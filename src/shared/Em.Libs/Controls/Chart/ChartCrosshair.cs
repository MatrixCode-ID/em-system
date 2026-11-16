using System.Collections.Immutable;
using System.Globalization;

namespace Em.Controls.Chart;

/// <summary>One series value listed in a crosshair label.</summary>
/// <param name="SeriesIndex">The index of the series in <see cref="ChartData.Series"/>, which also selects its palette color.</param>
/// <param name="Series">The owning series.</param>
/// <param name="Sample">The sample at the snapped argument. Its point always has a value.</param>
/// <param name="ValueText">The point value formatted for display.</param>
public readonly record struct ChartCrosshairItem(int SeriesIndex, ChartSeries Series, ChartSample Sample, string ValueText)
{
    /// <summary>Gets the display line, the series title followed by the formatted value.</summary>
    public string Text => $"{Series.Title} : {ValueText}";
}

/// <summary>
/// The values of every series at the argument nearest to the pointer, shown together in one crosshair label with the
/// argument as its header.
/// </summary>
/// <param name="X">The snapped, resolved argument.</param>
/// <param name="Header">The argument formatted for display: the category label, date, or number.</param>
/// <param name="Items">The series values at <paramref name="X"/> in series order. Series without a value are omitted.</param>
/// <param name="StackTotals">The totals of the stack groups that have at least one listed item, in stack group order.</param>
public sealed record ChartCrosshair(double X, string Header, ImmutableArray<ChartCrosshairItem> Items, ImmutableArray<ChartStackTotal> StackTotals)
{
    /// <summary>Formats the net total of a stack group, for example <c>Total : 1,250</c>.</summary>
    /// <param name="total">The stack total to format.</param>
    /// <param name="format">The numeric format string. Null uses <c>G10</c>.</param>
    /// <param name="provider">The format provider. Null uses the current culture.</param>
    /// <param name="includeGroup">Whether to name the stack group, which is needed when more than one group is listed.</param>
    public static string FormatTotal(ChartStackTotal total, string? format = null, IFormatProvider? provider = null, bool includeGroup = false) =>
        (includeGroup ? $"Total ({total.Group})" : "Total") + " : " +
        total.Total.ToString(format ?? "G10", provider ?? CultureInfo.CurrentCulture);

    /// <summary>Returns the label as text lines: the header, one line per item and optionally one line per stack total.</summary>
    /// <param name="includeStackTotals">Whether to append the stack total lines.</param>
    /// <param name="totalFormat">The numeric format string of the totals. Null uses <c>G10</c>.</param>
    /// <param name="provider">The format provider of the totals. Null uses the current culture.</param>
    public ImmutableArray<string> ToLines(bool includeStackTotals = false, string? totalFormat = null, IFormatProvider? provider = null)
    {
        var lines = ImmutableArray.CreateBuilder<string>(1 + Items.Length + (includeStackTotals ? StackTotals.Length : 0));
        lines.Add(Header);
        foreach (var item in Items)
            lines.Add(item.Text);
        if (includeStackTotals)
            foreach (var total in StackTotals)
                lines.Add(FormatTotal(total, totalFormat, provider, StackTotals.Length > 1));
        return lines.MoveToImmutable();
    }
}
