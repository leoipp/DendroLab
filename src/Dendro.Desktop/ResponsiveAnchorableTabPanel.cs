using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using AvalonDock.Controls;

namespace Dendro.Desktop;

/// <summary>Fills a stacked pane's width and exposes overflowed tabs from one menu.</summary>
public sealed class ResponsiveAnchorableTabPanel : AnchorablePaneTabPanel
{
    private const double MinimumTabWidth = 112;
    private const double OverflowButtonWidth = 34;
    private const double BottomRadius = 10;
    private bool hasOverflow;
    private bool followSelection = true;
    private int firstVisibleIndex;
    private int visibleTabCount;
    private TabControl? owner;

    public static readonly DependencyProperty IsFirstTabProperty = DependencyProperty.RegisterAttached(
        "IsFirstTab", typeof(bool), typeof(ResponsiveAnchorableTabPanel), new FrameworkPropertyMetadata(false));
    public static readonly DependencyProperty IsLastTabProperty = DependencyProperty.RegisterAttached(
        "IsLastTab", typeof(bool), typeof(ResponsiveAnchorableTabPanel), new FrameworkPropertyMetadata(false));
    public static readonly DependencyProperty IsSingleVisibleTabProperty = DependencyProperty.RegisterAttached(
        "IsSingleVisibleTab", typeof(bool), typeof(ResponsiveAnchorableTabPanel), new FrameworkPropertyMetadata(false));

    public static bool GetIsFirstTab(DependencyObject element) => (bool)element.GetValue(IsFirstTabProperty);
    public static void SetIsFirstTab(DependencyObject element, bool value) => element.SetValue(IsFirstTabProperty, value);
    public static bool GetIsLastTab(DependencyObject element) => (bool)element.GetValue(IsLastTabProperty);
    public static void SetIsLastTab(DependencyObject element, bool value) => element.SetValue(IsLastTabProperty, value);
    public static bool GetIsSingleVisibleTab(DependencyObject element) => (bool)element.GetValue(IsSingleVisibleTabProperty);
    public static void SetIsSingleVisibleTab(DependencyObject element, bool value) => element.SetValue(IsSingleVisibleTabProperty, value);

    public ResponsiveAnchorableTabPanel()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        UpdateVisibilityForTabCount();
        if (InternalChildren.Count <= 1)
            return new Size(0, 0);

