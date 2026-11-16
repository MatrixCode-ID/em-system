using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Em.Controls.Chart;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixChart
{
    private static readonly string[] SeriesRoles = ["Primary", "OnTertiaryContainer", "Success", "Error", "OnSurfaceVariant"];

    private Brush Role(string role) => TryFindResource("MatrixGrid.Brush." + role) as Brush ?? Foreground ?? SystemColors.ControlTextBrush;
    private Brush SeriesBrush(int index) => Role(SeriesRoles[index % SeriesRoles.Length]);

    private FormattedText Label(string value, double maxWidth = 140) => new(value, CultureInfo.CurrentCulture,
        FlowDirection, new Typeface(FontFamily, FontStyle, FontWeights.Normal, FontStretch), FontSize, Foreground ?? SystemColors.ControlTextBrush,
        VisualTreeHelper.GetDpi(this).PixelsPerDip)
    {
        MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis
    };

    private void DrawAxes(DrawingContext context, ChartData data, ChartProjection p, Rect plot)
    {
        var rule = new Pen(Role("OutlineVariant"), 1);
        context.DrawRectangle(null, rule, plot);
        int divisions = Math.Clamp((int)(p.Rotated ? plot.Width : plot.Height) / 42, 2, 8);
        foreach (double value in NumericTicks(p.Viewport.Y, divisions))
        {
            var text = Label(value.ToString("G4", CultureInfo.CurrentCulture), 62);
            Point point = ToPoint(p, p.Viewport.X.Min, value);
            if (p.Rotated)
            {
                context.DrawLine(rule, point, new Point(point.X, plot.Bottom));
                context.DrawText(text, new Point(point.X - text.Width / 2, plot.Bottom + 5));
            }
            else
            {
                context.DrawLine(rule, point, new Point(plot.Right, point.Y));
                context.DrawText(text, new Point(plot.Left - text.Width - 8, point.Y - text.Height / 2));
            }
        }

        int labels = Math.Clamp((int)((p.Rotated ? plot.Height : plot.Width) / (p.Rotated ? 27 : 96)), 2, 12);
        if (data.ArgumentKind == ChartAxisKind.Category)
        {
            int first = (int)Math.Clamp(Math.Ceiling(p.Viewport.X.Min), 0, data.Categories.Length);
            int last = (int)Math.Clamp(Math.Floor(p.Viewport.X.Max), -1, data.Categories.Length - 1);
            int step = Math.Max(1, (int)Math.Ceiling((last - first + 1) / (double)labels));
            for (int i = first; i <= last; i += step)
                DrawArgument(i);
        }
        else
        {
            for (int i = 0; i <= labels; i++)
                DrawArgument(p.Viewport.X.At((double)i / labels));
        }

        void DrawArgument(double x)
        {
            Point point = ToPoint(p, x, p.Viewport.Y.Min);
            var text = Label(FormatArgument(data, x, p.Viewport.X.Span), p.Rotated ? 96 : 92);
            var location = p.Rotated
                ? new Point(plot.Left - text.Width - 8, point.Y - text.Height / 2)
                : new Point(Math.Clamp(point.X - text.Width / 2, 0, Math.Max(0, ActualWidth - text.Width)), plot.Bottom + 5);
            context.DrawText(text, location);
        }
    }

    private static IEnumerable<double> NumericTicks(ChartRange range, int divisions)
    {
        double approximate = range.Span / divisions;
        double magnitude = Math.Pow(10, Math.Floor(Math.Log10(approximate)));
        if (magnitude == 0)
        {
            yield return range.Min;
            yield return range.Max;
            yield break;
        }
        double step = (approximate / magnitude) switch
        {
            <= 1 => magnitude,
            <= 2 => 2 * magnitude,
            <= 2.5 => 2.5 * magnitude,
            <= 5 => 5 * magnitude,
            _ => 10 * magnitude
        };
        double start = Math.Ceiling(range.Min / step) * step;
        for (int i = 0; i <= divisions; i++)
        {
            double tick = start + step * i;
            if (tick > range.Max)
                yield break;
            yield return tick;
        }
    }

    private static string FormatArgument(ChartData data, double x, double span)
    {
        var culture = CultureInfo.CurrentCulture;
        if (data.ArgumentKind == ChartAxisKind.Category && x >= 0 && x < data.Categories.Length)
            return data.Categories[(int)x];
        if (data.ArgumentKind == ChartAxisKind.Time)
        {
            long seconds = (long)Math.Clamp(Math.Floor(x), -62135596800, 253402300799);
            return DateTimeOffset.FromUnixTimeSeconds(seconds).ToString(span < 120 ? "HH:mm:ss" : span < 86_400 ? "HH:mm" : "dd MMM yy", culture);
        }
        return x.ToString("G5", culture);
    }

    private void DrawLegend(DrawingContext context, ChartData data, Rect plot)
    {
        double left = plot.Left, top = ActualHeight - 29;
        for (int i = 0; i < data.Series.Length && left + 33 <= ActualWidth; i++)
        {
            var text = Label(data.Series[i].Title, Math.Min(156, ActualWidth - left - 21));
            context.DrawRoundedRectangle(SeriesBrush(i), null, new Rect(left, top + 4, 12, 10), 2, 2);
            context.DrawText(text, new Point(left + 18, top));
            left += text.Width + 35;
        }
    }

    private static void DrawConnected(DrawingContext context, ImmutableArray<ChartSample> points,
        ChartProjection plot, Brush brush, bool area)
    {
        if (points.IsEmpty)
            return;
        var geometry = new StreamGeometry();
        using (var path = geometry.Open())
        {
            for (int index = 0; index < points.Length;)
            {
                var first = points[index++];
                if (first.Point.Y is not { } y)
                    continue;
                var point = ToPoint(plot, first.X, y);
                path.BeginFigure(area ? ToPoint(plot, first.X, 0) : point, area, area);
                if (area)
                    path.LineTo(point, true, false);
                double lastX = first.X;
                while (index < points.Length && points[index].Point.Y is { } next)
                {
                    lastX = points[index++].X;
                    path.LineTo(ToPoint(plot, lastX, next), true, true);
                }
                if (area)
                    path.LineTo(ToPoint(plot, lastX, 0), true, false);
                else if (lastX == first.X)
                    context.DrawEllipse(brush, null, point, 2, 2);
            }
        }
        geometry.Freeze();
        if (area)
        {
            context.PushOpacity(0.25);
            context.DrawGeometry(brush, null, geometry);
            context.Pop();
        }
        context.DrawGeometry(null, new Pen(brush, 1.6), geometry);
    }

    private static void DrawScatter(DrawingContext context, ImmutableArray<ChartSample> points, ChartProjection projection, Brush fill)
    {
        foreach (var sample in points)
            if (sample.Point.Y is { } value)
                context.DrawEllipse(fill, null, ToPoint(projection, sample.X, value), 3, 3);
    }

    private void DrawColumns(DrawingContext context, ImmutableArray<ChartSample> points, ChartProjection projection,
        Brush brush, int seriesIndex, int seriesCount)
    {
        var (offset, width) = ColumnSpacing(points.Length, projection, seriesIndex, seriesCount);
        foreach (var sample in points)
            if (sample.Point.Y is not null)
                context.DrawRectangle(brush, null, ColumnBounds(projection, sample, offset, width));
    }

    private (double Offset, double Width) ColumnSpacing(int count, ChartProjection projection, int seriesIndex, int seriesCount)
    {
        double units = projection.Rotated ? projection.Height : projection.Width;
        double span = Data?.ArgumentKind == ChartAxisKind.Category
            ? units / projection.Viewport.X.Span
            : units / Math.Max(1, count);
        double slot = Math.Clamp(span * 0.76, 1, 76) / seriesCount;
        return ((seriesIndex + 0.5 - seriesCount / 2d) * slot, slot * .88);
    }

    private static Rect ColumnBounds(ChartProjection projection, ChartSample sample, double offset, double width)
    {
        var baseline = ToPoint(projection, sample.X, 0);
        var value = ToPoint(projection, sample.X, sample.Point.Y!.Value);
        return projection.Rotated
            ? new Rect(Math.Min(value.X, baseline.X), value.Y + offset - width / 2, Math.Abs(value.X - baseline.X), width)
            : new Rect(value.X + offset - width / 2, Math.Min(value.Y, baseline.Y), width, Math.Abs(value.Y - baseline.Y));
    }
}
