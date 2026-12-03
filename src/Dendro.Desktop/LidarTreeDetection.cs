using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Kuoste.LasZipNetStandard;
using NetTopologySuite.Features;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO.Esri;

namespace Dendro.Desktop;

internal sealed record LidarTreeDetectionOptions(string InputFolder, string OutputFolder,
    int Epsg, bool Recursive, double GridSize = 0.25, int Percentile = 85, double NeighborRadius = 0.45,
    double GaussianSigma = 0.25, double NmsDistance = 2.25, double MinimumHeight = 9,
    int MinimumPoints = 3, double BlockSize = 100, double BlockBuffer = 3,
    LidarTreeAlgorithm Algorithm = LidarTreeAlgorithm.PercentileSurfaceNms);
internal enum LidarTreeAlgorithm { PercentileSurfaceNms, VariableWindowLocalMax, PointCloudSpacing }
internal sealed record LidarTreeCandidate(double X, double Y, double Height, string Source);
internal sealed record LidarTreeFileSummary(string File, long PointsTotal, long PointsAboveMinimum, int Trees, double Seconds, string Status);

/// <summary>Individual-tree detection on normalized LAS/LAZ clouds, using a P85 canopy surface.</summary>
internal static class LidarTreeDetection
{
    private readonly record struct Point3(double X, double Y, double Z);
    private const int MaxGridCells = 16_000_000;
    private const int MaxBlockPoints = 2_000_000;
    private const int OpenSpoolFiles = 32;

