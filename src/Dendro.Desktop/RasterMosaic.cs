using System.IO;
using System.IO.Enumeration;
using Dendro.Core.Tabular;

namespace Dendro.Desktop;

internal enum RasterMosaicMethod { First, Last, Maximum, Minimum, Mean }
internal enum RasterMosaicResampling { Nearest, Bilinear, Cubic, Lanczos }
internal sealed record RasterMosaicOptions(string InputFolder, string Pattern, string OutputPath, bool Batch, string GroupPattern,
    RasterMosaicMethod Method, float? NoData, double? Resolution, int EpsgIfMissing, RasterMosaicResampling Resampling, bool Overwrite);
internal sealed record RasterMosaicOutput(string Path, int Width, int Height, int Bands, int Epsg);
internal sealed record RasterMosaicResult(RasterMosaicOutput[] Outputs, int InputCount);
internal sealed record RasterMosaicGroup(string Name, string OutputName, string[] Files);

internal static class RasterMosaic
{
    private const int MaxOutputSamples = 40_000_000;
    private const double HugeThreshold = 1e20;
    private sealed record Source(string Path, GeoTiffMetadata Metadata)
    {
        internal double Right => Metadata.Right;
        internal double Top => Metadata.Top;
        internal bool IsNoData(float value) => !float.IsFinite(value) || Math.Abs((double)value) > HugeThreshold
            || !float.IsNaN(Metadata.NoData) && value == Metadata.NoData;
    }

    internal static RasterMosaicOutput MergeFiles(string[] paths, string target, RasterMosaicMethod method,
        RasterMosaicResampling resampling, int epsgIfMissing = 0, IProgress<TableProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        if (paths.Length < 2) throw new InvalidDataException("O mosaico exige ao menos dois GeoTIFFs com o sufixo selecionado na mesma pasta.");
        string folder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? Environment.CurrentDirectory;
        var options = new RasterMosaicOptions(folder, "*.tif", target, false, "", method, null, null, epsgIfMissing, resampling, true);
        var result = MergeOne(paths, target, options, 0, 1, progress, cancellationToken);
        return new(target, result.Width, result.Height, result.Bands, result.Epsg);
    }

