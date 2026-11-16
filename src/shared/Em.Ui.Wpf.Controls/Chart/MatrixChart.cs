using System.Collections.Immutable;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Em.Controls.Chart;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

/// <summary>A bindable Cartesian chart drawn into a single WPF visual.</summary>
public sealed partial class MatrixChart : Control
{
    private Point? crosshair;
    private Point? panStart;
    private ChartViewport? panViewport;
    private ChartData? frameData;
    private ChartRange frameRange;
    private int framePixels;
    private ImmutableArray<ChartSample>[] frame = [];
    private string? cursorLabel;
    private ToolTip? crosshairPopup;
    private ChartCrosshair? crosshairInfo;

    static MatrixChart() => DefaultStyleKeyProperty.OverrideMetadata(typeof(MatrixChart), new FrameworkPropertyMetadata(typeof(MatrixChart)));

    /// <summary>Creates a chart and closes its crosshair label when the chart is unloaded or hidden.</summary>
    public MatrixChart()
    {
        Unloaded += (_, _) => HideCrosshairLabel();
        IsVisibleChanged += (_, e) =>
        {
            if (!(bool)e.NewValue)
                HideCrosshairLabel();
        };
    }

    /// <summary>Identifies the <see cref="Data"/> dependency property.</summary>
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data),
        typeof(ChartData), typeof(MatrixChart), new FrameworkPropertyMetadata(null, OnDataChanged));

    /// <summary>Identifies the <see cref="Viewport"/> dependency property.</summary>
    public static readonly DependencyProperty ViewportProperty = DependencyProperty.Register(nameof(Viewport),
        typeof(ChartViewport?), typeof(MatrixChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault),
        value => value is null || value is ChartViewport { X.Span: > 0, Y.Span: > 0 });

    /// <summary>Identifies the <see cref="SelectedPoint"/> dependency property.</summary>
    public static readonly DependencyProperty SelectedPointProperty = DependencyProperty.Register(nameof(SelectedPoint),
        typeof(ChartSelection?), typeof(MatrixChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender | FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    /// <summary>Identifies the <see cref="IsRotated"/> dependency property.</summary>
    public static readonly DependencyProperty IsRotatedProperty = DependencyProperty.Register(nameof(IsRotated),
        typeof(bool), typeof(MatrixChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="ShowCrosshair"/> dependency property.</summary>
    public static readonly DependencyProperty ShowCrosshairProperty = DependencyProperty.Register(nameof(ShowCrosshair),
        typeof(bool), typeof(MatrixChart), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="ShowCrosshairLabel"/> dependency property.</summary>
    public static readonly DependencyProperty ShowCrosshairLabelProperty = DependencyProperty.Register(nameof(ShowCrosshairLabel),
        typeof(bool), typeof(MatrixChart), new FrameworkPropertyMetadata(true, OnShowCrosshairLabelChanged));

    /// <summary>Identifies the <see cref="ShowStackTotals"/> dependency property.</summary>
    public static readonly DependencyProperty ShowStackTotalsProperty = DependencyProperty.Register(nameof(ShowStackTotals),
        typeof(bool), typeof(MatrixChart), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Identifies the <see cref="StackTotalFormat"/> dependency property.</summary>
    public static readonly DependencyProperty StackTotalFormatProperty = DependencyProperty.Register(nameof(StackTotalFormat),
        typeof(string), typeof(MatrixChart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender),
        value => value is null || IsNumericFormat((string)value));

    /// <summary>Gets or sets the immutable data snapshot.</summary>
    public ChartData? Data { get => (ChartData?)GetValue(DataProperty); set => SetValue(DataProperty, value); }

    /// <summary>Gets or sets the current view. Null displays the data extent.</summary>
    public ChartViewport? Viewport { get => (ChartViewport?)GetValue(ViewportProperty); set => SetValue(ViewportProperty, value); }

    /// <summary>Gets or sets the selected series and point identity.</summary>
    public ChartSelection? SelectedPoint { get => (ChartSelection?)GetValue(SelectedPointProperty); set => SetValue(SelectedPointProperty, value); }

    /// <summary>Gets or sets whether values grow to the right, with arguments ordered down the plot.</summary>
    public bool IsRotated { get => (bool)GetValue(IsRotatedProperty); set => SetValue(IsRotatedProperty, value); }

    /// <summary>Gets or sets whether the pointer position displays a crosshair while inside the plot.</summary>
    public bool ShowCrosshair { get => (bool)GetValue(ShowCrosshairProperty); set => SetValue(ShowCrosshairProperty, value); }

    /// <summary>
    /// Gets or sets whether hovering the plot shows a crosshair label. The label snaps to the nearest argument with a
    /// value and lists that argument and the value of every series there, with each series color. When
    /// <see cref="ShowStackTotals"/> is set the label also lists the total of each stack group.
    /// </summary>
    public bool ShowCrosshairLabel { get => (bool)GetValue(ShowCrosshairLabelProperty); set => SetValue(ShowCrosshairLabelProperty, value); }

    /// <summary>
    /// Gets or sets whether the net total of each stack group is drawn beyond the outer end of its stack and listed in
    /// the crosshair label.
    /// </summary>
    public bool ShowStackTotals { get => (bool)GetValue(ShowStackTotalsProperty); set => SetValue(ShowStackTotalsProperty, value); }

    /// <summary>Gets or sets the numeric format string of stack total labels. Null uses <c>G4</c>.</summary>
    public string? StackTotalFormat { get => (string?)GetValue(StackTotalFormatProperty); set => SetValue(StackTotalFormatProperty, value); }

    /// <summary>Resets the view to the data extent and preserves the viewport binding.</summary>
    public void ResetViewport() => SetCurrentValue(ViewportProperty, null);

    /// <summary>Returns the currently arranged plot projection if data and plot space are available.</summary>
    public bool TryGetProjection(out ChartProjection projection)
    {
        projection = default;
        if (Data is not { } data || ActualWidth <= 148 || ActualHeight <= 110)
            return false;
        double left = IsRotated ? 104 : 64;
        projection = new(Viewport ?? data.Extent, left, 14, ActualWidth - left - 24, ActualHeight - 80, IsRotated);
        return true;
    }

    /// <summary>Reacts to a palette or font change that affects the plot.</summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == GridTheme.ModeProperty || e.Property == FontFamilyProperty || e.Property == FontSizeProperty ||
            e.Property == BackgroundProperty || e.Property == ForegroundProperty || e.Property == IsKeyboardFocusedProperty)
            InvalidateVisual();
    }

    /// <summary>Draws axes, visible samples, interaction feedback and the legend.</summary>
    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        drawingContext.DrawRectangle(Background, null, new Rect(RenderSize));
        if (Data is not { } data || !TryGetProjection(out var projection))
            return;
        var plot = Plot(projection);
        DrawAxes(drawingContext, data, projection, plot);
        var samples = GetFrame(data, projection);
        drawingContext.PushClip(new RectangleGeometry(plot));
        for (int i = 0; i < data.Series.Length; i++)
        {
            var series = data.Series[i];
            var brush = SeriesBrush(i);
            if (series.Kind == ChartSeriesKind.Column)
                DrawColumns(drawingContext, samples[i], projection, brush, data.GetColumnSlot(i), data.ColumnSlotCount);
            else if (series.Kind == ChartSeriesKind.Scatter)
                DrawScatter(drawingContext, samples[i], projection, brush);
            else
                DrawConnected(drawingContext, samples[i], projection, brush, series.Kind == ChartSeriesKind.Area);
            if (SelectedPoint is { } selected && selected.SeriesId == series.Id)
                foreach (var sample in samples[i])
                    if (sample.Point.Id == selected.PointId && sample.StackedValue is { } y)
                    {
                        drawingContext.DrawEllipse(Background, new Pen(brush, 2), ToPoint(projection, sample.X, y), 5, 5);
                        break;
                    }
        }

        DrawValueLabels(drawingContext, data, projection, plot, samples);
        if (ShowCrosshair && crosshair is { } pointer && plot.Contains(pointer))
        {
            var pen = new Pen(Role("Outline"), 1) { DashStyle = DashStyles.Dash };
            // The argument line snaps to the argument listed in the crosshair label.
            var snapped = crosshairInfo is { } info ? ToPoint(projection, info.X, projection.Viewport.Y.Min) : pointer;
            if (projection.Rotated)
            {
                drawingContext.DrawLine(pen, new Point(plot.Left, snapped.Y), new Point(plot.Right, snapped.Y));
                drawingContext.DrawLine(pen, new Point(pointer.X, plot.Top), new Point(pointer.X, plot.Bottom));
            }
            else
            {
                drawingContext.DrawLine(pen, new Point(plot.Left, pointer.Y), new Point(plot.Right, pointer.Y));
                drawingContext.DrawLine(pen, new Point(snapped.X, plot.Top), new Point(snapped.X, plot.Bottom));
            }
        }
        if (crosshairInfo is { } hover)
            foreach (var item in hover.Items)
                if (item.Series.Kind != ChartSeriesKind.Column && item.Sample.StackedValue is { } value)
                    drawingContext.DrawEllipse(Background, new Pen(SeriesBrush(item.SeriesIndex), 2), ToPoint(projection, item.Sample.X, value), 4, 4);
        drawingContext.Pop();
        DrawLegend(drawingContext, data, plot);
        if (IsKeyboardFocused)
            drawingContext.DrawRectangle(null, new Pen(Role("Primary"), 1), new Rect(0.5, 0.5, ActualWidth - 1, ActualHeight - 1));
    }

    internal string AccessibleDescription => cursorLabel ?? (Data is { } data ? $"Chart, {data.Series.Length} series" : "Chart");

    /// <summary>Creates the accessibility peer for the chart.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new ChartPeer(this);

    private static void OnDataChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        var chart = (MatrixChart)target;
        chart.frameData = null;
        chart.HideCrosshairLabel();
        chart.InvalidateVisual();
    }

    private static void OnShowCrosshairLabelChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (!(bool)e.NewValue)
            ((MatrixChart)target).HideCrosshairLabel();
    }

    private ImmutableArray<ChartSample>[] GetFrame(ChartData data, ChartProjection projection)
    {
        int pixels = Math.Clamp((int)Math.Ceiling(IsRotated ? projection.Height : projection.Width), 1, 8192);
        if (!ReferenceEquals(frameData, data) || frameRange != projection.Viewport.X || framePixels != pixels)
        {
            frame = new ImmutableArray<ChartSample>[data.Series.Length];
            for (int i = 0; i < frame.Length; i++)
                frame[i] = data.GetSamples(i, projection.Viewport.X, pixels);
            frameData = data;
            frameRange = projection.Viewport.X;
            framePixels = pixels;
        }
        return frame;
    }

    private static Point ToPoint(ChartProjection projection, double x, double y)
    {
        var p = projection.Project(x, y);
        // Keep clipped off-screen segments within WPF's stable geometry range.
        return new(Math.Clamp(p.X, -1e6, 1e6), Math.Clamp(p.Y, -1e6, 1e6));
    }

    private static bool IsNumericFormat(string format)
    {
        try
        {
            _ = 1.5.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static Rect Plot(ChartProjection p) => new(p.Left, p.Top, p.Width, p.Height);

    private sealed class ChartPeer(MatrixChart owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Custom;
        protected override string GetClassNameCore() => nameof(MatrixChart);
        protected override string GetNameCore()
        {
            var name = base.GetNameCore();
            return string.IsNullOrEmpty(name) ? owner.AccessibleDescription : name;
        }
    }
}
