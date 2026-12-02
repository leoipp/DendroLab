using System.IO;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dendro.Desktop;

public partial class MainWindow
{
    private sealed record RasterRangeCache(long Length, long LastWriteTicks, double Minimum, double Maximum);
    private readonly Dictionary<string, RasterRangeCache> rasterRangeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> rasterRangePending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim RasterRangeReader = new(1, 1);
    private static readonly Dictionary<string, LinearGradientBrush> RasterRampCache = new(StringComparer.OrdinalIgnoreCase);

    private void ConfigureRasterLegend(TreeViewItem item, string storedPath)
    {
        string extension = Path.GetExtension(storedPath);
        if (!extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
            && !extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)) return;
        string path;
        try { path = Session.Resolve(storedPath); }
        catch (Exception ex) when (ex is IOException or ArgumentException) { return; }
        if (!File.Exists(path)) return;
        var info = new FileInfo(path);
        string key = Path.GetFullPath(path);
        RasterDisplayStyle style = RasterDisplayStyleStore.Load(Session, storedPath);
        if (rasterRangeCache.TryGetValue(key, out var cached)
            && cached.Length == info.Length && cached.LastWriteTicks == info.LastWriteTimeUtc.Ticks)
        {
            SetRasterLegend(item, style, cached.Minimum, cached.Maximum);
            return;
        }
        ShellVisuals.SetRasterLegend(item, new(RasterRamp(style.Palette), "Mín. …", "Máx. …"));
        _ = LoadRasterLegendRange(key, info.Length, info.LastWriteTimeUtc.Ticks);
    }

    private async Task LoadRasterLegendRange(string path, long length, long lastWriteTicks)
    {
        lock (rasterRangePending)
            if (!rasterRangePending.Add(path)) return;
        await RasterRangeReader.WaitAsync();
        try
        {
            var grid = await Task.Run(() => Path.GetExtension(path).Equals(".asc", StringComparison.OrdinalIgnoreCase)
                ? AsciiGridGeoTiff.Read(path)
                : GeoTiffReader.ReadNumericRaster(path, allowMissingCrs: true).Grid);
            if (grid.Bands != 1) return;
            double minimum = double.PositiveInfinity, maximum = double.NegativeInfinity;
            for (int i = 0; i < grid.Values.Length; i++)
            {
                float value = grid.Values[i];
                if (!float.IsFinite(value) || (!float.IsNaN((float)grid.NoData) && value == (float)grid.NoData)) continue;
                minimum = Math.Min(minimum, value);
                maximum = Math.Max(maximum, value);
            }
            if (!double.IsFinite(minimum) || !double.IsFinite(maximum)) return;
            var result = new RasterRangeCache(length, lastWriteTicks, minimum, maximum);
            await Dispatcher.InvokeAsync(() =>
            {
                rasterRangeCache[path] = result;
                TreeViewItem? item = ContentsDescendants(ContentsTree).FirstOrDefault(node => node.Tag is string stored
                    && string.Equals(Session.Resolve(stored), path, StringComparison.OrdinalIgnoreCase));
                if (item == null) return;
                SetRasterLegend(item, RasterDisplayStyleStore.Load(Session, item.Tag as string ?? path), minimum, maximum);
            });
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException or OverflowException)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                TreeViewItem? item = ContentsDescendants(ContentsTree).FirstOrDefault(node => node.Tag is string stored
                    && string.Equals(Session.Resolve(stored), path, StringComparison.OrdinalIgnoreCase));
                if (item != null) ShellVisuals.SetRasterLegend(item, null);
            });
        }
        finally
        {
            RasterRangeReader.Release();
            lock (rasterRangePending) rasterRangePending.Remove(path);
        }
    }

    private static void SetRasterLegend(TreeViewItem item, RasterDisplayStyle style, double minimum, double maximum)
    {
        double displayMinimum = style.Minimum ?? minimum, displayMaximum = style.Maximum ?? maximum;
        if (!double.IsFinite(displayMinimum) || !double.IsFinite(displayMaximum) || displayMinimum >= displayMaximum)
        {
            displayMinimum = minimum;
            displayMaximum = maximum;
        }
        ShellVisuals.SetRasterLegend(item, new(RasterRamp(style.Palette),
            "Mín. " + displayMinimum.ToString("G6", CultureInfo.CurrentCulture),
            "Máx. " + displayMaximum.ToString("G6", CultureInfo.CurrentCulture)));
    }

    private static LinearGradientBrush RasterRamp(string palette)
    {
        lock (RasterRampCache)
        {
            if (RasterRampCache.TryGetValue(palette, out var cached)) return cached;
            var ramp = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
            for (int i = 0; i <= 16; i++) ramp.GradientStops.Add(new GradientStop(AsciiGridGeoTiff.RasterColor(i / 16d, palette), i / 16d));
            ramp.Freeze();
            RasterRampCache[palette] = ramp;
            return ramp;
        }
    }
}
