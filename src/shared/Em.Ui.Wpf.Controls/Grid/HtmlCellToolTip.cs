using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Em.Controls.Html.Layout;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>The tooltip content of a clipped HTML cell: the whole fragment rendered on the grid's surface colour.</summary>
internal sealed class HtmlCellToolTip : Border
{
    internal const double MaxContentWidth = 480;
    internal const double MaxContentHeight = 400;

    public HtmlCellToolTip(MatrixGrid grid, string html) : this(grid, html, MaxContentHeight) { }

    /// <summary>Creates the content with a height limit; the popup of a clipped cell passes infinity and scrolls.</summary>
    public HtmlCellToolTip(MatrixGrid grid, string html, double maxHeight)
    {
        Background = grid.GetBrush("SurfaceContainerLowest");
        BorderBrush = grid.GetBrush("OutlineVariant");
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(4);
        Padding = new Thickness(10, 8, 10, 8);
        Child = new HtmlView(grid, grid.HtmlToolTipLayout(html, MaxContentWidth), maxHeight);
    }

    /// <summary>Gets the laid-out fragment, for tests.</summary>
    internal HtmlLayout Layout => ((HtmlView)Child).Layout;

    private sealed class HtmlView(MatrixGrid grid, HtmlLayout layout, double maxHeight) : FrameworkElement
    {
        public HtmlLayout Layout => layout;

        protected override Size MeasureOverride(Size availableSize) =>
            new(Math.Max(layout.Width, layout.ExtentWidth), Math.Min(layout.Height, maxHeight));

        protected override void OnRender(DrawingContext drawing)
        {
            drawing.PushClip(new RectangleGeometry(new Rect(RenderSize)));
            new HtmlPainter(grid.GetBrush).DrawBox(drawing, layout.Root);
            drawing.Pop();
        }
    }
}
