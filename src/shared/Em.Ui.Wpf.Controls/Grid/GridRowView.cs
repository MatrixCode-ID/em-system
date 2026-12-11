using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Em.Controls.Grid;
using Em.Controls.Grid.Data;
using Em.Controls.Grid.Menus;
using Em.Controls.Grid.Query;

namespace Em.Ui.Wpf.Controls;

internal sealed class GridRowView : Canvas
{
    public static readonly DependencyProperty OwnerProperty = DependencyProperty.Register(
        nameof(Owner), typeof(MatrixGrid), typeof(GridRowView),
        new PropertyMetadata(null, (element, _) => ((GridRowView)element).Synchronize()));

    internal const double CellPadding = 12;
    private string? _contextColumn;
    private readonly Dictionary<string, ContentPresenter> _cellTemplates = new(StringComparer.Ordinal);
    private ContentPresenter? _details;
    private Control? _editor;
    private string? _editorColumn;
    private double _dataHeight = MatrixGrid.StandardRowHeight;

    public GridRowView()
    {
        Height = MatrixGrid.StandardRowHeight;
        ClipToBounds = true;
        DataContextChanged += (_, _) => Synchronize();
        ToolTipOpening += OnCellToolTipOpening;
        Loaded += (_, _) => Synchronize();
        Unloaded += (_, _) => Owner?.OnRowUnloaded(this);
    }

    private void OnCellToolTipOpening(object sender, ToolTipEventArgs e)
    {
        if (Owner is not { } grid || Row is not { Group: null } row
            || grid.ColumnAt(Mouse.GetPosition(this).X) is not { } column)
        {
            e.Handled = true;
            return;
        }
        // A tooltip of the host wins; otherwise a clipped HTML or wrapped text cell shows its whole content rendered.
        object? content = grid.PresentationFor(column)?.ToolTip is { } tip
            ? tip(grid.CellInfo(row, column))
            : ClippedContent(grid, row, column) is { } html
                ? new HtmlCellToolTip(grid, html)
                : null;
        if (content is null)
        {
            e.Handled = true;
            return;
        }
        ToolTip = content;
    }

    /// <summary>Gets the whole content of a clipped cell as HTML: the HTML of an HTML cell, or the text of a
    /// <see cref="GridColumn.TextWrapping"/> cell as paragraphs; null when the cell shows all of its content.</summary>
    private string? ClippedContent(MatrixGrid grid, GridRow row, GridColumn column)
    {
        var presentation = grid.PresentationFor(column);
        if (presentation?.Template is not null)
            return null;
        if (presentation?.DisplayText is null && grid.HtmlFor(row, column) is { } html)
            return IsHtmlClipped(grid, column, html) ? html : null;
        return column.TextWrapping && grid.Display(row, column) is { Length: > 0 } text && IsTextClipped(grid, column, text)
            ? Em.Controls.Html.IO.HtmlPlainText.FromPlainText(text) : null;
    }

    private bool IsTextClipped(MatrixGrid grid, GridColumn column, string text) =>
        grid.WrappedCellText(text, column, System.Windows.Media.Brushes.Black).Height + MatrixGrid.HtmlCellPaddingY > _dataHeight - 1;

    private bool IsHtmlClipped(MatrixGrid grid, GridColumn column, string html)
    {
        double width = MatrixGrid.HtmlContentWidth(column);
        var layout = grid.HtmlCellLayoutFor(html, width);
        // Content taller than the row starts at the top padding, so it is clipped only when it passes the cell's bottom edge.
        return MatrixGrid.HtmlContentHeight(layout) + MatrixGrid.HtmlCellPaddingY > _dataHeight - 1 || layout.ExtentWidth > width + 1;
    }

    public MatrixGrid? Owner
    {
        get => (MatrixGrid?)GetValue(OwnerProperty);
        set => SetValue(OwnerProperty, value);
    }

    public GridRow? Row => DataContext as GridRow;

