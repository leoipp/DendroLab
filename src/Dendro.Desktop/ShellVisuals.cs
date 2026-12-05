using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Runtime.CompilerServices;
using AvalonDock.Controls;
using Microsoft.Windows.Shell;

namespace Dendro.Desktop;

public static class ShellVisuals
{
    private static readonly ConditionalWeakTable<LayoutAnchorablePaneControl, Style> PaneTabStyles = new();
    public sealed record RasterLegendInfo(Brush Ramp, string Minimum, string Maximum);
    public static readonly DependencyProperty RasterLegendProperty = DependencyProperty.RegisterAttached(
        "RasterLegend", typeof(RasterLegendInfo), typeof(ShellVisuals), new PropertyMetadata(null));
    public static RasterLegendInfo? GetRasterLegend(DependencyObject element) => (RasterLegendInfo?)element.GetValue(RasterLegendProperty);
    public static void SetRasterLegend(DependencyObject element, RasterLegendInfo? value) => element.SetValue(RasterLegendProperty, value);

    public static readonly DependencyProperty PaneHeaderMenuProperty = DependencyProperty.RegisterAttached(
        "PaneHeaderMenu", typeof(bool), typeof(ShellVisuals), new PropertyMetadata(false, (element, args) =>
        {
            if (element is not System.Windows.Controls.Border header) return;
            header.PreviewMouseRightButtonUp -= OpenPaneHeaderMenu;
            if ((bool)args.NewValue) header.PreviewMouseRightButtonUp += OpenPaneHeaderMenu;
        }));
    public static bool GetPaneHeaderMenu(DependencyObject element) => (bool)element.GetValue(PaneHeaderMenuProperty);
    public static void SetPaneHeaderMenu(DependencyObject element, bool value) => element.SetValue(PaneHeaderMenuProperty, value);

    private static void OpenPaneHeaderMenu(object sender, System.Windows.Input.MouseButtonEventArgs args)
    {
        if (args.Handled || sender is not System.Windows.Controls.Border header
            || header.Child is not AvalonDock.Controls.AnchorablePaneTitle title) return;
        var menu = title.Model?.Root?.Manager?.AnchorableContextMenu;
        if (menu == null) return;
        menu.DataContext = title.LayoutItem;
        menu.PlacementTarget = header;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.HorizontalOffset = menu.VerticalOffset = 0;
        menu.IsOpen = true;
        args.Handled = true;
    }

