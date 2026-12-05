using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dendro.Desktop;

/// <summary>Clips hosted content to the same radius as its border, including while docked.</summary>
public sealed class RoundedPanel : Border
{
    protected override Size ArrangeOverride(Size arrangeSize)
    {
        var result = base.ArrangeOverride(arrangeSize);
        if (Child == null)
            return result;
        // Clip only the content, inside the stroke. Clipping the Border itself cuts
        // its antialiased outline and lets rectangular child backgrounds cover it.
        double width = Child.RenderSize.Width;
        double height = Child.RenderSize.Height;
        double topLeft = Math.Max(0, CornerRadius.TopLeft - Math.Max(BorderThickness.Left, BorderThickness.Top));
        double topRight = Math.Max(0, CornerRadius.TopRight - Math.Max(BorderThickness.Right, BorderThickness.Top));
        double bottomRight = Math.Max(0, CornerRadius.BottomRight - Math.Max(BorderThickness.Right, BorderThickness.Bottom));
        double bottomLeft = Math.Max(0, CornerRadius.BottomLeft - Math.Max(BorderThickness.Left, BorderThickness.Bottom));
        double scale = Math.Min(1, Math.Min(
            width / Math.Max(1, topLeft + topRight),
            Math.Min(width / Math.Max(1, bottomLeft + bottomRight),
                Math.Min(height / Math.Max(1, topLeft + bottomLeft), height / Math.Max(1, topRight + bottomRight)))));
        topLeft *= scale;
        topRight *= scale;
        bottomRight *= scale;
        bottomLeft *= scale;

        var clip = new StreamGeometry();
        using (var path = clip.Open())
        {
            path.BeginFigure(new Point(topLeft, 0), true, true);
            path.LineTo(new Point(width - topRight, 0), true, false);
            if (topRight > 0) path.ArcTo(new Point(width, topRight), new Size(topRight, topRight), 0, false, SweepDirection.Clockwise, true, false);
            else path.LineTo(new Point(width, 0), true, false);
            path.LineTo(new Point(width, height - bottomRight), true, false);
            if (bottomRight > 0) path.ArcTo(new Point(width - bottomRight, height), new Size(bottomRight, bottomRight), 0, false, SweepDirection.Clockwise, true, false);
            else path.LineTo(new Point(width, height), true, false);
            path.LineTo(new Point(bottomLeft, height), true, false);
            if (bottomLeft > 0) path.ArcTo(new Point(0, height - bottomLeft), new Size(bottomLeft, bottomLeft), 0, false, SweepDirection.Clockwise, true, false);
            else path.LineTo(new Point(0, height), true, false);
            path.LineTo(new Point(0, topLeft), true, false);
            if (topLeft > 0) path.ArcTo(new Point(topLeft, 0), new Size(topLeft, topLeft), 0, false, SweepDirection.Clockwise, true, false);
            else path.LineTo(new Point(0, 0), true, false);
        }
        clip.Freeze();
        Child.Clip = clip;
        return result;
    }
}
