using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Data;
using Em.Controls.Chart;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf.Chart;

public sealed class ChartControlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Binds_projects_selects_and_zooms_without_a_window(bool rotated) => SheetToolbarTests.OnSta(() =>
    {
        _ = Application.ResourceAssembly;
        var styles = new ResourceDictionary { Source = new Uri("/Em.Ui.Wpf.Controls;component/Themes/Generic.xaml", UriKind.Relative) };
        var chart = new MatrixChart { IsRotated = rotated, Style = (Style)styles[typeof(MatrixChart)] };
        var binding = new Source();
        chart.SetBinding(MatrixChart.DataProperty, new Binding(nameof(Source.Data)) { Source = binding });
        chart.SetBinding(MatrixChart.SelectedPointProperty, new Binding(nameof(Source.Selection)) { Source = binding });
        chart.SetBinding(MatrixChart.ViewportProperty, new Binding(nameof(Source.Viewport)) { Source = binding });
        chart.Measure(new Size(640, 400));
        chart.Arrange(new Rect(0, 0, 640, 400));
        Assert.True(chart.ApplyTemplate() || chart.Template is not null);
        Assert.True(chart.TryGetProjection(out var projection));
        var hit = projection.Project(1, 4);
        Assert.True(chart.SelectAt(new Point(hit.X, hit.Y)));
        Assert.Equal(new ChartSelection("volume", "a"), binding.Selection);
        Assert.True(chart.ZoomAt(new Point(hit.X, hit.Y), 2));
        Assert.Equal(binding.Data.Extent.X.Span / 2, binding.Viewport!.Value.X.Span, 9);
        chart.ResetViewport();
        Assert.Null(binding.Viewport);
        Assert.Equal(nameof(MatrixChart), UIElementAutomationPeer.CreatePeerForElement(chart)?.GetClassName());
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Stacked_columns_hit_their_segments_and_render_value_labels(bool rotated) => SheetToolbarTests.OnSta(() =>
    {
        _ = Application.ResourceAssembly;
        var styles = new ResourceDictionary { Source = new Uri("/Em.Ui.Wpf.Controls;component/Themes/Generic.xaml", UriKind.Relative) };
        var data = new ChartData(ChartAxisKind.Category,
        [
            new("a", "A", ChartSeriesKind.Column, [new("1", 0, 4, "Mon"), new("2", 0, 2, "Tue")]) { StackGroup = "load", ShowValueLabels = true },
            new("b", "B", ChartSeriesKind.Column, [new("1", 0, 6, "Mon"), new("2", 0, -3, "Tue")]) { StackGroup = "load", ShowValueLabels = true },
            new("t", "Total", ChartSeriesKind.Line, [new("1", 0, 10, "Mon"), new("2", 0, -1, "Tue")]) { ShowValueLabels = true, ValueLabelFormat = "N0" }
        ]);
        var chart = new MatrixChart { IsRotated = rotated, Data = data, ShowStackTotals = true, StackTotalFormat = "N1", ShowCrosshair = false,
            Style = (Style)styles[typeof(MatrixChart)] };
        chart.Measure(new Size(640, 400));
        chart.Arrange(new Rect(0, 0, 640, 400));
        Assert.True(chart.TryGetProjection(out var projection));
        var upper = projection.Project(0, 7);
        Assert.True(chart.SelectAt(new Point(upper.X, upper.Y)));
        Assert.Equal(new ChartSelection("b", "1"), chart.SelectedPoint);
        var lower = projection.Project(0, 2);
        Assert.True(chart.SelectAt(new Point(lower.X, lower.Y)));
        Assert.Equal(new ChartSelection("a", "1"), chart.SelectedPoint);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(640, 400, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(chart);
        Assert.Throws<ArgumentException>(() => chart.StackTotalFormat = "D2");

        // Hovering anywhere over the Tuesday band lists every series there with the stack total.
        var tuesday = projection.Project(1.3, 0.5);
        var crosshair = chart.GetCrosshairAt(new Point(tuesday.X, tuesday.Y));
        Assert.NotNull(crosshair);
        Assert.Equal("Tue", crosshair.Header);
        Assert.Equal(new[] { "a", "b", "t" }, crosshair.Items.Select(i => i.Series.Id).ToArray());
        Assert.Equal(-1, crosshair.StackTotals.Single().Total);
        Assert.Null(chart.GetCrosshairAt(new Point(2, 2)));
    });

    private sealed class Source
    {
        public ChartData Data { get; } = new(ChartAxisKind.Numeric,
            [new("volume", "Volume", ChartSeriesKind.Column, [new("a", 1, 7), new("b", 2, 10)])]);
        public ChartSelection? Selection { get; set; }
        public ChartViewport? Viewport { get; set; }
    }
}
