using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text;

namespace Dendro.Desktop;

internal enum LidarRasterMetric { StandardDeviation, CubicMean }
internal enum LidarRasterFormat { GeoTiff, Ascii, Both }
internal sealed record LidarRasterOptions(string InputPath, string OutputFolder, double CellSize, int Epsg,
    float NoData, int MinimumPoints, string Suffix, LidarRasterFormat Format);
internal sealed record LidarRasterResult(string Path, int Width, int Height, long ValidCells, long PointsRead);

internal static class LidarRasterizer
{
    private const int MaxCells = 40_000_000;
    private sealed class CellStats
    {
        internal long Count;
        internal double Mean, M2, SumCubes;
        internal void Add(double z)
        {
            Count++;
            double delta = z - Mean;
            Mean += delta / Count;
            M2 += delta * (z - Mean);
            SumCubes += z * z * z;
        }
    }

    internal static LidarRasterResult Generate(LidarRasterOptions options, LidarRasterMetric metric,
        IProgress<(long Read, long Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(options.InputPath)) throw new FileNotFoundException("Arquivo de pontos não encontrado.", options.InputPath);
        if (!(options.CellSize > 0) || !double.IsFinite(options.CellSize)) throw new InvalidDataException("O tamanho da célula deve ser positivo e finito.");
        if (options.Epsg < 0) throw new InvalidDataException("O EPSG deve ser zero ou um inteiro positivo.");
        if (!float.IsFinite(options.NoData)) throw new InvalidDataException("O NoData deve ser finito.");
        if (options.MinimumPoints < (metric == LidarRasterMetric.StandardDeviation ? 2 : 1))
            throw new InvalidDataException(metric == LidarRasterMetric.StandardDeviation ? "O desvio padrão exige pelo menos 2 pontos por célula." : "O mínimo de pontos deve ser pelo menos 1.");

        (double minX, double minY, double maxX, double maxY, long total) = ReadBounds(options.InputPath, cancellationToken);
        if (total == 0) throw new InvalidDataException("O arquivo não contém pontos XYZ válidos.");
        double xMin = Math.Floor(minX / options.CellSize) * options.CellSize;
        double yMin = Math.Floor(minY / options.CellSize) * options.CellSize;
        double xMax = Math.Ceiling(maxX / options.CellSize) * options.CellSize;
        double yMax = Math.Ceiling(maxY / options.CellSize) * options.CellSize;
        int width = Math.Max(1, checked((int)Math.Ceiling((xMax - xMin) / options.CellSize)));
        int height = Math.Max(1, checked((int)Math.Ceiling((yMax - yMin) / options.CellSize)));
        if ((long)width * height > MaxCells) throw new InvalidDataException("A grade excede o limite de 40 milhões de células.");

        var cells = new Dictionary<int, CellStats>();
        long read = 0;
        foreach (var point in ReadPoints(options.InputPath, cancellationToken))
        {
            int col = Math.Clamp((int)Math.Floor((point.X - xMin) / options.CellSize), 0, width - 1);
            int row = Math.Clamp((int)Math.Floor((yMax - point.Y) / options.CellSize), 0, height - 1);
            int key = checked(row * width + col);
            if (!cells.TryGetValue(key, out CellStats? stats)) cells[key] = stats = new CellStats();
            stats.Add(point.Z);
            read++;
            if ((read & 0xFFFF) == 0) { cancellationToken.ThrowIfCancellationRequested(); progress?.Report((read, total)); }
        }
        cancellationToken.ThrowIfCancellationRequested();

        var values = Enumerable.Repeat(options.NoData, checked(width * height)).ToArray();
        long valid = 0;
        foreach (var (index, stats) in cells)
        {
            if (stats.Count < options.MinimumPoints) continue;
            double value = metric == LidarRasterMetric.StandardDeviation
                ? Math.Sqrt(Math.Max(0, stats.M2 / (stats.Count - 1)))
                : Math.Cbrt(stats.SumCubes / stats.Count);
            if (!double.IsFinite(value) || value > float.MaxValue || value < -float.MaxValue) continue;
            values[index] = (float)value;
            valid++;
        }
        if (valid == 0) throw new InvalidDataException("Nenhuma célula atingiu o mínimo de pontos informado.");

        Directory.CreateDirectory(options.OutputFolder);
        string suffix = string.IsNullOrWhiteSpace(options.Suffix) ? metric == LidarRasterMetric.StandardDeviation ? "_stddev" : "_cubmean" : options.Suffix.Trim();
        string stem = Path.GetFileNameWithoutExtension(options.InputPath) + suffix;
        var grid = new AsciiGrid(width, height, xMin, yMin, options.CellSize, options.CellSize, options.NoData, values);
        var outputs = new List<string>();
        if (options.Format is LidarRasterFormat.GeoTiff or LidarRasterFormat.Both)
        {
            string tif = Path.Combine(options.OutputFolder, stem + ".tif");
            if (options.Epsg > 0) AsciiGridGeoTiff.Write(tif, grid, options.Epsg);
            else AsciiGridGeoTiff.WriteWithoutCrs(tif, grid);
            outputs.Add(tif);
        }
        if (options.Format is LidarRasterFormat.Ascii or LidarRasterFormat.Both)
        {
            string asc = Path.Combine(options.OutputFolder, stem + ".asc");
            WriteAscii(asc, grid);
            outputs.Add(asc);
        }
        progress?.Report((read, total));
        return new(outputs[0], width, height, valid, read);
    }

