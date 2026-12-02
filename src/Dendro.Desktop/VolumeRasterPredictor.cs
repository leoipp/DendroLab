using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using Dendro.Core.NeuralNetworks;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal sealed record VolumePredictionResult(string[] Outputs, int Width, int Height, int ValidPixels,
    double Minimum, double Mean, double Maximum, double StandardDeviation, int TreeCount);

internal sealed record VolumeStandAttributes(double AgeMonths, string Regional, string Regime);

internal static class VolumeRasterPredictor
{
    private const int MaxPredictionCells = 20_000_000;
    private const float OutputNoData = -9999;

    private sealed record FeaturePlan(string Name, int RasterIndex, FeaturePlan? Left, FeaturePlan? Right)
    {
        public double At(int pixel, float[][] rasters, VolumeStandAttributes stand) => Left is null
            ? RasterIndex >= 0 ? rasters[RasterIndex][pixel]
                : IsAgeFeature(Name) ? stand.AgeMonths
                : TryDummy(Name, out string category, out string value) ? DummyValue(category, value, stand)
                : throw new InvalidDataException($"Feature do modelo não pode ser montada: {Name}.")
            : Left.At(pixel, rasters, stand) * Right!.At(pixel, rasters, stand);
    }
    private sealed class GroupVolumeStats
    {
        internal List<float> Values { get; } = [];
    }
    private sealed class WorkerStats(int featureCount)
    {
        public double[] Features { get; } = new double[featureCount];
        public int Count;
        public double Minimum = double.PositiveInfinity, Maximum = double.NegativeInfinity, Sum, Squares;
    }

    internal static string[] RasterFeatures(IEnumerable<string> features)
    {
        var result = new List<string>();
        foreach (string feature in features)
        {
            if (SplitInteraction(feature) is not null || TryDummy(feature, out _, out _)) continue;
            string normalized = Normalize(feature);
            if (normalized is "regional" or "regime" or "rotacao" || IsAgeFeature(feature)) continue;
            result.Add(feature);
        }
        return result.ToArray();
    }

