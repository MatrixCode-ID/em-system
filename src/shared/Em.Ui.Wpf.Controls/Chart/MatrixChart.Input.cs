using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Em.Controls.Chart;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixChart
{
    /// <summary>Zooms relative to the specified control-local position.</summary>
    public bool ZoomAt(Point position, double factor)
    {
        if (Data is not { } data || !TryGetProjection(out var plot) || !Plot(plot).Contains(position))
            return false;
        var point = plot.Unproject(position.X, position.Y);
        SetCurrentValue(ViewportProperty, plot.Viewport.Zoom(factor, plot.Viewport.X.Fraction(point.X),
            plot.Viewport.Y.Fraction(point.Y), data.Extent));
        return true;
    }

    /// <summary>Selects the rendered point or column under a control-local position.</summary>
    public bool SelectAt(Point position)
    {
        var hit = FindPoint(position);
        ChartSelection? selection = hit is { } item ? new(item.Series.Id, item.Sample.Point.Id) : null;
        SetCurrentValue(SelectedPointProperty, selection);
        return selection.HasValue;
    }

    /// <summary>Selects a point or begins a middle-button pan.</summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        var position = e.GetPosition(this);
        if (!TryGetProjection(out var plot) || !Plot(plot).Contains(position))
            return;
        Focus();
        if (e.ChangedButton == MouseButton.Middle && CaptureMouse())
        {
            panStart = position;
            panViewport = plot.Viewport;
            e.Handled = true;
        }
        else if (e.ChangedButton == MouseButton.Left)
        {
            SelectAt(position);
            e.Handled = true;
        }
    }

    /// <summary>Updates the crosshair, hover details or active pan.</summary>
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point position = e.GetPosition(this);
        if (panStart is { } start && panViewport is { } original &&
            Data is { } data && TryGetProjection(out var plot))
        {
            double dx = position.X - start.X, dy = position.Y - start.Y;
            SetCurrentValue(ViewportProperty, original.Pan(plot.Rotated ? -dy / plot.Height : -dx / plot.Width,
                plot.Rotated ? -dx / plot.Width : dy / plot.Height, data.Extent));
        }
        crosshair = position;
        var hit = FindPoint(position);
        string? details = null;
        if (hit is { } point && Data is { } current && TryGetProjection(out var frame))
        {
            details = $"{point.Series.Title}: {FormatArgument(current, point.Sample.X, frame.Viewport.X.Span)}, {point.Sample.Point.Y?.ToString("G6", CultureInfo.CurrentCulture)}";
            if (point.Series.StackGroup is { } group && current.TryGetStackTotal(group, point.Sample.X, out var total))
                details += $" (stack total {total.Total.ToString("G6", CultureInfo.CurrentCulture)})";
        }
        if (details != cursorLabel)
        {
            cursorLabel = details;
            ToolTip = details;
        }
        InvalidateVisual();
    }

    /// <summary>Ends the current pan on middle-button release.</summary>
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Middle && IsMouseCaptured)
        {
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    /// <summary>Clears the pan state when WPF breaks capture.</summary>
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        panStart = null;
        panViewport = null;
    }

    /// <summary>Clears hover feedback when the pointer leaves.</summary>
    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        crosshair = null;
        cursorLabel = null;
        ToolTip = null;
        InvalidateVisual();
    }

    /// <summary>Zooms around the pointer while inside the plot.</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta != 0 && ZoomAt(e.GetPosition(this), Math.Pow(1.25, e.Delta / 120d)))
            e.Handled = true;
    }

    /// <summary>Provides keyboard zoom, pan, reset, and point selection.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Data is not { } data || !TryGetProjection(out var plot))
            return;
        if (e.Key == Key.Home)
            ResetViewport();
        else if (e.Key is Key.Add or Key.OemPlus or Key.Subtract or Key.OemMinus)
            ZoomAt(new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2),
                e.Key is Key.Add or Key.OemPlus ? 1.25 : 0.8);
        else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            double dx = e.Key == Key.Left ? -.15 : e.Key == Key.Right ? .15 : 0;
            double dy = e.Key == Key.Down ? -.15 : e.Key == Key.Up ? .15 : 0;
            SetCurrentValue(ViewportProperty, plot.Viewport.Pan(plot.Rotated ? -dy : dx,
                plot.Rotated ? dx : dy, data.Extent));
        }
        else if (e.Key == Key.Space)
        {
            var samples = GetFrame(data, plot);
            ChartSelection? first = null;
            ChartSelection? next = null;
            bool found = SelectedPoint is null;
            for (int i = 0; i < samples.Length && next is null; i++)
                foreach (var sample in samples[i])
                {
                    if (sample.StackedValue is not { } y || sample.X < plot.Viewport.X.Min || sample.X > plot.Viewport.X.Max ||
                        y < plot.Viewport.Y.Min || y > plot.Viewport.Y.Max)
                        continue;
                    var candidate = new ChartSelection(data.Series[i].Id, sample.Point.Id);
                    first ??= candidate;
                    if (found)
                    {
                        next = candidate;
                        break;
                    }
                    found = candidate == SelectedPoint;
                }
            SetCurrentValue(SelectedPointProperty, next ?? first);
        }
        else
            return;
        e.Handled = true;
    }

    private (ChartSeries Series, ChartSample Sample)? FindPoint(Point position)
    {
        if (Data is not { } data || !TryGetProjection(out var plot) || !Plot(plot).Contains(position))
            return null;
        var samples = GetFrame(data, plot);
        (ChartSeries, ChartSample)? hit = null;
        double best = 100;
        for (int i = samples.Length - 1; i >= 0; i--)
        {
            var series = data.Series[i];
            bool column = series.Kind == ChartSeriesKind.Column;
            var (offset, width) = column ? ColumnSpacing(samples[i].Length, plot, data.GetColumnSlot(i), data.ColumnSlotCount) : (0d, 0d);
            foreach (var sample in samples[i])
            {
                if (sample.StackedValue is not { } y)
                    continue;
                if (column && ColumnBounds(plot, sample, offset, width).Contains(position))
                    return (series, sample);
                var delta = ToPoint(plot, sample.X, y) - position;
                if (delta.LengthSquared > best)
                    continue;
                best = delta.LengthSquared;
                hit = (series, sample);
            }
        }
        return hit;
    }
}