    private static void WriteAscii(string path, AsciiGrid grid)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        writer.WriteLine($"ncols {grid.Width}"); writer.WriteLine($"nrows {grid.Height}");
        writer.WriteLine($"xllcorner {grid.XMin.ToString("R", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"yllcorner {grid.YMin.ToString("R", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"cellsize {grid.CellWidth.ToString("R", CultureInfo.InvariantCulture)}");
        writer.WriteLine($"NODATA_value {grid.NoData.ToString("R", CultureInfo.InvariantCulture)}");
        for (int row = 0; row < grid.Height; row++)
        {
            for (int col = 0; col < grid.Width; col++)
            {
                if (col > 0) writer.Write(' ');
                writer.Write(grid.Values[row * grid.Width + col].ToString("0.###", CultureInfo.InvariantCulture));
            }
            writer.WriteLine();
        }
    }

    private static (double MinX, double MinY, double MaxX, double MaxY, long Count) ReadBounds(string path, CancellationToken token)
    {
        if (IsLas(path))
        {
            using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream);
            if (stream.Length < 227 || Encoding.ASCII.GetString(reader.ReadBytes(4)) != "LASF") throw new InvalidDataException("Cabeçalho LAS inválido.");
            stream.Position = 94; ushort headerSize = reader.ReadUInt16(); stream.Position = 96; uint pointOffset = reader.ReadUInt32(); stream.Position = 104;
            byte rawFormat = reader.ReadByte(); byte format = (byte)(rawFormat & 0x3F); ushort recordLength = reader.ReadUInt16();
            stream.Position = 107; ulong count = reader.ReadUInt32();
            stream.Position = 131; double sx = reader.ReadDouble(), sy = reader.ReadDouble(), sz = reader.ReadDouble();
            double ox = reader.ReadDouble(), oy = reader.ReadDouble(), oz = reader.ReadDouble();
            if ((rawFormat & 0x80) != 0) throw new NotSupportedException("Arquivos LAZ comprimidos não são lidos pelo mecanismo interno. Converta o arquivo para LAS.");
            if (count == 0 && headerSize >= 375) { stream.Position = 247; count = reader.ReadUInt64(); }
            if (pointOffset + (double)recordLength * count > stream.Length) throw new InvalidDataException("Registros de pontos LAS truncados.");
            if (count == 0) return (0, 0, 0, 0, 0);
            // LAS header stores extrema as max/min X, max/min Y, max/min Z.
            stream.Position = 179; double maxX = reader.ReadDouble(), minX = reader.ReadDouble(), maxY = reader.ReadDouble(), minY = reader.ReadDouble();
            _ = format; _ = sx; _ = sy; _ = sz; _ = ox; _ = oy; _ = oz;
            return (minX, minY, maxX, maxY, checked((long)count));
        }
        double loX = double.PositiveInfinity, loY = double.PositiveInfinity, hiX = double.NegativeInfinity, hiY = double.NegativeInfinity;
        long n = 0;
        foreach (var p in ReadTextPoints(path, token)) { loX = Math.Min(loX, p.X); hiX = Math.Max(hiX, p.X); loY = Math.Min(loY, p.Y); hiY = Math.Max(hiY, p.Y); n++; }
        return (loX, loY, hiX, hiY, n);
    }

