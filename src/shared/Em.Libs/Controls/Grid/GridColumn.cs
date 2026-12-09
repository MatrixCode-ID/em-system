using Em.Editors;

namespace Em.Controls.Grid;

/// <summary>Horizontal alignment of a column's header and cell content.</summary>
public enum GridColumnAlignment
{
    /// <summary>Numbers align right, booleans center, everything else left.</summary>
    Auto,
    /// <summary>Aligns cell content to the leading edge.</summary>
    Left,
    /// <summary>Centers cell content.</summary>
    Center,
    /// <summary>Aligns cell content to the trailing edge.</summary>
    Right
}

/// <summary>How the text of a column is interpreted when it is shown.</summary>
public enum GridTextFormat
{
    /// <summary>The text is shown as it is, on one line.</summary>
    Plain,
    /// <summary>
    /// The text is an HTML fragment. The grid shows it rendered and read-only, and rows grow to fit it. Sorting,
    /// filtering, grouping, searching, copying and exports use its plain text. Text without HTML tags is shown as
    /// plain text with its line breaks.
    /// </summary>
    Html
}

/// <summary>How a cell shows content that needs more room than one row line.</summary>
public enum GridCellOverflow
{
    /// <summary>The row grows to fit the content, up to the grid's maximum row height.</summary>
    AutoHeight,
    /// <summary>The row keeps its standard height; a clipped cell shows a more button that opens the whole content, and
    /// its tooltip shows the whole content too.</summary>
    Clip
}

/// <summary>Describes one grid column: the row field it reads, its caption, value kind and presentation options.</summary>
/// <param name="Key">The field key used to read and update values in a row.</param>
/// <param name="Header">The caption shown in the column header.</param>
/// <param name="Kind">The value kind the column holds, which drives sorting, filtering, alignment and formatting.</param>
public sealed record GridColumn(string Key, string Header, GridValueKind Kind)
{
    /// <summary>Creates an empty text column, for XAML and serializers that need a parameterless constructor.</summary>
    public GridColumn() : this(string.Empty, string.Empty, GridValueKind.Text) { }

    /// <summary>Gets the requested content alignment; <c>Auto</c> lets <see cref="EffectiveAlignment"/> choose by value kind.</summary>
    public GridColumnAlignment Alignment { get; init; }

    /// <summary>The alignment in effect: <see cref="Alignment"/>, or for <see cref="GridColumnAlignment.Auto"/> right for numbers, center for booleans and left otherwise.</summary>
    public GridColumnAlignment EffectiveAlignment => Alignment != GridColumnAlignment.Auto ? Alignment
        : Kind switch
        {
            GridValueKind.Number => GridColumnAlignment.Right,
            GridValueKind.Boolean => GridColumnAlignment.Center,
            _ => GridColumnAlignment.Left
        };