    internal static Dictionary<string, string> DetectRasterPaths(string folder, IEnumerable<string> featureNames)
    {
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("Selecione uma pasta existente com os rasters de entrada.");
        string[] required = RasterFeatures(featureNames);
        string[] files = Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(path => Path.GetExtension(path).Equals(".tif", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(path).Equals(".tiff", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string path in files)
        {
            var matches = required.Where(feature => FeatureTokens(feature).Any(token => ContainsToken(Path.GetFileNameWithoutExtension(path), token))).ToArray();
            if (matches.Length > 1)
                throw new InvalidDataException($"O arquivo '{Path.GetFileName(path)}' corresponde a mais de uma feature: {string.Join(", ", matches)}.");
            if (matches.Length == 0) continue;
            if (found.TryGetValue(matches[0], out string? previous))
                throw new InvalidDataException($"Mais de um raster corresponde a '{matches[0]}': '{Path.GetFileName(previous)}' e '{Path.GetFileName(path)}'.");
            found.Add(matches[0], Path.GetFullPath(path));
        }
        return found;
    }

    internal static VolumePredictionResult Generate(SklearnRandomForestModel model, IReadOnlyDictionary<string, string> rasterPaths,
        string referenceRaster, string shapePath, string ageField, string regimeField, string regionalField, string summaryKeyField,
        string outputFolder, string? outputName, bool saveUncertainty,
        IProgress<TableProgress> progress, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string[] required = RasterFeatures(model.FeatureNames);
        string[] missing = required.Where(feature => !rasterPaths.ContainsKey(feature)).ToArray();
        if (missing.Length > 0) throw new InvalidOperationException("Selecione rasters para todas as features: " + string.Join(", ", missing));

        var reference = Read(referenceRaster);
        var target = reference.Grid;
        int pixels = checked(target.Width * target.Height);
        if (pixels > MaxPredictionCells) throw new InvalidDataException($"A grade contém {pixels:N0} células; o limite desta operação é {MaxPredictionCells:N0}.");
        if (reference.Epsg <= 0) throw new InvalidDataException("O raster de referência precisa conter o código EPSG.");

        progress.Report(new TableProgress(2, "Alinhando os rasters de entrada…"));
        var aligned = new float[required.Length][];
        var noData = new double[required.Length];
        for (int i = 0; i < required.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string feature = required[i], path = Path.GetFullPath(rasterPaths[feature]);
            var source = string.Equals(path, Path.GetFullPath(referenceRaster), StringComparison.OrdinalIgnoreCase)
                ? reference : Read(path);
            if (source.Epsg != reference.Epsg)
                aligned[i] = ReprojectBilinear(source, target, source.Epsg, reference.Epsg, cancellationToken);
            else
                aligned[i] = SameGrid(source.Grid, target) ? source.Grid.Values : ResampleBilinear(source.Grid, target, cancellationToken);
            noData[i] = source.Grid.NoData;
            progress.Report(new TableProgress(2 + (i + 1) * 10 / required.Length,
                $"Raster alinhado: {feature} ({i + 1}/{required.Length})"));
        }

        var vectorLayer = ShapefileReader.Read(shapePath, Path.GetFileNameWithoutExtension(shapePath));
        if (vectorLayer.Features.Any(feature => feature.Type != 5))
            throw new InvalidDataException("A camada selecionada precisa ser um shapefile de polígonos.");
        var dbf = DbfTable.Read(Path.ChangeExtension(shapePath, ".dbf"));
        int ageColumn = FindField(dbf, ageField), regimeColumn = FindField(dbf, regimeField), regionalColumn = FindField(dbf, regionalField);
        int summaryKeyColumn = FindField(dbf, summaryKeyField);
        ValidateOheMetadata(model);
        progress.Report(new TableProgress(12, "Associando os polígonos do shapefile aos pixels do raster P90…"));
        var (standRows, usedRows) = RasterizeStandRows(vectorLayer, dbf, target, reference.Epsg, cancellationToken);
        var attributes = new Dictionary<int, VolumeStandAttributes>();
        foreach (int row in usedRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string ageText = dbf.ReadValue(dbf.Rows[row], ageColumn);
            if (!TryParseAge(ageText, out double age) || age < 0)
                throw new InvalidDataException($"Idade inválida no registro {row + 1}: '{ageText}'. O campo deve estar em meses, como no treinamento.");
            string regime = NormalizeTrainingCategory("Regime", dbf.ReadValue(dbf.Rows[row], regimeColumn), model.OheCategories);
            string regional = NormalizeTrainingCategory("REGIONAL", dbf.ReadValue(dbf.Rows[row], regionalColumn), model.OheCategories);
            attributes[row] = new(age, regional, regime);
        }
        progress.Report(new TableProgress(18, $"Atributos validados em {usedRows.Count:N0} polígonos com pixels válidos…"));
        var plans = model.FeatureNames.Select(name => Compile(name, required)).ToArray();
        var prediction = new float[pixels]; Array.Fill(prediction, OutputNoData);
        var uncertainty = saveUncertainty ? new float[pixels] : [];
        if (saveUncertainty) Array.Fill(uncertainty, OutputNoData);
        int reported = 0, validPixels = 0;
        double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity, sum = 0, squares = 0;
        var statsLock = new object();
        progress.Report(new TableProgress(18, "Calculando volume pixel a pixel e gerando interações do modelo…"));
        var parallel = new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) };
        Parallel.For(0, pixels, parallel, () => new WorkerStats(plans.Length), (pixel, _, worker) =>
        {
            bool valid = true;
            int standRow = standRows[pixel];
            VolumeStandAttributes? stand = null;
            if (standRow < 0 || !attributes.TryGetValue(standRow, out stand)) valid = false;
            for (int r = 0; valid && r < aligned.Length; r++)
            {
                float value = aligned[r][pixel];
                if (!float.IsFinite(value) || (!double.IsNaN(noData[r]) && value == noData[r])) { valid = false; break; }
            }
            if (valid)
            {
                for (int f = 0; f < plans.Length; f++) worker.Features[f] = plans[f].At(pixel, aligned, stand!);
                var fit = model.Predict(worker.Features);
                if (double.IsFinite(fit.Mean) && double.IsFinite(fit.StandardDeviation)
                    && fit.Mean >= -float.MaxValue && fit.Mean <= float.MaxValue
                    && fit.StandardDeviation <= float.MaxValue)
                {
                    prediction[pixel] = (float)fit.Mean;
                    if (saveUncertainty) uncertainty[pixel] = (float)fit.StandardDeviation;
                    worker.Count++;
                    worker.Minimum = Math.Min(worker.Minimum, fit.Mean); worker.Maximum = Math.Max(worker.Maximum, fit.Mean);
                    worker.Sum += fit.Mean; worker.Squares += fit.Mean * fit.Mean;
                }
            }
            int complete = Interlocked.Increment(ref reported);
            if (complete % Math.Max(1, pixels / 80) == 0)
                progress.Report(new TableProgress(18 + 78.0 * complete / pixels, $"Predição de volume · {complete:N0}/{pixels:N0} pixels"));
            return worker;
        }, worker =>
        {
            lock (statsLock)
            {
                validPixels += worker.Count; minimum = Math.Min(minimum, worker.Minimum); maximum = Math.Max(maximum, worker.Maximum);
                sum += worker.Sum; squares += worker.Squares;
            }
        });
        cancellationToken.ThrowIfCancellationRequested();
        if (validPixels == 0) throw new InvalidDataException("Nenhum pixel válido para predição; confira NoData e cobertura dos rasters.");

        Directory.CreateDirectory(outputFolder);
        string safeName = SafeFileName(string.IsNullOrWhiteSpace(outputName) ? Path.GetFileNameWithoutExtension(shapePath) : outputName!);
        var predictionGrid = target with { NoData = OutputNoData, Values = prediction };
        string predictedPath = Path.Combine(outputFolder, safeName + "_volume_estimado.tif");
        AsciiGridGeoTiff.Write(predictedPath, predictionGrid, reference.Epsg);
        var outputs = new List<string> { predictedPath };
        if (saveUncertainty)
        {
            string uncertaintyPath = Path.Combine(outputFolder, safeName + "_volume_incerteza.tif");
            AsciiGridGeoTiff.Write(uncertaintyPath, target with { NoData = OutputNoData, Values = uncertainty }, reference.Epsg);
            outputs.Add(uncertaintyPath);
        }
        string summaryPath = Path.Combine(outputFolder, safeName + "_resumo_volume.xlsx");
        WriteGroupSummary(summaryPath, summaryKeyField, summaryKeyColumn, dbf, standRows, prediction, cancellationToken);
        outputs.Add(summaryPath);
        double mean = sum / validPixels, std = Math.Sqrt(Math.Max(0, squares / validPixels - mean * mean));
        progress.Report(new TableProgress(98, "Gravando rasters e resumo Excel da predição…"));
        return new(outputs.ToArray(), target.Width, target.Height, validPixels, minimum, mean, maximum, std, model.TreeCount);
    }

