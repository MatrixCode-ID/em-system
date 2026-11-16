using System.Collections.Immutable;
using Em.Controls.Chart;
using Xunit;

namespace Em.Libs.Tests.Controls.Chart;

public sealed class ChartDataTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Projection_round_trips_and_zoom_keeps_the_anchor(bool rotated)
    {
        var extent = new ChartViewport(new(-12, 48), new(-10, 90));
        var plot = new ChartProjection(extent, 18, 22, 500, 90, rotated);
        var xy = plot.Project(7, 34);
        var result = plot.Unproject(xy.X, xy.Y);
        Assert.Equal(7, result.X, 10);
        Assert.Equal(34, result.Y, 10);
        var zoomed = extent.Zoom(2, .25, .8, extent);
        Assert.Equal(extent.X.At(.25), zoomed.X.At(.25), 10);
        Assert.Equal(extent.Y.At(.8), zoomed.Y.At(.8), 10);
        Assert.Equal(extent.X.Min, zoomed.Pan(-1, 0, extent).X.Min);
    }

    [Fact]
    public void Category_order_is_shared_and_column_extent_includes_zero()
    {
        var data = new ChartData(ChartAxisKind.Category,
            [new("ship", "Shipped", ChartSeriesKind.Column, [new("a", 0, 15, "West"), new("b", 0, 20, "East")]),
             new("plan", "Planned", ChartSeriesKind.Line, [new("a", 0, 8, "East"), new("b", 0, 10, "North")])]);
        Assert.Equal(new[] { "West", "East", "North" }, data.Categories);
        Assert.Equal(new ChartRange(-.5, 2.5), data.Extent.X);
        Assert.Equal(0, data.Extent.Y.Min);
        Assert.Equal(1, data.GetSamples(1, data.Extent.X, 100)[0].X);
    }

    [Fact]
    public void Dense_lines_preserve_extrema_and_gaps()
    {
        var points = Enumerable.Range(0, 500).Select(i => new ChartPoint(i.ToString(), i,
            i switch { 181 => 500, 200 => null, 220 => -200, _ => 1 })).ToImmutableArray();
        var data = new ChartData(ChartAxisKind.Numeric, [new("line", "Line", ChartSeriesKind.Line, points)]);
        var visible = data.GetSamples(0, new(100, 300), 21);
        Assert.True(visible.Length < 201);
        Assert.Contains(visible, p => p.Point.Id == "181");
        Assert.Contains(visible, p => p.Point.Y is null);
        Assert.Contains(visible, p => p.Point.Id == "220");
        Assert.Equal(99, visible[0].X);
        Assert.Equal(301, visible[^1].X);
    }

    [Fact]
    public void Time_arguments_match_across_offsets_and_duplicate_ids_are_rejected()
    {
        var time = new DateTimeOffset(2026, 11, 17, 7, 30, 0, TimeSpan.FromHours(7));
        Assert.Equal(ChartPoint.AtTime("a", time, 1), ChartPoint.AtTime("a", time.ToUniversalTime(), 1));
        Assert.Throws<ArgumentException>(() => new ChartData(ChartAxisKind.Time,
            [new("time", "Time", ChartSeriesKind.Line, [ChartPoint.AtTime("a", time, 1), ChartPoint.AtTime("a", time, 2)])]));
        var extremes = new ChartData(ChartAxisKind.Time, [new("time", "Time", ChartSeriesKind.Line,
            [ChartPoint.AtTime("min", DateTimeOffset.MinValue, 2), ChartPoint.AtTime("max", DateTimeOffset.MaxValue, 3)])]);
        Assert.Equal(2, extremes.GetSamples(0, extremes.Extent.X, 80).Length);
    }
}