    internal static async Task<bool> RunAsync(LidarTreeDetectionOptions options, IProgress<string> log,
        IProgress<int> progress, CancellationToken token)
    {
        Validate(options);
        string[] files = Directory.EnumerateFiles(options.InputFolder, "*.*",
                options.Recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(p => Path.GetExtension(p).Equals(".las", StringComparison.OrdinalIgnoreCase)
                     || Path.GetExtension(p).Equals(".laz", StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 0) throw new InvalidDataException("Nenhum arquivo LAS/LAZ foi encontrado na pasta selecionada.");

        Directory.CreateDirectory(options.OutputFolder);
        var all = new List<LidarTreeCandidate>();
        var summaries = new List<LidarTreeFileSummary>();
        bool allOk = true;
        for (int i = 0; i < files.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            string file = files[i]; var timer = System.Diagnostics.Stopwatch.StartNew();
            log.Report($"\nNuvem {i + 1}/{files.Length}: {Path.GetFileName(file)}");
            try
            {
                var result = await Task.Run(() => ProcessFile(file, options, log, token), token);
                log.Report($"Pontos lidos: {result.Total:N0}; pontos com altura ≥ {options.MinimumHeight:0.##} m: {result.AboveMinimum:N0}.");
                var trees = result.Trees;
                all.AddRange(trees);
                summaries.Add(new(Path.GetFileName(file), result.Total, result.AboveMinimum, trees.Count, timer.Elapsed.TotalSeconds, "OK"));
                log.Report($"Árvores candidatas: {trees.Count:N0} ({timer.Elapsed.TotalSeconds:0.0} s).");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                allOk = false;
                summaries.Add(new(Path.GetFileName(file), 0, 0, 0, timer.Elapsed.TotalSeconds, "ERRO: " + ex.Message));
                log.Report($"ERRO em {Path.GetFileName(file)}: {ex.Message}");
            }
            progress.Report((i + 1) * 75 / files.Length);
        }
        if (all.Count == 0)
        {
            WriteSummary(Path.Combine(options.OutputFolder, "RESUMO_ITS.csv"), summaries);
            throw new InvalidDataException("Nenhuma árvore foi detectada. Confira o CRS, os dados normalizados e MIN_HEIGHT.");
        }

        log.Report("NMS global: removendo detecções próximas entre blocos e arquivos…");
        var final = await Task.Run(() => SpatialNms(all, options, token), token);
        string stem = "ARVORES_LIDAR_ITS";
        WriteShapefile(Path.Combine(options.OutputFolder, stem + ".shp"), final, options);
        WriteGeoJson(Path.Combine(options.OutputFolder, stem + ".geojson"), final, options);
        WriteCsv(Path.Combine(options.OutputFolder, stem + ".csv"), final, options);
        WriteSummary(Path.Combine(options.OutputFolder, "RESUMO_ITS.csv"), summaries);
        progress.Report(100);
        log.Report($"Concluído: {all.Count:N0} candidatos, {final.Count:N0} árvores após NMS global.");
        log.Report($"Saídas: {stem}.shp, {stem}.geojson, {stem}.csv e RESUMO_ITS.csv em {options.OutputFolder}");
        return allOk;
    }

    private static void WriteShapefile(string path, List<LidarTreeCandidate> trees, LidarTreeDetectionOptions options)
    {
        foreach (string extension in new[] { ".shp", ".shx", ".dbf", ".prj", ".cpg" })
        {
            string sidecar = Path.ChangeExtension(path, extension);
            if (File.Exists(sidecar)) File.Delete(sidecar);
        }
        var factory = new GeometryFactory();
        var features = trees.Select((tree, index) =>
        {
            var attributes = new AttributesTable
            {
                { "ID", index + 1 },
                { "ARQ_LAS", tree.Source },
                { "Z_PICO", tree.Height },
                { "ALGORITMO", AlgorithmName(options.Algorithm) },
            };
            var point = factory.CreatePoint(new CoordinateZ(tree.X, tree.Y, tree.Height));
            return new Feature(point, attributes);
        }).ToArray();
        Shapefile.WriteAllFeatures(features, path);
        string? wkt = ProjectionWkt(options.Epsg);
        if (wkt != null) File.WriteAllText(Path.ChangeExtension(path, ".prj"), wkt, new UTF8Encoding(false));
        File.WriteAllText(Path.ChangeExtension(path, ".cpg"), "UTF-8", new UTF8Encoding(false));
    }

    private static string? ProjectionWkt(int epsg)
    {
        const string geographic = "GEOGCS[\"GCS_SIRGAS_2000\",DATUM[\"D_SIRGAS_2000\",SPHEROID[\"GRS_1980\",6378137,298.257222101]],PRIMEM[\"Greenwich\",0],UNIT[\"Degree\",0.0174532925199433]]";
        if (epsg == 0) return null;
        if (epsg == 4326)
            return "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]";
        if (epsg == 3857)
            return "PROJCS[\"WGS 84 / Pseudo-Mercator\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]],PROJECTION[\"Mercator_Auxiliary_Sphere\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",0],PARAMETER[\"scale_factor\",1],PARAMETER[\"false_easting\",0],PARAMETER[\"false_northing\",0],UNIT[\"metre\",1]]";
        bool sirgas = epsg is >= 31960 and <= 31985;
        int zone = sirgas ? epsg - 31960 : epsg is >= 32601 and <= 32660 ? epsg - 32600 : epsg is >= 32701 and <= 32760 ? epsg - 32700 : 0;
        if (zone is < 1 or > 60) throw new InvalidOperationException($"EPSG:{epsg} não é compatível com o formato de projeção usado pela Detecção de Árvores. Use EPSG:4326, EPSG:3857, UTM WGS 84 (326xx/327xx) ou SIRGAS 2000 / UTM (319xx).");
        string geog = sirgas ? geographic : "GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563]],PRIMEM[\"Greenwich\",0],UNIT[\"degree\",0.0174532925199433]]";
        int southern = sirgas || epsg >= 32701 ? 1 : 0;
        string name = sirgas ? $"SIRGAS 2000 / UTM zone {zone}{(southern == 1 ? "S" : "N")}" : $"WGS 84 / UTM zone {zone}{(southern == 1 ? "S" : "N")}";
        return $"PROJCS[\"{name}\",{geog},PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",{zone * 6 - 183}],PARAMETER[\"scale_factor\",0.9996],PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",{(southern == 1 ? 10000000 : 0)}],UNIT[\"metre\",1]]";
    }

    private static (List<LidarTreeCandidate> Trees, long Total, long AboveMinimum) ProcessFile(string file,
        LidarTreeDetectionOptions options, IProgress<string> log, CancellationToken token)
    {
        string temp = Path.Combine(options.OutputFolder, ".its_work_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var spool = new BlockSpool(temp, options.BlockSize, options.BlockBuffer);
            long total, above = 0;
            using (var reader = new LasZip(out string version))
            {
                if (!reader.OpenReader(file)) throw new InvalidDataException($"LASzip não conseguiu abrir {Path.GetFileName(file)}. Verifique se o arquivo está íntegro e se a arquitetura é x64.");
                var header = reader.GetReaderHeader();
                total = checked((long)Math.Max(header.NumberOfPointRecords, header.ExtendedNumberOfPointRecords));
                var point = new LasPoint();
                for (ulong i = 0; i < (ulong)total; i++)
                {
                    if ((i & 0x3FFFF) == 0) token.ThrowIfCancellationRequested();
                    reader.ReadPoint(ref point);
                    if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(point.Z) || point.Z < options.MinimumHeight) continue;
                    spool.Add(new(point.X, point.Y, point.Z)); above++;
                    if ((i & 0xFFFFF) == 0 && i > 0) log.Report($"Leitura LASzip {version}: {i:N0}/{total:N0} pontos; {above:N0} acima da altura mínima.");
                }
                reader.CloseReader();
            }
            spool.CloseWriters();
            var trees = new List<LidarTreeCandidate>(); int done = 0;
            foreach (var key in spool.Blocks)
            {
                token.ThrowIfCancellationRequested();
                double x0 = key.X * options.BlockSize, y0 = key.Y * options.BlockSize;
                double x1 = x0 + options.BlockSize, y1 = y0 + options.BlockSize;
                List<Point3> blockPoints = spool.Read(key, MaxBlockPoints);
                var candidates = DetectBlock(blockPoints, file, x0 - options.BlockBuffer, x1 + options.BlockBuffer,
                    y0 - options.BlockBuffer, y1 + options.BlockBuffer, options, token);
                trees.AddRange(candidates.Where(c => c.X >= x0 && c.X < x1 && c.Y >= y0 && c.Y < y1));
                if (++done % 10 == 0) log.Report($"Blocos concluídos: {done:N0}/{spool.Blocks.Count:N0}.");
            }
            return (trees, total, above);
        }
        finally { try { Directory.Delete(temp, recursive: true); } catch { } }
    }

    private sealed class BlockSpool(string folder, double blockSize, double buffer) : IDisposable
    {
        private readonly Dictionary<(int X, int Y), (BinaryWriter Writer, LinkedListNode<(int X, int Y)> Node)> open = [];
        private readonly LinkedList<(int X, int Y)> lru = [];
        private readonly HashSet<(int X, int Y)> blocks = [];
        internal IReadOnlyCollection<(int X, int Y)> Blocks => blocks;

        internal void Add(Point3 point)
        {
            int bx0 = (int)Math.Floor((point.X - buffer) / blockSize), bx1 = (int)Math.Floor((point.X + buffer) / blockSize);
            int by0 = (int)Math.Floor((point.Y - buffer) / blockSize), by1 = (int)Math.Floor((point.Y + buffer) / blockSize);
            for (int bx = bx0; bx <= bx1; bx++) for (int by = by0; by <= by1; by++)
            {
                var key = (bx, by); blocks.Add(key);
                if (!open.TryGetValue(key, out var entry))
                {
                    if (open.Count >= OpenSpoolFiles) EvictOldest();
                    string path = Path.Combine(folder, $"{bx}_{by}.bin");
                    var writer = new BinaryWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read, 1 << 16, FileOptions.SequentialScan));
                    var node = lru.AddLast(key); entry = (writer, node); open.Add(key, entry);
                }
                else { lru.Remove(entry.Node); lru.AddLast(entry.Node); }
                entry.Writer.Write(point.X); entry.Writer.Write(point.Y); entry.Writer.Write(point.Z);
            }
        }