    private static void WriteGroupSummary(string path, string keyField, int keyColumn, DbfTable dbf, int[] standRows,
        float[] prediction, CancellationToken cancellationToken)
    {
        var groups = new Dictionary<string, GroupVolumeStats>(StringComparer.Ordinal);
        for (int pixel = 0; pixel < prediction.Length; pixel++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            float value = prediction[pixel];
            int row = standRows[pixel];
            if (row < 0 || !float.IsFinite(value) || value == OutputNoData) continue;
            string key = dbf.ReadValue(dbf.Rows[row], keyColumn).Trim();
            if (key.Length == 0) key = "(vazio)";
            if (!groups.TryGetValue(key, out GroupVolumeStats? stats)) groups[key] = stats = new GroupVolumeStats();
            stats.Values.Add(value);
        }
        IEnumerable<object?[]> Rows()
        {
            foreach (var group in groups.OrderBy(pair => pair.Key, StringComparer.CurrentCultureIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                List<float> values = group.Value.Values;
                values.Sort();
                double mean = values.Average(value => (double)value);
                double median = values.Count % 2 == 0
                    ? ((double)values[values.Count / 2 - 1] + values[values.Count / 2]) / 2
                    : values[values.Count / 2];
                double sumSquares = 0;
                foreach (float value in values) sumSquares += (value - mean) * (value - mean);
                double standardDeviation = values.Count > 1 ? Math.Sqrt(sumSquares / (values.Count - 1)) : 0;
                yield return [group.Key, (double)values.Count, mean, median, standardDeviation];
            }
        }
        StreamingExcelWriter.Write(path,
            [keyField, "Pixels", "Média (m³/ha)", "Mediana (m³/ha)", "Desvio padrão amostral (m³/ha)"], Rows(), cancellationToken);
    }

    private static (AsciiGrid Grid, int Epsg) Read(string path) => GeoTiffReader.ReadNumericRaster(path);

    private static bool SameGrid(AsciiGrid a, AsciiGrid b) => a.Width == b.Width && a.Height == b.Height
        && NearlyEqual(a.XMin, b.XMin) && NearlyEqual(a.YMin, b.YMin)
        && NearlyEqual(a.CellWidth, b.CellWidth) && NearlyEqual(a.CellHeight, b.CellHeight);

    private static float[] ResampleBilinear(AsciiGrid source, AsciiGrid target, CancellationToken cancellationToken) =>
        ResampleBilinear(source, target, (x, y) => new Point(x, y), cancellationToken);

    private static float[] ReprojectBilinear((AsciiGrid Grid, int Epsg) source, AsciiGrid target, int sourceEpsg, int targetEpsg,
        CancellationToken cancellationToken) => ResampleBilinear(source.Grid, target,
        (x, y) => GeoTiffReader.FromWorld(GeoTiffReader.ToWorld(new Point(x, y), targetEpsg), sourceEpsg), cancellationToken);

    private static float[] ResampleBilinear(AsciiGrid source, AsciiGrid target, Func<double, double, Point> project, CancellationToken cancellationToken)
    {
        int count = checked(target.Width * target.Height);
        var result = new float[count]; Array.Fill(result, float.IsFinite((float)source.NoData) ? (float)source.NoData : float.NaN);
        Parallel.For(0, target.Height, new ParallelOptions { CancellationToken = cancellationToken }, row =>
        {
            double y = target.YMin + (target.Height - row - .5) * target.CellHeight;
            for (int column = 0; column < target.Width; column++)
            {
                double x = target.XMin + (column + .5) * target.CellWidth;
                Point src = project(x, y);
                double col = (src.X - source.XMin) / source.CellWidth - .5;
                double sourceRow = (source.YMin + source.Height * source.CellHeight - src.Y) / source.CellHeight - .5;
                result[row * target.Width + column] = Bilinear(source, col, sourceRow);
            }
        });
        return result;
    }

    private static float Bilinear(AsciiGrid grid, double column, double row)
    {
        if (!double.IsFinite(column) || !double.IsFinite(row) || column < -.5 || column > grid.Width - .5 || row < -.5 || row > grid.Height - .5)
            return float.IsFinite((float)grid.NoData) ? (float)grid.NoData : float.NaN;
        int left = (int)Math.Floor(column), top = (int)Math.Floor(row);
        double fx = column - left, fy = row - top, weighted = 0, weights = 0;
        for (int dy = 0; dy <= 1; dy++)
        for (int dx = 0; dx <= 1; dx++)
        {
            int c = left + dx, r = top + dy;
            double weight = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy);
            if (weight <= 0 || c < 0 || c >= grid.Width || r < 0 || r >= grid.Height) continue;
            float sample = grid.Values[r * grid.Width + c];
            if (!float.IsFinite(sample) || (double.IsFinite(grid.NoData) && sample == grid.NoData)) continue;
            weighted += weight * sample; weights += weight;
        }
        return weights > 0 ? (float)(weighted / weights) : float.IsFinite((float)grid.NoData) ? (float)grid.NoData : float.NaN;
    }

