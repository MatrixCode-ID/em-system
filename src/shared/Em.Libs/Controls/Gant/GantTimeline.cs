namespace Em.Controls.Gant;

/// <summary>A linear date ruler in logical units per calendar day.</summary>
public readonly struct GantTimeline
{
    /// <summary>Creates a date ruler with an origin and a positive scale.</summary>
    public GantTimeline(DateOnly origin, double unitsPerDay)
    {
        if (!(unitsPerDay > 0) || !double.IsFinite(unitsPerDay) ||
            !double.IsFinite(unitsPerDay * DateOnly.MaxValue.DayNumber))
            throw new ArgumentOutOfRangeException(nameof(unitsPerDay));
        Origin = origin;
        UnitsPerDay = unitsPerDay;
    }

    /// <summary>Gets the date at logical coordinate zero.</summary>
    public DateOnly Origin { get; }

    /// <summary>Gets the logical space assigned to one calendar day.</summary>
    public double UnitsPerDay { get; }

    /// <summary>Converts a calendar date to its ruler coordinate.</summary>
    public double Position(DateOnly date) => (date.DayNumber - Origin.DayNumber) * UnitsPerDay;

    /// <summary>Converts a ruler coordinate to the nearest date inside the supported calendar.</summary>
    public DateOnly DateAt(double position)
    {
        if (!double.IsFinite(position) || UnitsPerDay <= 0)
            throw new ArgumentOutOfRangeException(nameof(position));
        return DateOnly.FromDayNumber((int)Math.Clamp(
            Origin.DayNumber + Math.Round(position / UnitsPerDay, MidpointRounding.AwayFromZero),
            DateOnly.MinValue.DayNumber, DateOnly.MaxValue.DayNumber));
    }

    /// <summary>Returns the calendar-date delta at a position, rounded to the nearest day.</summary>
    public int DayDelta(double distance)
    {
        if (!double.IsFinite(distance) || UnitsPerDay <= 0)
            throw new ArgumentOutOfRangeException(nameof(distance));
        return (int)Math.Clamp(Math.Round(distance / UnitsPerDay, MidpointRounding.AwayFromZero),
            -DateOnly.MaxValue.DayNumber, DateOnly.MaxValue.DayNumber);
    }

    /// <summary>Returns the first intersecting row and the exclusive end of a fixed-height row viewport.</summary>
    public static (int First, int End) VisibleRowRange(int count, double scroll, double height, double rowHeight)
    {
        if (count < 0 || !double.IsFinite(scroll) || !double.IsFinite(height) || height < 0 ||
            !(rowHeight > 0) || !double.IsFinite(rowHeight))
            throw new ArgumentException("Invalid row viewport.");
        double offset = Math.Max(0, scroll);
        int first = (int)Math.Clamp(Math.Floor(offset / rowHeight), 0, count);
        return (first, height == 0 ? first : (int)Math.Clamp(Math.Ceiling((offset + height) / rowHeight), first, count));
    }
}
