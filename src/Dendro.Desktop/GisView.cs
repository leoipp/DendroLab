using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using Dendro.Core.Sampling;
using Dendro.Core;

namespace Dendro.Desktop;

internal sealed record GisFeature(int Type, Point[][] Parts, int Round = 0, int RecordIndex = -1, Rect Bounds = default);
internal sealed record GisLayerFeatureHit(GisLayer Layer, GisFeature Feature);
internal sealed record GisBasemapSource(string Id, string Name, string? TileUrl, string Attribution, string AttributionUrl)
{
    internal static readonly GisBasemapSource[] Available =
    [
        new("openstreetmap", "OpenStreetMap", "https://tile.openstreetmap.org/{z}/{x}/{y}.png", "© OpenStreetMap contributors", "https://www.openstreetmap.org/copyright"),
        new("esri-imagery", "Imagem de satélite (Esri)", "https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}", "Tiles © Esri, Maxar, Earthstar Geographics, and the GIS User Community", "https://www.esri.com/en-us/legal/terms/full-master-agreement"),
        new("none", "Sem mapa base", null, "", "https://www.openstreetmap.org/copyright"),
    ];
    internal static GisBasemapSource FromId(string id) => Available.FirstOrDefault(source => source.Id == id) ?? Available[0];
}

internal sealed record GisRasterLayer(string Path, string Name, BitmapSource Image, Rect Extent)
{
    internal bool Visible { get; set; } = true;
}

internal sealed record GeoTiffMetadata(int Width, int Height, int Bands, int Epsg, double XMin, double YMin,
    double CellWidth, double CellHeight, float NoData)
{
    internal double Right => XMin + Width * CellWidth;
    internal double Top => YMin + Height * CellHeight;
}

internal sealed class GisLayer
{
    private sealed record IndexNode(Rect Bounds,int[]? Items,IndexNode[]? Children);
    private readonly IndexNode? featureIndex;
    internal string Path { get; }
    internal string Name { get; }
    internal GisFeature[] Features { get; }
    internal Rect Extent { get; }
    internal string? Warning { get; }
    internal bool Visible { get; set; } = true;
    internal VectorSymbology? Symbology { get; set; }
    internal string?[]? CategoryKeys { get; set; }
    internal string? CategoryWarning { get; set; }
    internal GisLayer(string path,string name,GisFeature[] features,Rect extent,string? warning)
    {
        Path=path;Name=name;Features=features;Extent=extent;Warning=warning;
        var level=PackSpatially(Enumerable.Range(0,features.Length).ToArray(),i=>features[i].Bounds)
            .Select(indices=>new IndexNode(Union(indices.Select(i=>features[i].Bounds)),indices,null)).ToArray();
        while(level.Length>1)level=PackSpatially(level,node=>node.Bounds)
            .Select(children=>new IndexNode(Union(children.Select(node=>node.Bounds)),null,children)).ToArray();
        featureIndex=level.FirstOrDefault();
    }
    private static T[][] PackSpatially<T>(T[] items,Func<T,Rect> bounds)
    {
        const int capacity=64;
        if(items.Length<=capacity)return [items];
        int slices=(int)Math.Ceiling(Math.Sqrt(items.Length/(double)capacity));
        int sliceSize=(int)Math.Ceiling(items.Length/(double)slices);
        var ordered=items.OrderBy(item=>bounds(item).X+bounds(item).Width/2).ToArray();
        var result=new List<T[]>((items.Length+capacity-1)/capacity);
        for(int start=0;start<ordered.Length;start+=sliceSize)
        {
            int length=Math.Min(sliceSize,ordered.Length-start);
            var strip=new T[length];Array.Copy(ordered,start,strip,0,length);
            strip=strip.OrderBy(item=>bounds(item).Y+bounds(item).Height/2).ToArray();
            result.AddRange(strip.Chunk(capacity));
        }
        return result.ToArray();
    }
    internal int[] Query(Rect bounds)
    {
        if(featureIndex==null)return [];
        var result=new List<int>();var stack=new Stack<IndexNode>();stack.Push(featureIndex);
        while(stack.Count>0){var node=stack.Pop();if(!node.Bounds.IntersectsWith(bounds))continue;
            if(node.Items!=null){foreach(int index in node.Items)if(Features[index].Bounds.IntersectsWith(bounds))result.Add(index);}
            else if(node.Children!=null)foreach(var child in node.Children)stack.Push(child);
        }
        return result.ToArray();
    }
    internal (DbfTable.Field[] Fields, string[] Values) ReadAttributes(int recordIndex)
        => DbfTable.ReadRecord(System.IO.Path.ChangeExtension(Path, ".dbf"), recordIndex, 40);
    private static Rect Union(IEnumerable<Rect> rectangles)
    { using var iterator=rectangles.GetEnumerator();if(!iterator.MoveNext())return Rect.Empty;Rect result=iterator.Current;while(iterator.MoveNext())result.Union(iterator.Current);return result; }
}

internal sealed class GisView : DockPanel, IDisposable
{
    private readonly ProjectSession session;
    private string[] layerPaths;
    private readonly GisMapCanvas map = new();
    private readonly List<GisLayer> layers = new();
    private readonly List<GisRasterLayer> rasters = new();
    private readonly Popup identifyPopup = new() { StaysOpen = false, AllowsTransparency = true, Placement = System.Windows.Controls.Primitives.PlacementMode.RelativePoint };
    private readonly TextBlock mapReadout = new() { FontSize = 11, Foreground = new SolidColorBrush(Color.FromRgb(39, 61, 82)) };
    private bool disposed;
    internal IReadOnlyList<GisLayer> VectorLayers => layers;
    internal bool IdentifyMode => map.IdentifyMode;
    internal GisMeasurementMode MeasurementMode => map.MeasurementMode;

    internal GisView(ProjectSession session) : this(session,
        session.Files.Where(path => Path.GetExtension(path).Equals(".shp", StringComparison.OrdinalIgnoreCase) || IsSupportedRaster(path)).ToArray(),
        GisBasemapSource.Available[0]) { }