    private static FeaturePlan Compile(string feature, string[] rasterFeatures)
    {
        var interaction = SplitInteraction(feature);
        if (interaction is not null) return new(feature, -1, Compile(interaction.Value.Left, rasterFeatures), Compile(interaction.Value.Right, rasterFeatures));
        if (TryDummy(feature, out string category, out string value))
            return new(feature, -1, null, null);
        if (IsAgeFeature(feature)) return new(feature, -1, null, null);
        int index = Array.IndexOf(rasterFeatures, feature);
        return index >= 0 ? new(feature, index, null, null)
            : throw new InvalidDataException($"Feature do modelo não pode ser montada: {feature}.");
    }

    private static (string Left, string Right)? SplitInteraction(string feature)
    {
        foreach (string separator in new[] { "__x__", " × ", "*" })
        {
            int index = feature.IndexOf(separator, StringComparison.Ordinal);
            if (index >= 0) return (feature[..index].Trim(), feature[(index + separator.Length)..].Trim());
        }
        return null;
    }

    private static bool TryDummy(string feature, out string category, out string value)
    {
        string normalized = Normalize(feature);
        foreach (string prefix in new[] { "regional", "regime", "rotacao" })
        {
            if (!normalized.StartsWith(prefix + "_", StringComparison.Ordinal)) continue;
            category = prefix; value = feature.Length > prefix.Length ? feature[(prefix.Length + 1)..].Trim() : "";
            return true;
        }
        category = value = "";
        return false;
    }