    private static IEnumerable<(double X, double Y, double Z)> ReadPoints(string path, CancellationToken token)
    {
        if (!IsLas(path)) return ReadTextPoints(path, token);
        return ReadLasPoints(path, token);
    }

    private static IEnumerable<(double X, double Y, double Z)> ReadTextPoints(string path, CancellationToken token)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, true);
        int[]? columns = null;
        while (reader.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line) || line.TrimStart().StartsWith('#')) continue;
            string[] parts = Split(line);
            if (TryCoordinates(parts, out var point, columns)) { yield return point; continue; }
            columns ??= FindColumns(parts);
        }
    }

    private static string[] Split(string line) => line.Contains(',') ? line.Split(',').Select(s => s.Trim().Trim('"')).ToArray() : line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
    private static int[]? FindColumns(string[] names)
    {
        int x = Array.FindIndex(names, n => n.Trim().Equals("x", StringComparison.OrdinalIgnoreCase));
        int y = Array.FindIndex(names, n => n.Trim().Equals("y", StringComparison.OrdinalIgnoreCase));
        int z = Array.FindIndex(names, n => n.Trim().Equals("z", StringComparison.OrdinalIgnoreCase));
        return x >= 0 && y >= 0 && z >= 0 ? [x, y, z] : null;
    }
    private static bool TryCoordinates(string[] parts, out (double X, double Y, double Z) point, int[]? columns = null)
    {
        point = default;
        int x = columns?[0] ?? 0, y = columns?[1] ?? 1, z = columns?[2] ?? 2;
        if (parts.Length > Math.Max(x, Math.Max(y, z))
            && double.TryParse(parts[x], NumberStyles.Float, CultureInfo.InvariantCulture, out double px) && double.IsFinite(px)
            && double.TryParse(parts[y], NumberStyles.Float, CultureInfo.InvariantCulture, out double py) && double.IsFinite(py)
            && double.TryParse(parts[z], NumberStyles.Float, CultureInfo.InvariantCulture, out double pz) && double.IsFinite(pz))
        { point = (px, py, pz); return true; }
        return false;
    }

    private static IEnumerable<(double X, double Y, double Z)> ReadLasPoints(string path, CancellationToken token)
    {
        using var stream = File.OpenRead(path); using var reader = new BinaryReader(stream);
        stream.Position = 94; ushort headerSize = reader.ReadUInt16(); stream.Position = 96; uint offset = reader.ReadUInt32(); stream.Position = 104; byte rawFormat = reader.ReadByte();
        if ((rawFormat & 0x80) != 0) throw new NotSupportedException("Arquivos LAZ comprimidos não são lidos pelo mecanismo interno. Converta para LAS.");
        ushort length = reader.ReadUInt16(); stream.Position = 107; ulong count = reader.ReadUInt32();
        if (count == 0 && headerSize >= 375) { stream.Position = 247; count = reader.ReadUInt64(); }
        stream.Position = 131; double sx = reader.ReadDouble(), sy = reader.ReadDouble(), sz = reader.ReadDouble();
        double ox = reader.ReadDouble(), oy = reader.ReadDouble(), oz = reader.ReadDouble();
        stream.Position = offset;
        byte[] record = new byte[length];
        for (ulong i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            int got = stream.Read(record, 0, record.Length); if (got != record.Length) throw new InvalidDataException("Registro LAS truncado.");
            int ix = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(0, 4));
            int iy = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(4, 4));
            int iz = BinaryPrimitives.ReadInt32LittleEndian(record.AsSpan(8, 4));
            yield return (ix * sx + ox, iy * sy + oy, iz * sz + oz);
        }
    }

    private static bool IsLas(string path) => Path.GetExtension(path).Equals(".las", StringComparison.OrdinalIgnoreCase)
        || Path.GetExtension(path).Equals(".laz", StringComparison.OrdinalIgnoreCase);
}
