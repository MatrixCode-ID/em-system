using System.Collections.Immutable;
using Em.Controls.Chart;
using Xunit;

namespace Em.Libs.Tests.Controls.Chart;

public sealed class ChartStackTests
{
    private static ChartData Stacked(ChartAxisKind kind = ChartAxisKind.Category) => new(kind,
    [
        new("a", "A", ChartSeriesKind.Column, [new("1", 0, 4, "Mon"), new("2", 1, -3, "Tue")]) { StackGroup = "load" },
        new("solo", "Solo", ChartSeriesKind.Column, [new("1", 0, 2, "Mon")]),
        new("b", "B", ChartSeriesKind.Column, [new("1", 0, 6, "Mon"), new("2", 1, -2, "Tue"), new("3", 1, 5, "Tue")]) { StackGroup = "load" },
        new("total", "Total", ChartSeriesKind.Line, [new("1", 0, 10, "Mon"), new("2", 1, 0, "Tue")]) { ShowValueLabels = true, ValueLabelFormat = "N0" }
    ]);

    [Fact]
    public void Stacked_columns_accumulate_positive_and_negative_sides_separately()
    {
        var data = Stacked();
        var b = data.GetSamples(2, data.Extent.X, 100);
        Assert.Equal(4, b.Single(s => s.Point.Id == "1").StackBase);
        Assert.Equal(10, b.Single(s => s.Point.Id == "1").StackedValue);
        Assert.Equal(-3, b.Single(s => s.Point.Id == "2").StackBase);
        Assert.Equal(-5, b.Single(s => s.Point.Id == "2").StackedValue);
        Assert.Equal(0, b.Single(s => s.Point.Id == "3").StackBase);
        Assert.Equal(0, data.GetSamples(1, data.Extent.X, 100)[0].StackBase);
        Assert.True(data.Extent.Y.Min < -5 && data.Extent.Y.Max > 10);
    }

    [Fact]
    public void Stack_groups_share_one_column_slot_and_report_totals()
    {
        var data = Stacked();
        Assert.Equal(new[] { "load" }, data.StackGroups.ToArray());
        Assert.Equal(2, data.ColumnSlotCount);
        Assert.Equal(new[] { 0, 1, 0, -1 }, Enumerable.Range(0, 4).Select(data.GetColumnSlot).ToArray());
        Assert.True(data.TryGetStackTotal("load", 1, out var tuesday));
        Assert.Equal(new ChartStackTotal("load", 1, 5, -5), tuesday);
        Assert.Equal(0, tuesday.Total);
        Assert.Equal(2, data.GetStackTotals("load", data.Extent.X).Length);
        Assert.Equal(1, data.GetStackTotals("load", new(0.5, 2)).Length);
        Assert.False(data.TryGetStackTotal("other", 0, out _));
        Assert.Equal("1,235", data.Series[3].FormatValue(1234.6, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Dense_stacked_sampling_keeps_the_stacked_extrema()
    {
        var lower = Enumerable.Range(0, 2000).Select(i => new ChartPoint(i.ToString(), i, 1)).ToImmutableArray();
        var upper = Enumerable.Range(0, 2000).Select(i => new ChartPoint(i.ToString(), i, i == 777 ? 50 : 1)).ToImmutableArray();
        var data = new ChartData(ChartAxisKind.Numeric,
            [new("l", "L", ChartSeriesKind.Column, lower) { StackGroup = "s" }, new("u", "U", ChartSeriesKind.Column, upper) { StackGroup = "s" }]);
        var visible = data.GetSamples(1, data.Extent.X, 50);
        Assert.True(visible.Length < 2000);
        Assert.Contains(visible, s => s.Point.Id == "777" && s.StackedValue == 51);
        Assert.True(data.Extent.Y.Max >= 51);
    }

    [Fact]
    public void Invalid_stack_and_format_options_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => new ChartData(ChartAxisKind.Numeric,
            [new("l", "L", ChartSeriesKind.Line, [new("1", 0, 1)]) { StackGroup = "s" }]));
        Assert.Throws<ArgumentException>(() => new ChartData(ChartAxisKind.Numeric,
            [new("c", "C", ChartSeriesKind.Column, [new("1", 0, 1)]) { StackGroup = " " }]));
        Assert.Throws<ArgumentException>(() => new ChartData(ChartAxisKind.Numeric,
            [new("c", "C", ChartSeriesKind.Column, [new("1", 0, 1)]) { ValueLabelFormat = "D2" }]));
    }
}