    internal static RasterMosaicResult Run(RasterMosaicOptions options, IProgress<TableProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(options.InputFolder)) throw new DirectoryNotFoundException("A pasta de entrada não existe.");
        if (string.IsNullOrWhiteSpace(options.Pattern)) throw new InvalidDataException("Informe o padrão dos arquivos, por exemplo *.tif.");
        if (!options.Batch && string.IsNullOrWhiteSpace(options.OutputPath)) throw new InvalidDataException("Informe o arquivo GeoTIFF de saída.");
        if (options.Batch && string.IsNullOrWhiteSpace(options.OutputPath)) throw new InvalidDataException("Informe a pasta de saída.");
        if (!options.Batch && Path.GetExtension(options.OutputPath) is string extension
            && !extension.Equals(".tif", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("O arquivo de saída precisa ter extensão .tif ou .tiff.");
        if (options.Resolution is double resolution && (!(resolution > 0) || !double.IsFinite(resolution)))
            throw new InvalidDataException("A resolução deve ser positiva e finita.");

        string[] files = Directory.EnumerateFiles(options.InputFolder, "*", SearchOption.TopDirectoryOnly)
            .Where(path => FileSystemName.MatchesSimpleExpression(options.Pattern, Path.GetFileName(path), ignoreCase: true))
            .Where(path => Path.GetExtension(path).Equals(".tif", StringComparison.OrdinalIgnoreCase)
                || Path.GetExtension(path).Equals(".tiff", StringComparison.OrdinalIgnoreCase))
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) throw new InvalidDataException($"Nenhum GeoTIFF corresponde ao padrão '{options.Pattern}'.");

        string[] excluded = options.Batch ? [] : [Path.GetFullPath(options.OutputPath)];
        files = files.Where(path => !excluded.Any(output => string.Equals(Path.GetFullPath(path), output, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (files.Length == 0) throw new InvalidDataException("A pasta contém apenas o arquivo de saída selecionado.");

        RasterMosaicGroup[] groups = BuildGroups(files, options);
        if (groups.Length == 0) throw new InvalidDataException("Nenhum GeoTIFF corresponde ao padrão ou ao marcador de grupo informado.");
        if (options.Batch) Directory.CreateDirectory(options.OutputPath);
        var outputs = new List<RasterMosaicOutput>();
        int groupIndex = 0, groupCount = groups.Length;
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string target = options.Batch
                ? Path.Combine(options.OutputPath, SafeName(group.OutputName) + ".tif")
                : Path.GetFullPath(options.OutputPath);
            if (!options.Overwrite && File.Exists(target)) throw new IOException($"O arquivo de saída já existe: {target}");
            var result = MergeOne(group.Files, target, options, groupIndex, groupCount, progress, cancellationToken);
            outputs.Add(new(target, result.Width, result.Height, result.Bands, result.Epsg));
            groupIndex++;
        }
        return new(outputs.ToArray(), groups.Sum(group => group.Files.Length));
    }

    private static RasterMosaicGroup[] BuildGroups(string[] files, RasterMosaicOptions options)
    {
        if (!options.Batch) return [new("Mosaico", Path.GetFileNameWithoutExtension(options.OutputPath), files)];
        if (!string.IsNullOrWhiteSpace(options.GroupPattern))
        {
            string marker = options.GroupPattern.Trim();
            return files.Where(path => Path.GetFileNameWithoutExtension(path).Contains(marker, StringComparison.OrdinalIgnoreCase))
                .GroupBy(path => PrefixBefore(Path.GetFileNameWithoutExtension(path), marker), StringComparer.OrdinalIgnoreCase)
                .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    string name = group.Key.Length > 0 ? group.Key : marker.Trim('_', '-', ' ');
                    return new RasterMosaicGroup(name, name + marker + "_mosaic", group.ToArray());
                }).ToArray();
        }
        return files.GroupBy(Suffix, StringComparer.OrdinalIgnoreCase).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase)
            .Select(group => new RasterMosaicGroup(group.Key, group.Key + "_mosaic", group.ToArray())).ToArray();
    }

    private static (int Width, int Height, int Bands, int Epsg) MergeOne(string[] paths, string target,
        RasterMosaicOptions options, int groupIndex, int groupCount, IProgress<TableProgress>? progress, CancellationToken token)
    {
        if (paths.Length == 0) throw new InvalidDataException("Um grupo de mosaico não contém arquivos.");
        int ReadProgress(int done, int total) => (int)Math.Round(8 + 75.0 * (groupIndex + (double)done / Math.Max(1, total)) / groupCount);
        var sources = new List<Source>(paths.Length);
        for (int i = 0; i < paths.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new(ReadProgress(i, paths.Length), $"Lendo GeoTIFF {i + 1:N0}/{paths.Length:N0}: {Path.GetFileName(paths[i])}"));
            GeoTiffMetadata metadata = GeoTiffReader.ReadNumericRasterMetadata(paths[i], options.EpsgIfMissing, allowMissingCrs: true);
            if (sources.Count > 0)
            {
                Source reference = sources[0];
                if (metadata.Bands != reference.Metadata.Bands) throw new InvalidDataException("Todos os GeoTIFFs precisam ter a mesma quantidade de bandas.");
                if (metadata.Epsg != reference.Metadata.Epsg) throw new InvalidDataException("Os GeoTIFFs precisam ter o mesmo EPSG (ou todos estar sem CRS). Reprojeção não é realizada.");
            }
            sources.Add(new(paths[i], metadata));
        }

        Source first = sources[0];
        double dx = options.Resolution ?? first.Metadata.CellWidth, dy = options.Resolution ?? first.Metadata.CellHeight;
        if (!(dx > 0) || !(dy > 0) || !double.IsFinite(dx) || !double.IsFinite(dy)) throw new InvalidDataException("Resolução GeoTIFF inválida.");
        double xmin = sources.Min(source => source.Metadata.XMin), sourceYMin = sources.Min(source => source.Metadata.YMin);
        double xmax = sources.Max(source => source.Right), ymax = sources.Max(source => source.Top);
        int width = checked((int)Math.Ceiling((xmax - xmin) / dx - 1e-10));
        int height = checked((int)Math.Ceiling((ymax - sourceYMin) / dy - 1e-10));
        if (width < 1 || height < 1 || (long)width * height * first.Metadata.Bands > MaxOutputSamples)
            throw new InvalidDataException("O mosaico excede o limite de 40 milhões de amostras raster.");
        double outputTop = ymax, ymin = ymax - height * dy;
        float nodata = options.NoData ?? (float.IsFinite(first.Metadata.NoData) ? first.Metadata.NoData : -9999f);
        var output = new float[checked(width * height * first.Metadata.Bands)]; Array.Fill(output, nodata);
        int[] samplesPerSource = new int[sources.Count];
        for (int sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            token.ThrowIfCancellationRequested();
            Source source = sources[sourceIndex]; GeoTiffMetadata metadata = source.Metadata;
            progress?.Report(new(ReadProgress(sourceIndex, sources.Count), $"Lendo pixels: {Path.GetFileName(source.Path)}"));
            var (grid, epsg) = GeoTiffReader.ReadNumericRaster(source.Path, options.EpsgIfMissing, allowMissingCrs: true);
            if (epsg != metadata.Epsg || grid.Width != metadata.Width || grid.Height != metadata.Height || grid.Bands != metadata.Bands)
                throw new InvalidDataException($"O GeoTIFF mudou durante o processamento: {Path.GetFileName(source.Path)}.");
            int col0 = Math.Clamp((int)Math.Floor((metadata.XMin - xmin) / dx), 0, width);
            int col1 = Math.Clamp((int)Math.Ceiling((source.Right - xmin) / dx), 0, width);
            int row0 = Math.Clamp((int)Math.Floor((outputTop - source.Top) / dy), 0, height);
            int row1 = Math.Clamp((int)Math.Ceiling((outputTop - metadata.YMin) / dy), 0, height);
            for (int row = row0; row < row1; row++)
            {
                if ((row & 63) == 0) { token.ThrowIfCancellationRequested(); progress?.Report(new(ReadProgress(sourceIndex, sources.Count), $"Mosaico {groupIndex + 1:N0}/{groupCount:N0}: camada {sourceIndex + 1:N0}/{sources.Count:N0}")); }
                double worldY = outputTop - (row + .5) * dy;
                if (worldY < metadata.YMin || worldY >= source.Top) continue;
                for (int col = col0; col < col1; col++)
                {
                    double worldX = xmin + (col + .5) * dx;
                    if (worldX < metadata.XMin || worldX >= source.Right) continue;
                    double sx = (worldX - metadata.XMin) / metadata.CellWidth - .5;
                    double sy = (source.Top - worldY) / metadata.CellHeight - .5;
                    int baseIndex = checked((row * width + col) * grid.Bands);
                    bool any = false;
                    for (int band = 0; band < grid.Bands; band++)
                    {
                        float sample = Sample(grid, sx, sy, band, source.IsNoData, options.Resampling);
                        if (!float.IsFinite(sample) || Math.Abs((double)sample) > HugeThreshold) continue;
                        any = true;
                        int index = baseIndex + band; float old = output[index]; bool oldValid = IsOutputValid(old, nodata);
                        output[index] = options.Method switch
                        {
                            RasterMosaicMethod.First => oldValid ? old : sample,
                            RasterMosaicMethod.Last => sample,
                            RasterMosaicMethod.Maximum => oldValid ? Math.Max(old, sample) : sample,
                            RasterMosaicMethod.Minimum => oldValid ? Math.Min(old, sample) : sample,
                            RasterMosaicMethod.Mean => oldValid ? (old + sample) / 2f : sample,
                            _ => throw new ArgumentOutOfRangeException(nameof(options.Method)),
                        };
                    }
                    if (any) samplesPerSource[sourceIndex]++;
                }
            }
        }
        token.ThrowIfCancellationRequested();
        if (samplesPerSource.All(count => count == 0)) throw new InvalidDataException("Nenhum pixel válido foi encontrado nas entradas.");
        for (int i = 0; i < output.Length; i++)
            if (!float.IsFinite(output[i]) || Math.Abs((double)output[i]) > HugeThreshold) output[i] = nodata;
        var mosaic = new AsciiGrid(width, height, xmin, ymin, dx, dy, nodata, output, first.Metadata.Bands);
        Directory.CreateDirectory(Path.GetDirectoryName(target) ?? Environment.CurrentDirectory);
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp.tif";
        try
        {
            progress?.Report(new(ReadProgress(paths.Length, paths.Length), "Gravando GeoTIFF float32 sem compressão…"));
            if (first.Metadata.Epsg > 0) AsciiGridGeoTiff.Write(temp, mosaic, first.Metadata.Epsg); else AsciiGridGeoTiff.WriteWithoutCrs(temp, mosaic);
            File.Move(temp, target, options.Overwrite);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        return (width, height, first.Metadata.Bands, first.Metadata.Epsg);
    }

    private static float Sample(AsciiGrid grid, double x, double y, int band, Func<float, bool> isNoData, RasterMosaicResampling method)
    {
        float At(int col, int row)
        {
            if (col < 0 || row < 0 || col >= grid.Width || row >= grid.Height) return float.NaN;
            float value = grid.Values[(row * grid.Width + col) * grid.Bands + band];
            return isNoData(value) ? float.NaN : value;
        }
        if (method == RasterMosaicResampling.Nearest)
            return At((int)Math.Floor(x + .5), (int)Math.Floor(y + .5));
        int radius = method switch { RasterMosaicResampling.Bilinear => 1, RasterMosaicResampling.Cubic => 2, _ => 3 };
        int startX = (int)Math.Floor(x) - radius + 1, startY = (int)Math.Floor(y) - radius + 1;
        double sum = 0, weightSum = 0;
        for (int row = startY; row <= Math.Floor(y) + radius; row++)
        for (int col = startX; col <= Math.Floor(x) + radius; col++)
        {
            double wx = Kernel(x - col, method), wy = Kernel(y - row, method), weight = wx * wy;
            if (weight == 0) continue;
            float value = At(col, row);
            if (!float.IsFinite(value)) continue;
            sum += value * weight; weightSum += weight;
        }
        if (Math.Abs(weightSum) < 1e-12) return float.NaN;
        double sample = sum / weightSum;
        return double.IsFinite(sample) && Math.Abs(sample) <= float.MaxValue ? (float)sample : float.NaN;
    }

    private static double Kernel(double distance, RasterMosaicResampling method)
    {
        double x = Math.Abs(distance);
        if (method == RasterMosaicResampling.Bilinear) return Math.Max(0, 1 - x);
        if (method == RasterMosaicResampling.Cubic)
        {
            const double a = -.5;
            if (x < 1) return (a + 2) * x * x * x - (a + 3) * x * x + 1;
            if (x < 2) return a * x * x * x - 5 * a * x * x + 8 * a * x - 4 * a;
            return 0;
        }
        if (x == 0) return 1;
        if (x >= 3) return 0;
        double pix = Math.PI * x;
        return (Math.Sin(pix) / pix) * (Math.Sin(pix / 3) / (pix / 3));
    }

    private static bool IsOutputValid(float value, float nodata) => float.IsFinite(value) && (float.IsNaN(nodata) || value != nodata);
    private static string Suffix(string path) { string stem = Path.GetFileNameWithoutExtension(path); int split = stem.LastIndexOf('_'); return split >= 0 && split < stem.Length - 1 ? stem[(split + 1)..] : stem; }
    private static string PrefixBefore(string stem, string marker)
    {
        int index = stem.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        return (index < 0 ? stem : stem[..index]).TrimEnd('_', '-', ' ');
    }
    private static string SafeName(string value)
    {
        foreach (char invalid in Path.GetInvalidFileNameChars()) value = value.Replace(invalid, '_');
        return string.IsNullOrWhiteSpace(value) ? "mosaico" : value;
    }
}