    /// <summary>Gets the column width in device-independent pixels. The default is 120.</summary>
    public double Width { get; init; } = 120;
    /// <summary>Gets whether the column is shown. Hidden columns stay in the layout and can be shown again.</summary>
    public bool IsVisible { get; init; } = true;
    /// <summary>Gets whether the grid search and the finder look at this column's text. The default is true.</summary>
    public bool IsSearchable { get; init; } = true;
    /// <summary>Gets whether the column chooser lists the column, so users can show or hide it. The default is true. A column that is not listed keeps the visibility its definition gives it, also when a layout is restored or the chooser is reset.</summary>
    public bool ShowInColumnChooser { get; init; } = true;
    /// <summary>Gets whether the finder also searches this column while it is hidden. The default is false; hidden columns are otherwise not searched.</summary>
    public bool SearchWhenHidden { get; init; }
    /// <summary>Gets an optional format for the total and group summaries of the column, other than Count. When null, the summaries use <see cref="DisplayFormat"/>.</summary>
    public string? SummaryFormat { get; init; }
    /// <summary>Gets whether total and group summaries show their operation name before the value (for example <c>Sum = 130</c>). The default is true; when false only the value is shown, for dense grids where the meaning is clear from the column.</summary>
    public bool ShowSummaryLabel { get; init; } = true;
    /// <summary>Gets whether the header shows its sort indicator and filter button only while the column is sorted or filtered. The default is false, which shows the idle sort indicator always and the filter button on hover. In a compact header the sort indicator is a small marker in the header corner, so the caption keeps its full width. Compact headers suit narrow numeric columns: clicking the header sorts instead of hitting the filter button, the filter stays available from the header context menu, and best fit leaves no room for either glyph.</summary>
    public bool CompactHeader { get; init; }
    /// <summary>Gets whether in-place editing is blocked for this column even when the grid is editable.</summary>
    public bool IsReadOnly { get; init; }
    /// <summary>Gets whether the column stays pinned at the leading edge while the grid scrolls horizontally.</summary>
    public bool IsFrozen { get; init; }
    /// <summary>Gets the optional band caption that groups this column with neighbouring columns under a shared header.</summary>
    public string? Band { get; init; }
    /// <summary>Gets the editor settings used to edit and format the column's values, or null for the default text editor.</summary>
    public EditorSettings? Editor { get; init; }
    /// <summary>Gets the display format taken from <see cref="Editor"/>, or null when no editor is set.</summary>
    public string? DisplayFormat => Editor?.DisplayFormat;
    /// <summary>
    /// Gets how the column's text is interpreted. The default is <see cref="GridTextFormat.Plain"/>.
    /// <see cref="GridTextFormat.Html"/> makes the WPF grid render text values as read-only HTML and use their plain
    /// text for display text, copy, sorting, filtering, searching and exports.
    /// </summary>
    public GridTextFormat TextFormat { get; init; }
    /// <summary>
    /// Gets whether plain text wraps at the column width and keeps its line breaks, so long or multi-line text grows
    /// the row as <see cref="Overflow"/> allows. The default is false: plain text shows one line and ends with an
    /// ellipsis when it does not fit. <see cref="GridTextFormat.Html"/> columns always wrap.
    /// </summary>
    public bool TextWrapping { get; init; }
    /// <summary>
    /// Gets how cells of an <see cref="GridTextFormat.Html"/> column, or of a <see cref="TextWrapping"/> column, show
    /// content taller than one line. The default, <see cref="GridCellOverflow.AutoHeight"/>, grows the row;
    /// <see cref="GridCellOverflow.Clip"/> keeps the standard row height and offers the whole content through a more
    /// button and the tooltip.
    /// </summary>
    public GridCellOverflow Overflow { get; init; }
    /// <summary>Gets the number format written to spreadsheet exports, or null to derive one from the value kind.</summary>
    public string? SpreadsheetFormat { get; init; }

    /// <summary>Formats a value for display in this column, using the editor settings when present.</summary>
    /// <param name="value">The cell value to format.</param>
    /// <param name="culture">The culture used for numbers and dates.</param>
    /// <returns>The display text; booleans without an editor show a check mark for true and an empty string otherwise.
    /// The value is formatted as it is for every <see cref="TextFormat"/>; the WPF grid converts HTML to plain text itself.</returns>
    public string Format(GridValue value, System.Globalization.CultureInfo culture)
    {
        if (Editor is { } editor)
        {
            var unwrapped = value.Kind switch
            {
                GridValueKind.Text => (object?)value.Text,
                GridValueKind.Number => value.Number,
                GridValueKind.Boolean => value.Boolean,
                GridValueKind.Date => value.Date,
                _ => null
            };
            return editor.Format(unwrapped);
        }
        return value.Kind == GridValueKind.Boolean ? value.Boolean == true ? "✓" : ""
            : value.Format(culture, Kind == GridValueKind.Date ? "dd MMM yyyy" : null);
    }
}