    private static double DummyValue(string category, string value, VolumeStandAttributes attributes)
    {
        string observed = category == "regional" ? attributes.Regional : attributes.Regime;
        return Canonical(observed) == Canonical(value) ? 1 : 0;
    }

    private static bool IsAgeFeature(string feature)
    {
        string normalized = Canonical(feature);
        return normalized.StartsWith("idade", StringComparison.Ordinal) || normalized.StartsWith("age", StringComparison.Ordinal);
    }

    private static void ValidateOheMetadata(SklearnRandomForestModel model)
    {
        foreach (string field in new[] { "Regime", "REGIONAL" })
        {
            if (!model.OheCategories.TryGetValue(field, out string[]? categories) || categories.Length == 0)
                throw new InvalidDataException($"O modelo não contém as categorias de treinamento de {field}; não é possível reproduzir o one-hot encoding com segurança.");
            foreach (string category in categories)
                if (!model.FeatureNames.Any(feature => TryDummy(feature, out string name, out string value)
                    && Canonical(name) == Canonical(field) && Canonical(value) == Canonical(category)))
                    throw new InvalidDataException($"A categoria '{category}' de {field} não tem uma coluna one-hot no modelo.");
        }
    }

    private static string NormalizeTrainingCategory(string field, string raw, IReadOnlyDictionary<string, string[]> categories)
    {
        if (!categories.TryGetValue(field, out string[]? expected))
            throw new InvalidDataException($"Categorias de treinamento para {field} não encontradas no modelo.");
        string observed = raw.Trim();
        if (Canonical(field) == "regime")
            observed = Canonical(observed) switch { "p" => "Alto fuste", "r" => "Talhadia", _ => observed };
        string? matched = expected.FirstOrDefault(category => Canonical(category) == Canonical(observed));
        return matched ?? throw new InvalidDataException($"Valor '{raw}' no campo {field} não existe nas categorias do treinamento: {string.Join(", ", expected)}.");
    }