    static ShellVisuals()
    {
        // AvalonDock already opens the same menu on right-click over the title.
        // Remove only the redundant options arrow, including floating single panes.
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.DropDownButton),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var button = (AvalonDock.Controls.DropDownButton)sender;
                DependencyObject? parent = button;
                while (parent != null && parent is not AvalonDock.Controls.AnchorablePaneTitle)
                    parent = System.Windows.Media.VisualTreeHelper.GetParent(parent);
                if (parent != null || button.Name == "SinglePaneContextMenu")
                    button.Visibility = Visibility.Collapsed;
            }));
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutAnchorableControl),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var pane = (AvalonDock.Controls.LayoutAnchorableControl)sender;
                // Auto-hide creates a new control with a local theme Style value.
                // Apply our frame to the actual content control on each creation;
                // changing the outer host's style after creation does not update it.
                if (Application.Current.TryFindResource("RoundedAnchorable") is Style style)
                    pane.Style = style;
            }));
        // Auto-hidden panes are hosted outside the docking manager's resource scope.
        // Supply the same chrome explicitly to their temporary host.
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutAutoHideWindowControl),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var host = (AvalonDock.Controls.LayoutAutoHideWindowControl)sender;
                if (Application.Current.TryFindResource("RoundedAnchorable") is Style style)
                    host.AnchorableStyle = style;
                host.Background = System.Windows.Media.Brushes.Transparent;
            }));
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutAnchorControl),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var anchor = (AvalonDock.Controls.LayoutAnchorControl)sender;
                if (anchor.Model is AvalonDock.Layout.LayoutAnchorable pane)
                    EnsureAutoHideSize(pane);
            }));
        // AvalonDock assigns an explicit theme style to panes as it creates them,
        // including floating/restored panes. Apply the shell chrome at Loaded so
        // all hosts use the same single rounded frame without replacing docking templates.
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutAnchorablePaneControl),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var pane = (AvalonDock.Controls.LayoutAnchorablePaneControl)sender;
                pane.Background = System.Windows.Media.Brushes.Transparent;
                pane.BorderThickness = new Thickness(0);
                if (pane.TryFindResource("StackedPaneStyle") is not Style stacked) return;
                var tabStyleSetter = stacked.Setters.OfType<Setter>()
                    .FirstOrDefault(setter => setter.Property == ItemsControl.ItemContainerStyleProperty);
                if (tabStyleSetter?.Value is not Style tabStyle) return;
                var applied = PaneTabStyles.GetValue(pane, control =>
                {
                    var combined = new Style(typeof(TabItem), control.ItemContainerStyle);
                    foreach (var setter in tabStyle.Setters) combined.Setters.Add(setter);
                    return combined;
                });
                if (!ReferenceEquals(pane.ItemContainerStyle, applied)) pane.ItemContainerStyle = applied;
            }));
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.AnchorablePaneTabPanel),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                if (!ReferenceEquals(sender, args.OriginalSource)) return;
                var tabs = (AvalonDock.Controls.AnchorablePaneTabPanel)sender;
                var inset = new Thickness(4, 0, 4, 0);
                if (tabs.Margin != inset) tabs.Margin = inset;
            }));
        EventManager.RegisterClassHandler(typeof(AvalonDock.Controls.LayoutAnchorableFloatingWindowControl),
            FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, args) =>
            {
                var window = (AvalonDock.Controls.LayoutAnchorableFloatingWindowControl)sender;
                var chrome = WindowChrome.GetWindowChrome(window);
                if (chrome != null)
                {
                    if (chrome.IsFrozen) chrome = (WindowChrome)chrome.Clone();
                    chrome.CornerRadius = new CornerRadius(10);
                    chrome.GlassFrameThickness = new Thickness(0);
                    chrome.CaptionHeight = 32;
                    chrome.ResizeBorderThickness = new Thickness(6);
                    WindowChrome.SetWindowChrome(window, chrome);
                }
                window.Background = new SolidColorBrush(Color.FromRgb(234, 240, 245));
                window.Icon = Application.Current.MainWindow?.Icon;
                window.Foreground = new SolidColorBrush(Color.FromRgb(48, 74, 96));
                window.FontFamily = new FontFamily("Segoe UI");
                window.FontSize = 13;
                var neutralBorder = new SolidColorBrush(Color.FromRgb(213, 223, 233));
                window.BorderBrush = neutralBorder;
                window.Resources[SystemColors.HighlightBrushKey] = neutralBorder;
                if (Application.Current.TryFindResource("DendroFloatingAnchorableWindow") is Style style)
                    window.Style = style;
                window.ApplyTemplate();
                if (window.Template?.FindName("FloatingPinButton", window) is UIElement pin)
                    WindowChrome.SetIsHitTestVisibleInChrome(pin, true);
                if (window.Template?.FindName("FloatingCloseButton", window) is UIElement close)
                    WindowChrome.SetIsHitTestVisibleInChrome(close, true);
            }));
    }

    internal static void EnsureAutoHideSize(AvalonDock.Layout.LayoutAnchorable pane)
    {
        double minimumWidth = pane.ContentId == "tools" ? 320 : 260;
        double defaultWidth = pane.ContentId == "tools" ? 380 : 320;
        pane.AutoHideMinWidth = Math.Max(pane.AutoHideMinWidth, minimumWidth);
        if (pane.AutoHideWidth < minimumWidth) pane.AutoHideWidth = defaultWidth;
        pane.AutoHideMinHeight = Math.Max(pane.AutoHideMinHeight, 150);
        if (pane.AutoHideHeight < 150) pane.AutoHideHeight = 220;
    }

    internal static void Initialize() { }
    public static readonly DependencyProperty LayerToggleProperty = DependencyProperty.RegisterAttached(
        "LayerToggle", typeof(bool), typeof(ShellVisuals), new PropertyMetadata(false));
    public static bool GetLayerToggle(DependencyObject element) => (bool)element.GetValue(LayerToggleProperty);
    public static void SetLayerToggle(DependencyObject element, bool value) => element.SetValue(LayerToggleProperty, value);
    public static readonly DependencyProperty LayerVisibilityChangedProperty = DependencyProperty.RegisterAttached(
        "LayerVisibilityChanged", typeof(Action<bool>), typeof(ShellVisuals));
    public static void SetLayerVisibilityChanged(DependencyObject element, Action<bool> value) => element.SetValue(LayerVisibilityChangedProperty, value);
    public static readonly DependencyProperty LayerVisibleProperty = DependencyProperty.RegisterAttached(
        "LayerVisible", typeof(bool), typeof(ShellVisuals), new FrameworkPropertyMetadata(true,
            (element, args) => (element.GetValue(LayerVisibilityChangedProperty) as Action<bool>)?.Invoke((bool)args.NewValue)));
    public static bool GetLayerVisible(DependencyObject element) => (bool)element.GetValue(LayerVisibleProperty);
    public static void SetLayerVisible(DependencyObject element, bool value)
    {
        element.SetValue(LayerVisibleProperty, value);
    }
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon",
        typeof(CommandIconKind),
        typeof(ShellVisuals),
        new PropertyMetadata(CommandIconKind.Contents)
    );

    public static CommandIconKind GetIcon(DependencyObject element) =>
        (CommandIconKind)element.GetValue(IconProperty);

    public static void SetIcon(DependencyObject element, CommandIconKind value) =>
        element.SetValue(IconProperty, value);

    public static readonly DependencyProperty MissingProperty = DependencyProperty.RegisterAttached(
        "Missing", typeof(bool), typeof(ShellVisuals), new PropertyMetadata(false));

    public static bool GetMissing(DependencyObject element) =>
        (bool)element.GetValue(MissingProperty);

    public static void SetMissing(DependencyObject element, bool value) =>
        element.SetValue(MissingProperty, value);

    public static readonly DependencyProperty MultiSelectedProperty = DependencyProperty.RegisterAttached(
        "MultiSelected", typeof(bool), typeof(ShellVisuals), new PropertyMetadata(false));

    public static bool GetMultiSelected(DependencyObject element) =>
        (bool)element.GetValue(MultiSelectedProperty);

    public static void SetMultiSelected(DependencyObject element, bool value) =>
        element.SetValue(MultiSelectedProperty, value);
}
