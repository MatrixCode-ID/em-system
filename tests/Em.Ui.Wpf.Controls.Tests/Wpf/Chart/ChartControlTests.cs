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

    private sealed class Source
    {
        public ChartData Data { get; } = new(ChartAxisKind.Numeric,
            [new("volume", "Volume", ChartSeriesKind.Column, [new("a", 1, 7), new("b", 2, 10)])]);
        public ChartSelection? Selection { get; set; }
        public ChartViewport? Viewport { get; set; }
    }
}