        internal void CloseWriters()
        { foreach (var entry in open.Values) entry.Writer.Dispose(); open.Clear(); lru.Clear(); }

        internal List<Point3> Read((int X, int Y) key, int maximumPoints)
        {
            string path = Path.Combine(folder, $"{key.X}_{key.Y}.bin");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
            if (stream.Length % 24 != 0) throw new InvalidDataException("Bloco temporário LiDAR incompleto.");
            long count = stream.Length / 24;
            if (count > maximumPoints) throw new InvalidDataException($"O bloco {key.X},{key.Y} tem {count:N0} pontos acima da altura mínima (limite {maximumPoints:N0}). Reduza o tamanho do bloco para limitar a memória.");
            var points = new List<Point3>((int)count); using var reader = new BinaryReader(stream);
            while (stream.Position < stream.Length) points.Add(new(reader.ReadDouble(), reader.ReadDouble(), reader.ReadDouble()));
            return points;
        }

        private void EvictOldest()
        { var node = lru.First!; open[node.Value].Writer.Dispose(); open.Remove(node.Value); lru.RemoveFirst(); }
        public void Dispose() => CloseWriters();
    }

    private static List<LidarTreeCandidate> DetectBlock(List<Point3> points, string source, double xmin, double xmax, double ymin, double ymax,
        LidarTreeDetectionOptions o, CancellationToken token)
    {
        if (o.Algorithm == LidarTreeAlgorithm.PointCloudSpacing)
            return DetectPointCloudSpacing(points, source, token);

        double gx0 = Math.Floor(xmin / o.GridSize) * o.GridSize, gy0 = Math.Floor(ymin / o.GridSize) * o.GridSize;
        int nx = checked((int)Math.Ceiling((xmax - gx0) / o.GridSize)), ny = checked((int)Math.Ceiling((ymax - gy0) / o.GridSize));
        if (nx <= 0 || ny <= 0 || (long)nx * ny > MaxGridCells) throw new InvalidDataException("Bloco excede o limite de células; reduza o tamanho do bloco.");
        var bins = new Dictionary<int, List<double>>(); int radius = (int)Math.Ceiling(o.NeighborRadius / o.GridSize);
        foreach (Point3 p in points)
        {
            int col = (int)Math.Floor((p.X - gx0) / o.GridSize), row = (int)Math.Floor((p.Y - gy0) / o.GridSize);
            for (int dr = -radius; dr <= radius; dr++) for (int dc = -radius; dc <= radius; dc++)
            {
                int rr = row + dr, cc = col + dc; if ((uint)rr >= (uint)ny || (uint)cc >= (uint)nx) continue;
                double cx = gx0 + (cc + 0.5) * o.GridSize, cy = gy0 + (rr + 0.5) * o.GridSize;
                double dx = p.X - cx, dy = p.Y - cy; if (dx * dx + dy * dy > o.NeighborRadius * o.NeighborRadius) continue;
                int id = rr * nx + cc; if (!bins.TryGetValue(id, out var values)) bins[id] = values = []; values.Add(p.Z);
            }
        }
        var surface = new float[nx * ny]; Array.Fill(surface, float.NaN);
        foreach (var (index, values) in bins)
        {
            if (values.Count < o.MinimumPoints) continue;
            values.Sort(); double pos = (values.Count - 1) * (o.Percentile / 100d); int lo = (int)pos, hi = Math.Min(lo + 1, values.Count - 1);
            surface[index] = (float)(values[lo] + (values[hi] - values[lo]) * (pos - lo));
        }
        if (o.GaussianSigma > 0) surface = Smooth(surface, nx, ny, o.GaussianSigma);
        var raw = new bool[surface.Length];
        for (int r = 0; r < ny; r++) for (int c = 0; c < nx; c++)
        {
            int i = r * nx + c; if (!float.IsFinite(surface[i])) continue;
            bool maximum = true;
            for (int dr = -1; dr <= 1 && maximum; dr++) for (int dc = -1; dc <= 1; dc++)
            { int rr = r + dr, cc = c + dc; if ((uint)rr < (uint)ny && (uint)cc < (uint)nx && surface[rr * nx + cc] > surface[i]) { maximum = false; break; } }
            raw[i] = maximum;
        }
        if (o.Algorithm == LidarTreeAlgorithm.VariableWindowLocalMax)
        {
            var peaks = Enumerable.Range(0, raw.Length).Where(i => raw[i])
                .Select(i => new LidarTreeCandidate(gx0 + (i % nx + 0.5) * o.GridSize,
                    gy0 + (i / nx + 0.5) * o.GridSize, surface[i], source))
                .OrderByDescending(p => p.Height).ToArray();
            const double cellSize = 7.75;
            var accepted = new List<LidarTreeCandidate>(); var selectedGrid = new Dictionary<(int X, int Y), List<LidarTreeCandidate>>();
            foreach (var peak in peaks)
            {
                double r = VariableWindowRadius(peak.Height);
                int cx = (int)Math.Floor(peak.X / cellSize), cy = (int)Math.Floor(peak.Y / cellSize); bool keep = true;
                for (int dx = -1; dx <= 1 && keep; dx++) for (int dy = -1; dy <= 1 && keep; dy++)
                    if (selectedGrid.TryGetValue((cx + dx, cy + dy), out var nearby))
                        foreach (var previous in nearby) if (SquaredDistance(previous, peak) <= r * r) { keep = false; break; }
                if (!keep) continue;
                accepted.Add(peak);
                var key = (cx, cy); if (!selectedGrid.TryGetValue(key, out var cell)) selectedGrid[key] = cell = []; cell.Add(peak);
            }
            return accepted;
        }
        var visited = new bool[raw.Length]; var result = new List<LidarTreeCandidate>();
        for (int i = 0; i < raw.Length; i++)
        {
            if (!raw[i] || visited[i]) continue;
            var component = new List<int>(); var queue = new Queue<int>(); queue.Enqueue(i); visited[i] = true; float top = float.NegativeInfinity;
            while (queue.Count > 0)
            {
                int id = queue.Dequeue(); component.Add(id); top = Math.Max(top, surface[id]); int r = id / nx, c = id % nx;
                for (int dr = -1; dr <= 1; dr++) for (int dc = -1; dc <= 1; dc++) { int rr = r + dr, cc = c + dc; if ((uint)rr >= (uint)ny || (uint)cc >= (uint)nx) continue; int ni = rr * nx + cc; if (raw[ni] && !visited[ni]) { visited[ni] = true; queue.Enqueue(ni); } }
            }
            double cr = component.Average(id => id / nx), cc0 = component.Average(id => id % nx);
            int chosen = component.Where(id => Math.Abs(surface[id] - top) < 1e-5).MinBy(id => Math.Pow(id / nx - cr, 2) + Math.Pow(id % nx - cc0, 2));
            result.Add(new(gx0 + (chosen % nx + 0.5) * o.GridSize, gy0 + (chosen / nx + 0.5) * o.GridSize, surface[chosen], source));
        }
        token.ThrowIfCancellationRequested(); return result;
    }

    // Point-cloud treetop variant of the top-down spacing method in Li et al. (2012):
    // select raw 3D local maxima, then suppress nearby maxima with height-adaptive spacing.
    private static List<LidarTreeCandidate> DetectPointCloudSpacing(List<Point3> points, string source, CancellationToken token)
    {
        const double localMaximumRadius = 2.0;
        const double binSize = 2.0;
        var ordered = points.OrderByDescending(p => p.Z).ToArray();
        var maximaGrid = new Dictionary<(int X, int Y), List<Point3>>();
        var maxima = new List<Point3>();
        foreach (var p in ordered)
        {
            token.ThrowIfCancellationRequested();
            int gx = (int)Math.Floor(p.X / binSize), gy = (int)Math.Floor(p.Y / binSize);
            bool dominated = false;
            for (int dx = -2; dx <= 2 && !dominated; dx++) for (int dy = -2; dy <= 2 && !dominated; dy++)
                if (maximaGrid.TryGetValue((gx + dx, gy + dy), out var nearby))
                    foreach (var q in nearby)
                    { double x = q.X - p.X, y = q.Y - p.Y; if (x * x + y * y <= localMaximumRadius * localMaximumRadius) { dominated = true; break; } }
            if (dominated) continue;
            maxima.Add(p);
            var key = (gx, gy); if (!maximaGrid.TryGetValue(key, out var bucket)) maximaGrid[key] = bucket = []; bucket.Add(p);
        }

        var kept = new List<LidarTreeCandidate>(); var acceptedGrid = new Dictionary<(int X, int Y), List<LidarTreeCandidate>>();
        foreach (var p in maxima)
        {
            double spacing = p.Z > 15 ? 2.0 : 1.5;
            int gx = (int)Math.Floor(p.X / 2.0), gy = (int)Math.Floor(p.Y / 2.0); bool accept = true;
            for (int dx = -1; dx <= 1 && accept; dx++) for (int dy = -1; dy <= 1 && accept; dy++)
                if (acceptedGrid.TryGetValue((gx + dx, gy + dy), out var nearby))
                    foreach (var q in nearby) if (SquaredDistance(q, p.X, p.Y) <= spacing * spacing) { accept = false; break; }
            if (!accept) continue;
            var candidate = new LidarTreeCandidate(p.X, p.Y, p.Z, source); kept.Add(candidate);
            var key = (gx, gy); if (!acceptedGrid.TryGetValue(key, out var list)) acceptedGrid[key] = list = []; list.Add(candidate);
        }
        return kept;
    }

    // Combined crown-width model reported by Popescu & Wynne (2004), converted to
    // a radius and clipped to their evaluated 1.5–15.5 m crown-diameter interval.
    private static double VariableWindowRadius(double height)
        => Math.Clamp((2.51503 + 0.00901 * height * height) / 2, 0.75, 7.75);
    private static double SquaredDistance(LidarTreeCandidate a, LidarTreeCandidate b) => SquaredDistance(a, b.X, b.Y);
    private static double SquaredDistance(LidarTreeCandidate a, double x, double y)
    { double dx = a.X - x, dy = a.Y - y; return dx * dx + dy * dy; }

    private static float[] Smooth(float[] source, int width, int height, double sigma)
    {
        int radius = Math.Max(1, (int)Math.Ceiling(4 * sigma)); var output = (float[])source.Clone();
        for (int r = 0; r < height; r++) for (int c = 0; c < width; c++)
        {
            int i = r * width + c; if (!float.IsFinite(source[i])) continue; double sum = 0, weights = 0;
            for (int dr = -radius; dr <= radius; dr++) for (int dc = -radius; dc <= radius; dc++) { int rr = r + dr, cc = c + dc; if ((uint)rr >= (uint)height || (uint)cc >= (uint)width) continue; float v = source[rr * width + cc]; if (!float.IsFinite(v)) continue; double w = Math.Exp(-(dr * dr + dc * dc) / (2 * sigma * sigma)); sum += v * w; weights += w; }
            output[i] = (float)(sum / weights);
        }
        return output;
    }

    private static List<LidarTreeCandidate> SpatialNms(List<LidarTreeCandidate> candidates, LidarTreeDetectionOptions options, CancellationToken token)
    {
        double cellSize = options.Algorithm switch { LidarTreeAlgorithm.VariableWindowLocalMax => 7.75, LidarTreeAlgorithm.PointCloudSpacing => 2.0, _ => options.NmsDistance };
        var ordered = candidates.OrderByDescending(c => c.Height).ToArray(); var cells = new Dictionary<(long X, long Y), List<LidarTreeCandidate>>(); var kept = new List<LidarTreeCandidate>();
        foreach (var p in ordered)
        {
            token.ThrowIfCancellationRequested(); long gx = (long)Math.Floor(p.X / cellSize), gy = (long)Math.Floor(p.Y / cellSize); bool accept = true;
            double distance = options.Algorithm switch { LidarTreeAlgorithm.VariableWindowLocalMax => VariableWindowRadius(p.Height), LidarTreeAlgorithm.PointCloudSpacing => p.Height > 15 ? 2.0 : 1.5, _ => options.NmsDistance };
            double d2 = distance * distance;
            for (long dx = -1; dx <= 1 && accept; dx++) for (long dy = -1; dy <= 1 && accept; dy++) if (cells.TryGetValue((gx + dx, gy + dy), out var list))
                foreach (var q in list) { if (SquaredDistance(q, p.X, p.Y) <= d2) { accept = false; break; } }
            if (!accept) continue; kept.Add(p); var key = (gx, gy); if (!cells.TryGetValue(key, out var bucket)) cells[key] = bucket = []; bucket.Add(p);
        }
        return kept;
    }

    private static void WriteGeoJson(string path, List<LidarTreeCandidate> trees, LidarTreeDetectionOptions o)
    {
        using var stream = File.Create(path); using var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false });
        json.WriteStartObject(); json.WriteString("type", "FeatureCollection"); json.WritePropertyName("name"); json.WriteStringValue("ARVORES_LIDAR_ITS");
        if (o.Epsg > 0) { json.WritePropertyName("crs"); json.WriteStartObject(); json.WriteString("type", "name"); json.WritePropertyName("properties"); json.WriteStartObject(); json.WriteString("name", $"urn:ogc:def:crs:EPSG::{o.Epsg}"); json.WriteEndObject(); json.WriteEndObject(); }
        json.WritePropertyName("features"); json.WriteStartArray();
        for (int i = 0; i < trees.Count; i++) { var p = trees[i]; json.WriteStartObject(); json.WriteString("type", "Feature"); json.WriteNumber("id", i + 1); json.WritePropertyName("geometry"); json.WriteStartObject(); json.WriteString("type", "Point"); json.WritePropertyName("coordinates"); json.WriteStartArray(); json.WriteNumberValue(p.X); json.WriteNumberValue(p.Y); json.WriteNumberValue(p.Height); json.WriteEndArray(); json.WriteEndObject(); json.WritePropertyName("properties"); json.WriteStartObject(); json.WriteNumber("ID", i + 1); json.WriteString("ARQ_LAS", p.Source); json.WriteNumber("Z_PICO", p.Height); json.WriteString("ALGORITMO", AlgorithmName(o.Algorithm)); json.WriteNumber("GRID_M", o.GridSize); json.WriteNumber("PCTL", o.Percentile); json.WriteNumber("NMS_M", o.NmsDistance); json.WriteEndObject(); json.WriteEndObject(); }
        json.WriteEndArray(); json.WriteEndObject(); json.Flush();
    }
    private static void WriteCsv(string path, List<LidarTreeCandidate> trees, LidarTreeDetectionOptions o)
    { using var w = new StreamWriter(path, false, new UTF8Encoding(true)); w.WriteLine("ID;ARQ_LAS;X;Y;Z_PICO;ALGORITMO;GRID_M;PCTL;NMS_M"); for (int i = 0; i < trees.Count; i++) { var p = trees[i]; w.WriteLine($"{i + 1};{p.Source.Replace(";", ",")};{F(p.X)};{F(p.Y)};{F(p.Height)};{AlgorithmName(o.Algorithm)};{F(o.GridSize)};{o.Percentile};{F(o.NmsDistance)}"); } }
    private static void WriteSummary(string path, List<LidarTreeFileSummary> items)
    { using var w = new StreamWriter(path, false, new UTF8Encoding(true)); w.WriteLine("Arquivo;Pontos_Total;Pontos_Acima_MinHeight;Arvores_Detectadas;Tempo_s;Status"); foreach (var x in items) w.WriteLine($"{x.File.Replace(";", ",")};{x.PointsTotal};{x.PointsAboveMinimum};{x.Trees};{F(x.Seconds)};{x.Status.Replace(";", ",")}"); }
    private static async Task Pump(StreamReader reader, IProgress<string> log) { while (await reader.ReadLineAsync() is { } line) if (!string.IsNullOrWhiteSpace(line)) log.Report("  " + line); }
    private static string AlgorithmName(LidarTreeAlgorithm algorithm) => algorithm switch
    { LidarTreeAlgorithm.VariableWindowLocalMax => "VAR_WINDOW_POPESCU_WYNNE", LidarTreeAlgorithm.PointCloudSpacing => "POINT_SPACING_LI_INSPIRED", _ => "P85_NMS" };
    private static bool TryDouble(string value, out double number) => double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number) && double.IsFinite(number);
    private static string F(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);
    internal static void Validate(LidarTreeDetectionOptions o)
    {
        if (!Directory.Exists(o.InputFolder)) throw new DirectoryNotFoundException("Selecione uma pasta de entrada existente.");
        if (string.IsNullOrWhiteSpace(o.OutputFolder)) throw new InvalidOperationException("Selecione uma pasta de saída.");
        double requiredBuffer = o.Algorithm switch
        { LidarTreeAlgorithm.VariableWindowLocalMax => 8.0, LidarTreeAlgorithm.PointCloudSpacing => 2.0, _ => o.NmsDistance + o.NeighborRadius };
        if (o.Epsg < 0 || !(o.GridSize > 0) || o.Percentile is < 1 or > 99 || !(o.NeighborRadius > 0) || o.GaussianSigma < 0 || !(o.NmsDistance > 0) || o.MinimumPoints < 1 || !(o.BlockSize > 2 * o.BlockBuffer) || o.BlockBuffer < requiredBuffer)
            throw new InvalidOperationException($"Parâmetros inválidos. Para este algoritmo, o buffer do bloco precisa ser de pelo menos {requiredBuffer:0.##} m.");
    }
}
