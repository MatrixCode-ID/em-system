using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using Em.Controls.Grid;
using Em.Controls.Grid.Data;
using Em.Controls.Html.Css;
using Em.Controls.Html.IO;
using Em.Controls.Html.Layout;
using Em.Controls.Html.Parsing;
using Em.Ui.Wpf.Controls;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixGrid
{
    /// <summary>The vertical padding above and below the content of an HTML cell.</summary>
    internal const double HtmlCellPaddingY = 8;
    // Created on first use: the font provider reads pack URIs, which are not registered while the type initializes.
    private static HtmlLayoutEngine HtmlEngine => field ??= new(WpfFontProvider.Instance);

    /// <summary>Identifies the <see cref="RowMaxHeight"/> dependency property.</summary>
    public static readonly DependencyProperty RowMaxHeightProperty = DependencyProperty.Register(
        nameof(RowMaxHeight), typeof(double), typeof(MatrixGrid),
        new PropertyMetadata(double.PositiveInfinity, (element, _) => ((MatrixGrid)element).InvalidateRowHeights()),
        value => value is double height && !double.IsNaN(height) && height >= RowHeight);

    /// <summary>
    /// Gets or sets the largest height a data row grows to when its <see cref="GridTextFormat.Html"/> cells need more
    /// room than one line. Content beyond it is clipped and shown in the cell tooltip. The default is unlimited; values
    /// below the standard row height of 36 are rejected.
    /// </summary>
    public double RowMaxHeight
    {
        get => (double)GetValue(RowMaxHeightProperty);
        set => SetValue(RowMaxHeightProperty, value);
    }

    // Raw HTML of in-memory rows: their values hold the plain text, so sorting, filtering, grouping, searching and
    // exports use it, and the cells render the HTML kept here.
    private Dictionary<CellAddress, string> _htmlSources = [];
    private HashSet<string> _htmlKeys = new(StringComparer.Ordinal);
    private readonly ConditionalWeakTable<string, HtmlCellLayout> _htmlLayouts = new();
    private (string Key, HtmlStyleResolver Styles, bool Dark)? _htmlStyles;

    private sealed record HtmlCellLayout(HtmlStyleResolver Styles, double Width, HtmlLayout Layout);

    private HashSet<string> HtmlColumnKeys(IEnumerable<GridColumn> columns) =>
        columns.Where(column => column.TextFormat == GridTextFormat.Html && !string.IsNullOrWhiteSpace(column.Key))
            .Select(column => column.Key).ToHashSet(StringComparer.Ordinal);

    private IEnumerable<GridColumn> CandidateColumns =>
        Columns.Count > 0 ? Columns : AutoGenerateColumns ? _generatedColumns : Array.Empty<GridColumn>();

    /// <summary>Replaces the values of HTML columns by their plain text and keeps the HTML for rendering.</summary>
    private GridRow[] ConvertHtmlRows(GridRow[] rows)
    {
        _htmlKeys = HtmlColumnKeys(CandidateColumns);
        _htmlSources = [];
        if (_htmlKeys.Count == 0)
            return rows;
        var converted = new GridRow[rows.Length];
        for (int index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            var values = row.Values;
            foreach (var key in _htmlKeys)
            {
                if (values.TryGetValue(key, out var value) && value.Kind == GridValueKind.Text && GridHtmlText.IsMarkup(value.Text))
                {
                    _htmlSources[new CellAddress(row.Key, key)] = value.Text!;
                    values = values.WithValue(key, GridValue.From(GridHtmlText.ToPlainText(value.Text)));
                }
            }
            converted[index] = ReferenceEquals(values, row.Values) ? row : row with { Values = values };
        }
        return converted;
    }

    /// <summary>Rebuilds the in-memory rows when the set of HTML columns changed after they were read.</summary>
    private void CheckHtmlColumns()
    {
        if (Provider is null && IsLoaded && (!HtmlColumnKeys(CandidateColumns).SetEquals(_htmlKeys) ||
                Columns.Any(column => column.Key.Contains('.', StringComparison.Ordinal) && !_nestedKeys.Contains(column.Key))))
            ScheduleRebuild();
    }

    /// <summary>Gets the HTML of a cell in an HTML column, or null for other columns and empty cells.</summary>
    internal string? HtmlFor(GridRow row, GridColumn column)
    {
        if (column.TextFormat != GridTextFormat.Html || row.Group is not null)
            return null;
        if (_htmlSources.TryGetValue(new CellAddress(row.Key, column.Key), out var html))
            return html;
        var value = row.Values.GetValueOrDefault(column.Key);
        return value.Kind == GridValueKind.Text && !string.IsNullOrEmpty(value.Text) ? value.Text : null;
    }

    internal string FormatCell(GridRow row, GridColumn column)
    {
        var value = row.Values.GetValueOrDefault(column.Key);
        if (column.TextFormat == GridTextFormat.Html && row.Group is null)
        {
            // In-memory HTML cells hold their plain text already; the kept HTML is converted, never the plain text.
            if (_htmlSources.TryGetValue(new CellAddress(row.Key, column.Key), out var html))
                return GridHtmlText.ToPlainText(html);
            if (Provider is not null && value.Kind == GridValueKind.Text)
                return GridHtmlText.ToPlainText(value.Text);
        }
        return column.Format(value, System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>Lays out an HTML cell at a content width, reusing the layout while the HTML, width and theme stay.</summary>
    internal HtmlLayout HtmlCellLayoutFor(string html, double width)
    {
        var styles = HtmlCellStyles();
        width = Math.Max(16, Math.Round(width));
        if (_htmlLayouts.TryGetValue(html, out var cached) && ReferenceEquals(cached.Styles, styles) && cached.Width == width)
            return cached.Layout;
        var document = HtmlParser.Parse(GridHtmlText.ToHtml(html));
        var layout = HtmlEngine.Layout(document, styles, width,
            new HtmlLayoutOptions { ContrastCorrection = _htmlStyles?.Dark == true });
        _htmlLayouts.AddOrUpdate(html, new HtmlCellLayout(styles, width, layout));
        return layout;
    }

    /// <summary>Lays out HTML for a tooltip: as wide as its longest line, up to a maximum width. Not cached.</summary>
    internal HtmlLayout HtmlToolTipLayout(string html, double maxWidth)
    {
        var styles = HtmlCellStyles();
        var document = HtmlParser.Parse(GridHtmlText.ToHtml(html));
        var (_, max) = HtmlEngine.MeasureIntrinsic(document, styles);
        double width = Math.Clamp(Math.Ceiling(max) + 1, 40, maxWidth);
        return HtmlEngine.Layout(document, styles, width, new HtmlLayoutOptions { ContrastCorrection = _htmlStyles?.Dark == true });
    }

    /// <summary>Gets the height a data row needs for its HTML cells, between the standard row height and <see cref="RowMaxHeight"/>.</summary>
    internal double DataRowHeight(GridRow row)
    {
        if (row.Group is not null)
            return RowHeight;
        double height = RowHeight;
        foreach (var column in _displayColumns)
        {
            var presentation = PresentationFor(column);
            if (column.Overflow == GridCellOverflow.Clip || presentation?.Template is not null)
                continue;
            if (presentation?.DisplayText is null && HtmlFor(row, column) is { } html)
            {
                var layout = HtmlCellLayoutFor(html, HtmlContentWidth(column));
                height = Math.Max(height, Math.Ceiling(HtmlContentHeight(layout) + 2 * HtmlCellPaddingY));
            }
            else if (column.TextWrapping && Display(row, column) is { Length: > 0 } text)
                height = Math.Max(height, Math.Ceiling(WrappedCellText(text, column, Brushes.Black).Height + 2 * HtmlCellPaddingY));
        }
        return Math.Min(height, RowMaxHeight);
    }

    /// <summary>Gets the height of what a layout draws: its lines and bordered or filled boxes, without the bottom
    /// margin of the last block, so a one-line paragraph fits the standard row.</summary>
    internal static double HtmlContentHeight(HtmlLayout layout)
    {
        double bottom = 0;
        foreach (var line in layout.Lines)
            bottom = Math.Max(bottom, line.Bounds.Bottom);
        foreach (var box in layout.Root.Descendants())
        {
            var border = box.Border;
            if (box.Element?.Name != "body" && (!box.Style.BackgroundColor.IsTransparent
                || border.Top.IsVisible || border.Bottom.IsVisible || border.Left.IsVisible || border.Right.IsVisible))
                bottom = Math.Max(bottom, box.Bounds.Bottom);
        }
        return bottom > 0 ? bottom : layout.Height;
    }

    /// <summary>Builds the text of a plain cell at the column's content width; it wraps unless the caller limits the
    /// line count.</summary>
    internal FormattedText WrappedCellText(string text, GridColumn column, Brush foreground) =>
        new(text, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
            GridRowView.CellFontSize, foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(1, WidthFor(column) - 2 * GridRowView.CellPadding),
            TextAlignment = TextAlignmentFor(column)
        };

    internal static double HtmlContentWidth(GridColumn column) => Math.Max(16, WidthFor(column) - 2 * GridRowView.CellPadding);

    private HtmlStyleResolver HtmlCellStyles()
    {
        CssColor Color(string role) => GetBrush(role) is SolidColorBrush brush
            ? new CssColor(brush.Color.R, brush.Color.G, brush.Color.B, brush.Color.A) : CssColor.Black;
        var text = Color("OnSurface");
        var canvas = Color("SurfaceContainerLowest");
        // The layout measures installed fonts only, so embedded (pack URI) families such as the bundled Roboto are skipped.
        var families = (FontFamily?.Source ?? string.Empty).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(name => !name.Contains("://", StringComparison.Ordinal) && !name.StartsWith('#')).Select(name => name.Replace("\"", string.Empty));
        string family = string.Join(", ", families.Append("Segoe UI").Distinct(StringComparer.OrdinalIgnoreCase).Select(name => $"\"{name}\""));
        string key = $"{text}|{canvas}|{family}";
        if (_htmlStyles is { } current && current.Key == key)
            return current.Styles;
        var colors = new HtmlBaseColors(text, canvas, Color("Primary"), Color("OutlineVariant"), Color("SurfaceContainerHigh"),
            Color("SecondaryContainer"), Color("OnSecondaryContainer"));
        string font = $"font-family: {family}, Arial, sans-serif; font-size: {GridRowView.CellFontSize}px";
        string css = HtmlBaseCss.Create(colors, font) + """

            p { margin-top: 0; margin-bottom: 4px }
            ul, ol { margin-top: 0; margin-bottom: 4px; padding-left: 24px }
            h1, h2, h3, h4, h5, h6 { margin-top: 0; margin-bottom: 4px }
            """;
        bool dark = GridTheme.IsDark(this);
        var styles = new HtmlStyleResolver(css, null, dark ? CssColorScheme.Dark : CssColorScheme.Light);
        _htmlStyles = (key, styles, dark);
        return styles;
    }

    /// <summary>Gets the popup that shows the whole content of a clipped HTML cell, while it is open.</summary>
    internal System.Windows.Controls.Primitives.Popup? HtmlPopup { get; private set; }

    /// <summary>Opens the whole content of a clipped HTML cell below the cell, scrolling when it is taller than 400 DIP.</summary>
    internal void ShowHtmlPopup(FrameworkElement target, Rect cell, string html)
    {
        HtmlPopup?.SetCurrentValue(System.Windows.Controls.Primitives.Popup.IsOpenProperty, false);
        var scroller = new System.Windows.Controls.ScrollViewer
        {
            Content = new HtmlCellToolTip(this, html, double.PositiveInfinity),
            MaxHeight = HtmlCellToolTip.MaxContentHeight + 24,
            VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Disabled,
            Focusable = true
        };
        var popup = new System.Windows.Controls.Primitives.Popup
        {
            Child = scroller, PlacementTarget = target, PlacementRectangle = cell,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, StaysOpen = false,
            AllowsTransparency = true
        };
        GridTheme.SetMode(scroller, GridTheme.GetMode(this));
        scroller.KeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape)
                return;
            popup.IsOpen = false;
            e.Handled = true;
        };
        popup.Opened += (_, _) => scroller.Focus();
        popup.Closed += (_, _) =>
        {
            if (ReferenceEquals(HtmlPopup, popup))
                HtmlPopup = null;
            Focus();
        };
        HtmlPopup = popup;
        popup.IsOpen = true;
    }

    private void InvalidateRowHeights()
    {
        foreach (var row in _realized.ToArray())
            row.Synchronize();
    }
}