        double height = 28;
        for (int i = 0; i < InternalChildren.Count; i++)
        {
            var child = InternalChildren[i];
            child.Measure(new Size(double.PositiveInfinity, double.IsInfinity(availableSize.Height) ? 28 : availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }

        double desiredWidth = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        if (owner is { ActualWidth: > 0 })
            desiredWidth = Math.Max(0, owner.ActualWidth - Margin.Left - Margin.Right);
        return new Size(desiredWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int count = InternalChildren.Count;
        if (count == 0) return finalSize;
        double scaleX = Math.Max(0.1, VisualTreeHelper.GetDpi(this).DpiScaleX);
        double SnapX(double value) => Math.Round(value * scaleX, MidpointRounding.AwayFromZero) / scaleX;
        int capacityWithoutMenu = Math.Max(1, (int)Math.Floor(finalSize.Width / MinimumTabWidth));
        hasOverflow = count > capacityWithoutMenu;
        double viewportWidth = hasOverflow ? Math.Max(0, finalSize.Width - OverflowButtonWidth) : finalSize.Width;
        visibleTabCount = hasOverflow
            ? Math.Max(1, Math.Min(count, (int)Math.Floor(viewportWidth / MinimumTabWidth)))
            : count;

        if (!hasOverflow) firstVisibleIndex = 0;
        else if (followSelection)
        {
            int selected = Enumerable.Range(0, count).FirstOrDefault(i =>
                InternalChildren[i] is TabItem { IsSelected: true }, -1);
            if (selected >= 0 && (selected < firstVisibleIndex || selected >= firstVisibleIndex + visibleTabCount))
                firstVisibleIndex = selected < firstVisibleIndex ? selected : selected - visibleTabCount + 1;
        }
        followSelection = false;
        firstVisibleIndex = Math.Clamp(firstVisibleIndex, 0, Math.Max(0, count - visibleTabCount));

        for (int i = 0; i < count; i++)
        {
            var item = InternalChildren[i];
            bool visible = i >= firstVisibleIndex && i < firstVisibleIndex + visibleTabCount;
            bool firstVisible = visible && i == firstVisibleIndex;
            bool lastVisible = visible && i == firstVisibleIndex + visibleTabCount - 1;
            SetIsFirstTab(item, firstVisible);
            SetIsLastTab(item, lastVisible);
            SetIsSingleVisibleTab(item, firstVisible && lastVisible && hasOverflow);
            if (!visible)
            {
                item.Clip = Geometry.Empty;
                item.Arrange(new Rect(0, 0, 0, 0));
                continue;
            }
            int slot = i - firstVisibleIndex;
            double left = slot == 0 ? 0 : SnapX(viewportWidth * slot / visibleTabCount);
            double right = slot == visibleTabCount - 1 ? viewportWidth : SnapX(viewportWidth * (slot + 1) / visibleTabCount);
            item.Clip = null;
            item.Arrange(new Rect(left, 0, Math.Max(0, right - left), finalSize.Height));
        }
        InvalidateVisual();
        return finalSize;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var shape = BottomRoundedShape(new Rect(0, 0, width, height), BottomRadius);
        drawingContext.DrawGeometry(new SolidColorBrush(Color.FromRgb(245, 248, 251)), null, shape);

        if (hasOverflow)
        {
            double buttonX = Math.Max(0, width - OverflowButtonWidth);
            var buttonRect = new Rect(buttonX, 0, Math.Min(OverflowButtonWidth, width), height);
            var border = new Pen(new SolidColorBrush(Color.FromRgb(213, 223, 233)), 1);
            if (Mouse.GetPosition(this).X >= buttonX)
                drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(232, 239, 245)), null,
                    new Rect(buttonX + 2, 2, Math.Max(0, buttonRect.Width - 4), Math.Max(0, height - 4)), 5, 5);
            drawingContext.DrawLine(border, new Point(buttonX + 0.5, 0), new Point(buttonX + 0.5, height - 0.5));
            drawingContext.DrawLine(border, new Point(width - 0.5, 0), new Point(width - 0.5, height - BottomRadius));
            drawingContext.DrawLine(border, new Point(buttonX + 0.5, height - 0.5), new Point(width - BottomRadius, height - 0.5));
            var dots = new SolidColorBrush(Color.FromRgb(83, 106, 125));
            double centerX = buttonRect.X + buttonRect.Width / 2;
            double centerY = height / 2;
            for (int i = -1; i <= 1; i++)
                drawingContext.DrawEllipse(dots, null, new Point(centerX + i * 5, centerY), 1.25, 1.25);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (hasOverflow && e.GetPosition(this).X >= ActualWidth - OverflowButtonWidth)
        {
            OpenOverflowMenu();
            e.Handled = true;
            return;
        }
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (hasOverflow) InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (!hasOverflow)
        {
            base.OnMouseWheel(e);
            return;
        }
        firstVisibleIndex = Math.Clamp(firstVisibleIndex - Math.Sign(e.Delta), 0,
            Math.Max(0, InternalChildren.Count - visibleTabCount));
        followSelection = false;
        InvalidateArrange();
        e.Handled = true;
    }

    protected override void OnVisualChildrenChanged(DependencyObject visualAdded, DependencyObject visualRemoved)
    {
        base.OnVisualChildrenChanged(visualAdded, visualRemoved);
        UpdateVisibilityForTabCount();
        InvalidateMeasure();
    }

    private void UpdateVisibilityForTabCount()
    {
        System.Windows.Visibility desired = InternalChildren.Count > 1
            ? System.Windows.Visibility.Visible
            : System.Windows.Visibility.Collapsed;
        if (Visibility != desired)
            Visibility = desired;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateVisibilityForTabCount();
        DependencyObject? current = this;
        while (current != null)
        {
            if (current is TabControl tabs)
            {
                owner = tabs;
                owner.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                owner.SelectionChanged += OwnerSelectionChanged;
                owner.SizeChanged += OwnerSizeChanged;
                InvalidateMeasure();
                break;
            }
            current = VisualTreeHelper.GetParent(current);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (owner != null)
        {
            owner.SelectionChanged -= OwnerSelectionChanged;
            owner.SizeChanged -= OwnerSizeChanged;
        }
        owner = null;
    }

    private void OwnerSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        followSelection = true;
        InvalidateArrange();
    }

    private void OwnerSizeChanged(object sender, SizeChangedEventArgs e)
    {
        followSelection = true;
        InvalidateMeasure();
    }

    private void OpenOverflowMenu()
    {
        var menu = new ContextMenu();
        foreach (var item in InternalChildren.OfType<TabItem>())
        {
            string title = ItemTitle(item);
            var entry = new MenuItem { Header = title, IsCheckable = true, IsChecked = item.IsSelected };
            entry.Click += (_, _) =>
            {
                item.IsSelected = true;
                item.Focus();
                Dispatcher.BeginInvoke(InvalidateArrange, DispatcherPriority.Loaded);
            };
            menu.Items.Add(entry);
        }
        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = Math.Max(0, ActualWidth - OverflowButtonWidth - 220);
        menu.IsOpen = true;
    }

    private static string ItemTitle(TabItem item)
    {
        foreach (object? source in new[] { item.DataContext, item.Content, item.Header })
        {
            if (source == null) continue;
            string? title = source.GetType().GetProperty("Title", BindingFlags.Instance | BindingFlags.Public)?.GetValue(source) as string;
            if (!string.IsNullOrWhiteSpace(title)) return title;
        }
        return item.Header?.ToString() ?? item.Content?.ToString() ?? "Painel";
    }

    private static Geometry BottomRoundedShape(Rect bounds, double radius)
    {
        double r = Math.Min(radius, Math.Min(bounds.Width / 2, bounds.Height));
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            path.BeginFigure(new Point(0, 0), true, true);
            path.LineTo(new Point(bounds.Width, 0), true, false);
            path.LineTo(new Point(bounds.Width, bounds.Height - r), true, false);
            path.ArcTo(new Point(bounds.Width - r, bounds.Height), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(r, bounds.Height), true, false);
            path.ArcTo(new Point(0, bounds.Height - r), new Size(r, r), 0, false, SweepDirection.Clockwise, true, false);
            path.LineTo(new Point(0, 0), true, false);
        }
        geometry.Freeze();
        return geometry;
    }
}