    public void Synchronize()
    {
        if (Owner is not { } grid || Row is not { } row)
        {
            ClearPresenters();
            return;
        }
        Width = grid.SurfaceWidth;
        _dataHeight = grid.DataRowHeight(row);
        Height = row.Group is { IsFooter: true } ? 34 : row.Group is not null ? 40 : _dataHeight;
        if (ContextMenu is null)
        {
            PreviewMouseRightButtonDown += (_, e) =>
            {
                _contextColumn = Owner?.ColumnAt(e.GetPosition(this).X)?.Key;
                // A right-click selects the row first, so selection-bound commands act on the row under the pointer.
                if (Row is { } clicked)
                    Owner?.SelectForMenu(clicked, _contextColumn);
            };
            grid.AttachGridMenu(this, () =>
            {
                var target = Row;
                return new MenuHit(target?.Group is { IsFooter: true } ? MenuRegion.GroupFooter :
                        target?.Group is not null ? MenuRegion.GroupRow : MenuRegion.RowCell,
                    target?.Group is { IsFooter: false } header ? header.ColumnKey : _contextColumn,
                    target?.Key.Value, target?.Group?.Level);
            });
        }
        // A placeholder makes WPF raise ToolTipOpening, where the cell under the pointer supplies the real tooltip.
        if (grid.HasCellToolTips)
            ToolTip ??= string.Empty;
        else
            ClearValue(ToolTipProperty);
        AutomationProperties.SetName(this, string.Join(", ", grid.RenderColumns().Select(entry => grid.Display(row, entry.Column))));
        grid.OnRowRebound(this);
        UpdatePresenters(grid, row);
        if (_editor is { } editor && _editorColumn is { } key && grid.GetColumn(key) is { } column)
            PositionEditor(editor, column);
        InvalidateVisual();
    }

    public void PlaceEditor(Control editor, GridColumn column)
    {
        if (!Children.Contains(editor))
            Children.Add(editor);
        _editor = editor;
        _editorColumn = column.Key;
        Panel.SetZIndex(editor, 3);
        editor.HorizontalContentAlignment = MatrixGrid.HorizontalAlignmentFor(column);
        PositionEditor(editor, column);
        if (Owner is { } grid && Row is { } row)
            UpdatePresenters(grid, row);
    }

    private void PositionEditor(Control editor, GridColumn column)
    {
        if (Owner is not { } grid)
            return;
        double left = grid.VisualColumnLeft(column);
        double width = MatrixGrid.WidthFor(column);
        if (editor is Em.Ui.Wpf.Controls.ValueEditor { PreferredWidth: > 0 } preferred && preferred.PreferredWidth > width)
        {
            // Widen the editor over the neighbouring cells instead of clipping its content. Keep it inside the row.
            width = preferred.PreferredWidth;
            left = Math.Max(0, Math.Min(left, grid.SurfaceWidth - width));
        }
        SetLeft(editor, left);
        SetTop(editor, 0);
        editor.Width = width;
        editor.Height = _dataHeight;
        editor.MinHeight = 0;
        ClipBehindFrozen(editor, grid, column, left, editor.Width);
    }

    public void RemoveEditor(Control editor)
    {
        Children.Remove(editor);
        _editor = null;
        _editorColumn = null;
        if (Owner is { } grid && Row is { } row)
            UpdatePresenters(grid, row);
    }

    private void UpdatePresenters(MatrixGrid grid, GridRow row)
    {
        if (row.Group is not null)
        {
            ClearPresenters();
            return;
        }

        var needed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (column, left, width) in grid.RenderColumns())
        {
            if (_editorColumn == column.Key || grid.PresentationFor(column)?.Template is not { } template)
                continue;
            needed.Add(column.Key);
            if (!_cellTemplates.TryGetValue(column.Key, out var presenter))
            {
                presenter = new ContentPresenter { IsHitTestVisible = false, Focusable = false };
                _cellTemplates.Add(column.Key, presenter);
                Children.Add(presenter);
            }
            presenter.ContentTemplate = template;
            presenter.Content = grid.CellInfo(row, column);
            presenter.Width = width;
            presenter.Height = _dataHeight;
            SetLeft(presenter, left);
            Panel.SetZIndex(presenter, column.IsFrozen ? 2 : 1);
            ClipBehindFrozen(presenter, grid, column, left, width);
        }
        foreach (var key in _cellTemplates.Keys.Where(key => !needed.Contains(key)).ToArray())
        {
            Children.Remove(_cellTemplates[key]);
            _cellTemplates.Remove(key);
        }

