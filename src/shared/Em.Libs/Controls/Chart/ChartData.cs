using System.Collections.Immutable;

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
public sealed record ChartSeries(string Id, string Title, ChartSeriesKind Kind, ImmutableArray<ChartPoint> Points);

/// <summary>Uniquely identifies a selected point in the chart.</summary>
/// <param name="SeriesId">The owning series identity.</param>
/// <param name="PointId">The series-local point identity.</param>
public readonly record struct ChartSelection(string SeriesId, string PointId);

/// <summary>A sample with its argument resolved to a numeric chart coordinate.</summary>
/// <param name="X">The resolved argument.</param>
/// <param name="Point">The original source point.</param>
public readonly record struct ChartSample(double X, ChartPoint Point);

/// <summary>Validated, preindexed chart data shared by renderers.</summary>
public sealed class ChartData
{
    private readonly ImmutableArray<ChartSeriesIndex> indexes;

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

        foreach (var item in Series)
        {
            ArgumentNullException.ThrowIfNull(item);
            if (string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id) || item.Title is null ||
                !Enum.IsDefined(item.Kind) || item.Points.IsDefault)
                throw new ArgumentException("Each series needs a unique identity, title, kind and initialized points.", nameof(series));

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
                points[i] = new(x, point);
                minX = Math.Min(minX, x);
                maxX = Math.Max(maxX, x);
                if (point.Y is { } value)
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

    /// <summary>Collects samples for the visible argument range at the supplied logical pixel budget.</summary>
    public ImmutableArray<ChartSample> GetSamples(int seriesIndex, ChartRange visibleArguments, int pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixels);
        var kind = Series[seriesIndex].Kind;
        return indexes[seriesIndex].Sample(visibleArguments, pixels, kind is ChartSeriesKind.Line or ChartSeriesKind.Area);
    }

    private static bool Valid(double value) => double.IsFinite(value) && Math.Abs(value) <= 1e300;
}
