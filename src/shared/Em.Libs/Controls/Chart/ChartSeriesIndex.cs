using System.Collections.Immutable;

namespace Em.Controls.Chart;

internal sealed class ChartSeriesIndex
{
    private const int BlockSize = 128;
    private readonly ChartSample[] points;
    private readonly (int Low, int High)[] blocks;

    internal ChartSeriesIndex(ChartSample[] source)
    {
        for (int i = 1; i < source.Length; i++)
        {
            if (source[i - 1].X <= source[i].X)
                continue;
            source = source.OrderBy(point => point.X).ToArray();
            break;
        }
        points = source;
        blocks = new (int Low, int High)[points.Length / BlockSize];
        for (int block = 0; block < blocks.Length; block++)
        {
            int start = block * BlockSize;
            int low = start, high = start;
            for (int i = start; i < start + BlockSize; i++)
            {
                if (points[i].StackedValue is not { } current)
                {
                    low = high = -1;
                    break;
                }
                if (current < points[low].StackedValue) low = i;
                if (current > points[high].StackedValue) high = i;
            }
            blocks[block] = (low, high);
        }
    }

    internal ImmutableArray<ChartSample> Sample(ChartRange range, int pixels, bool connect)
    {
        if (range.Span <= 0)
            throw new ArgumentException("A visible range must have a positive span.", nameof(range));
        if (points.Length == 0 || points[0].X > range.Max || points[^1].X < range.Min)
            return [];
        int first = Bound(range.Min, upper: false);
        int end = Bound(range.Max, upper: true);
        if (connect)
        {
            first = Math.Max(first - 1, 0);
            end = Math.Min(end + 1, points.Length);
        }
        if (end - first <= pixels * 4L)
            return ImmutableArray.Create(points, first, end - first);

        var output = ImmutableArray.CreateBuilder<ChartSample>();
        Span<int> order = stackalloc int[4];
        for (int i = first; i < end;)
        {
            if (points[i].Point.Y is null)
            {
                // Consecutive missing samples represent a single gap.
                if (connect && (output.Count == 0 || output[^1].Point.Y is not null))
                    output.Add(points[i]);
                i++;
                continue;
            }
            int bin = Pixel(points[i].X);
            int start = i, low = i, high = i;
            double min = points[i].StackedValue!.Value, max = min;
            i++;
            while (i < end && points[i].StackedValue is { } value && Pixel(points[i].X) == bin)
            {
                int block = i / BlockSize;
                if (i % BlockSize == 0 && i <= end - BlockSize && blocks[block] is (>= 0, >= 0) &&
                    Pixel(points[i + BlockSize - 1].X) == bin)
                {
                    var (blockLow, blockHigh) = blocks[block];
                    if (points[blockLow].StackedValue!.Value < min) { low = blockLow; min = points[low].StackedValue!.Value; }
                    if (points[blockHigh].StackedValue!.Value > max) { high = blockHigh; max = points[high].StackedValue!.Value; }
                    i += BlockSize;
                    continue;
                }
                if (value < min) { min = value; low = i; }
                if (value > max) { max = value; high = i; }
                i++;
            }
            order[0] = start;
            order[1] = low;
            order[2] = high;
            order[3] = i - 1;
            order.Sort();
            int last = -1;
            foreach (int index in order)
            {
                if (index != last)
                    output.Add(points[index]);
                last = index;
            }
        }
        return output.ToImmutable();

        int Pixel(double x) => (int)(Math.Clamp(range.Fraction(x), 0, 1) * (pixels - 1));
    }

    // Finds the sample with a value whose argument is nearest to x within the range; ties prefer the lower argument.
    internal ChartSample? Nearest(double x, ChartRange range)
    {
        int split = Bound(x, upper: false);
        ChartSample? best = null;
        for (int i = split - 1; i >= 0 && points[i].X >= range.Min; i--)
            if (points[i].Point.Y is not null && points[i].X <= range.Max)
            {
                best = points[i];
                break;
            }
        for (int i = split; i < points.Length && points[i].X <= range.Max; i++)
            if (points[i].Point.Y is not null && points[i].X >= range.Min)
            {
                if (best is not { } lower || points[i].X - x < x - lower.X)
                    best = points[i];
                break;
            }
        return best;
    }

    // Appends every sample with a value at exactly the argument x, in source order.
    internal void CollectAt(double x, List<ChartSample> output)
    {
        for (int i = Bound(x, upper: false); i < points.Length && points[i].X == x; i++)
            if (points[i].Point.Y is not null)
                output.Add(points[i]);
    }

    private int Bound(double x, bool upper)
    {
        int left = 0, right = points.Length;
        while (left < right)
        {
            int middle = left + (right - left) / 2;
            if (points[middle].X < x || upper && points[middle].X == x)
                left = middle + 1;
            else
                right = middle;
        }
        return left;
    }
}
