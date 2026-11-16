namespace Em.Controls.Chart;

/// <summary>A finite, nonempty interval in chart coordinates.</summary>
public readonly record struct ChartRange
{
    /// <summary>Creates a range with strictly increasing bounds and finite length.</summary>
    public ChartRange(double min, double max)
    {
        if (!double.IsFinite(min) || !double.IsFinite(max) || max <= min || !double.IsFinite(max - min))
            throw new ArgumentException("A chart range must have a positive finite span.");
        Min = min;
        Max = max;
    }

    /// <summary>Gets the lower endpoint.</summary>
    public double Min { get; }

    /// <summary>Gets the upper endpoint.</summary>
    public double Max { get; }

    /// <summary>Gets the distance between endpoints.</summary>
    public double Span => Max - Min;

    /// <summary>Maps a coordinate to its fractional position within the range.</summary>
    public double Fraction(double value) => (value - Min) / Span;

    /// <summary>Maps a fraction back to a coordinate.</summary>
    public double At(double fraction) => Min + Span * fraction;

    internal static ChartRange Enclose(double min, double max)
    {
        if (min > max)
            return new(-0.5, 0.5);
        if (min < max)
            return new(min, max);
        double padding = Math.Max(Math.Abs(min) * 0.05, 0.5);
        return new(min - padding, max + padding);
    }

    internal ChartRange Fit(double min, double max, ChartRange bounds)
    {
        double span = max - min;
        if (span >= bounds.Span)
            return bounds;
        double fittedMin = Math.Clamp(min, bounds.Min, Math.Max(bounds.Min, bounds.Max - span));
        double fittedMax = fittedMin + span;
        return fittedMax > fittedMin ? new ChartRange(fittedMin, fittedMax) : this;
    }
}

/// <summary>Visible argument and value ranges in chart coordinates.</summary>
/// <param name="X">The visible argument range.</param>
/// <param name="Y">The visible value range.</param>
public readonly record struct ChartViewport(ChartRange X, ChartRange Y)
{
    /// <summary>Zooms around a fractional chart location, constrained to the full extent.</summary>
    public ChartViewport Zoom(double factor, double xAnchor, double yAnchor, ChartViewport bounds)
    {
        if (!double.IsFinite(factor) || factor <= 0 || !double.IsFinite(xAnchor) || !double.IsFinite(yAnchor))
            throw new ArgumentException("Zoom and anchor coordinates must be finite, and zoom must be positive.");
        return new(ZoomAxis(X, bounds.X, factor, xAnchor), ZoomAxis(Y, bounds.Y, factor, yAnchor));
    }

    /// <summary>Pans by a fraction of the current visible spans, constrained to the full extent.</summary>
    public ChartViewport Pan(double xFraction, double yFraction, ChartViewport bounds)
    {
        if (!double.IsFinite(xFraction) || !double.IsFinite(yFraction))
            throw new ArgumentException("Pan distances must be finite.");
        double dx = X.Span * Math.Clamp(xFraction, -1, 1);
        double dy = Y.Span * Math.Clamp(yFraction, -1, 1);
        return new(X.Fit(X.Min + dx, X.Max + dx, bounds.X), Y.Fit(Y.Min + dy, Y.Max + dy, bounds.Y));
    }

    private static ChartRange ZoomAxis(ChartRange axis, ChartRange bounds, double factor, double anchor)
    {
        anchor = Math.Clamp(anchor, 0, 1);
        double span = Math.Clamp(axis.Span / factor, bounds.Span / 100_000, bounds.Span);
        double target = axis.At(anchor);
        return axis.Fit(target - span * anchor, target + span * (1 - anchor), bounds);
    }
}

/// <summary>A chart projection into a rectangular logical viewport.</summary>
public readonly struct ChartProjection
{
    /// <summary>Creates an affine projection with the value axis increasing upward or to the right.</summary>
    public ChartProjection(ChartViewport viewport, double left, double top, double width, double height, bool rotated = false)
    {
        if (!(width > 0 && height > 0) || !double.IsFinite(width) || !double.IsFinite(height) ||
            !double.IsFinite(left) || !double.IsFinite(top) || viewport.X.Span <= 0 || viewport.Y.Span <= 0)
            throw new ArgumentException("The viewport and plot rectangle must have positive finite spans.");
        Viewport = viewport;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
        Rotated = rotated;
    }

    /// <summary>Gets the source coordinate bounds.</summary>
    public ChartViewport Viewport { get; }

    /// <summary>Gets the left edge of the logical plot.</summary>
    public double Left { get; }

    /// <summary>Gets the upper edge of the logical plot.</summary>
    public double Top { get; }

    /// <summary>Gets the logical plot width.</summary>
    public double Width { get; }

    /// <summary>Gets the logical plot height.</summary>
    public double Height { get; }

    /// <summary>Gets whether arguments run vertically and values horizontally.</summary>
    public bool Rotated { get; }

    /// <summary>Projects an argument/value pair into logical coordinates.</summary>
    public (double X, double Y) Project(double x, double y) => Rotated
        ? (Left + Viewport.Y.Fraction(y) * Width, Top + Viewport.X.Fraction(x) * Height)
        : (Left + Viewport.X.Fraction(x) * Width, Top + (1 - Viewport.Y.Fraction(y)) * Height);

    /// <summary>Inverts a logical point to chart coordinates, including points outside the plot.</summary>
    public (double X, double Y) Unproject(double x, double y) => Rotated
        ? (Viewport.X.At((y - Top) / Height), Viewport.Y.At((x - Left) / Width))
        : (Viewport.X.At((x - Left) / Width), Viewport.Y.At(1 - (y - Top) / Height));
}
