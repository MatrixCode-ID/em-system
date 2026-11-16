using System.Globalization;

namespace Em.Controls.Gant;

/// <summary>Describes how an outline column aligns its header, cell and summary text.</summary>
public enum GantColumnAlignment
{
    /// <summary>Text starts at the left cell inset.</summary>
    Left,
    /// <summary>Text is centered in the cell.</summary>
    Center,
    /// <summary>Text ends at the right cell inset.</summary>
    Right
}

/// <summary>
/// An additional read-only outline column displayed between the task name and the timeline.
/// The column is renderer-neutral: it only describes its header, width, alignment and text.
/// </summary>
/// <param name="Header">The header caption.</param>
/// <param name="Width">The preferred width in device-independent units. Values below 24 are treated as 24.</param>
/// <param name="Text">Returns the cell text for a display row, or null for an empty cell.</param>
/// <param name="Alignment">The horizontal text alignment.</param>
public sealed record GantColumn(string Header, double Width, Func<GantRow, string?> Text,
    GantColumnAlignment Alignment = GantColumnAlignment.Left)
{
    /// <summary>The smallest width a column occupies.</summary>
    public const double MinWidth = 24;

    /// <summary>Gets the header caption.</summary>
    public string Header { get; init; } = Header ?? throw new ArgumentNullException(nameof(Header));

    /// <summary>Gets the preferred width, at least <see cref="MinWidth"/>.</summary>
    public double Width { get; init; } = double.IsFinite(Width) ? Math.Max(MinWidth, Width) : throw new ArgumentOutOfRangeException(nameof(Width));

    /// <summary>Gets the function that returns the cell text for a display row.</summary>
    public Func<GantRow, string?> Text { get; init; } = Text ?? throw new ArgumentNullException(nameof(Text));

    /// <summary>
    /// Gets the optional total summary. It receives every leaf row of the project, including rows hidden by collapsed
    /// branches, and returns the footer text for this column, or null for an empty footer cell.
    /// </summary>
    public Func<IReadOnlyList<GantRow>, string?>? Summary { get; init; }

    /// <summary>Returns the cell text for a row. Exceptions from the host function propagate to the caller.</summary>
    public string? GetText(GantRow row) => Text(row);

    /// <summary>Returns the summary text for the given leaf rows, or null when the column has no summary.</summary>
    public string? GetSummary(IReadOnlyList<GantRow> leaves)
    {
        ArgumentNullException.ThrowIfNull(leaves);
        return Summary?.Invoke(leaves);
    }

    /// <summary>Returns the last calendar day covered by a row: the day before its exclusive finish, or the start of a milestone.</summary>
    public static DateOnly InclusiveFinish(GantRow row) =>
        row.Finish > row.Start ? row.Finish.AddDays(-1) : row.Start;

    /// <summary>Creates a column showing each row's start date. Summary rows show their derived start.</summary>
    /// <param name="header">The header caption.</param>
    /// <param name="format">A <see cref="DateOnly"/> format string; the culture's short date pattern when null.</param>
    /// <param name="width">The preferred width.</param>
    /// <param name="culture">The formatting culture; the current culture at formatting time when null.</param>
    public static GantColumn Start(string header = "Start", string? format = null, double width = 92, CultureInfo? culture = null) =>
        new(header, width, row => FormatDate(row.Start, format, culture));

    /// <summary>
    /// Creates a column showing each row's inclusive finish date (see <see cref="InclusiveFinish"/>), which matches how
    /// people read a due date. Use a custom column to show the exclusive finish.
    /// </summary>
    /// <param name="header">The header caption.</param>
    /// <param name="format">A <see cref="DateOnly"/> format string; the culture's short date pattern when null.</param>
    /// <param name="width">The preferred width.</param>
    /// <param name="culture">The formatting culture; the current culture at formatting time when null.</param>
    public static GantColumn Finish(string header = "Finish", string? format = null, double width = 92, CultureInfo? culture = null) =>
        new(header, width, row => FormatDate(InclusiveFinish(row), format, culture));

    /// <summary>Creates a right-aligned column showing the duration in calendar days of each row's display span.</summary>
    /// <param name="header">The header caption.</param>
    /// <param name="width">The preferred width.</param>
    /// <param name="culture">The formatting culture; the current culture at formatting time when null.</param>
    public static GantColumn Duration(string header = "Duration", double width = 72, CultureInfo? culture = null) =>
        new(header, width, row => (row.Finish.DayNumber - row.Start.DayNumber).ToString("N0", culture ?? CultureInfo.CurrentCulture),
            GantColumnAlignment.Right);

    /// <summary>Creates a right-aligned column showing leaf progress as a percentage. Summary rows stay empty.</summary>
    /// <param name="header">The header caption.</param>
    /// <param name="width">The preferred width.</param>
    /// <param name="culture">The formatting culture; the current culture at formatting time when null.</param>
    public static GantColumn Progress(string header = "Progress", double width = 72, CultureInfo? culture = null) =>
        new(header, width, row => row.IsSummary ? null : row.Task.Progress.ToString("P0", culture ?? CultureInfo.CurrentCulture),
            GantColumnAlignment.Right);

    private static string FormatDate(DateOnly date, string? format, CultureInfo? culture) =>
        date.ToString(string.IsNullOrEmpty(format) ? "d" : format, culture ?? CultureInfo.CurrentCulture);
}
