using System.Collections.Immutable;
using System.Globalization;
using Em.Controls.Chart;
using Xunit;

namespace Em.Libs.Tests.Controls.Chart;

public sealed class ChartCrosshairTests
{
    private static ChartData Load() => new(ChartAxisKind.Category,
    [
        new("cut", "130-CUT", ChartSeriesKind.Column, [new("1", 0, 664, "30-Nov"), new("2", 0, 120, "01-Dec")]) { StackGroup = "load" },
        new("pre", "140-PRE", ChartSeriesKind.Column, [new("1", 0, 622, "30-Nov"), new("2", 0, null, "01-Dec")]) { StackGroup = "load" },
        new("sew", "150-SEW", ChartSeriesKind.Column, [new("3", 0, 360, "02-Dec")]) { StackGroup = "load" },
        new("total", "Total per day", ChartSeriesKind.Line,
            [new("1", 0, 1286, "30-Nov"), new("2", 0, 120, "01-Dec"), new("3", 0, 360, "02-Dec")]) { ValueLabelFormat = "N0" }
    ]);

    [Fact]
    public void Category_hover_lists_every_series_with_a_value_and_the_stack_total()
    {
        var data = Load();
        var info = data.FindCrosshair(0.3, data.Extent.X, CultureInfo.InvariantCulture);
        Assert.NotNull(info);
        Assert.Equal(0, info.X);
        Assert.Equal("30-Nov", info.Header);
        Assert.Equal(new[] { "130-CUT : 664", "140-PRE : 622", "Total per day : 1,286" }, info.Items.Select(i => i.Text).ToArray());
        Assert.Equal(new[] { 0, 1, 3 }, info.Items.Select(i => i.SeriesIndex).ToArray());
        Assert.Equal(new ChartStackTotal("load", 0, 1286, 0), Assert.Single(info.StackTotals));
        Assert.Equal(new[] { "30-Nov", "130-CUT : 664", "140-PRE : 622", "Total per day : 1,286", "Total : 1286" },
            info.ToLines(includeStackTotals: true, provider: CultureInfo.InvariantCulture).ToArray());
        Assert.Equal(4, info.ToLines().Length);
    }

    [Fact]
    public void Missing_values_are_omitted_and_the_pointer_snaps_to_the_nearest_argument()
    {
        var data = Load();
        var info = data.FindCrosshair(1.4, data.Extent.X, CultureInfo.InvariantCulture)!;
        Assert.Equal("01-Dec", info.Header);
        Assert.Equal(new[] { "cut", "total" }, info.Items.Select(i => i.Series.Id).ToArray());
        Assert.Equal(120, info.StackTotals.Single().Total);
        Assert.Equal("02-Dec", data.FindCrosshair(1.6, data.Extent.X, CultureInfo.InvariantCulture)!.Header);
        Assert.Null(data.FindCrosshair(5, data.Extent.X));
        Assert.Null(data.FindCrosshair(double.NaN, data.Extent.X));
    }

    [Fact]
    public void Snapping_stays_inside_the_visible_range_and_skips_gaps()
    {
        var data = new ChartData(ChartAxisKind.Numeric,
        [
            new("a", "A", ChartSeriesKind.Line, [new("1", 0, 1), new("2", 10, null), new("3", 20, 3)]),
            new("b", "B", ChartSeriesKind.Scatter, [new("1", 12, 2.5)])
        ]);
        Assert.Equal(12, data.FindCrosshair(9, data.Extent.X)!.X);
        Assert.Equal("B : 2.5", data.FindCrosshair(9, data.Extent.X, CultureInfo.InvariantCulture)!.Items.Single().Text);
        Assert.Equal(0, data.FindCrosshair(5, new ChartRange(-1, 11))!.X);
        Assert.Null(data.FindCrosshair(5, new ChartRange(1, 9)));
    }

    [Fact]
    public void Time_headers_show_the_date_and_add_the_time_of_day_when_it_is_not_midnight()
    {
        var midnight = new DateTimeOffset(2026, 11, 30, 0, 0, 0, TimeSpan.Zero);
        var data = new ChartData(ChartAxisKind.Time,
        [
            new("a", "A", ChartSeriesKind.Column,
                [ChartPoint.AtTime("1", midnight, 5), ChartPoint.AtTime("2", midnight.AddHours(30), -2)]) { StackGroup = "s" },
            new("b", "B", ChartSeriesKind.Column, [ChartPoint.AtTime("1", midnight, 7)]) { StackGroup = "s", ValueLabelFormat = "N1" },
            new("c", "C", ChartSeriesKind.Column, [ChartPoint.AtTime("1", midnight, 3)]) { StackGroup = "t" }
        ]);
        var culture = CultureInfo.InvariantCulture;
        var first = data.FindCrosshair(data.Extent.X.Min, data.Extent.X, culture)!;
        Assert.Equal("11/30/2026", first.Header);
        Assert.Equal(new[] { "A : 5", "B : 7.0", "C : 3" }, first.Items.Select(i => i.Text).ToArray());
        Assert.Equal(new[] { "Total (s) : 12", "Total (t) : 3" }, first.ToLines(true, null, culture).Skip(4).ToArray());
        var second = data.FindCrosshair(data.Extent.X.Max, data.Extent.X, culture)!;
        Assert.Equal("12/01/2026 06:00", second.Header);
        Assert.Equal(-2, second.StackTotals.Single().Total);
        Assert.Equal("Total : -2", ChartCrosshair.FormatTotal(second.StackTotals[0], provider: culture));
    }

    [Fact]
    public void Arguments_format_at_full_precision_in_the_supplied_culture()
    {
        var data = new ChartData(ChartAxisKind.Numeric, [new("a", "A", ChartSeriesKind.Line, ImmutableArray.Create(new ChartPoint("1", 1234.5, 1)))]);
        Assert.Equal("1234,5", data.FormatArgument(1234.5, CultureInfo.GetCultureInfo("id-ID")));
        Assert.Equal("30-Nov", Load().FormatArgument(0));
        Assert.Equal("0.5", Load().FormatArgument(0.5, CultureInfo.InvariantCulture));
    }
}