        if (grid.RowDetailsTemplate is { } details && grid.IsRowDetailsOpen(row.Key))
        {
            if (_details is null)
            {
                _details = new ContentPresenter();
                Children.Add(_details);
            }
            SetTop(_details, _dataHeight);
            _details.ContentTemplate = details;
            _details.Content = row;
            _details.Width = Math.Max(0, grid.ViewportWidth - 24);
            _details.Height = grid.RowDetailsHeight;
            SetLeft(_details, grid.ViewportLeft + 12);
            Height = _dataHeight + grid.RowDetailsHeight;
        }
        else
            ClearDetails();
    }

    private void ClearPresenters()
    {
        foreach (var presenter in _cellTemplates.Values)
            Children.Remove(presenter);
        _cellTemplates.Clear();
        ClearDetails();
    }

    private void ClearDetails()
    {
        if (_details is null)
            return;
        Children.Remove(_details);
        _details = null;
    }

    private void ClipBehindFrozen(FrameworkElement element, MatrixGrid grid, GridColumn column, double left, double width)
    {
        double covered = column.IsFrozen ? 0 : Math.Clamp(grid.ViewportLeft + grid.FrozenViewportWidth - left, 0, width);
        element.Clip = covered > 0
            ? new RectangleGeometry(new Rect(covered, 0, width - covered, _dataHeight))
            : null;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (Owner is not { } grid || Row is not { } row)
            return;

        if (row.Group is { } group)
        {
            DrawGroup(drawing, grid, row, group);
            return;
        }

        // In cell mode the row keeps its plain surface and each selected cell is filled on its own.
        bool cellMode = grid.SelectionMode == GridSelectionMode.Cell;
        bool selected = !cellMode && grid.State.SelectedRows.Contains(row.Key);
        double total = Math.Max(ActualWidth, grid.ViewportWidth);
        double rowHeight = _dataHeight;
        var bounds = new Rect(0, 0, total, rowHeight);
        drawing.DrawRectangle(Brush(selected ? "SecondaryContainer" : "SurfaceContainerLowest"), null, bounds);
        if (IsMouseOver)
            drawing.DrawRectangle(Brush("StateHover"), null, bounds);
        if (selected)
            drawing.DrawRectangle(Brush("Primary"), null, new Rect(grid.ViewportLeft, 0, 4, rowHeight));


        foreach (var (column, left, width) in grid.RenderColumns())
            DrawCell(drawing, grid, row, column, left, width,
                cellMode ? grid.State.IsCellSelected(new CellAddress(row.Key, column.Key)) : selected);
        if (ActualHeight > rowHeight)
            drawing.DrawRectangle(Brush("SurfaceContainerLow"), null, new Rect(0, rowHeight, total, ActualHeight - rowHeight));
        double line = grid.GridLineThickness;
        if (grid.GridLines.HasFlag(GridLines.Vertical))
            DrawColumnLines(drawing, grid, rowHeight, line);
        if (grid.GridLines.HasFlag(GridLines.Horizontal))
            drawing.DrawRectangle(Brush("OutlineVariant"), null, new Rect(0, rowHeight - line, total, line));
    }

    /// <summary>Draws the line after every visible column of a data row. Scrolled columns are drawn first and skip
    /// the area covered by frozen columns, so a frozen column never shows a line from a column behind it.</summary>
    private void DrawColumnLines(DrawingContext drawing, MatrixGrid grid, double rowHeight, double line)
    {
        var brush = Brush("OutlineVariant");
        double frozenRight = grid.ViewportLeft + grid.FrozenViewportWidth;
        var columns = grid.RenderColumns().ToArray();
        foreach (var (column, left, width) in columns.Where(item => !item.Column.IsFrozen))
        {
            double x = left + width - line;
            if (x >= frozenRight)
                drawing.DrawRectangle(brush, null, new Rect(x, 0, line, rowHeight));
        }
        foreach (var (column, left, width) in columns.Where(item => item.Column.IsFrozen))
            drawing.DrawRectangle(brush, null, new Rect(left + width - line, 0, line, rowHeight));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var point = e.GetPosition(this);
        if (Owner is not { } grid || Row is not { } row || (row.Group is null && point.Y >= _dataHeight) ||
            grid.ColumnAt(point.X) is not { } column)
            return;
        if (TryOpenMore(point))
        {
            e.Handled = true;
            return;
        }
        grid.Focus();
        grid.SelectCell(new CellAddress(row.Key, column.Key),
            (Keyboard.Modifiers & ModifierKeys.Control) != 0, (Keyboard.Modifiers & ModifierKeys.Shift) != 0);
        if (row.Group is { IsFooter: false } group)
            grid.ToggleGroup(group);
        else if (e.ClickCount == 2 && !grid.BeginEdit())
            grid.ActivateRow(row);
        else if (e.ClickCount == 1)
            grid.BeginCellDrag();
        e.Handled = true;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    private void DrawCell(DrawingContext drawing, MatrixGrid grid, GridRow row, GridColumn column,
        double x, double width, bool selected)
    {
        double rowHeight = _dataHeight;
        var cell = new Rect(x, 0, width, rowHeight);
        var presentation = grid.PresentationFor(column);
        bool cellMode = grid.SelectionMode == GridSelectionMode.Cell;
        if (column.IsFrozen)
        {
            drawing.DrawRectangle(Brush(selected ? "SecondaryContainer" : "SurfaceContainerLowest"), null, cell);
            if (IsMouseOver)
                drawing.DrawRectangle(Brush("StateHover"), null, cell);
            if (selected && !cellMode && x <= grid.ViewportLeft)
                drawing.DrawRectangle(Brush("Primary"), null, new Rect(x, 0, 4, rowHeight));
        }
        else if (selected && cellMode)
            drawing.DrawRectangle(Brush("SecondaryContainer"), null, cell);
        GridCellInfo? info = presentation is { Background: not null } or { Foreground: not null } or { Opacity: not null } or { Strikethrough: not null }
            ? grid.CellInfo(row, column) : null;
        double opacity = info is not null && presentation?.Opacity is { } fade ? Math.Clamp(fade(info), 0, 1) : 1;
        if (opacity < 1)
            drawing.PushOpacity(opacity);
        try
        {
            DrawCellContent(drawing, grid, row, column, x, width, selected, presentation, info, cell);
        }
        finally
        {
            if (opacity < 1)
                drawing.Pop();
        }
    }

    private void DrawCellContent(DrawingContext drawing, MatrixGrid grid, GridRow row, GridColumn column,
        double x, double width, bool selected, GridCellPresentation? presentation, GridCellInfo? info, Rect cell)
    {
        double rowHeight = _dataHeight;
        if (!selected && info is not null && presentation?.Background?.Invoke(info) is { } background)
            drawing.DrawRectangle(background, null, cell);

        var address = new CellAddress(row.Key, column.Key);
        if (grid.State.FocusedCell == address)
            drawing.DrawRectangle(null, new Pen(Brush("Primary"), 2), new Rect(x + 1, 1, width - 2, rowHeight - 2));
        bool activeMatch = grid.IsActiveMatch(address);
        if (grid.EditingCell == address || presentation?.Template is not null)
        {
            if (activeMatch)
                drawing.DrawRectangle(null, new Pen(Brush("Primary"), 2), new Rect(x + 2, 2, width - 4, rowHeight - 4));
            return;
        }

        if (presentation?.DisplayText is null && grid.HtmlFor(row, column) is { } html)
        {
            DrawHtmlCell(drawing, grid, row, column, html, x, width, activeMatch);
            return;
        }

        var value = grid.Display(row, column);
        if (string.IsNullOrEmpty(value))
            return;
        var foreground = !selected && info is not null && presentation?.Foreground?.Invoke(info) is { } custom
            ? custom : Brush(selected ? "OnSecondaryContainer" : "OnSurface");
        var text = grid.WrappedCellText(value, column, foreground);
        text.Trimming = TextTrimming.CharacterEllipsis;
        double y;
        bool clipped = false;
        if (column.TextWrapping)
        {
            // Wrapped text shows the whole lines that fit; the rest ends with an ellipsis and opens from the more button.
            double padding = MatrixGrid.HtmlCellPaddingY;
            if (text.Height + 2 * padding <= rowHeight)
                y = (rowHeight - text.Height) / 2;
            else
            {
                y = padding;
                clipped = text.Height + padding > rowHeight - 1;
                if (clipped)
                    text.MaxTextHeight = Math.Max(rowHeight - padding - 1, (Owner?.CellFontSize ?? 14) * 1.4);
            }
        }
        else
        {
            // One line with an ellipsis, as a standard cell; wrapping would cut lines at the row edges.
            text.MaxLineCount = 1;
            y = (rowHeight - text.Height) / 2;
        }
        if (info is not null && presentation?.Strikethrough?.Invoke(info) == true)
            text.SetTextDecorations(TextDecorations.Strikethrough);
        var origin = new Point(x + CellPadding, y);
        var outline = activeMatch ? new Pen(Brush("Primary"), 2) : null;
        foreach (var (start, length) in grid.HighlightSpans(row.Key, column.Key, value))
        {
            if (text.BuildHighlightGeometry(origin, start, length) is not { } geometry)
                continue;
            drawing.DrawGeometry(Brush(activeMatch ? "PrimaryContainer" : "TertiaryContainer"), outline, geometry);
            text.SetForegroundBrush(Brush(activeMatch ? "OnPrimaryContainer" : "OnTertiaryContainer"), start, length);
        }
        drawing.DrawText(text, origin);
        if (clipped && MoreButton(x, width) is { } more)
            DrawMoreButton(drawing, grid, more);
    }

    private void DrawHtmlCell(DrawingContext drawing, MatrixGrid grid, GridRow row, GridColumn column, string html,
        double x, double width, bool activeMatch)
    {
        double rowHeight = _dataHeight;
        var layout = grid.HtmlCellLayoutFor(html, MatrixGrid.HtmlContentWidth(column));
        double padding = MatrixGrid.HtmlCellPaddingY;
        double content = MatrixGrid.HtmlContentHeight(layout);
        double top = content + 2 * padding <= rowHeight ? (rowHeight - content) / 2 : padding;
        var inner = new Rect(x + 1, 1, Math.Max(0, width - 2), Math.Max(0, rowHeight - 2));
        drawing.PushClip(new RectangleGeometry(inner));
        try
        {
            // HTML keeps its own colours, so finder matches tint the cell instead of individual characters.
            if (grid.HighlightSpans(row.Key, column.Key, grid.Display(row, column)).Any())
            {
                drawing.PushOpacity(0.6);
                drawing.DrawRectangle(Brush(activeMatch ? "PrimaryContainer" : "TertiaryContainer"), null, inner);
                drawing.Pop();
            }
            // Content taller than the cell shows whole lines only; a half-cut line would look like a rendering fault.
            // The rest stays available through the more button and the tooltip.
            var visible = inner;
            if (top + content > inner.Bottom)
            {
                double bottom = 0;
                foreach (var line in layout.Lines)
                    if (top + line.Bounds.Bottom <= inner.Bottom)
                        bottom = Math.Max(bottom, top + line.Bounds.Bottom);
                if (bottom > inner.Top)
                    visible = new Rect(inner.X, inner.Y, inner.Width, Math.Min(inner.Height, bottom + 1 - inner.Y));
            }
            drawing.PushClip(new RectangleGeometry(visible));
            drawing.PushTransform(new TranslateTransform(x + CellPadding, top));
            new Em.Ui.Wpf.Controls.HtmlPainter(Brush).DrawBox(drawing, layout.Root);
            drawing.Pop();
            drawing.Pop();
        }
        finally
        {
            drawing.Pop();
        }
        if (IsHtmlClipped(grid, column, html) && MoreButton(x, width) is { } more)
            DrawMoreButton(drawing, grid, more);
        if (activeMatch)
            drawing.DrawRectangle(null, new Pen(Brush("Primary"), 2), new Rect(x + 2, 2, width - 4, rowHeight - 4));
    }

    /// <summary>Draws the more button (⋯) that opens the whole content of a clipped cell: a
    /// <see cref="GridCellOverflow.Clip"/> cell, or an auto-height cell cut by <see cref="MatrixGrid.RowMaxHeight"/>.</summary>
    private void DrawMoreButton(DrawingContext drawing, MatrixGrid grid, Rect more)
    {
        drawing.DrawRoundedRectangle(Brush("SurfaceContainerHigh"), new Pen(Brush("OutlineVariant"), 1), more, 4, 4);
        var dots = new FormattedText("⋯", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(grid.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), 14,
            Brush("OnSurfaceVariant"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawing.DrawText(dots, new Point(more.X + (more.Width - dots.Width) / 2, more.Y + (more.Height - dots.Height) / 2));
    }

    /// <summary>Gets where the more button of a clipped cell sits, or null when the cell is too narrow for it.</summary>
    private Rect? MoreButton(double x, double width) =>
        width >= 48 ? new Rect(x + width - 30, (Math.Min(_dataHeight, Owner?.RowHeight ?? MatrixGrid.StandardRowHeight) - 22) / 2, 24, 22) : null;

    /// <summary>Opens the whole content of the clipped cell under a point when the point is on its more button.</summary>
    internal bool TryOpenMore(Point point)
    {
        if (Owner is not { } grid || Row is not { Group: null } row || grid.ColumnAt(point.X) is not { } column
            || ClippedContent(grid, row, column) is not { } html)
            return false;
        double left = grid.VisualColumnLeft(column), width = MatrixGrid.WidthFor(column);
        if (MoreButton(left, width) is not { } more || !more.Contains(point))
            return false;
        grid.SelectCell(new CellAddress(row.Key, column.Key));
        grid.ShowHtmlPopup(this, new Rect(left, 0, width, _dataHeight), html);
        return true;
    }

    private void DrawGroup(DrawingContext drawing, MatrixGrid grid, GridRow row, GroupRowInfo group)
    {
        drawing.DrawRectangle(Brush("SurfaceContainerLow"), null, new Rect(0, 0, ActualWidth, ActualHeight));
        if (grid.State.FocusedCell?.Row == row.Key)
            drawing.DrawRectangle(null, new Pen(Brush("Primary"), 2), new Rect(1, 1, Math.Max(1, ActualWidth - 2), ActualHeight - 2));
        drawing.DrawRectangle(Brush("OutlineVariant"), null, new Rect(0, ActualHeight - 1, ActualWidth, 1));
        if (group.IsFooter)
        {
            foreach (var (column, left, width) in grid.RenderColumns())
            {
                if (column.IsFrozen)
                    drawing.DrawRectangle(Brush("SurfaceContainerLow"), null, new Rect(left, 0, width, ActualHeight - 1));
                DrawLabel(grid.SummaryText(row.Summaries, column, SummaryScope.Group), left + CellPadding, width - 2 * CellPadding);
            }
        }
        else
        {
            var header = grid.GetColumn(group.ColumnKey)?.Header ?? group.ColumnKey;
            var value = group.Value.Kind == GridValueKind.Null ? "(Blank)" : group.Value.ToString();
            double left = grid.ViewportLeft + 8 + group.Level * 24;
            DrawLabel($"{(group.IsExpanded ? "▾" : "▸")}  {header}: {value}  ({group.Count:N0})", left,
                Math.Max(1, grid.ViewportWidth - 16 - group.Level * 24));
        }

        void DrawLabel(string label, double x, double width)
        {
            if (string.IsNullOrEmpty(label))
                return;
            var text = new FormattedText(label, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(grid.FontFamily, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal),
                group.IsFooter ? 12 : 14, Brush("OnSurface"), VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(1, width), Trimming = TextTrimming.CharacterEllipsis };
            drawing.DrawText(text, new Point(x, (ActualHeight - text.Height) / 2));
        }
    }

    private Brush Brush(string role) => Owner?.GetBrush(role)
        ?? System.Windows.Media.Brushes.Transparent;
}