    private static int FindField(DbfTable dbf, string name)
    {
        int index = dbf.Fields.FindIndex(field => field.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 ? index : throw new InvalidDataException($"O campo '{name}' não existe no DBF do shapefile.");
    }

    private static bool TryParseAge(string text, out double age) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.GetCultureInfo("pt-BR"), out age)
        || double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out age);

    private static (int[] RasterRows, HashSet<int> UsedRows) RasterizeStandRows(GisLayer layer, DbfTable dbf,
        AsciiGrid raster, int epsg, CancellationToken cancellationToken)
    {
        int[] rows = new int[checked(raster.Width * raster.Height)]; Array.Fill(rows, -1);
        var usedRows = new HashSet<int>();
        double rasterTop = raster.YMin + raster.Height * raster.CellHeight;
        for (int fi = 0; fi < layer.Features.Length; fi++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GisFeature feature = layer.Features[fi];
            int record = feature.RecordIndex >= 0 ? feature.RecordIndex : fi;
            if (record >= dbf.Rows.Count || dbf.Rows[record][0] == (byte)'*') continue;
            Point[][] rings = feature.Parts.Select(part => part.Select(point => GeoTiffReader.FromWorld(point, epsg)).ToArray()).ToArray();
            Point[] all = rings.SelectMany(ring => ring).ToArray();
            if (all.Length < 3) continue;
            double minX = all.Min(point => point.X), maxX = all.Max(point => point.X);
            double minY = all.Min(point => point.Y), maxY = all.Max(point => point.Y);
            int colStart = Math.Clamp((int)Math.Floor((minX - raster.XMin) / raster.CellWidth), 0, raster.Width);
            int colEnd = Math.Clamp((int)Math.Ceiling((maxX - raster.XMin) / raster.CellWidth), 0, raster.Width);
            int rowStart = Math.Clamp((int)Math.Floor((rasterTop - maxY) / raster.CellHeight), 0, raster.Height);
            int rowEnd = Math.Clamp((int)Math.Ceiling((rasterTop - minY) / raster.CellHeight), 0, raster.Height);
            for (int row = rowStart; row < rowEnd; row++)
            for (int col = colStart; col < colEnd; col++)
            {
                double x = raster.XMin + (col + .5) * raster.CellWidth;
                double y = rasterTop - (row + .5) * raster.CellHeight;
                if (!RasterShapeClipper.Contains(rings, new Point(x, y))) continue;
                int pixel = row * raster.Width + col;
                if (rows[pixel] >= 0 && rows[pixel] != record)
                    throw new InvalidDataException($"Os polígonos dos registros {rows[pixel] + 1} e {record + 1} se sobrepõem na grade do raster. Corrija a sobreposição para evitar atribuir atributos ambíguos.");
                rows[pixel] = record;
                usedRows.Add(record);
            }
        }
        if (usedRows.Count == 0)
            throw new InvalidDataException("Nenhum pixel do raster P90 ficou dentro de um polígono válido do shapefile.");
        return (rows, usedRows);
    }

    private static IEnumerable<string> FeatureTokens(string feature)
    {
        string normalized = Normalize(feature);
        yield return CanonicalToken(normalized);
        if (normalized.StartsWith("elev_", StringComparison.Ordinal)) yield return CanonicalToken(normalized[5..]);
        var p = Regex.Match(normalized, "p(\\d+)");
        if (p.Success) yield return "p" + p.Groups[1].Value;
        if (normalized.Contains("idade", StringComparison.Ordinal) || normalized.Contains("age", StringComparison.Ordinal)) { yield return "idade"; yield return "age"; }
        if (normalized.Contains("curt", StringComparison.Ordinal) || normalized.Contains("cub", StringComparison.Ordinal))
        { yield return "cub"; yield return "curt"; yield return "cubicmean"; yield return "cubmean"; }
        if (normalized.Contains("stddev", StringComparison.Ordinal) || Regex.IsMatch(normalized, "(^|_)std($|_)"))
        { yield return "std"; yield return "stddev"; }
    }

    private static bool ContainsToken(string stem, string token)
    {
        if (token.Length == 0) return false;
        string normalized = CanonicalToken(stem);
        return Regex.IsMatch(normalized, "(?<![a-z0-9])" + Regex.Escape(token) + "(?![a-z0-9])", RegexOptions.IgnoreCase)
            || normalized.Equals(token, StringComparison.OrdinalIgnoreCase);
    }

    private static string Normalize(string value) => Regex.Replace(value.Trim().ToLowerInvariant(), "\\s+", "_");
    private static string CanonicalToken(string value)
    {
        string decomposed = value.Normalize(NormalizationForm.FormD);
        string ascii = new string(decomposed.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(ascii.ToLowerInvariant(), "[^a-z0-9]+", "_").Trim('_');
    }
    private static string Canonical(string value)
    {
        string decomposed = value.Normalize(NormalizationForm.FormD);
        return new string(decomposed.Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
            .Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }
    private static bool NearlyEqual(double a, double b) => Math.Abs(a - b) <= Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b))) * 1e-10;
    private static string SafeFileName(string value)
    {
        string invalid = new string(Path.GetInvalidFileNameChars());
        string name = new string(value.Where(ch => !invalid.Contains(ch) && !char.IsControl(ch)).ToArray()).Trim().TrimEnd('.');
        return name.Length == 0 ? "talhao" : name;
    }
}
