using System.Windows;
using System.Windows.Media;

namespace Dendro.Desktop;

public enum CommandIconKind
{
    New,
    Open,
    Save,
    SaveAs,
    SaveSettings,
    Settings,
    Volume,
    Growth,
    SiteIndex,
    Contents,
    Tools,
    History,
    Layout,
    Table,
    Database,
    Shape,
    Chart,
    Regression,
    Frontier,
    Increments,
    Identity,
    Statistics,
    Merge,
    Stratify,
    ForestSampling,
    TemporalCatalog,
    PixelSeries,
    TimeSeriesExplorer,
    Processor,
    Rename,
    Remove,
    Search,
    Add,
    Execute,
    Copy,
    CalculateColumn,
    CurveComparison,
    Anomaly,
    ProcessingReview,
    InventoryAudit,
    BiologicalAsset,
    IntegratedCleaning,
    Updates,
    SelectRows,
    ClearSelection,
    Export,
    Filter,
    ArrowLeft,
    ArrowRight,
    Folder,
    Ungroup,
    Undo,
    Restore,
    Map,
    Satellite,
    Multispectral,
    Activate,
    Deactivate,
    PairedMeasurements,
    ApplyRegression,
    NeuralNetwork,
    RandomForest,
    GradientBoosting,
    SupportVectorMachine,
    ModelValidation,
    FullScreen,
    ExitFullScreen,
    Broom,
    Taper,
    TaperApplication,
    HypothesisTest,
    KMeans,
    LidarPreprocessing,
    RasterStdDev,
    RasterCubicMean,
    VolumePrediction,
    TreeDetection,
    RasterMosaic,
    CoordinateSystem,
    Clip,
    MeasureDistance,
    MeasureArea,
}

