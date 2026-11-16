using System.Collections.Immutable;
using System.Globalization;

namespace Em.Controls.Chart;

/// <summary>Identifies the argument domain displayed on the chart's X axis.</summary>
public enum ChartAxisKind
{
    /// <summary>Continuous numbers.</summary>
    Numeric,
    /// <summary>Discrete string labels in first-appearance order.</summary>
    Category,
    /// <summary>UTC instants represented internally as elapsed seconds since the Unix epoch.</summary>
    Time
}

/// <summary>Determines how a series is drawn.</summary>
public enum ChartSeriesKind
{
    /// <summary>Connects adjacent points with straight segments.</summary>
    Line,
    /// <summary>Fills between each contiguous line run and zero.</summary>
    Area,
    /// <summary>Draws columns from zero, or bars in the rotated orientation.</summary>
    Column,
    /// <summary>Draws an individual marker per selected sample.</summary>
    Scatter
}

/// <summary>A stable series-local point with a numeric value or an explicit missing value.</summary>
/// <param name="Id">The nonempty series-local identity.</param>
/// <param name="X">The numeric argument or UTC seconds. Category arguments use <paramref name="Category"/>.</param>
/// <param name="Y">The finite numeric value. A null value breaks a line or area.</param>
/// <param name="Category">The label used on a category axis.</param>
public readonly record struct ChartPoint(string Id, double X, double? Y, string? Category = null)
{
    /// <summary>Creates a point using an absolute timestamp.</summary>
    public static ChartPoint AtTime(string id, DateTimeOffset time, double? value) =>
        new(id, Math.Min(Math.BitDecrement(253402300800d), (time.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / (double)TimeSpan.TicksPerSecond), value);
}

/// <summary>A named, immutable sequence of points in a single visual style.</summary>
/// <param name="Id">The nonempty series identity.</param>
/// <param name="Title">The legend title.</param>
/// <param name="Kind">The visual style.</param>
/// <param name="Points">The immutable series-local points.</param>
public sealed record ChartSeries(string Id, string Title, ChartSeriesKind Kind, ImmutableArray<ChartPoint> Points)
{
    /// <summary>
    /// Gets the stack identity of a <see cref="ChartSeriesKind.Column"/> series. Column series with the same group are
    /// stacked at equal arguments in series order, positive values away from zero on the positive side and negative
    /// values on the negative side. Null draws the series as its own side-by-side column. Other kinds must leave it null.
    /// </summary>
    public string? StackGroup { get; init; }

    /// <summary>Gets whether renderers draw the value of each visible point next to its marker or inside its column.</summary>
    public bool ShowValueLabels { get; init; }

    /// <summary>Gets the numeric format string for value labels, for example <c>N0</c>. Null uses <c>G4</c>.</summary>
    public string? ValueLabelFormat { get; init; }

    /// <summary>Formats a value with <see cref="ValueLabelFormat"/> in the supplied culture, or the current culture.</summary>
    public string FormatValue(double value, IFormatProvider? provider = null) =>
        value.ToString(ValueLabelFormat ?? "G4", provider ?? CultureInfo.CurrentCulture);
}

/// <summary>The accumulated values of one stack group at one argument.</summary>
/// <param name="Group">The stack group.</param>
/// <param name="X">The resolved argument.</param>
/// <param name="Positive">The sum of positive values, which is the outer end of the positive stack.</param>
/// <param name="Negative">The sum of negative values, which is the outer end of the negative stack.</param>
public readonly record struct ChartStackTotal(string Group, double X, double Positive, double Negative)
{
    /// <summary>Gets the net total of all stacked values.</summary>
    public double Total => Positive + Negative;
}

/// <summary>Uniquely identifies a selected point in the chart.</summary>
/// <param name="SeriesId">The owning series identity.</param>
/// <param name="PointId">The series-local point identity.</param>
public readonly record struct ChartSelection(string SeriesId, string PointId);

/// <summary>A sample with its argument resolved to a numeric chart coordinate.</summary>
/// <param name="X">The resolved argument.</param>
/// <param name="Point">The original source point.</param>
public readonly record struct ChartSample(double X, ChartPoint Point)
{
    /// <summary>Gets the value where a stacked column segment starts. Unstacked samples start at zero.</summary>
    public double StackBase { get; init; }

    /// <summary>Gets the drawn value coordinate, <see cref="StackBase"/> plus the point value, or null for a missing value.</summary>
    public double? StackedValue => Point.Y is { } y ? StackBase + y : null;
}

/// <summary>Validated, preindexed chart data shared by renderers.</summary>
public sealed class ChartData
{
    private readonly ImmutableArray<ChartSeriesIndex> indexes;
    private readonly ImmutableArray<int> columnSlots;
    private readonly Dictionary<string, ChartStackTotal[]> stackTotals = new(StringComparer.Ordinal);

    /// <summary>Prepares sorted argument indices and computes the full plot extent.</summary>
    public ChartData(ChartAxisKind argumentKind, IEnumerable<ChartSeries> series)
    {
        ArgumentNullException.ThrowIfNull(series);
        if (!Enum.IsDefined(argumentKind))
            throw new ArgumentOutOfRangeException(nameof(argumentKind));
        ArgumentKind = argumentKind;
        Series = series.ToImmutableArray();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var categories = new Dictionary<string, int>(StringComparer.Ordinal);
        var names = ImmutableArray.CreateBuilder<string>();
        var prepared = ImmutableArray.CreateBuilder<ChartSeriesIndex>(Series.Length);
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        bool columns = false;
        var stacks = new Dictionary<string, (int Slot, Dictionary<double, (double Positive, double Negative)> Sums)>(StringComparer.Ordinal);
        var groups = ImmutableArray.CreateBuilder<string>();
        var slots = ImmutableArray.CreateBuilder<int>(Series.Length);
        int slotCount = 0;

        foreach (var item in Series)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) || item.Title is null ||
                !Enum.IsDefined(item.Kind) || item.Points.IsDefault)
                throw new ArgumentException("Each series needs a unique identity, title, kind and initialized points.", nameof(series));
            if (item.StackGroup is { } group && (string.IsNullOrWhiteSpace(group) || item.Kind != ChartSeriesKind.Column))
                throw new ArgumentException($"Series {item.Id} can use a nonempty stack group only as a column series.", nameof(series));
            if (item.ValueLabelFormat is { } format)
            {
                try { _ = 1.5.ToString(format, CultureInfo.InvariantCulture); }
                catch (FormatException exception)
                {
                    throw new ArgumentException($"Series {item.Id} has an invalid value label format.", nameof(series), exception);
                }
            }
            Dictionary<double, (double Positive, double Negative)>? stack = null;
            if (item.StackGroup is { } stackGroup)
            {
                if (!stacks.TryGetValue(stackGroup, out var entry))
                {
                    entry = (slotCount++, []);
                    stacks.Add(stackGroup, entry);
                    groups.Add(stackGroup);
                }
                stack = entry.Sums;
                slots.Add(entry.Slot);
            }
            else
                slots.Add(item.Kind == ChartSeriesKind.Column ? slotCount++ : -1);

            var points = new ChartSample[item.Points.Length];
            var pointIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < points.Length; i++)
            {
                var point = item.Points[i];
                if (string.IsNullOrWhiteSpace(point.Id) || !pointIds.Add(point.Id))
                    throw new ArgumentException($"Duplicate or missing point ID in {item.Id}.", nameof(series));
                double x = argumentKind == ChartAxisKind.Category ? CategoryIndex(point.Category) : point.X;
                if (!Valid(x) || argumentKind == ChartAxisKind.Time && (x < -62135596800 || x >= 253402300800) ||
                    point.Y is { } y && !Valid(y))
                    throw new ArgumentException($"Invalid coordinate for point {point.Id}.", nameof(series));
                double stackBase = 0;
                if (stack is not null && point.Y is { } stacked)
                {
                    var sums = stack.GetValueOrDefault(x);
                    stackBase = stacked >= 0 ? sums.Positive : sums.Negative;
                    if (!Valid(stackBase + stacked))
                        throw new ArgumentException($"The stacked value of point {point.Id} is out of range.", nameof(series));
                    stack[x] = stacked >= 0 ? sums with { Positive = stackBase + stacked } : sums with { Negative = stackBase + stacked };
                }
                points[i] = new(x, point) { StackBase = stackBase };
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                if (points[i].StackedValue is { } value)
                {
                    minY = Math.Min(minY, value);
                    maxY = Math.Max(maxY, value);
                }
            }

            if (item.Kind is ChartSeriesKind.Area or ChartSeriesKind.Column)
            {
                minY = Math.Min(minY, 0);
                maxY = Math.Max(maxY, 0);
            }
            columns |= item.Kind == ChartSeriesKind.Column;
            prepared.Add(new ChartSeriesIndex(points));
        }

        Categories = names.ToImmutable();
        indexes = prepared.MoveToImmutable();
        columnSlots = slots.MoveToImmutable();
        ColumnSlotCount = slotCount;
        StackGroups = groups.ToImmutable();
        foreach (var (group, entry) in stacks)
            stackTotals[group] = entry.Sums.OrderBy(pair => pair.Key)
                .Select(pair => new ChartStackTotal(group, pair.Key, pair.Value.Positive, pair.Value.Negative)).ToArray();
        double xPadding = columns && argumentKind != ChartAxisKind.Category && minX < maxX ? (maxX - minX) * 0.04 : 0;
        if (argumentKind == ChartAxisKind.Time && minX == maxX)
        {
            minX -= 1800;
            maxX += 1800;
        }
        double yPadding = minY < maxY ? (maxY - minY) * 0.05 : 0;
        Extent = new(
            argumentKind == ChartAxisKind.Category && names.Count > 0
                ? new ChartRange(-0.5, names.Count - 0.5)
                : ChartRange.Enclose(minX - xPadding, maxX + xPadding),
            ChartRange.Enclose(minY == 0 ? 0 : minY - yPadding, maxY == 0 ? 0 : maxY + yPadding));

        int CategoryIndex(string? label)
        {
            if (string.IsNullOrWhiteSpace(label))
                throw new ArgumentException("Each categorical point needs a label.", nameof(series));
            if (categories.TryGetValue(label, out int index))
                return index;
            index = categories.Count;
            categories.Add(label, index);
            names.Add(label);
            return index;
        }
    }

    /// <summary>Gets the argument domain.</summary>
    public ChartAxisKind ArgumentKind { get; }

    /// <summary>Gets the immutable input series in legend order.</summary>
    public ImmutableArray<ChartSeries> Series { get; }

    /// <summary>Gets the domain labels in category-axis order.</summary>
    public ImmutableArray<string> Categories { get; }

    /// <summary>Gets the initial viewport that shows all supplied data.</summary>
    public ChartViewport Extent { get; }

    /// <summary>Gets the stack groups in first-appearance order.</summary>
    public ImmutableArray<string> StackGroups { get; }

    /// <summary>Gets the number of side-by-side column positions per argument. Each stack group uses one position.</summary>
    public int ColumnSlotCount { get; }

    /// <summary>Gets the side-by-side column position of a series, or -1 when the series is not a column series.</summary>
    public int GetColumnSlot(int seriesIndex) => columnSlots[seriesIndex];

    /// <summary>Returns the accumulated values of a stack group for arguments within the range, in argument order.</summary>
    public ReadOnlySpan<ChartStackTotal> GetStackTotals(string group, ChartRange arguments)
    {
        ArgumentNullException.ThrowIfNull(group);
        if (!stackTotals.TryGetValue(group, out var totals))
            return [];
        int first = Bound(totals, arguments.Min, upper: false), end = Bound(totals, arguments.Max, upper: true);
        return totals.AsSpan(first, end - first);
    }

    /// <summary>Finds the accumulated values of a stack group at an exact resolved argument.</summary>
    public bool TryGetStackTotal(string group, double x, out ChartStackTotal total)
    {
        ArgumentNullException.ThrowIfNull(group);
        total = default;
        if (!stackTotals.TryGetValue(group, out var totals))
            return false;
        int index = Bound(totals, x, upper: false);
        if (index >= totals.Length || totals[index].X != x)
            return false;
        total = totals[index];
        return true;
    }

    /// <summary>Collects samples for the visible argument range at the supplied logical pixel budget.</summary>
    public ImmutableArray<ChartSample> GetSamples(int seriesIndex, ChartRange visibleArguments, int pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixels);
        var kind = Series[seriesIndex].Kind;
        return indexes[seriesIndex].Sample(visibleArguments, pixels, kind is ChartSeriesKind.Line or ChartSeriesKind.Area);
    }

    /// <summary>
    /// Snaps an argument to the nearest visible argument where any series has a value, and collects the value of every
    /// series there for a crosshair label.
    /// </summary>
    /// <param name="argument">The argument under the pointer, for example from <see cref="ChartProjection.Unproject"/>.</param>
    /// <param name="visibleArguments">The visible argument range. Arguments outside it are neither hit nor snapped to.</param>
    /// <param name="provider">The format provider of the header and values. Null uses the current culture.</param>
    /// <returns>The crosshair label content, or null when the argument is outside the range or no visible point has a value.</returns>
    /// <remarks>
    /// Values use the series <see cref="ChartSeries.ValueLabelFormat"/>, or <c>G10</c> when it is null. Each stacked
    /// item shows its own value, not its accumulated end; <see cref="ChartCrosshair.StackTotals"/> carries the totals.
    /// </remarks>
    public ChartCrosshair? FindCrosshair(double argument, ChartRange visibleArguments, IFormatProvider? provider = null)
    {
        if (!double.IsFinite(argument) || argument < visibleArguments.Min || argument > visibleArguments.Max)
            return null;
        double? snapped = null;
        foreach (var index in indexes)
            if (index.Nearest(argument, visibleArguments) is { } sample &&
                (snapped is not { } best || Math.Abs(sample.X - argument) < Math.Abs(best - argument)))
                snapped = sample.X;
        if (snapped is not { } x)
            return null;

        provider ??= CultureInfo.CurrentCulture;
        var items = ImmutableArray.CreateBuilder<ChartCrosshairItem>();
        var buffer = new List<ChartSample>();
        for (int i = 0; i < indexes.Length; i++)
        {
            buffer.Clear();
            indexes[i].CollectAt(x, buffer);
            var series = Series[i];
            foreach (var sample in buffer)
                items.Add(new(i, series, sample, sample.Point.Y!.Value.ToString(series.ValueLabelFormat ?? "G10", provider)));
        }

        var totals = ImmutableArray.CreateBuilder<ChartStackTotal>();
        foreach (string group in StackGroups)
        {
            bool listed = false;
            foreach (var item in items)
                listed |= item.Series.StackGroup == group;
            if (listed && TryGetStackTotal(group, x, out var total))
                totals.Add(total);
        }
        return new ChartCrosshair(x, FormatArgument(x, provider), items.ToImmutable(), totals.ToImmutable());
    }

    /// <summary>
    /// Formats a resolved argument at full precision: the category label, the UTC date (with time of day when it is not
    /// midnight), or the number.
    /// </summary>
    /// <param name="x">The resolved argument.</param>
    /// <param name="provider">The format provider. Null uses the current culture.</param>
    public string FormatArgument(double x, IFormatProvider? provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        if (ArgumentKind == ChartAxisKind.Category)
            return x >= 0 && x < Categories.Length && x == Math.Floor(x) ? Categories[(int)x] : x.ToString("G10", provider);
        if (ArgumentKind == ChartAxisKind.Time)
        {
            long seconds = (long)Math.Clamp(Math.Floor(x), -62135596800, 253402300799);
            var time = DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            return time.ToString(time.TimeOfDay == TimeSpan.Zero ? "d" : "g", provider);
        }
        return x.ToString("G10", provider);
    }

    private static int Bound(ChartStackTotal[] totals, double x, bool upper)
    {
        int left = 0, right = totals.Length;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (totals[middle].X < x || upper && totals[middle].X == x)
                left = middle + 1;
            else
                right = middle;
        }
        return left;
    }

    private static bool Valid(double value) => double.IsFinite(value) && Math.Abs(value) <= 1e300;
}