    internal GisView(ProjectSession session, string[] layerPaths, GisBasemapSource source)
    {
        this.session = session;
        this.layerPaths = layerPaths;
        Background = Brushes.White;
        map.IdentifyRequested += IdentifyAt;
        map.ReadoutChanged += UpdateMapReadout;
        map.MeasurementChanged += UpdateMapReadout;
        map.BasemapSource = source;
        var mapHost = new Grid();
        mapHost.Children.Add(map);
        var readout = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
            CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 4, 7, 4), Margin = new Thickness(8),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom,
            Child = mapReadout,
        };
        mapHost.Children.Add(readout);
        var credit = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(225, 255, 255, 255)),
            CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(6),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = new TextBlock { FontSize = 11 },
        };
        var attribution = (TextBlock)credit.Child;
        if (source.TileUrl != null)
        {
            var copyright = new Hyperlink(new Run(source.Attribution)) { NavigateUri = new Uri(source.AttributionUrl) };
            copyright.RequestNavigate += (_, e) => Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            attribution.Inlines.Add(copyright);
            mapHost.Children.Add(credit);
        }
        Children.Add(mapHost);
    }

    internal void ToggleIdentifyMode()
    {
        map.IdentifyMode = !map.IdentifyMode;
        identifyPopup.IsOpen = false;
    }

    private async void IdentifyAt(Point screenPoint)
    {
        identifyPopup.IsOpen = false;
        Point worldPoint = map.WorldAt(screenPoint);
        var vectorHits = map.HitTest(screenPoint);
        var activeRasters = rasters.Where(raster => raster.Visible
            && Path.GetExtension(raster.Path) is string extension
            && (extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)))
            .Select(raster => (raster.Name, raster.Path, EpsgOverride: RasterEpsgOverride(raster.Path)))
            .ToArray();
        var values = await Task.Run(() => activeRasters.Select(raster =>
        {
            try { return (raster.Name, Value: GeoTiffReader.SampleNumericRaster(raster.Path, worldPoint, raster.EpsgOverride)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or NotSupportedException or OverflowException or ArgumentException)
            { return (raster.Name, Value: "não foi possível ler: " + ex.Message); }
        }).ToArray());
        if (disposed) return;

        var attributes = await Task.Run(() => vectorHits.Select(hit =>
        {
            try
            {
                int rowIndex = hit.Feature.RecordIndex;
                var record = hit.Layer.ReadAttributes(rowIndex);
                return (hit.Layer.Name, Fields: record.Fields.Select((field, index) => (Name: field.Name, Value: record.Values[index])).ToArray(), Error: (string?)null);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            { return (hit.Layer.Name, Fields: Array.Empty<(string Name, string Value)>(), Error: ex.Message); }
        }).ToArray());
        if (disposed) return;

        var lonLat = GisMapCanvas.ToLonLat(worldPoint);
        var content = new StackPanel { MinWidth = 260, MaxWidth = 440, Margin = new Thickness(12) };
        content.Children.Add(Ui.Text("Identificar feições e pixels", 15));
        content.Children.Add(Ui.Text($"Longitude {lonLat.X:0.######} · Latitude {lonLat.Y:0.######}", 11));
        if (attributes.Length == 0)
            content.Children.Add(Ui.Text("Nenhuma feição vetorial encontrada perto do ponto."));
        else
            foreach (var hit in attributes)
            {
                content.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)), Margin = new Thickness(0, 7, 0, 5) });
                content.Children.Add(Ui.Text(hit.Name, 12));
                if (hit.Error != null) content.Children.Add(Ui.Text("Atributos indisponíveis: " + hit.Error, 11));
                else foreach (var field in hit.Fields)
                    content.Children.Add(Ui.Text($"{field.Name}: {LimitIdentifyValue(field.Value)}", 11));
                if (hit.Fields.Length >= 40) content.Children.Add(Ui.Text("Exibindo os primeiros 40 campos.", 10));
            }
        if (values.Length > 0)
            foreach (var sample in values)
            {
                content.Children.Add(new Border { Height = 1, Background = new SolidColorBrush(Color.FromRgb(226, 232, 240)), Margin = new Thickness(0, 7, 0, 5) });
                content.Children.Add(Ui.Text("Raster · " + sample.Name, 12));
                content.Children.Add(Ui.Text(sample.Value, 11));
            }
        else content.Children.Add(Ui.Text("Nenhum raster numérico visível para consultar.", 10));
        identifyPopup.Child = new Border
        {
            Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184)), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Child = new ScrollViewer { MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = content },
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 12, ShadowDepth = 3, Opacity = 0.22 },
        };
        identifyPopup.PlacementTarget = map;
        identifyPopup.HorizontalOffset = screenPoint.X + 8;
        identifyPopup.VerticalOffset = screenPoint.Y + 8;
        identifyPopup.IsOpen = true;
    }

    private static string LimitIdentifyValue(string value) => value.Length <= 200 ? value : value[..197] + "…";

    private void UpdateMapReadout(string text) => mapReadout.Text = text;

    internal void ToggleMeasureDistance() => map.ToggleMeasurement(GisMeasurementMode.Distance);
    internal void ToggleMeasureArea() => map.ToggleMeasurement(GisMeasurementMode.Area);

    private int RasterEpsgOverride(string resolvedPath)
    {
        foreach (var pair in session.Meta.Obj("gis_layer_epsg"))
            if (string.Equals(session.Resolve(pair.Key), resolvedPath, StringComparison.OrdinalIgnoreCase)
                && pair.Value is JsonValue value && value.TryGetValue<int>(out int epsg)) return epsg;
        return 0;
    }

    internal async Task Initialize(string? selectedVector = null)
    {
        var paths = layerPaths.Where(path => session.Files.Contains(path, StringComparer.OrdinalIgnoreCase)).ToArray();
        var vectorPaths = paths.Where(path => Path.GetExtension(path).Equals(".shp", StringComparison.OrdinalIgnoreCase)).ToArray();
        var rasterPaths = paths.Where(IsSupportedRaster).ToArray();
        var loadedVectors = await Task.Run(() => vectorPaths.Select(path =>
        {
            try { return (Layer: ShapefileReader.Read(session.Resolve(path), session.ContentName(path)), Error: (string?)null); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
            { return (Layer: (GisLayer?)null, Error: $"{session.ContentName(path)}: {ex.Message}"); }
        }).ToArray());
        var loadedRasters = await Task.Run(() => rasterPaths.Select(path =>
        {
            try
            {
                int epsg = session.Meta.Obj("gis_layer_epsg")[path]?.GetValue<int>() ?? 0;
                RasterDisplayStyle rasterStyle = RasterDisplayStyleStore.Load(session, path);
                return (Layer: GeoTiffReader.Read(session.Resolve(path), session.ContentName(path), epsg, rasterStyle), Error: (string?)null);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            { return (Layer: (GisRasterLayer?)null, Error: $"{session.ContentName(path)}: o TIFF não pôde ser decodificado e foi ignorado. Remova a camada antiga e gere novamente a imagem de satélite."); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException
                or System.IO.FileFormatException or ArgumentException or OverflowException)
            { return (Layer: (GisRasterLayer?)null, Error: $"{session.ContentName(path)}: {ex.Message}"); }
        }).ToArray());
        layers.Clear();
        rasters.Clear();
        layers.AddRange(loadedVectors.Where(result => result.Layer != null).Select(result => result.Layer!));
        rasters.AddRange(loadedRasters.Where(result => result.Layer != null).Select(result => result.Layer!));
        foreach (var layer in layers)
        {
            layer.Visible = LayerIsVisible(layer.Path);
            string styleKey = session.Files.FirstOrDefault(path => string.Equals(session.Resolve(path), layer.Path, StringComparison.OrdinalIgnoreCase)) ?? layer.Path;
            layer.Symbology = VectorSymbology.Load(session, styleKey);
            await ReadCategories(layer);
            var sampling = session.Meta.Arr("sampling_results").FirstOrDefault(entry =>
                string.Equals(session.Resolve(entry.S("path")), layer.Path, StringComparison.OrdinalIgnoreCase));
            if (sampling != null)
            {
                var rounds = sampling.AsObject().Arr("rounds");
                for (int i = 0; i < layer.Features.Length; i++)
                {
                    int row = layer.Features[i].RecordIndex >= 0 ? layer.Features[i].RecordIndex : i;
                    if (row < rounds.Count) layer.Features[i] = layer.Features[i] with { Round = rounds[row]?.GetValue<int>() ?? 1 };
                }
            }
        }
        foreach (var raster in rasters)
            raster.Visible = LayerIsVisible(raster.Path);
        map.SetLayers(layers, rasters, paths.Select(session.Resolve).ToArray());
        var failures = loadedVectors.Where(result => result.Error != null).Select(result => result.Error!)
            .Concat(loadedRasters.Where(result => result.Error != null).Select(result => result.Error!)).ToArray();
        var warnings = layers.SelectMany(layer => new[] { layer.Warning, layer.CategoryWarning }.Where(w => w != null).Select(w => layer.Name + ": " + w)).ToArray();
        if (failures.Length > 0 || warnings.Length > 0)
            MessageBox.Show(string.Join("\n", failures.Concat(warnings)), "Camadas do mapa", MessageBoxButton.OK, MessageBoxImage.Warning);
        map.Fit(layers.Where(layer => selectedVector == null || string.Equals(layer.Path, selectedVector, StringComparison.OrdinalIgnoreCase)).Select(layer => layer.Extent)
            .Concat(rasters.Where(layer => selectedVector == null || string.Equals(layer.Path, selectedVector, StringComparison.OrdinalIgnoreCase)).Select(layer => layer.Extent)).ToArray());
    }

    internal void SetLayerPaths(string[] paths) => layerPaths = paths;

    private static bool IsSupportedRaster(string path) => Path.GetExtension(path) is string extension
        && (extension.Equals(".tif", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".tiff", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".asc", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".png", StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.ChangeExtension(path, ".pgw"))
                && File.Exists(Path.ChangeExtension(path, ".prj")));

    internal void SetLayerVisible(string path, bool visible)
    {
        foreach (var layer in layers.Where(layer => string.Equals(layer.Path, path, StringComparison.OrdinalIgnoreCase))) layer.Visible = visible;
        foreach (var layer in rasters.Where(layer => string.Equals(layer.Path, path, StringComparison.OrdinalIgnoreCase))) layer.Visible = visible;
        map.InvalidateVisual();
    }

    private bool LayerIsVisible(string resolvedPath)
    {
        string key = session.Files.FirstOrDefault(path => string.Equals(session.Resolve(path), resolvedPath, StringComparison.OrdinalIgnoreCase)) ?? resolvedPath;
        return session.Meta.Obj("gis_layer_visibility")[key]?.GetValue<bool>() ?? true;
    }

    private static async Task ReadCategories(GisLayer layer)
    {
        layer.CategoryKeys = null; layer.CategoryWarning = null;
        if (layer.Symbology is not { CategoryField.Length: > 0 } symbol) return;
        try { layer.CategoryKeys = await Task.Run(() => VectorSymbology.ReadCategoryKeys(layer.Path, symbol.CategoryField)); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException)
        { layer.CategoryWarning = ex.Message + " Usando o símbolo de outros valores."; }
    }

    internal async Task RefreshSymbology(string path)
    {
        foreach (var layer in layers.Where(layer => string.Equals(layer.Path, session.Resolve(path), StringComparison.OrdinalIgnoreCase)))
        {
            layer.Symbology = VectorSymbology.Load(session, path);
            await ReadCategories(layer);
            if (layer.CategoryWarning != null) Ui.Alert("Simbologia", layer.CategoryWarning, Ui.MessageTone.Warning);
        }
        map.ClearSymbolCache();
        map.InvalidateVisual();
    }

    internal async Task RefreshRasterStyle(string path)
    {
        string resolved = session.Resolve(path);
        int index = rasters.FindIndex(layer => string.Equals(layer.Path, resolved, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        GisRasterLayer previous = rasters[index];
        int epsg = RasterEpsgOverride(resolved);
        RasterDisplayStyle style = RasterDisplayStyleStore.Load(session, path);
        GisRasterLayer updated = await Task.Run(() => GeoTiffReader.Read(resolved, previous.Name, epsg, style));
        updated.Visible = previous.Visible;
        rasters[index] = updated;
        map.SetLayers(layers, rasters, layerPaths.Select(session.Resolve).ToArray());
    }

    internal bool HasLayer(string path) => layers.Any(layer => string.Equals(layer.Path, path, StringComparison.OrdinalIgnoreCase))
        || rasters.Any(layer => string.Equals(layer.Path, path, StringComparison.OrdinalIgnoreCase));

    internal void FocusLayer(string path)
    {
        var layer = layers.FirstOrDefault(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
        if (layer != null) { map.Fit([layer.Extent]); return; }
        var raster = rasters.FirstOrDefault(item => string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
        if (raster != null) map.Fit([raster.Extent]);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        map.Dispose();
    }
}

internal enum GisMeasurementMode { None, Distance, Area }

internal sealed class GisMapCanvas : FrameworkElement, IDisposable
{
    private sealed record SymbolResources(VectorSymbology Style,Brush? Fill,Pen? Pen,Brush? PointFill,Pen? PointPen);
    private readonly record struct SymbolKey(VectorSymbology Style,string Category,bool Line,int Lod);
    private const double EarthRadius = 6378137d;
    private const double WorldWidth = 2d * Math.PI * EarthRadius;
    private const long GeometryCacheVertexBudget = 2_000_000;
    private const long TileCacheByteBudget = 96L * 1024 * 1024;
    private static readonly SemaphoreSlim GeometryWorkers = new(Math.Max(1, Environment.ProcessorCount / 2));
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim Requests = new(4, 4);
    private static readonly string TileCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DENDRO", "map-tiles");
    private readonly Dictionary<(string Source,int Z,int X,int Y), BitmapSource> tiles = new();
    private readonly Dictionary<(string Source,int Z,int X,int Y),LinkedListNode<(string Source,int Z,int X,int Y)>> tileLruNodes=new();
    private readonly LinkedList<(string Source,int Z,int X,int Y)> tileLru=new();
    private long tileCacheBytes;
    private readonly HashSet<(string Source,int Z, int X, int Y)> pending = new();
    private readonly Dictionary<(string Source,int Z, int X, int Y), DateTimeOffset> retryAfter = new();
    private readonly Dictionary<GeometryKey, Geometry> geometryCache = new();
    private readonly Dictionary<SymbolKey, SymbolResources?> symbolCache=new();
    private readonly Dictionary<GeometryKey, int> geometryVertices = new();
    private readonly Dictionary<GeometryKey, LinkedListNode<GeometryKey>> geometryLruNodes = new();
    private readonly LinkedList<GeometryKey> geometryLru = new();
    private readonly HashSet<GeometryKey> geometryPending = new();
    private readonly ConcurrentQueue<(GeometryKey Key, StreamGeometry Geometry, int Vertices)> completedGeometry = new();
    private readonly System.Windows.Threading.DispatcherTimer geometryFlushTimer;
    private readonly CancellationTokenSource cancellation = new();
    private IReadOnlyList<GisLayer> layers = Array.Empty<GisLayer>();
    private IReadOnlyList<GisRasterLayer> rasters = Array.Empty<GisRasterLayer>();
    private IReadOnlyList<string> layerOrder = Array.Empty<string>();
    private Point center;
    private double zoom = 4;
    private Point dragOrigin;
    private Point dragCenter;
    private bool dragging;
    private bool identifyMode;
    private GisMeasurementMode measurementMode;
    private readonly List<Point> measurementPoints = [];
    private bool hasCenter;
    private bool disposed;
    private GisBasemapSource basemapSource = GisBasemapSource.Available[0];
    private readonly record struct GeometryKey(GisLayer Layer,int Feature,int Lod,bool Coarse);
    internal GisBasemapSource BasemapSource { get => basemapSource; set { basemapSource = value; InvalidateVisual(); } }
    internal bool IdentifyMode
    {
        get => identifyMode;
        set
        {
            identifyMode = value;
            if (value) { measurementMode = GisMeasurementMode.None; measurementPoints.Clear(); }
            Cursor = value ? Cursors.Cross : measurementMode == GisMeasurementMode.None ? Cursors.SizeAll : Cursors.Cross;
            InvalidateVisual();
        }
    }
    internal GisMeasurementMode MeasurementMode => measurementMode;
    internal event Action<Point>? IdentifyRequested;
    internal event Action<string>? ReadoutChanged;
    internal event Action<string>? MeasurementChanged;
    internal bool ShowBasemap
    {
        get => BasemapSource.TileUrl != null;
        set => BasemapSource = value ? GisBasemapSource.Available[0] : GisBasemapSource.FromId("none");
    }

    internal GisMapCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
        Cursor = Cursors.SizeAll;
        geometryFlushTimer=new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background)
        { Interval=TimeSpan.FromMilliseconds(35) };
        geometryFlushTimer.Tick+=(_,_)=>FlushCompletedGeometries();
        MouseWheel += (_, e) =>
        {
            double next = Math.Clamp(zoom + (e.Delta > 0 ? 0.5 : -0.5), 1, 19);
            if (Math.Abs(next - zoom) < 0.001) return;
            Point anchor = WorldAt(e.GetPosition(this));
            zoom = next;
            Point position = e.GetPosition(this);
            double scale = PixelScale(zoom);
            center = new Point(anchor.X - (position.X - ActualWidth / 2) / scale,
                anchor.Y + (position.Y - ActualHeight / 2) / scale);
            InvalidateVisual();
        };
        Point identifyOrigin = default;
        bool identifyPressed = false;
        MouseLeftButtonDown += (_, e) =>
        {
            if (measurementMode != GisMeasurementMode.None)
            {
                measurementPoints.Add(WorldAt(e.GetPosition(this)));
                InvalidateVisual();
                MeasurementChanged?.Invoke(MeasurementText());
                e.Handled = true;
                return;
            }
            if (IdentifyMode)
            {
                identifyPressed = true;
                identifyOrigin = e.GetPosition(this);
                CaptureMouse();
                e.Handled = true;
                return;
            }
            dragging = true;
            dragOrigin = e.GetPosition(this);
            dragCenter = center;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
        };
        MouseMove += (_, e) =>
        {
            Point pointerWorld = WorldAt(e.GetPosition(this));
            Point pointerLonLat = ToLonLat(pointerWorld);
            string coordinateText = $"Lon {pointerLonLat.X:0.000000} · Lat {pointerLonLat.Y:0.000000}";
            if (measurementMode != GisMeasurementMode.None && measurementPoints.Count > 0)
            {
                measurementPoints.Add(pointerWorld);
                MeasurementChanged?.Invoke(MeasurementText());
                measurementPoints.RemoveAt(measurementPoints.Count - 1);
            }
            ReadoutChanged?.Invoke(measurementMode == GisMeasurementMode.None
                ? coordinateText : coordinateText + "   ·   " + MeasurementText());
            if (identifyPressed) return;
            if (!dragging) return;
            Point p = e.GetPosition(this);
            double scale = PixelScale(zoom);
            center = new Point(dragCenter.X - (p.X - dragOrigin.X) / scale, dragCenter.Y + (p.Y - dragOrigin.Y) / scale);
            InvalidateVisual();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (identifyPressed)
            {
                identifyPressed = false;
                Point position = e.GetPosition(this);
                ReleaseMouseCapture();
                if ((position - identifyOrigin).Length <= 6) IdentifyRequested?.Invoke(position);
                e.Handled = true;
                return;
            }
            dragging = false; ReleaseMouseCapture(); InvalidateVisual();
        };
        MouseLeave += (_, _) => { if (!dragging) Cursor = IdentifyMode || measurementMode != GisMeasurementMode.None ? Cursors.Cross : Cursors.Arrow; };
        MouseRightButtonDown += (_, e) =>
        {
            if (measurementMode == GisMeasurementMode.None) return;
            measurementPoints.Clear();
            InvalidateVisual();
            MeasurementChanged?.Invoke(MeasurementText());
            ReadoutChanged?.Invoke("Medida limpa · clique no mapa para começar");
            e.Handled = true;
        };
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("DendroLab/1.0");
        return client;
    }

    internal void SetLayers(IReadOnlyList<GisLayer> value, IReadOnlyList<GisRasterLayer> rasterLayers, IReadOnlyList<string> orderedPaths)
    { layers = value; rasters = rasterLayers; layerOrder = orderedPaths; ClearGeometryCache(); symbolCache.Clear();geometryPending.Clear(); while(completedGeometry.TryDequeue(out _)){} InvalidateVisual(); }
    internal void ClearSymbolCache()=>symbolCache.Clear();
    internal void SetLayers(IReadOnlyList<GisLayer> value, IReadOnlyList<GisRasterLayer> rasterLayers)
        => SetLayers(value, rasterLayers, value.Select(layer => layer.Path).Concat(rasterLayers.Select(layer => layer.Path)).ToArray());

    internal Point WorldAt(Point screen)
    {
        double scale = PixelScale(zoom);
        return new Point(center.X + (screen.X - ActualWidth / 2) / scale,
            center.Y - (screen.Y - ActualHeight / 2) / scale);
    }

    internal static Point ToLonLat(Point world)
    {
        double longitude = world.X / EarthRadius * 180 / Math.PI;
        double latitude = (2 * Math.Atan(Math.Exp(world.Y / EarthRadius)) - Math.PI / 2) * 180 / Math.PI;
        return new Point(longitude, latitude);
    }

    internal void ToggleMeasurement(GisMeasurementMode mode)
    {
        measurementMode = measurementMode == mode ? GisMeasurementMode.None : mode;
        identifyMode = false;
        measurementPoints.Clear();
        Cursor = measurementMode == GisMeasurementMode.None ? Cursors.SizeAll : Cursors.Cross;
        InvalidateVisual();
        string instruction = measurementMode switch
        {
            GisMeasurementMode.Distance => "Distância · clique para adicionar pontos; botão direito limpa",
            GisMeasurementMode.Area => "Área · clique para desenhar o polígono; botão direito limpa",
            _ => "",
        };
        MeasurementChanged?.Invoke(instruction);
        ReadoutChanged?.Invoke(instruction);
    }

    internal GisLayerFeatureHit[] HitTest(Point screenPoint)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return [];
        double tolerance = 9 / PixelScale(zoom);
        Point worldPoint = WorldAt(screenPoint);
        var search = new Rect(worldPoint.X - tolerance, worldPoint.Y - tolerance, tolerance * 2, tolerance * 2);
        var hits = new List<GisLayerFeatureHit>();
        foreach (string path in layerOrder)
        {
            var layer = layers.FirstOrDefault(item => item.Visible && string.Equals(item.Path, path, StringComparison.OrdinalIgnoreCase));
            if (layer == null) continue;
            foreach (int index in layer.Query(search))
                if (FeatureContains(layer.Features[index], worldPoint, tolerance))
                    hits.Add(new GisLayerFeatureHit(layer, layer.Features[index]));
            if (hits.Count >= 5) break;
        }
        return hits.ToArray();
    }

    private static bool FeatureContains(GisFeature feature, Point point, double tolerance)
    {
        if (feature.Type is 1 or 8)
            return feature.Parts.SelectMany(part => part).Any(vertex => (vertex - point).Length <= tolerance);
        bool inside = false;
        foreach (var part in feature.Parts)
        {
            for (int i = 1; i < part.Length; i++)
                if (DistanceToSegment(point, part[i - 1], part[i]) <= tolerance) return true;
            if (feature.Type == 5 && part.Length >= 3 && PointInRing(point, part)) inside = !inside;
        }
        return inside;
    }

    private static double DistanceToSegment(Point point, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length2 = dx * dx + dy * dy;
        if (length2 <= 1e-18) return (point - a).Length;
        double t = Math.Clamp(((point.X - a.X) * dx + (point.Y - a.Y) * dy) / length2, 0, 1);
        return (point - new Point(a.X + t * dx, a.Y + t * dy)).Length;
    }

    private static bool PointInRing(Point point, Point[] ring)
    {
        bool inside = false;
        for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
        {
            Point a = ring[i], b = ring[j];
            if ((a.Y > point.Y) != (b.Y > point.Y)
                && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    private string MeasurementText()
    {
        if (measurementMode == GisMeasurementMode.Distance)
        {
            if (measurementPoints.Count < 2) return "Distância: adicione mais um ponto";
            double meters = 0;
            for (int i = 1; i < measurementPoints.Count; i++) meters += Haversine(ToLonLat(measurementPoints[i - 1]), ToLonLat(measurementPoints[i]));
            return $"Distância: {FormatLength(meters)}";
        }
        if (measurementMode == GisMeasurementMode.Area)
        {
            if (measurementPoints.Count < 3) return "Área: adicione pelo menos 3 pontos";
            double area = SphericalArea(measurementPoints.Select(ToLonLat).ToArray());
            return $"Área: {FormatArea(area)}";
        }
        return "";
    }

    private static double Haversine(Point a, Point b)
    {
        double lat1 = a.Y * Math.PI / 180, lat2 = b.Y * Math.PI / 180;
        double dLat = lat2 - lat1, dLon = (b.X - a.X) * Math.PI / 180;
        double h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * EarthRadius * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static double SphericalArea(Point[] points)
    {
        double sum = 0;
        for (int i = 0; i < points.Length; i++)
        {
            Point a = points[i], b = points[(i + 1) % points.Length];
            double deltaLon = (b.X - a.X) * Math.PI / 180;
            sum += deltaLon * (2 + Math.Sin(a.Y * Math.PI / 180) + Math.Sin(b.Y * Math.PI / 180));
        }
        return Math.Abs(sum * EarthRadius * EarthRadius / 2);
    }

    private static string FormatLength(double meters) => meters >= 1000 ? $"{meters / 1000:0.###} km" : $"{meters:0.##} m";
    private static string FormatArea(double squareMeters) => squareMeters >= 1_000_000 ? $"{squareMeters / 1_000_000:0.###} km²" : $"{squareMeters:0.##} m²";

    internal void Fit(IReadOnlyList<Rect> visible)
    {
        if (visible.Count == 0)
        {
            center = ToWorld(new Point(-54, -10)); zoom = 4; hasCenter = true; InvalidateVisual(); return;
        }
        Rect bounds = visible[0];
        for (int i = 1; i < visible.Count; i++) bounds.Union(visible[i]);
        center = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        hasCenter = true;
        double width = Math.Max(ActualWidth, 500) * 0.84, height = Math.Max(ActualHeight, 400) * 0.84;
        zoom = 4;
        for (int candidate = 19; candidate >= 1; candidate--)
        {
            double scale = PixelScale(candidate);
            if (Math.Max(bounds.Width, 5) * scale <= width && Math.Max(bounds.Height, 5) * scale <= height)
            { zoom = candidate; break; }
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var viewport = new Rect(0, 0, ActualWidth, ActualHeight);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(235, 241, 246)), null, viewport);
        if (!hasCenter || ActualWidth <= 0 || ActualHeight <= 0) return;
        if (ShowBasemap) DrawTiles(dc);
        // Contents is ordered from top to bottom. Paint in reverse so the first
        // visible entry is the last one drawn and therefore stays on top.
        foreach (string path in layerOrder.Reverse())
        {
            if (rasters.Any(raster => string.Equals(raster.Path, path, StringComparison.OrdinalIgnoreCase)))
                DrawRasters(dc, path);
            else
                DrawLayers(dc, path);
        }
        DrawMeasurement(dc);
    }

    private void DrawMeasurement(DrawingContext dc)
    {
        if (measurementPoints.Count == 0) return;
        double scale = PixelScale(zoom);
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            context.BeginFigure(Screen(measurementPoints[0], scale), false, measurementMode == GisMeasurementMode.Area && measurementPoints.Count >= 3);
            if (measurementPoints.Count > 1) context.PolyLineTo(measurementPoints.Skip(1).Select(point => Screen(point, scale)).ToArray(), true, false);
        }
        geometry.Freeze();
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(220, 86, 42)), 2.5) { DashStyle = DashStyles.Dash };
        dc.DrawGeometry(measurementMode == GisMeasurementMode.Area && measurementPoints.Count >= 3
            ? new SolidColorBrush(Color.FromArgb(40, 220, 86, 42)) : null, pen, geometry);
        foreach (Point point in measurementPoints) dc.DrawEllipse(Brushes.White, pen, Screen(point, scale), 4.5, 4.5);
    }

    private void DrawRasters(DrawingContext dc, string path)
    {
        double scale = PixelScale(zoom);
        var group = new DrawingGroup();
        RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
        using (DrawingContext rasterContext = group.Open())
        {
            foreach (var raster in rasters)
            {
                if (!raster.Visible || !string.Equals(raster.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                // World Y increases northward, while Rect.Top is the smaller Y value.
                // Screen coordinates increase downward, so the raster's top edge is Rect.Bottom.
                Point upperLeft = Screen(new Point(raster.Extent.Left, raster.Extent.Bottom), scale);
                Point lowerRight = Screen(new Point(raster.Extent.Right, raster.Extent.Top), scale);
                if (lowerRight.X <= 0 || upperLeft.X >= ActualWidth || lowerRight.Y <= 0 || upperLeft.Y >= ActualHeight)
                    continue;
                rasterContext.DrawImage(raster.Image, new Rect(upperLeft, lowerRight));
            }
        }
        dc.DrawDrawing(group);
    }

    private void DrawTiles(DrawingContext dc)
    {
        int z = Math.Clamp((int)Math.Floor(zoom), 0, 19), count = 1 << z;
        double centerX = (center.X / WorldWidth + 0.5) * 256 * count;
        double centerY = (0.5 - center.Y / WorldWidth) * 256 * count;
        double ratio = Math.Pow(2, zoom - z), tileSize = 256 * ratio;
        int x0 = (int)Math.Floor((centerX - ActualWidth / (2 * ratio)) / 256);
        int x1 = (int)Math.Floor((centerX + ActualWidth / (2 * ratio)) / 256);
        int y0 = Math.Max(0, (int)Math.Floor((centerY - ActualHeight / (2 * ratio)) / 256));
        int y1 = Math.Min(count - 1, (int)Math.Floor((centerY + ActualHeight / (2 * ratio)) / 256));
        for (int x = x0; x <= x1; x++)
        for (int y = y0; y <= y1; y++)
        {
            if (x < 0 || x >= count) continue;
            var key = (BasemapSource.Id,z,x,y);
            var rect = new Rect((x * 256 - centerX) * ratio + ActualWidth / 2, (y * 256 - centerY) * ratio + ActualHeight / 2, tileSize, tileSize);
            if (tiles.TryGetValue(key, out var bitmap)) { TouchTile(key);dc.DrawImage(bitmap, rect); }
            else if ((!retryAfter.TryGetValue(key, out var retry) || retry <= DateTimeOffset.UtcNow) && pending.Add(key)) _ = LoadTile(key, cancellation.Token);
        }
    }

    private async Task LoadTile((string Source,int Z, int X, int Y) key, CancellationToken token)
    {
        try
        {
            string file = Path.Combine(TileCache, key.Source, key.Z.ToString(CultureInfo.InvariantCulture), key.X.ToString(CultureInfo.InvariantCulture), key.Y.ToString(CultureInfo.InvariantCulture) + ".png");
            string metaFile = file + ".json";
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            TileMetadata? metadata = null;
            byte[]? cached = null;
            if (File.Exists(file))
            {
                cached = await File.ReadAllBytesAsync(file, token);
                try { metadata = JsonSerializer.Deserialize<TileMetadata>(await File.ReadAllTextAsync(metaFile, token)); } catch (Exception) { }
                await DisplayTile(key, cached, token);
            }
            bool fresh = cached != null && metadata != null && metadata.ExpiresUtc > DateTimeOffset.UtcNow;
            if (!fresh)
            {
                await Requests.WaitAsync(token);
                try
                {
                    string tileUrl = GisBasemapSource.FromId(key.Source).TileUrl!.Replace("{z}", key.Z.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                        .Replace("{x}", key.X.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                        .Replace("{y}", key.Y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                    using var request = new HttpRequestMessage(HttpMethod.Get, tileUrl);
                    if (metadata?.ETag is string etag && EntityTagHeaderValue.TryParse(etag, out var parsedTag)) request.Headers.IfNoneMatch.Add(parsedTag);
                    if (metadata?.LastModifiedUtc is DateTimeOffset modified) request.Headers.IfModifiedSince = modified;
                    using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                    if (response.StatusCode == HttpStatusCode.NotModified && cached != null)
                    {
                        metadata!.ExpiresUtc = TileExpiry(response);
                        await File.WriteAllTextAsync(metaFile, JsonSerializer.Serialize(metadata), token);
                        await DisplayTile(key, cached, token);
                    }
                    else if (response.IsSuccessStatusCode)
                    {
                        byte[] bytes = await response.Content.ReadAsByteArrayAsync(token);
                        await File.WriteAllBytesAsync(file, bytes, token);
                        var headers = response.Content.Headers;
                        metadata = new TileMetadata
                        {
                            ExpiresUtc = TileExpiry(response),
                            ETag = response.Headers.ETag?.ToString(),
                            LastModifiedUtc = headers.LastModified ?? response.Content.Headers.LastModified,
                        };
                        await File.WriteAllTextAsync(metaFile, JsonSerializer.Serialize(metadata), token);
                        await DisplayTile(key, bytes, token);
                    }
                    else await SetTileRetry(key);
                }
                finally { Requests.Release(); }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (OperationCanceledException) { await SetTileRetry(key); }
        catch (HttpRequestException) { await SetTileRetry(key); }
        catch (IOException) { await SetTileRetry(key); }
        catch (UnauthorizedAccessException) { await SetTileRetry(key); }
        finally
        {
            if (!disposed) await Dispatcher.InvokeAsync(() => { pending.Remove(key); InvalidateVisual(); });
        }
    }

    private Task SetTileRetry((string Source,int Z, int X, int Y) key) => disposed ? Task.CompletedTask
        : Dispatcher.InvokeAsync(() => retryAfter[key] = DateTimeOffset.UtcNow.AddSeconds(45)).Task;

    private static DateTimeOffset TileExpiry(HttpResponseMessage response) => response.Headers.CacheControl?.MaxAge is TimeSpan maxAge
        ? DateTimeOffset.UtcNow + maxAge
        : response.Content.Headers.Expires ?? DateTimeOffset.UtcNow.AddDays(7);

    private async Task DisplayTile((string Source,int Z, int X, int Y) key, byte[] bytes, CancellationToken token)
    {
        await Dispatcher.InvokeAsync(() =>
        {
            if (disposed || token.IsCancellationRequested) return;
            try
            {
                var bitmap = new BitmapImage();
                using var stream = new MemoryStream(bytes);
                bitmap.BeginInit(); bitmap.CacheOption = BitmapCacheOption.OnLoad; bitmap.StreamSource = stream; bitmap.EndInit(); bitmap.Freeze();
                StoreTile(key,bitmap);
            }
            catch (NotSupportedException) { }
        });
    }

    private void TouchTile((string Source,int Z,int X,int Y) key)
    {
        if(!tileLruNodes.TryGetValue(key,out var node))return;
        tileLru.Remove(node);tileLru.AddLast(node);
    }

    private void StoreTile((string Source,int Z,int X,int Y) key,BitmapSource bitmap)
    {
        if(tiles.TryGetValue(key,out var previous))tileCacheBytes-=(long)previous.PixelWidth*previous.PixelHeight*4;
        else tileLruNodes[key]=tileLru.AddLast(key);
        tiles[key]=bitmap;tileCacheBytes+=(long)bitmap.PixelWidth*bitmap.PixelHeight*4;TouchTile(key);
        while(tileCacheBytes>TileCacheByteBudget&&tileLru.First is { } first)
        {
            var oldest=first.Value;tileLru.RemoveFirst();tileLruNodes.Remove(oldest);
            if(tiles.Remove(oldest,out var removed))tileCacheBytes-=(long)removed.PixelWidth*removed.PixelHeight*4;
        }
    }

    private void DrawLayers(DrawingContext dc, string path)
    {
        double scale = PixelScale(zoom);
        var viewportWorld=new Rect(center.X-ActualWidth/(2*scale),center.Y-ActualHeight/(2*scale),ActualWidth/scale,ActualHeight/scale);
        // Use discrete zoom bands so each feature keeps one reusable geometry
        // per useful scale instead of rebuilding for every half-step zoom.
        int lod=(int)Math.Round(zoom);
        bool coarse=dragging;
        var matrix = new Matrix(scale, 0, 0, -scale, ActualWidth / 2 - center.X * scale, ActualHeight / 2 + center.Y * scale);
        for (int li = 0; li < layers.Count; li++)
        {
            var layer = layers[li]; if (!layer.Visible || !string.Equals(layer.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
            var style = layer.Symbology ?? VectorSymbology.Default(li);
            SymbolResources? Symbol(GisFeature feature)
            {
                string key = "";
                bool missing = false;
                if (style.CategoryField.Length > 0)
                {
                    if (layer.CategoryKeys != null && feature.RecordIndex >= 0 && feature.RecordIndex < layer.CategoryKeys.Length)
                    {
                        if (layer.CategoryKeys[feature.RecordIndex] == null) return null; // deleted DBF row
                        key = layer.CategoryKeys[feature.RecordIndex]!;
                    }
                    else missing = true;
                }
                string categoryKey=missing ? "\0other" : key;
                var cacheKey = new SymbolKey(style,categoryKey,feature.Type==3,(int)Math.Round(zoom*2));
                if(symbolCache.TryGetValue(cacheKey,out var cached))return cached;
                var resolved = style.CategoryField.Length == 0 ? style : style.ResolveCategory(missing ? null : key, feature.Type == 3);
                Brush? pointFill=null;
                if(resolved?.FillEnabled==true)
                {
                    var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(resolved.FillColor)){Opacity=resolved.FillOpacity};
                    if(brush.CanFreeze)brush.Freeze();pointFill=brush;
                }
                SymbolResources? symbol=resolved==null?null:new SymbolResources(resolved,resolved.Fill(scale),resolved.Pen(scale),pointFill,resolved.Pen(1));
                if(symbolCache.Count>=8192)symbolCache.Clear();
                symbolCache[cacheKey]=symbol;
                return symbol;
            }
            var visibleFeatures=layer.Query(viewportWorld);
            foreach (int featureIndex in visibleFeatures)
            {
                var feature=layer.Features[featureIndex];if(feature.Type is not (1 or 8))continue;
                var item = Symbol(feature); if (item == null) continue;
                var pointStyle = item.Style;
                var pointFill = item.PointFill;
                var pointPen = item.PointPen;
                if (feature.Round > 0 && pointStyle.SamplingColors && pointStyle.FillEnabled)
                    pointFill = (SolidColorBrush)SamplingPointBrush(feature.Round);
                foreach (var point in feature.Parts.SelectMany(part => part))
                {
                    Point p = Screen(point, scale);
                    if (p.X < -pointStyle.PointSize || p.Y < -pointStyle.PointSize || p.X > ActualWidth + pointStyle.PointSize || p.Y > ActualHeight + pointStyle.PointSize) continue;
                    dc.DrawEllipse(pointFill, pointPen, p, pointStyle.PointSize / 2, pointStyle.PointSize / 2);
                }
            }
            dc.PushTransform(new MatrixTransform(matrix));
            foreach(int fi in visibleFeatures)
            {
                var feature = layer.Features[fi];
                if (feature.Type is 1 or 8) continue;
                var key=new GeometryKey(layer,fi,lod,coarse);
                var item = Symbol(feature); if (item == null) continue;
                Geometry? geometry=GetGeometry(key);
                if(geometry==null)
                {
                    double pixelTolerance=SimplificationTolerancePixels(lod)*(coarse?2:1);
                    if(geometryPending.Count<48&&geometryPending.Add(key))_ = BuildGeometryAsync(key,feature,pixelTolerance/scale,cancellation.Token);
                    geometry=GetNearestGeometry(key);
                    if(geometry==null)continue;
                }
                dc.DrawGeometry(feature.Type == 5 ? item.Fill : null, item.Pen, geometry);
            }
            dc.Pop();
        }
    }

    internal static Brush SamplingPointBrush(int round) => round switch
    {
        1 => Brushes.RoyalBlue,
        2 => Brushes.DarkOrange,
        3 => Brushes.MediumOrchid,
        4 => Brushes.Crimson,
        _ => Brushes.RoyalBlue,
    };

    private Geometry? GetGeometry(GeometryKey key)
    {
        if(!geometryCache.TryGetValue(key,out var geometry))return null;
        TouchGeometry(key);return geometry;
    }

    private Geometry? GetNearestGeometry(GeometryKey key)
    {
        var sameLevel=key with{Coarse=!key.Coarse};
        if(geometryCache.TryGetValue(sameLevel,out var sameGeometry)){TouchGeometry(sameLevel);return sameGeometry;}
        for(int delta=1;delta<=2;delta++)
            foreach(bool coarse in new[]{key.Coarse,!key.Coarse})
            {
                var candidate=key with{Lod=key.Lod+delta,Coarse=coarse};
                if(geometryCache.TryGetValue(candidate,out var geometry)){TouchGeometry(candidate);return geometry;}
                candidate=key with{Lod=key.Lod-delta,Coarse=coarse};
                if(geometryCache.TryGetValue(candidate,out geometry)){TouchGeometry(candidate);return geometry;}
            }
        return null;
    }

    private void TouchGeometry(GeometryKey key)
    {
        if(!geometryLruNodes.TryGetValue(key,out var node))return;
        geometryLru.Remove(node);geometryLru.AddLast(node);
    }

    private void StoreGeometry(GeometryKey key,StreamGeometry geometry,int vertices)
    {
        if(geometryCache.Remove(key)&&geometryVertices.Remove(key,out int oldVertices))geometryCacheVertices-=oldVertices;
        if(geometryLruNodes.Remove(key,out var oldNode))geometryLru.Remove(oldNode);
        geometryCache[key]=geometry;geometryVertices[key]=vertices;geometryCacheVertices+=vertices;
        geometryLruNodes[key]=geometryLru.AddLast(key);
        while(geometryCacheVertices>GeometryCacheVertexBudget&&geometryLru.First is { } first&&geometryCache.Count>1)
        {
            GeometryKey oldest=first.Value;geometryLru.RemoveFirst();geometryLruNodes.Remove(oldest);
            geometryCache.Remove(oldest);if(geometryVertices.Remove(oldest,out int removed))geometryCacheVertices-=removed;
        }
    }

    private long geometryCacheVertices;
    private void ClearGeometryCache()
    { geometryCache.Clear();geometryVertices.Clear();geometryLruNodes.Clear();geometryLru.Clear();geometryCacheVertices=0; }

    private void FlushCompletedGeometries()
    {
        bool changed=false;
        while(completedGeometry.TryDequeue(out var result))
        {
            geometryPending.Remove(result.Key);
            if(!disposed&&layers.Contains(result.Key.Layer))
            { StoreGeometry(result.Key,result.Geometry,result.Vertices);changed=true; }
        }
        geometryFlushTimer.Stop();
        if(changed)InvalidateVisual();
    }

    private async Task BuildGeometryAsync(GeometryKey key,GisFeature feature,double tolerance,CancellationToken cancellation)
    {
        bool queued=false;
        try
        {
            await GeometryWorkers.WaitAsync(cancellation);
            (StreamGeometry Geometry,int Vertices) result;
            try
            {
                result=await Task.Run(() =>
                {
                    cancellation.ThrowIfCancellationRequested();
                    var built=new StreamGeometry{FillRule=FillRule.EvenOdd};
                    int vertexCount=0;
                    using(var context=built.Open())
                    {
                        foreach(var sourcePart in feature.Parts)
                        {
                            cancellation.ThrowIfCancellationRequested();
                            var part=Simplify(sourcePart,tolerance,feature.Type==5);
                            if(part.Length==0)continue;
                            vertexCount+=part.Length;
                            context.BeginFigure(part[0],feature.Type==5,feature.Type==5);
                            if(part.Length>1)context.PolyLineTo(part.Skip(1).ToArray(),true,false);
                        }
                    }
                    built.Freeze();return (built,vertexCount);
                },cancellation);
            }
            finally{GeometryWorkers.Release();}
            if(!disposed)await Dispatcher.InvokeAsync(() =>
            {
                if(disposed||cancellation.IsCancellationRequested)return;
                completedGeometry.Enqueue((key,result.Geometry,result.Vertices));queued=true;
                if(!geometryFlushTimer.IsEnabled)geometryFlushTimer.Start();
            });
        }
        catch(OperationCanceledException){}
        catch(InvalidOperationException){}
        finally
        {
            if(!queued&&!disposed)await Dispatcher.InvokeAsync(()=>geometryPending.Remove(key));
        }
    }

    private static Point[] Simplify(Point[] source,double tolerance,bool closed)
    {
        if(source.Length<3)return source;
        int count=source.Length;
        bool repeats=closed&&(source[0]-source[^1]).LengthSquared<1e-16;
        int usable=repeats?count-1:count;
        if(usable<4)return source;
        var points=new Point[usable];int write=0;
        for(int i=0;i<usable;i++)if(write==0||(source[i]-points[write-1]).LengthSquared>1e-16)points[write++]=source[i];
        if(write<3)return source;Array.Resize(ref points,write);
        var keep=new bool[points.Length];keep[0]=true;keep[^1]=true;
        if(closed)
        {
            int farthest=1;double max=0;
            for(int i=1;i<points.Length;i++){double d=(points[i]-points[0]).LengthSquared;if(d>max){max=d;farthest=i;}}
            if(farthest>1&&farthest<points.Length-1){keep[farthest]=true;SimplifyRange(points,0,farthest,tolerance*tolerance,keep);SimplifyRange(points,farthest,points.Length-1,tolerance*tolerance,keep);}
            else SimplifyRange(points,0,points.Length-1,tolerance*tolerance,keep);
        }
        else SimplifyRange(points,0,points.Length-1,tolerance*tolerance,keep);
        var result=points.Where((_,index)=>keep[index]).ToList();
        if(closed){if(result.Count<3)return source;result.Add(result[0]);}
        else if(result.Count<2)return source;
        return result.ToArray();
    }

    private static void SimplifyRange(Point[] points,int start,int end,double toleranceSquared,bool[] keep)
    {
        var pending=new Stack<(int Start,int End)>();pending.Push((start,end));
        while(pending.Count>0)
        {
            var range=pending.Pop();if(range.End<=range.Start+1)continue;
            Point a=points[range.Start],b=points[range.End];Vector ab=b-a;double denominator=ab.LengthSquared,max=toleranceSquared;int best=-1;
            for(int i=range.Start+1;i<range.End;i++)
            {
                Vector ap=points[i]-a;double t=denominator<=1e-24?0:Math.Clamp(Vector.Multiply(ap,ab)/denominator,0,1);Vector delta=points[i]-(a+ab*t);double distance=delta.LengthSquared;
                if(distance>max){max=distance;best=i;}
            }
            if(best<0)continue;keep[best]=true;pending.Push((range.Start,best));pending.Push((best,range.End));
        }
    }

    private Point Screen(Point world, double scale) => new((world.X - center.X) * scale + ActualWidth / 2, (center.Y - world.Y) * scale + ActualHeight / 2);

    private static double PixelScale(double level) => 256 * Math.Pow(2, level) / WorldWidth;
    private static double SimplificationTolerancePixels(int level) => level switch
    {
        <= 2 => 5.0,
        <= 4 => 3.5,
        <= 6 => 2.75,
        <= 8 => 2.0,
        <= 10 => 1.5,
        <= 12 => 1.1,
        <= 14 => 0.8,
        _ => 0.55,
    };
    private static Point ToWorld(Point lonLat)
    {
        double lon = Math.Clamp(lonLat.X, -180, 180), lat = Math.Clamp(lonLat.Y, -85.05112878, 85.05112878) * Math.PI / 180;
        return new Point(EarthRadius * lon * Math.PI / 180, EarthRadius * Math.Log(Math.Tan(Math.PI / 4 + lat / 2)));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        geometryFlushTimer.Stop();while(completedGeometry.TryDequeue(out _)){};cancellation.Cancel(); cancellation.Dispose();
    }

    private sealed class TileMetadata
    {
        public DateTimeOffset ExpiresUtc { get; set; }
        public string? ETag { get; set; }
        public DateTimeOffset? LastModifiedUtc { get; set; }
    }
}

internal static class GeoTiffReader
{
    private sealed record Tag(ushort Type, uint Count, byte[] Data);
    private const double SemiMajor = 6378137d;
    private const double Flattening = 1d / 298.257223563d;
    private const double Scale = 0.9996d;

    internal static GisRasterLayer Read(string path, string name, int epsgOverride = 0, RasterDisplayStyle? rasterStyle = null)
    {
        if (Path.GetExtension(path).Equals(".asc", StringComparison.OrdinalIgnoreCase))
            return AsciiGridGeoTiff.ReadLayer(path, name, epsgOverride, rasterStyle);
        BitmapSource image;
        double[] pixelScale, tiepoint;
        int epsg;
        if (Path.GetExtension(path).Equals(".png", StringComparison.OrdinalIgnoreCase))
        {
            image = DecodeWithWpf(path);
            string projectionPath = Path.ChangeExtension(path, ".prj");
            if (!File.Exists(Path.ChangeExtension(path, ".pgw")) || !File.Exists(projectionPath))
                throw new NotSupportedException("O PNG precisa de um arquivo .pgw e um .prj para ser exibido como raster geográfico.");
            string projection = File.ReadAllText(projectionPath);
            if (!projection.Contains("WGS 84", StringComparison.OrdinalIgnoreCase)
                && !projection.Contains("WGS_1984", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException("O PNG georreferenciado precisa usar WGS 84 (EPSG:4326).");
            string[] lines = File.ReadAllLines(Path.ChangeExtension(path, ".pgw"));
            if (lines.Length < 6 || !lines.Take(6).All(line => double.TryParse(line, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)))
                throw new InvalidDataException("O arquivo .pgw do PNG está inválido.");
            double[] world = lines.Take(6).Select(line => double.Parse(line, CultureInfo.InvariantCulture)).ToArray();
            if (Math.Abs(world[1]) > 1e-12 || Math.Abs(world[2]) > 1e-12 || world[0] <= 0 || world[3] >= 0)
                throw new NotSupportedException("O PNG usa uma transformação geográfica que ainda não é suportada.");
            pixelScale = [world[0], -world[3]];
            tiepoint = [0, 0, 0, world[4] - world[0] / 2, world[5] + -world[3] / 2, 0];
            epsg = 4326;
        }
        else
        {
            var tags = ReadTags(path);
            uint imageWidth = UInts(tags, 256).FirstOrDefault();
            uint imageHeight = UInts(tags, 257).FirstOrDefault();
            if (imageWidth < 1 || imageHeight < 1 || (ulong)imageWidth * imageHeight > 180_000_000)
                throw new InvalidDataException("A imagem raster excede o limite de 180 megapixels ou não informa dimensões válidas.");
            image = DecodeUncompressedRgba(path, tags, (int)imageWidth, (int)imageHeight)
                ?? DecodeFloatGray(path, tags, (int)imageWidth, (int)imageHeight, epsgOverride, rasterStyle)
                ?? DecodeWithWpf(path);
            pixelScale = Doubles(tags, 33550);
            tiepoint = Doubles(tags, 33922);
            if (pixelScale.Length < 2 || tiepoint.Length < 6)
                throw new NotSupportedException("O TIFF não contém georreferenciamento GeoTIFF (escala e ponto de amarração).");
            double[] keys = Shorts(tags, 34735).Select(value => (double)value).ToArray();
            epsg = GeoEpsg(keys);
            if (epsg == 0) epsg = epsgOverride;
            if (epsg == 0) throw new NotSupportedException("Não foi possível identificar o sistema de coordenadas do GeoTIFF.");
        }

        // GeoTIFF PixelScale + Tiepoint describes the common north-up raster layout.
        double x0 = tiepoint[3] - tiepoint[0] * pixelScale[0];
        double y0 = tiepoint[4] + tiepoint[1] * pixelScale[1];
        double x1 = x0 + image.PixelWidth * pixelScale[0];
        double y1 = y0 - image.PixelHeight * pixelScale[1];
        Point[] corners = [ToWorld(new(x0, y0), epsg), ToWorld(new(x1, y0), epsg),
            ToWorld(new(x1, y1), epsg), ToWorld(new(x0, y1), epsg)];
        Rect extent = new(corners[0], new Size(0, 0));
        foreach (Point corner in corners.Skip(1)) extent.Union(corner);
        if (!double.IsFinite(extent.Width) || !double.IsFinite(extent.Height) || extent.Width <= 0 || extent.Height <= 0)
            throw new InvalidDataException("A extensão geográfica do raster é inválida.");
        return new GisRasterLayer(path, name, image, extent);
    }

    internal static (AsciiGrid Grid, int Epsg) ReadNumericRaster(string path, int epsgOverride = 0, bool allowMissingCrs = false)
    {
        if (Path.GetExtension(path).Equals(".asc", StringComparison.OrdinalIgnoreCase))
            return (AsciiGridGeoTiff.Read(path), epsgOverride > 0 ? epsgOverride : throw new InvalidDataException("O raster ASCII não informa EPSG."));
        var tags = ReadTags(path);
        int width = checked((int)UInts(tags, 256).FirstOrDefault()), height = checked((int)UInts(tags, 257).FirstOrDefault());
        if (width < 1 || height < 1 || (long)width * height > 40_000_000)
            throw new InvalidDataException("O recorte aceita GeoTIFFs de até 40 milhões de células.");
        int bands = checked((int)UInts(tags, 277).FirstOrDefault());
        uint photometric = UInts(tags, 262).FirstOrDefault();
        if ((long)width * height * bands > 40_000_000)
            throw new InvalidDataException("O recorte aceita até 40 milhões de amostras raster.");
        ushort[] bits = Shorts(tags, 258), sampleFormat = Shorts(tags, 339);
        uint compression = UInts(tags, 259).FirstOrDefault();
        if (compression is not (1 or 5 or 8 or 32946 or 32773) || UInts(tags, 284).FirstOrDefault() != 1
            || bands is not (1 or 3 or 4) || bits.Length != bands
            || (bands == 1 ? photometric != 1 : photometric != 2))
            throw new NotSupportedException("O recorte aceita GeoTIFF sem compressão, em tons de cinza ou RGB/RGBA.");
        bool float32 = bits.All(value => value == 32) && sampleFormat.Length == bands && sampleFormat.All(value => value == 3);
        bool byteRgb = bits.All(value => value == 8) && (sampleFormat.Length == 0 || sampleFormat.Length == bands && sampleFormat.All(value => value == 1));
        if (!float32 && !byteRgb) throw new NotSupportedException("O recorte aceita amostras float32 ou RGB/RGBA de 8 bits, sem compressão.");
        uint predictor = UInts(tags, 317).FirstOrDefault(1u);
        if (float32 && predictor is not (1 or 3) || byteRgb && predictor is not (1 or 2))
            throw new NotSupportedException("O Predictor deste GeoTIFF ainda não é suportado.");
        double[] scale = Doubles(tags, 33550), tie = Doubles(tags, 33922);
        if (scale.Length < 2 || tie.Length < 6 || tie[0] != 0 || tie[1] != 0 || scale[0] <= 0 || scale[1] <= 0)
            throw new NotSupportedException("O GeoTIFF precisa usar grade norte-sul regular com georreferenciamento PixelScale/Tiepoint.");
        int epsg = GeoEpsg(Shorts(tags, 34735).Select(value => (double)value).ToArray());
        if (epsg == 0) epsg = epsgOverride;
        if (epsg == 0 && !allowMissingCrs) throw new NotSupportedException("O GeoTIFF não informa um EPSG reconhecido.");
        float nodata = float.NaN;
        if (tags.TryGetValue(42113, out var noDataTag) && noDataTag.Type == 2
            && float.TryParse(Encoding.ASCII.GetString(noDataTag.Data).TrimEnd('\0'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)) nodata = parsed;
        uint rows = UInts(tags, 278).FirstOrDefault(); uint[] offsets = UInts(tags, 273), counts = UInts(tags, 279);
        if (rows == 0 || offsets.Length == 0 || offsets.Length != counts.Length) throw new InvalidDataException("O GeoTIFF não contém faixas raster válidas.");
        var values = new float[checked(width * height * bands)];
        using var stream = File.OpenRead(path); int row = 0;
        for (int strip = 0; row < height; strip++)
        {
            if (strip >= offsets.Length) throw new InvalidDataException("O GeoTIFF terminou antes da última faixa.");
            int bytesPerSample = float32 ? sizeof(float) : 1;
            int stripRows = (int)Math.Min(rows, (uint)(height - row)), length = checked(stripRows * width * bands * bytesPerSample);
            if ((ulong)offsets[strip] + counts[strip] > (ulong)stream.Length || counts[strip] > int.MaxValue) throw new InvalidDataException("Faixa GeoTIFF truncada.");
            byte[] encoded = new byte[(int)counts[strip]]; stream.Position = offsets[strip]; stream.ReadExactly(encoded);
            byte[] bytes = compression switch
            {
                1 => encoded,
                5 => DecodeTiffLzw(encoded, length),
                8 => InflateTiffStrip(encoded, length, zlib: true),
                32946 => InflateTiffStrip(encoded, length, zlib: false),
                32773 => DecodePackBits(encoded, length),
                _ => throw new NotSupportedException("Compressão GeoTIFF não suportada."),
            };
            if (bytes.Length != length) throw new InvalidDataException("O tamanho descompactado da faixa GeoTIFF é inválido.");
            if (float32 && predictor == 3) DecodeTiffFloatPredictor3(bytes, width, bands, stripRows);
            if (byteRgb && predictor == 2)
                for (int scan = 0; scan < stripRows; scan++)
                for (int pixel = 1; pixel < width; pixel++)
                    for (int band = 0; band < bands; band++)
                    {
                        int current = scan * width * bands + pixel * bands + band;
                        bytes[current] = unchecked((byte)(bytes[current] + bytes[current - bands]));
                    }
            if (float32)
                for (int i = 0; i < length / sizeof(float); i++) values[row * width * bands + i] = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(i * sizeof(float))));
            else
                for (int i = 0; i < length; i++) values[row * width * bands + i] = bytes[i];
            row += stripRows;
        }
        double xMin = tie[3], yTop = tie[4];
        return (new AsciiGrid(width, height, xMin, yTop - height * scale[1], scale[0], scale[1], nodata, values, bands), epsg);
    }

    internal static string SampleNumericRaster(string path, Point worldPoint, int epsgOverride = 0)
    {
        var (grid, epsg) = ReadNumericRaster(path, epsgOverride);
        Point coordinate = FromWorld(worldPoint, epsg);
        int column = (int)Math.Floor((coordinate.X - grid.XMin) / grid.CellWidth);
        int row = (int)Math.Floor((grid.YMin + grid.Height * grid.CellHeight - coordinate.Y) / grid.CellHeight);
        if (column < 0 || column >= grid.Width || row < 0 || row >= grid.Height) return "Fora da extensão do raster.";
        int pixel = (row * grid.Width + column) * grid.Bands;
        var parts = new string[grid.Bands];
        for (int band = 0; band < grid.Bands; band++)
        {
            float value = grid.Values[pixel + band];
            bool noData = !float.IsFinite(value) || (!double.IsNaN(grid.NoData) && value == (float)grid.NoData);
            parts[band] = $"Banda {band + 1}: {(noData ? "NoData" : value.ToString("0.######", CultureInfo.InvariantCulture))}";
        }
        return $"Pixel ({column + 1}, {row + 1}) · " + string.Join(" · ", parts);
    }

    internal static GeoTiffMetadata ReadNumericRasterMetadata(string path, int epsgOverride = 0, bool allowMissingCrs = false)
    {
        var tags = ReadTags(path);
        int width = checked((int)UInts(tags, 256).FirstOrDefault()), height = checked((int)UInts(tags, 257).FirstOrDefault());
        if (width < 1 || height < 1 || (long)width * height > 40_000_000)
            throw new InvalidDataException("O mosaico aceita GeoTIFFs de até 40 milhões de células por arquivo.");
        int bands = checked((int)UInts(tags, 277).FirstOrDefault());
        uint photometric = UInts(tags, 262).FirstOrDefault(); ushort[] bits = Shorts(tags, 258), sampleFormat = Shorts(tags, 339);
        uint compression = UInts(tags, 259).FirstOrDefault(), predictor = UInts(tags, 317).FirstOrDefault(1u);
        if ((long)width * height * bands > 40_000_000 || compression is not (1 or 5 or 8 or 32946 or 32773)
            || UInts(tags, 284).FirstOrDefault() != 1 || bands is not (1 or 3 or 4) || bits.Length != bands
            || (bands == 1 ? photometric != 1 : photometric != 2))
            throw new NotSupportedException("O mosaico aceita GeoTIFF float32 de uma banda ou RGB/RGBA uint8, com compressão sem compressão, LZW, Deflate ou PackBits.");
        bool float32 = bits.All(value => value == 32) && sampleFormat.Length == bands && sampleFormat.All(value => value == 3);
        bool byteRgb = bits.All(value => value == 8) && (sampleFormat.Length == 0 || sampleFormat.Length == bands && sampleFormat.All(value => value == 1));
        if (!float32 && !byteRgb) throw new NotSupportedException("O mosaico aceita apenas amostras float32 ou RGB/RGBA uint8.");
        if (float32 && predictor is not (1 or 3) || byteRgb && predictor is not (1 or 2)) throw new NotSupportedException("O Predictor deste GeoTIFF ainda não é suportado.");
        double[] scale = Doubles(tags, 33550), tie = Doubles(tags, 33922);
        if (scale.Length < 2 || tie.Length < 6 || tie[0] != 0 || tie[1] != 0 || scale[0] <= 0 || scale[1] <= 0)
            throw new NotSupportedException("O GeoTIFF precisa usar grade norte-sul regular, sem rotação.");
        double xMin = tie[3], yTop = tie[4], yMin = yTop - height * scale[1];
        if (!double.IsFinite(xMin) || !double.IsFinite(yMin) || !double.IsFinite(xMin + width * scale[0]) || !double.IsFinite(yTop))
            throw new InvalidDataException("A extensão geográfica do GeoTIFF é inválida.");
        int epsg = GeoEpsg(Shorts(tags, 34735).Select(value => (double)value).ToArray());
        if (epsg == 0) epsg = epsgOverride;
        if (epsg == 0 && !allowMissingCrs) throw new NotSupportedException("O GeoTIFF não informa um EPSG reconhecido.");
        float nodata = float.NaN;
        if (tags.TryGetValue(42113, out var nodataTag) && nodataTag.Type == 2
            && float.TryParse(Encoding.ASCII.GetString(nodataTag.Data).TrimEnd('\0'), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed)) nodata = parsed;
        return new(width, height, bands, epsg, xMin, yMin, scale[0], scale[1], nodata);
    }

    private static void DecodeTiffFloatPredictor3(byte[] bytes, int width, int bands, int rows)
    {
        int rowSamples = checked(width * bands), rowBytes = checked(rowSamples * sizeof(float));
        var shuffled = new byte[rowBytes];
        for (int rowIndex = 0; rowIndex < rows; rowIndex++)
        {
            Span<byte> row = bytes.AsSpan(rowIndex * rowBytes, rowBytes);
            for (int plane = 0; plane < sizeof(float); plane++)
            {
                int offset = plane * rowSamples;
                for (int sample = bands; sample < rowSamples; sample++)
                    row[offset + sample] = unchecked((byte)(row[offset + sample] + row[offset + sample - bands]));
            }
            row.CopyTo(shuffled);
            for (int sample = 0; sample < rowSamples; sample++)
                for (int plane = 0; plane < sizeof(float); plane++)
                    row[sample * sizeof(float) + plane] = shuffled[plane * rowSamples + sample];
        }
    }

    private static byte[] InflateTiffStrip(byte[] compressed, int expectedLength, bool zlib)
    {
        using var input = new MemoryStream(compressed, writable: false);
        using Stream decoder = zlib ? new ZLibStream(input, CompressionMode.Decompress) : new DeflateStream(input, CompressionMode.Decompress);
        byte[] output = new byte[expectedLength]; int offset = 0;
        while (offset < expectedLength)
        {
            int read = decoder.Read(output, offset, expectedLength - offset);
            if (read == 0) break;
            offset += read;
        }
        if (offset != expectedLength || decoder.ReadByte() != -1) throw new InvalidDataException("A faixa Deflate GeoTIFF tem tamanho inesperado.");
        return output;
    }

    private static byte[] DecodePackBits(byte[] input, int expectedLength)
    {
        var output = new byte[expectedLength]; int source = 0, target = 0;
        while (source < input.Length && target < expectedLength)
        {
            sbyte control = unchecked((sbyte)input[source++]);
            if (control >= 0)
            {
                int count = control + 1;
                if (source + count > input.Length || target + count > expectedLength) throw new InvalidDataException("Faixa PackBits GeoTIFF inválida.");
                Array.Copy(input, source, output, target, count); source += count; target += count;
            }
            else if (control != -128)
            {
                int count = 1 - control;
                if (source >= input.Length || target + count > expectedLength) throw new InvalidDataException("Faixa PackBits GeoTIFF inválida.");
                Array.Fill(output, input[source++], target, count); target += count;
            }
        }
        if (target != expectedLength) throw new InvalidDataException("Faixa PackBits GeoTIFF truncada.");
        return output;
    }

    private static byte[] DecodeTiffLzw(byte[] input, int expectedLength)
    {
        var output = new byte[expectedLength];
        var table = new byte[4096][];
        for (int i = 0; i < 256; i++) table[i] = [(byte)i];
        int bit = 0, codeSize = 9, next = 258, written = 0;
        byte[]? previous = null;
        int ReadCode()
        {
            if (bit + codeSize > input.Length * 8) return -1;
            int value = 0;
            for (int i = 0; i < codeSize; i++) value = (value << 1) | ((input[bit >> 3] >> (7 - (bit & 7))) & 1);
            bit += codeSize; return value;
        }
        while (true)
        {
            int code = ReadCode(); if (code < 0 || code == 257) break;
            if (code == 256)
            {
                for (int i = 258; i < table.Length; i++) table[i] = null!;
                codeSize = 9; next = 258; previous = null; continue;
            }
            byte[] current;
            if (code < next && code >= 0 && table[code] != null) current = table[code];
            else if (code == next && previous != null) current = [.. previous, previous[0]];
            else throw new InvalidDataException("Código LZW inválido no GeoTIFF.");
            if (written + current.Length > expectedLength) throw new InvalidDataException("Faixa LZW GeoTIFF excede as dimensões raster.");
            current.CopyTo(output, written); written += current.Length;
            if (previous != null && next < 4096)
            {
                byte[] entry = new byte[previous.Length + 1]; previous.CopyTo(entry, 0); entry[^1] = current[0]; table[next++] = entry;
                if (codeSize < 12 && next == (1 << codeSize) - 1) codeSize++;
            }
            previous = current;
        }
        if (written != expectedLength) throw new InvalidDataException("Faixa LZW GeoTIFF truncada.");
        return output;
    }

    private static Dictionary<ushort, Tag> ReadTags(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        byte[] header = reader.ReadBytes(8);
        if (header.Length != 8 || !((header[0] == 'I' && header[1] == 'I') || (header[0] == 'M' && header[1] == 'M')))
            throw new InvalidDataException("Cabeçalho TIFF inválido.");
        bool little = header[0] == 'I';
        ushort U16(ReadOnlySpan<byte> bytes) => little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes) : BinaryPrimitives.ReadUInt16BigEndian(bytes);
        uint U32(ReadOnlySpan<byte> bytes) => little ? BinaryPrimitives.ReadUInt32LittleEndian(bytes) : BinaryPrimitives.ReadUInt32BigEndian(bytes);
        if (U16(header.AsSpan(2, 2)) != 42) throw new NotSupportedException("O formato BigTIFF ainda não é suportado.");
        uint offset = U32(header.AsSpan(4, 4));
        if (offset > stream.Length - 2) throw new InvalidDataException("Índice TIFF fora dos limites do arquivo.");
        stream.Position = offset;
        ushort entries = U16(reader.ReadBytes(2));
        var tags = new Dictionary<ushort, Tag>();
        for (int i = 0; i < entries; i++)
        {
            byte[] entry = reader.ReadBytes(12);
            if (entry.Length != 12) throw new InvalidDataException("Diretório TIFF incompleto.");
            ushort id = U16(entry.AsSpan(0, 2)), type = U16(entry.AsSpan(2, 2));
            uint count = U32(entry.AsSpan(4, 4));
            if (id is not (256 or 257 or 258 or 259 or 262 or 273 or 277 or 278 or 279 or 284 or 317 or 338 or 339 or 33550 or 33922 or 34735 or 42113)) continue;
            int size = type switch { 2 or 1 => 1, 3 => 2, 4 => 4, 12 => 8, _ => throw new NotSupportedException($"Tipo de tag GeoTIFF não suportado ({type}).") };
            long length = (long)count * size;
            if (length <= 0 || length > 1_000_000) throw new InvalidDataException("Tag GeoTIFF excede o limite permitido.");
            byte[] data;
            if (length <= 4) data = entry.AsSpan(8, (int)length).ToArray();
            else
            {
                uint dataOffset = U32(entry.AsSpan(8, 4));
                if (dataOffset > stream.Length - length) throw new InvalidDataException("Tag GeoTIFF fora dos limites do arquivo.");
                stream.Position = dataOffset;
                data = reader.ReadBytes((int)length);
                stream.Position = offset + 2L + (i + 1) * 12L;
            }
            if (!little && size > 1)
                for (int start = 0; start < data.Length; start += size)
                    Array.Reverse(data, start, size);
            tags[id] = new Tag(type, count, data);
        }
        return tags;
    }

    private static BitmapSource DecodeWithWpf(string path)
    {
        var decoder = BitmapDecoder.Create(new Uri(Path.GetFullPath(path)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidDataException("O GeoTIFF não contém uma imagem raster.");
        BitmapSource image = decoder.Frames[0];
        if (image.PixelWidth < 1 || image.PixelHeight < 1 || (long)image.PixelWidth * image.PixelHeight > 180_000_000)
            throw new InvalidDataException("A imagem raster excede o limite de 180 megapixels.");
        image.Freeze();
        return image;
    }

    private static BitmapSource? DecodeUncompressedRgba(string path, Dictionary<ushort, Tag> tags, int width, int height)
    {
        if (UInts(tags, 259).FirstOrDefault() != 1
            || UInts(tags, 262).FirstOrDefault() != 2
            || UInts(tags, 277).FirstOrDefault() != 4
            || UInts(tags, 284).FirstOrDefault() != 1
            || !Shorts(tags, 258).SequenceEqual(new ushort[] { 8, 8, 8, 8 })) return null;

        uint rowsPerStrip = UInts(tags, 278).FirstOrDefault();
        uint[] offsets = UInts(tags, 273), byteCounts = UInts(tags, 279);
        if (rowsPerStrip == 0 || offsets.Length == 0 || offsets.Length != byteCounts.Length)
            throw new InvalidDataException("O TIFF não contém faixas raster válidas.");
        int stride = checked(width * 4);
        byte[] bgra = new byte[checked(stride * height)];
        using var stream = File.OpenRead(path);
        int row = 0;
        for (int strip = 0; row < height; strip++)
        {
            if (strip >= offsets.Length) throw new InvalidDataException("O TIFF terminou antes da última faixa raster.");
            int stripRows = (int)Math.Min(rowsPerStrip, (uint)(height - row));
            int stripLength = checked(stripRows * stride);
            if (byteCounts[strip] < stripLength || (ulong)offsets[strip] + (uint)stripLength > (ulong)stream.Length)
                throw new InvalidDataException("A faixa raster TIFF está truncada.");
            byte[] rgba = new byte[stripLength];
            stream.Position = offsets[strip];
            stream.ReadExactly(rgba);
            int target = row * stride;
            for (int i = 0; i < stripLength; i += 4)
            {
                bgra[target + i] = rgba[i + 2];
                bgra[target + i + 1] = rgba[i + 1];
                bgra[target + i + 2] = rgba[i];
                bgra[target + i + 3] = rgba[i + 3];
            }
            row += stripRows;
        }
        var image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bgra, stride);
        image.Freeze();
        return image;
    }

    private static BitmapSource? DecodeFloatGray(string path, Dictionary<ushort, Tag> tags, int width, int height,
        int epsgOverride, RasterDisplayStyle? rasterStyle)
    {
        if ((long)width * height > 40_000_000) return null;
        int bands = checked((int)UInts(tags, 277).FirstOrDefault());
        ushort[] bits = Shorts(tags, 258), sampleFormat = Shorts(tags, 339);
        if (UInts(tags, 284).FirstOrDefault() != 1 || bands != 1 || bits.Length != 1 || bits[0] != 32
            || sampleFormat.Length != 1 || sampleFormat[0] != 3) return null;
        return AsciiGridGeoTiff.Render(ReadNumericRaster(path, epsgOverride).Grid, rasterStyle);
    }

    private static double[] Doubles(Dictionary<ushort, Tag> tags, ushort id)
    {
        if (!tags.TryGetValue(id, out var tag) || tag.Type != 12) return [];
        return Enumerable.Range(0, (int)tag.Count).Select(i => BitConverter.Int64BitsToDouble(
            unchecked((long)BinaryPrimitives.ReadUInt64LittleEndian(tag.Data.AsSpan(i * 8, 8))))).ToArray();
    }

    private static ushort[] Shorts(Dictionary<ushort, Tag> tags, ushort id)
    {
        if (!tags.TryGetValue(id, out var tag) || tag.Type != 3) return [];
        return Enumerable.Range(0, (int)tag.Count).Select(i => BinaryPrimitives.ReadUInt16LittleEndian(tag.Data.AsSpan(i * 2, 2))).ToArray();
    }

    private static uint[] UInts(Dictionary<ushort, Tag> tags, ushort id)
    {
        if (!tags.TryGetValue(id, out var tag)) return [];
        return tag.Type switch
        {
            3 => Shorts(tags, id).Select(value => (uint)value).ToArray(),
            4 => Enumerable.Range(0, (int)tag.Count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(tag.Data.AsSpan(i * 4, 4))).ToArray(),
            _ => [],
        };
    }

    private static int GeoEpsg(double[] keyDirectory)
    {
        if (keyDirectory.Length < 4) return 0;
        int count = (int)keyDirectory[3];
        int geographic = 0, projected = 0;
        for (int i = 0, start = 4; i < count && start + 3 < keyDirectory.Length; i++, start += 4)
        {
            int key = (int)keyDirectory[start], location = (int)keyDirectory[start + 1];
            if (location == 0 && key is 3072 or 2048)
            {
                int code = (int)keyDirectory[start + 3];
                if (code is not (0 or 32767))
                {
                    if (key == 3072) projected = code;
                    else geographic = code;
                }
            }
        }
        return projected != 0 ? projected : geographic;
    }

    internal static Point ToWorld(Point coordinate, int epsg)
    {
        if (epsg == 3857 || epsg == 102100) return coordinate;
        Point lonLat = epsg == 4326 ? coordinate : IsUtm(epsg) ? UTMToLonLat(coordinate, epsg) : throw new NotSupportedException($"Sistema de coordenadas EPSG:{epsg} não suportado. Use EPSG:4326, EPSG:3857, UTM WGS84 ou SIRGAS 2000 / UTM 18S–25S.");
        double lon = Math.Clamp(lonLat.X, -180, 180), lat = Math.Clamp(lonLat.Y, -85.05112878, 85.05112878) * Math.PI / 180;
        return new Point(SemiMajor * lon * Math.PI / 180, SemiMajor * Math.Log(Math.Tan(Math.PI / 4 + lat / 2)));
    }

    internal static Point FromWorld(Point world, int epsg)
    {
        if (epsg == 3857 || epsg == 102100) return world;
        double lon = world.X / SemiMajor * 180 / Math.PI;
        double lat = (2 * Math.Atan(Math.Exp(world.Y / SemiMajor)) - Math.PI / 2) * 180 / Math.PI;
        if (epsg == 4326) return new Point(lon, lat);
        if (!IsUtm(epsg)) throw new NotSupportedException($"Sistema de coordenadas EPSG:{epsg} não suportado para recorte.");
        double phi = lat * Math.PI / 180, lambda = lon * Math.PI / 180;
        int zone = UTMZone(epsg); double lambda0 = (zone * 6 - 183) * Math.PI / 180;
        double e2 = Flattening * (2 - Flattening), ep2 = e2 / (1 - e2), sin = Math.Sin(phi), cos = Math.Cos(phi), tan = Math.Tan(phi);
        double n = SemiMajor / Math.Sqrt(1 - e2 * sin * sin), t = tan * tan, c = ep2 * cos * cos, a = cos * (lambda - lambda0);
        double m = SemiMajor * ((1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * phi
            - (3 * e2 / 8 + 3 * e2 * e2 / 32 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(2 * phi)
            + (15 * e2 * e2 / 256 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(4 * phi)
            - 35 * e2 * e2 * e2 / 3072 * Math.Sin(6 * phi));
        double x = 500000 + Scale * n * (a + (1 - t + c) * Math.Pow(a, 3) / 6
            + (5 - 18 * t + t * t + 72 * c - 58 * ep2) * Math.Pow(a, 5) / 120);
        double y = Scale * (m + n * tan * (a * a / 2 + (5 - t + 9 * c + 4 * c * c) * Math.Pow(a, 4) / 24
            + (61 - 58 * t + t * t + 600 * c - 330 * ep2) * Math.Pow(a, 6) / 720));
        if (IsSouthernUTM(epsg)) y += 10000000;
        return new Point(x, y);
    }

    private static bool IsUtm(int epsg) => epsg is >= 32601 and <= 32660 or >= 32701 and <= 32760 or >= 31978 and <= 31985;
    private static bool IsSouthernUTM(int epsg) => epsg is >= 32701 and <= 32760 or >= 31978 and <= 31985;
    private static int UTMZone(int epsg) => epsg is >= 31978 and <= 31985 ? epsg - 31960 : epsg % 100;

    private static Point UTMToLonLat(Point point, int epsg)
    {
        double e2 = Flattening * (2 - Flattening), ep2 = e2 / (1 - e2);
        int zone = UTMZone(epsg);
        double x = point.X - 500000, y = point.Y - (IsSouthernUTM(epsg) ? 10000000 : 0);
        double m = y / Scale, mu = m / (SemiMajor * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        double e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
        double phi1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu)
            + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
            + 151 * Math.Pow(e1, 3) / 96 * Math.Sin(6 * mu) + 1097 * Math.Pow(e1, 4) / 512 * Math.Sin(8 * mu);
        double sin = Math.Sin(phi1), cos = Math.Cos(phi1), tan = Math.Tan(phi1);
        double n1 = SemiMajor / Math.Sqrt(1 - e2 * sin * sin), t1 = tan * tan, c1 = ep2 * cos * cos;
        double r1 = SemiMajor * (1 - e2) / Math.Pow(1 - e2 * sin * sin, 1.5), d = x / (n1 * Scale);
        double lat = phi1 - n1 * tan / r1 * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * Math.Pow(d, 4) / 24
            + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * Math.Pow(d, 6) / 720);
        double lon0 = (zone * 6 - 183) * Math.PI / 180;
        double lon = lon0 + (d - (1 + 2 * t1 + c1) * Math.Pow(d, 3) / 6
            + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * Math.Pow(d, 5) / 120) / cos;
        return new Point(lon * 180 / Math.PI, lat * 180 / Math.PI);
    }
}

internal static class ShapefileReader
{
    internal static GisLayer Read(string path, string name)
    {
        Func<Point, Point> project = CreateProjection(path);
        using var stream = File.OpenRead(path);
        using var reader = new BinaryReader(stream);
        if (ReadBigEndianInt32(reader) != 9994) throw new InvalidDataException("Cabeçalho de shapefile inválido.");
        stream.Position = 24;
        int declaredWords = ReadBigEndianInt32(reader);
        if (declaredWords * 2L > stream.Length || stream.Length < 100) throw new InvalidDataException("Arquivo .shp incompleto.");
        stream.Position = 32;
        int headerType = reader.ReadInt32();
        stream.Position = 100;
        var features = new List<GisFeature>();
        Rect? bounds = null;
        int recordIndex = 0;
        while (stream.Position + 8 <= Math.Min(stream.Length, declaredWords * 2L))
        {
            _ = ReadBigEndianInt32(reader);
            int rowIndex = recordIndex++;
            int bytes = checked(ReadBigEndianInt32(reader) * 2);
            long end = stream.Position + bytes;
            if (bytes < 4 || end > stream.Length) throw new InvalidDataException("Registro vetorial truncado.");
            int type = reader.ReadInt32();
            if (type == 0) { stream.Position = end; continue; }
            int family = Family(type);
            Point[][] parts;
            if (family == 1)
            {
                Point p = new(reader.ReadDouble(), reader.ReadDouble()); parts = [[p]];
            }
            else if (family == 8)
            {
                stream.Position += 32;
                int count = reader.ReadInt32();
                if (count < 0 || count > 20_000_000) throw new InvalidDataException("Quantidade de pontos inválida.");
                var points = new Point[count]; for (int i = 0; i < count; i++) points[i] = new(reader.ReadDouble(), reader.ReadDouble());
                parts = [points];
            }
            else if (family is 3 or 5)
            {
                stream.Position += 32;
                int partCount = reader.ReadInt32(), pointCount = reader.ReadInt32();
                if (partCount < 0 || pointCount < 0 || partCount > pointCount || pointCount > 20_000_000) throw new InvalidDataException("Partes de geometria inválidas.");
                var starts = new int[partCount + 1]; for (int i = 0; i < partCount; i++) starts[i] = reader.ReadInt32(); starts[partCount] = pointCount;
                var points = new Point[pointCount]; for (int i = 0; i < pointCount; i++) points[i] = new(reader.ReadDouble(), reader.ReadDouble());
                parts = new Point[partCount][];
                for (int i = 0; i < partCount; i++) parts[i] = points[starts[i]..starts[i + 1]];
            }
            else throw new NotSupportedException($"Tipo de geometria SHP não suportado ({type}).");
            Rect? featureBounds=null;
            for (int pi = 0; pi < parts.Length; pi++)
            for (int i = 0; i < parts[pi].Length; i++)
            {
                Point lonLat = project(parts[pi][i]);
                if (!double.IsFinite(lonLat.X) || !double.IsFinite(lonLat.Y) || lonLat.X < -180 || lonLat.X > 180 || lonLat.Y < -90 || lonLat.Y > 90)
                    throw new InvalidDataException("coordenadas inválidas para longitude/latitude; confira o sistema de referência no arquivo .prj.");
                Point world = new(6378137d * lonLat.X * Math.PI / 180, 6378137d * Math.Log(Math.Tan(Math.PI / 4 + Math.Clamp(lonLat.Y, -85.05112878, 85.05112878) * Math.PI / 360)));
                parts[pi][i] = world;
                if(featureBounds==null)featureBounds=new Rect(world,new Size(0,0));else{var featureRect=featureBounds.Value;featureRect.Union(world);featureBounds=featureRect;}
                if (bounds == null) bounds = new Rect(world, new Size(0, 0));
                else { var currentBounds = bounds.Value; currentBounds.Union(world); bounds = currentBounds; }
            }
            features.Add(new GisFeature(family, parts, RecordIndex: rowIndex,Bounds:featureBounds??Rect.Empty));
            stream.Position = end;
        }
        if (features.Count == 0 || bounds == null) throw new InvalidDataException("O shapefile não contém feições.");
        string? warning = File.Exists(Path.ChangeExtension(path, ".prj")) ? null : "arquivo .prj ausente; as coordenadas foram interpretadas como longitude/latitude.";
        return new GisLayer(path, name, features.ToArray(), bounds.Value, warning);
    }

    private static int Family(int type) => type switch
    {
        1 or 11 or 21 => 1,
        3 or 13 or 23 => 3,
        5 or 15 or 25 => 5,
        8 or 18 or 28 => 8,
        _ => throw new NotSupportedException($"Tipo de geometria SHP não suportado ({type})."),
    };

    private static int ReadBigEndianInt32(BinaryReader reader)
    {
        Span<byte> bytes = stackalloc byte[4];
        if (reader.Read(bytes) != 4) throw new EndOfStreamException();
        return BinaryPrimitives.ReadInt32BigEndian(bytes);
    }

    internal static Func<Point, Point> CreateProjection(string path)
    {
        string prjPath = Path.ChangeExtension(path, ".prj");
        if (!File.Exists(prjPath)) return source => source;
        string wkt = File.ReadAllText(prjPath);
        if (wkt.Contains("Transverse_Mercator", StringComparison.OrdinalIgnoreCase))
        {
            var parameters = Regex.Matches(wkt, "PARAMETER\\s*\\[\\s*\"([^\"]+)\"\\s*,\\s*([-+0-9.Ee]+)", RegexOptions.IgnoreCase)
                .Cast<Match>().ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
            var spheroid = Regex.Match(wkt, "SPHEROID\\s*\\[\\s*\"[^\"]+\"\\s*,\\s*([-+0-9.Ee]+)\\s*,\\s*([-+0-9.Ee]+)", RegexOptions.IgnoreCase);
            double a = spheroid.Success ? double.Parse(spheroid.Groups[1].Value, CultureInfo.InvariantCulture) : 6378137d;
            double invF = spheroid.Success ? double.Parse(spheroid.Groups[2].Value, CultureInfo.InvariantCulture) : 298.257223563d;
            return source => InverseTransverseMercator(source, parameters, a, invF);
        }
        if (wkt.Contains("Pseudo_Mercator", StringComparison.OrdinalIgnoreCase)
            || wkt.Contains("Mercator_Auxiliary_Sphere", StringComparison.OrdinalIgnoreCase)
            || wkt.Contains("Popular Visualisation Pseudo Mercator", StringComparison.OrdinalIgnoreCase))
            return source => new Point(source.X / 6378137d * 180 / Math.PI, (2 * Math.Atan(Math.Exp(source.Y / 6378137d)) - Math.PI / 2) * 180 / Math.PI);
        if (Regex.IsMatch(wkt, @"^\s*(GEOGCS|GEOGCRS)\s*\[", RegexOptions.IgnoreCase))
            return source => source;
        throw new NotSupportedException("projeção não reconhecida; informe um .prj geográfico, Web Mercator ou Transversa de Mercator/UTM.");
    }

    private static Point InverseTransverseMercator(Point p, Dictionary<string, double> parameters, double a, double invF)
    {
        double e2 = 2 / invF - 1 / (invF * invF), ep2 = e2 / (1 - e2);
        double lat0 = Param(parameters, "latitude_of_origin") * Math.PI / 180, lon0 = Param(parameters, "central_meridian") * Math.PI / 180;
        double k0 = Param(parameters, "scale_factor", 1), x = p.X - Param(parameters, "false_easting"), y = p.Y - Param(parameters, "false_northing");
        double m = y / k0 + a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * lat0;
        double mu = m / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        double e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
        double phi1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu) + 151 * Math.Pow(e1, 3) / 96 * Math.Sin(6 * mu) + 1097 * Math.Pow(e1, 4) / 512 * Math.Sin(8 * mu);
        double sin = Math.Sin(phi1), cos = Math.Cos(phi1), tan = Math.Tan(phi1);
        double n1 = a / Math.Sqrt(1 - e2 * sin * sin), r1 = a * (1 - e2) / Math.Pow(1 - e2 * sin * sin, 1.5), t1 = tan * tan, c1 = ep2 * cos * cos, d = x / (n1 * k0);
        double lat = phi1 - n1 * tan / r1 * (d * d / 2 - (5 + 3 * t1 + 10 * c1 - 4 * c1 * c1 - 9 * ep2) * Math.Pow(d, 4) / 24 + (61 + 90 * t1 + 298 * c1 + 45 * t1 * t1 - 252 * ep2 - 3 * c1 * c1) * Math.Pow(d, 6) / 720);
        double lon = lon0 + (d - (1 + 2 * t1 + c1) * Math.Pow(d, 3) / 6 + (5 - 2 * c1 + 28 * t1 - 3 * c1 * c1 + 8 * ep2 + 24 * t1 * t1) * Math.Pow(d, 5) / 120) / cos;
        return new Point(lon * 180 / Math.PI, lat * 180 / Math.PI);
    }

    private static double Param(Dictionary<string, double> values, string name, double fallback = 0) => values.TryGetValue(name, out double value) ? value : fallback;
}