public sealed class CommandIcon : FrameworkElement
{
    public const double RibbonSize = 32;
    public const double ActionSize = 18;
    public const double MenuSize = 16;
    public const double ContentSize = 16;
    public const double CompactSize = 14;
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(
        nameof(Tint), typeof(Brush), typeof(CommandIcon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Tint
    {
        get => (Brush?)GetValue(TintProperty);
        set => SetValue(TintProperty, value);
    }
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind),
        typeof(CommandIconKind),
        typeof(CommandIcon),
        new FrameworkPropertyMetadata(
            CommandIconKind.New,
            FrameworkPropertyMetadataOptions.AffectsRender
        )
    );
    public CommandIconKind Kind
    {
        get => (CommandIconKind)GetValue(KindProperty);
        set => SetValue(KindProperty, value);
    }
    private static Brush Frozen(string color) { var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); brush.Freeze(); return brush; }
    private static readonly Brush Ink = Frozen("#304A60"), Accent = Frozen("#21669D");
    private static readonly Dictionary<CommandIconKind, Brush> Accents = new()
    {
        [CommandIconKind.Processor] = Frozen("#5866A8"), [CommandIconKind.CalculateColumn] = Frozen("#735A9E"),
        [CommandIconKind.SaveSettings] = Frozen("#23836B"),
        [CommandIconKind.CurveComparison] = Frozen("#397F89"), [CommandIconKind.Anomaly] = Frozen("#B85C70"),
        [CommandIconKind.Frontier] = Frozen("#397B70"), [CommandIconKind.Statistics] = Frozen("#715E9B"),
        [CommandIconKind.Increments] = Frozen("#3C7897"), [CommandIconKind.Remove] = Frozen("#B5535C"),
        [CommandIconKind.Satellite] = Frozen("#367FA3"), [CommandIconKind.Multispectral] = Frozen("#59835D"),
        [CommandIconKind.LidarPreprocessing] = Frozen("#4D728A"), [CommandIconKind.RasterStdDev] = Frozen("#A85F72"), [CommandIconKind.RasterCubicMean] = Frozen("#75649B"),
        [CommandIconKind.VolumePrediction] = Frozen("#39776A"),
        [CommandIconKind.TreeDetection] = Frozen("#4B7957"),
        [CommandIconKind.RasterMosaic] = Frozen("#397B91"),
        [CommandIconKind.CoordinateSystem] = Frozen("#6F6190"),
        [CommandIconKind.Clip] = Frozen("#A86A43"),
    };
    private static readonly Dictionary<CommandIconKind, string[]> Paths = new()
    {
        [CommandIconKind.Broom] = ["M14 11 L20 3 Q21 2 22 3 Q23 4 22 5 L16 13 M9 11 L17 15 L13 22 L2 17 Z", "M6 17 L5 19 M9 18 L8 20 M12 19 L11 21"],
        [CommandIconKind.Updates] = ["M4 8 A9 9 0 0 1 20 7 M21 3 V8 H16 M20 16 A9 9 0 0 1 4 17 M3 21 V16 H8", "M12 7 V16 M8.5 12.5 L12 16 15.5 12.5"],
        [CommandIconKind.IntegratedCleaning] = ["M2 4 H10 V14 H2 Z M14 10 H22 V20 H14 Z M4 11 L8 7 M16 17 L20 13", "M10 8 H13 Q16 8 16 5 V3 M13 5 L16 2 19 5 M8 18 H11 M9.5 16.5 V19.5"],
        [CommandIconKind.New] = ["M6 3.5 Q6 2.5 7 2.5 H14 L19 7.5 V20 Q19 21.5 17.5 21.5 H7.5 Q6 21.5 6 20 Z M14 2.5 V7.5 H19", "M9 14 H16 M12.5 10.5 V17.5"],
        [CommandIconKind.Open] = ["M3 7.5 Q3 6 4.5 6 H9 L11 8 H19.5 Q21 8 21 9.5 V10 M3 9 V18.5 Q3 20 4.5 20 H18.5 Q20 20 20.3 18.5 L22 11 H7 L5 18", "M12 4 H19 M16 1.5 L19 4 16 6.5"],
        [CommandIconKind.Save] = ["M4 4.5 Q4 3 5.5 3 H17 L21 7 V19.5 Q21 21 19.5 21 H5.5 Q4 21 4 19.5 Z M8 3 V9 H16 V3 M8 21 V14 H17 V21", "M13.5 5.5 V7"],
        [CommandIconKind.SaveAs] = ["M4 19.5 V4.5 Q4 3 5.5 3 H17 L20 6 V10 M8 3 V9 H16 V3 M4 20 H9 M8 20 V14 H12", "M13 17 L19 11 22 14 16 20 12 21 Z M17.5 12.5 L20.5 15.5"],
        [CommandIconKind.SaveSettings] = ["M4 5 H14 M4 12 H14 M4 19 H12", "M8 3 V7 M11 10 V14 M7 17 V21 M15 17 L18 20 22 14"],
        [CommandIconKind.Settings] = ["M5 3 V21 M12 3 V21 M19 3 V21", "M3 7 H7 V11 H3 Z M10 14 H14 V18 H10 Z M17 6 H21 V10 H17 Z"],
        [CommandIconKind.Volume] = ["M4 8 L12 4 20 8 V17 L12 21 4 17 Z M4 8 L12 12 20 8 M12 12 V21", "M8 6 L16 10 M16 10 V14"],
        [CommandIconKind.Growth] = ["M4 20 H21 M7 20 V13 M12 20 V8 M17 20 V4", "M4 11 L10 6 14 7 20 2 M16.5 2 H20 V5.5"],
        [CommandIconKind.Taper] = ["M9 3 H11 C11 9 12 16 15 21 H5 C8 16 9 9 9 3 Z", "M3 11 H17 M5 9 L3 11 5 13 M15 9 L17 11 15 13 M20 4 V20 M18 4 H22 M18 20 H22"],
        [CommandIconKind.TaperApplication] = ["M4 20 H20 M7 18 C7 13 9 10 12 7 C14 5 16 4 19 3", "M5 5 L8 8 M4 8 L8 4 M16 16 L18 18 22 13"],
        [CommandIconKind.HypothesisTest] = ["M3 19 H21 M5 16 C8 16 8 6 13 6 C18 6 18 16 21 16", "M4 4 V19 M7 12 H10 M15 12 H18"],
        [CommandIconKind.SiteIndex] = ["M8 3 L3 10 H5 L2 16 H14 L11 10 H13 Z M8 16 V21 M4 21 H12", "M19 3 V21 M17 3 H21 M17 21 H21 M17 8 H19 M17 13 H19 M17 18 H19"],
        [CommandIconKind.Contents] = ["M4 3.5 H20 V20.5 H4 Z M4 8.5 H20", "M7.5 12 H9 M12 12 H17 M7.5 16.5 H9 M12 16.5 H17"],
        [CommandIconKind.Tools] = ["M3 9 H21 V21 H3 Z M8 9 V5 H16 V9 M3 13 H21 M10 13 V15 H14 V13", "M7 18 H10 M14 18 H17"],
        [CommandIconKind.History] = ["M4 8 A9 9 0 1 1 4 17 M3 3 V9 H9", "M12 7 V12 L16 14"],
        [CommandIconKind.Layout] = ["M3 4 H21 V20 H3 Z M3 9 H21 M9 9 V20", "M13 12 H18 M13 16 H18"],
        [CommandIconKind.Table] = ["M4.5 4 H19.5 Q21 4 21 5.5 V18.5 Q21 20 19.5 20 H4.5 Q3 20 3 18.5 V5.5 Q3 4 4.5 4 Z M3 9 H21 M9 9 V20", "M9 14.5 H21 M15 9 V20"],
        [CommandIconKind.Database] = ["M4 6 C4 2 20 2 20 6 V18 C20 22 4 22 4 18 Z M4 6 C4 10 20 10 20 6", "M4 12 C4 16 20 16 20 12"],
        [CommandIconKind.Shape] = ["M4 6 L10 3 19 6 21 16 14 21 4 17 Z", "M4 6 L13 11 19 6 M13 11 L14 21 M4 17 L13 11 21 16"],
        [CommandIconKind.Chart] = ["M4 3 V20 H21", "M7 14 A1.2 1.2 0 1 0 9.4 14 A1.2 1.2 0 1 0 7 14 M12 10 A1.2 1.2 0 1 0 14.4 10 A1.2 1.2 0 1 0 12 10 M17 6 A1.2 1.2 0 1 0 19.4 6 A1.2 1.2 0 1 0 17 6 M15.5 15 A1.2 1.2 0 1 0 17.9 15 A1.2 1.2 0 1 0 15.5 15"],
        [CommandIconKind.Regression] = ["M4 3 V20 H21 M7 17 L20 5", "M7 11 A1 1 0 1 0 9 11 A1 1 0 1 0 7 11 M12 14 A1 1 0 1 0 14 14 A1 1 0 1 0 12 14 M17 8 A1 1 0 1 0 19 8 A1 1 0 1 0 17 8"],
        [CommandIconKind.Frontier] = ["M4 3 V20 H21", "M6 12 L10 6 16 4 21 4 M8 16 L8.1 16 M12 12 L12.1 12 M16 15 L16.1 15 M19 10 L19.1 10"],
        [CommandIconKind.Increments] = ["M4 3 V20 H21 M6 17 C10 17 12 7 20 6", "M6 7 C13 6 16 11 20 17 M14 11 V15"],
        [CommandIconKind.Identity] = ["M7 3 H4 V21 H7 M17 3 H20 V21 H17", "M8 9 H16 M8 15 H16"],
        [CommandIconKind.Statistics] = ["M3 20 H21 M5 17 V20 M9 11 V20 M13 6 V20 M17 14 V20", "M3 16 C7 16 7 4 12 4 C17 4 17 16 21 16"],
        [CommandIconKind.Merge] = ["M3 4 H8 V9 H3 Z M3 15 H8 V20 H3 Z M17 9 H22 V16 H17 Z", "M10 6.5 H12 V12.5 H16 M10 17.5 H12 V12.5 M13.5 10 L16 12.5 13.5 15"],
        [CommandIconKind.Stratify] = ["M3 3 H21 L14 10 V13 L10 15 V10 Z M4 19 H8 M16 19 H20", "M12 15 V17 M6 17 H18 M6 17 V21 M18 17 V21"],
        [CommandIconKind.ForestSampling] = ["M12 2 L5 12 H9 L4 19 H20 L15 12 H19 Z", "M12 13 V22 M8 19 H16"],
        [CommandIconKind.TemporalCatalog] = ["M3 5 H21 V21 H3 Z M3 9 H21 M8 2 V7 M16 2 V7", "M7 13 H10 M14 13 H17 M7 17 H10 M14 17 H17"],
        [CommandIconKind.PixelSeries] = ["M3 3 H9 V9 H3 Z M15 3 H21 V9 H15 Z M3 15 H9 V21 H3 Z M15 15 H21 V21 H15 Z", "M9 6 H15 M6 9 V15 M18 9 V15 M9 18 H15"],
        [CommandIconKind.TimeSeriesExplorer] = ["M3 4 H21 V20 H3 Z M3 8 H21", "M6 15 L10 11 13 14 18 9 M15 9 H18 V12"],
        [CommandIconKind.Processor] = ["M7 4 H17 Q20 4 20 7 V17 Q20 20 17 20 H7 Q4 20 4 17 V7 Q4 4 7 4 Z M8 1.5 V4 M16 1.5 V4 M8 20 V22.5 M16 20 V22.5 M1.5 8 H4 M1.5 16 H4 M20 8 H22.5 M20 16 H22.5", "M10 8 L16 12 10 16 Z"],
        [CommandIconKind.Rename] = ["M4 17 L16.5 4.5 Q18 3 19.5 4.5 L20.5 5.5 Q22 7 20.5 8.5 L8 21 H3 Z M15 6 L19 10", "M11 21 H21"],
        [CommandIconKind.Remove] = ["M6 8 L7 20 H17 L18 8 M4 5 H20 M9 5 V3 H15 V5", "M10 10 V17 M14 10 V17"],
        [CommandIconKind.Search] = ["M17.5 10 A7 7 0 1 1 3.5 10 A7 7 0 1 1 17.5 10", "M16 16 L21 21"],
        [CommandIconKind.Add] = ["M5 12 H19", "M12 5 V19"],
        [CommandIconKind.Execute] = ["M5 3 L20 12 5 21 Z"],
        [CommandIconKind.Copy] = ["M8 8 H20 V21 H8 Z M4 16 H3 V3 H16 V4", "M11 13 H17 M14 10 V16"],
        [CommandIconKind.CalculateColumn] = ["M3 4 H14 V20 H3 Z M3 9 H14 M8 9 V20 M3 14 H8", "M17 8 H22 M19.5 5.5 V10.5 M16 16 H22 M16 19 H20"],
        [CommandIconKind.CurveComparison] = ["M3 3 V21 H22 M5 17 C10 17 10 5 21 5", "M5 19 C13 19 13 10 21 9 M18 13 V18 M16 15 L18 13 20 15 M16 16 L18 18 20 16"],
        [CommandIconKind.Anomaly] = ["M5 12 A1.5 1.5 0 1 0 8 12 A1.5 1.5 0 1 0 5 12 M8 18 A1.5 1.5 0 1 0 11 18 A1.5 1.5 0 1 0 8 18 M12 13 A1.5 1.5 0 1 0 15 13 A1.5 1.5 0 1 0 12 13", "M15 2 H13 V8 H19 V6 M16 5 A1.5 1.5 0 1 0 19 5 A1.5 1.5 0 1 0 16 5 M19 11 L21 13 M19 18 L21 16"],
        [CommandIconKind.ProcessingReview] = ["M8 4 H5 V21 H19 V4 H16 M9 2 H15 V6 H9 Z M8 10 H15 M8 14 H11", "M12 17 L15 20 21 13"],
        [CommandIconKind.InventoryAudit] = ["M5 3 H16 V8 M5 3 V21 H12 M8 7 H12 M8 11 H11 M8 15 H10", "M21 15 A5 5 0 1 1 11 15 A5 5 0 1 1 21 15 M20 19 L23 22 M14 15 L16 17 19 13"],
        [CommandIconKind.BiologicalAsset] = ["M12 21 V11 M12 14 C4 14 3 8 5 4 C11 4 14 8 12 14 M12 11 C12 5 17 3 21 3 C22 9 19 13 12 11", "M3 20 H7 M5 18 V22 M17 18 H22 M17 21 H22"],
        [CommandIconKind.SelectRows] = ["M3 4 H21 V20 H3 Z M3 9 H21 M9 9 V20", "M6 14 L9 17 15 11"],
        [CommandIconKind.ClearSelection] = ["M4 4 H20 V20 H4 Z", "M8 8 L16 16 M16 8 L8 16"],
        [CommandIconKind.Export] = ["M5 3 H15 L20 8 V21 H5 Z M15 3 V8 H20", "M12 11 V19 M9 14 L12 11 15 14"],
        [CommandIconKind.Filter] = ["M3 4 H21 L14 11 V18 L10 20 V11 Z", "M7 7 H17"],
        [CommandIconKind.ArrowLeft] = ["M20 12 H4 M11 5 L4 12 11 19"],
        [CommandIconKind.ArrowRight] = ["M4 12 H20 M13 5 L20 12 13 19"],
        [CommandIconKind.Folder] = ["M3 7 V5 H9 L11 7 H21 V19 H3 Z", "M3 9 H21"],
        [CommandIconKind.Ungroup] = ["M3 7 V5 H9 L11 7 H21 V19 H3 Z M3 9 H21", "M8 13 L14 19 M14 13 L8 19"],
        [CommandIconKind.Undo] = ["M9 14 L4 9 9 4", "M4 9 H13 A7 7 0 1 1 7 15"],
        [CommandIconKind.Restore] = ["M4 12 A8 8 0 1 0 7 5", "M4 3 V8 H9"],
        [CommandIconKind.Activate] = ["M12 3 A9 9 0 1 0 12 21 A9 9 0 1 0 12 3 Z", "M7.5 12 L10.5 15 16.5 9"],
        [CommandIconKind.Deactivate] = ["M12 3 A9 9 0 1 0 12 21 A9 9 0 1 0 12 3 Z", "M7.5 12 H16.5"],
        [CommandIconKind.Map] = ["M3 5 L9 3 15 5 21 3 V19 L15 21 9 19 3 21 Z M9 3 V19 M15 5 V21", "M6 9 H6.1 M12 11 H12.1 M18 8 H18.1"],
        [CommandIconKind.Satellite] = ["M4 4 L9 9 M15 15 L20 20 M15 9 L20 4 M9 15 L4 20 M8 8 L16 16 M8 16 L16 8", "M10 10 H14 V14 H10 Z M3 3 H7 V7 H3 Z M17 17 H21 V21 H17 Z"],
        [CommandIconKind.Multispectral] = ["M3 6 H8 M3 12 H8 M3 18 H8 M11 4 L21 12 11 20 Z", "M12 8 L17 12 12 16 Z"],
        [CommandIconKind.PairedMeasurements] = ["M4 5 H9 V10 H4 Z M15 14 H20 V19 H15 Z", "M9 7 H13 A4 4 0 0 1 17 11 V14 M14 11 L17 14 20 11 M15 17 H11 A4 4 0 0 1 7 13 V10 M10 13 L7 10 4 13"],
        [CommandIconKind.ApplyRegression] = ["M4 20 H21 M5 18 L10 13 14 15 20 5", "M16 5 H20 V9 M8 7 H12 M8 10 H11"],
        [CommandIconKind.NeuralNetwork] = ["M5 5 A2 2 0 1 0 5 9 A2 2 0 1 0 5 5 M5 15 A2 2 0 1 0 5 19 A2 2 0 1 0 5 15 M18 10 A2 2 0 1 0 18 14 A2 2 0 1 0 18 10", "M7 7 L16 11 M7 17 L16 13 M5 9 V15 M18 5 V9 M18 15 V19"],
        [CommandIconKind.KMeans] = ["M12 3 A2 2 0 1 0 12 7 A2 2 0 1 0 12 3 M4 16 A2 2 0 1 0 4 20 A2 2 0 1 0 4 16 M20 16 A2 2 0 1 0 20 20 A2 2 0 1 0 20 16", "M10 7 L6 16 M14 7 L18 16 M6 18 H18"],
        [CommandIconKind.LidarPreprocessing] = ["M12 3 A2 2 0 1 0 12 7 A2 2 0 1 0 12 3 M12 6 L5 16 M12 6 V16 M12 6 L19 16 M3 20 H21", "M5 17 H5.1 M9 17 H9.1 M13 17 H13.1 M17 17 H17.1 M21 17 H21.1"],
        [CommandIconKind.RasterStdDev] = ["M3 20 H21 M5 20 V15 H8 V20 M10 20 V8 H13 V20 M15 20 V12 H18 V20", "M4 12 C7 12 7 5 11 5 C15 5 15 14 20 14"],
        [CommandIconKind.RasterCubicMean] = ["M12 3 L20 7 V17 L12 21 L4 17 V7 Z M4 7 L12 11 20 7 M12 11 V21", "M8 5 L16 9 M8 13 V17 M16 9 V13 M8 13 L12 15 L16 13"],
        [CommandIconKind.VolumePrediction] = ["M3 20 H21 M5 19 V13 H8 V19 M11 19 V8 H14 V19 M17 19 V4 H20 V19", "M5 10 L9 6 13 8 19 3 M16 3 H19 V6"],
        [CommandIconKind.RandomForest] = ["M5 20 V11 M5 14 L2 11 M5 15 L8 12 M12 20 V8 M12 12 L9 9 M12 13 L15 10 M19 20 V11 M19 14 L16 11 M19 14 L22 11", "M12 8 C6 8 7 3 7 3 C11 3 12 5 12 8 M12 8 C13 3 18 3 18 3 C18 7 15 8 12 8"],
        [CommandIconKind.GradientBoosting] = ["M4 20 H21 M5 17 L10 13 14 10 20 5", "M16 5 H20 V9 M5 8 L9 5 M5 11 L9 8 M5 14 L9 11"],
        [CommandIconKind.SupportVectorMachine] = ["M3 20 H21 M4 17 L8 13 12 14 19 5", "M5 6 L7 8 M11 4 L13 6 M17 11 L19 13 M7 16 L9 18 M14 14 L16 16"],
        [CommandIconKind.ModelValidation] = ["M4 20 H21 M5 18 L10 12 14 14 20 5", "M5 5 H10 V10 H5 Z M15 15 H20 V20 H15 Z"],
        [CommandIconKind.FullScreen] = ["M3 9 V3 H9 M3 3 L9 9 M15 3 H21 V9 M15 9 L21 3 M3 15 V21 H9 M3 21 L9 15 M15 21 H21 V15 M15 15 L21 21"],
        [CommandIconKind.ExitFullScreen] = ["M9 3 V9 H3 M15 3 V9 H21 M9 21 V15 H3 M15 21 V15 H21"],
        [CommandIconKind.TreeDetection] = ["M12 21 V14 M12 14 L5 7 M12 14 L19 7 M5 7 L8 3 H16 L19 7 M5 7 H19 M3 21 H21", "M6 9 H6.1 M12 9 H12.1 M18 9 H18.1 M9 16 H9.1 M15 16 H15.1"],
        [CommandIconKind.RasterMosaic] = ["M3 3 H10 V10 H3 Z M14 3 H21 V10 H14 Z M3 14 H10 V21 H3 Z M14 14 H21 V21 H14 Z", "M10 6 H14 M6 10 V14 M18 10 V14 M10 18 H14"],
        [CommandIconKind.CoordinateSystem] = ["M4 20 H21 M5 20 V3 M5 8 H19 M8 8 V11 M12 8 V5 M16 8 V11", "M8 17 L12 13 16 15 20 10"],
        [CommandIconKind.Clip] = ["M8 12 L17 3 A3 3 0 0 1 21 7 L10 18 A4 4 0 1 1 4 12 L15 2", "M5 7 L18 20 M4 6 A2 2 0 1 0 8 6 A2 2 0 1 0 4 6 M16 18 A2 2 0 1 0 20 18 A2 2 0 1 0 16 18"],
        [CommandIconKind.MeasureDistance] = ["M3 18 L18 3 M3 18 L3 13 M3 18 H8 M18 3 H13 M18 3 V8", "M7 14 L14 7"],
        [CommandIconKind.MeasureArea] = ["M4 18 L7 5 18 3 21 15 12 21 Z", "M7 5 L12 21 M18 3 L12 21"],
    };
    private static readonly Dictionary<CommandIconKind, Geometry[]> Shapes = Paths.ToDictionary(
        pair => pair.Key,
        pair =>
            pair.Value.Select(path =>
                {
                    var geometry = Geometry.Parse(path);
                    geometry.Freeze();
                    return geometry;
                })
                .ToArray()
    );

    static CommandIcon()
    {
        WidthProperty.OverrideMetadata(typeof(CommandIcon), new FrameworkPropertyMetadata(24d));
        HeightProperty.OverrideMetadata(typeof(CommandIcon), new FrameworkPropertyMetadata(24d));
    }

    public CommandIcon()
    {
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double side = Math.Min(ActualWidth, ActualHeight);
        if (side <= 0) return;
        double scale = side / 24;
        dc.PushTransform(new TranslateTransform((ActualWidth - side) / 2, (ActualHeight - side) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var shapes = Shapes[Kind];
        for (int i = 0; i < shapes.Length; i++)
        {
            var pen = new Pen(Tint ?? (i == 0 ? Ink : Accents.GetValueOrDefault(Kind, Accent)), Math.Max(1.65, 1.15 / scale))
                { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, pen, shapes[i]);
        }
        dc.Pop(); dc.Pop();
    }
}
