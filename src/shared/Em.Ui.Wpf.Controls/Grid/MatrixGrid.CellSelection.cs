using System.Collections.Immutable;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Em.Controls.Grid;

namespace Em.Ui.Wpf.Controls;

public sealed partial class MatrixGrid
{
    private CellAddress? _cellAnchor;
    private CellAddress? _dragAnchor;
    private CellAddress? _dragTarget;
    private bool _dragUnselect;
    private int _selectionBatch;
    private bool _selectionPending;
    private ImmutableHashSet<RowKey> _publishedRows = [];
    private ImmutableList<CellBlock> _publishedBlocks = [];

    /// <summary>
    /// Occurs after the selected rows or, in <see cref="GridSelectionMode.Cell"/> mode, the selected cells change.
    /// Changes made between <see cref="BeginSelection"/> and <see cref="EndSelection"/> raise it once.
    /// </summary>
    public event EventHandler? SelectionChanged;

    /// <summary>
    /// Selects every cell from <paramref name="start"/> to <paramref name="end"/> and keeps the current selection. In
    /// <see cref="GridSelectionMode.Cell"/> mode the block covers the rows and columns between both cells in display
    /// order; in <see cref="GridSelectionMode.Multiple"/> mode the rows between both cells are added; in
    /// <see cref="GridSelectionMode.Single"/> mode only <paramref name="end"/> is selected. The focus moves to
    /// <paramref name="end"/>.
    /// </summary>
    /// <param name="start">The first corner of the block.</param>
    /// <param name="end">The opposite corner of the block.</param>
    public void SelectCells(CellAddress start, CellAddress end) => ChangeCells(start, end, unselect: false);

    /// <summary>
    /// Removes every cell from <paramref name="start"/> to <paramref name="end"/> from the selection. In
    /// <see cref="GridSelectionMode.Cell"/> mode only the cells of the block are removed; in the row modes the rows
    /// between both cells are removed.
    /// </summary>
    /// <param name="start">The first corner of the block.</param>
    /// <param name="end">The opposite corner of the block.</param>
    public void UnselectCells(CellAddress start, CellAddress end) => ChangeCells(start, end, unselect: true);

    /// <summary>Removes one cell from the selection; in the row modes its row is removed.</summary>
    /// <param name="address">The cell.</param>
    public void UnselectCell(CellAddress address) => ChangeCells(address, address, unselect: true);

    /// <summary>
    /// Selects every loaded data row, or every cell of the loaded data rows and visible columns in
    /// <see cref="GridSelectionMode.Cell"/> mode. Does nothing in <see cref="GridSelectionMode.Single"/> mode.
    /// The keyboard shortcut is Ctrl+A.
    /// </summary>
    public void SelectAll()
    {
        if (SelectionMode == GridSelectionMode.Single)
            return;
        var rows = DataRowKeys(0, VisibleRows.Count - 1);
        if (rows.Count == 0)
            return;
        if (SelectionMode == GridSelectionMode.Cell)
        {
            SetCellSelection([new CellBlock(rows, ColumnKeys(0, _displayColumns.Count - 1))], State.FocusedCell);
            return;
        }
        State = State with { SelectedRows = rows };
        PublishState();
    }

    /// <summary>Clears the selection and keeps the focused cell.</summary>
    public void UnselectAll()
    {
        if (State.SelectedRows.Count == 0 && State.CellBlocks.Count == 0)
            return;
        State = State with { SelectedRows = [], CellBlocks = [] };
        PublishState();
    }

    /// <summary>
    /// Returns the selected cells of the loaded rows and visible columns in display order, row by row. In
    /// <see cref="GridSelectionMode.Cell"/> mode these are the selected cells; in the row modes they are all visible
    /// cells of the selected rows.
    /// </summary>
    /// <returns>The selected cells; empty when nothing is selected.</returns>
    public IReadOnlyList<CellAddress> GetSelectedCells()
    {
        var cells = new List<CellAddress>();
        bool cellMode = SelectionMode == GridSelectionMode.Cell;
        foreach (var row in VisibleRows)
        {
            if (row.Group is not null || !State.SelectedRows.Contains(row.Key))
                continue;
            foreach (var column in _displayColumns)
            {
                var address = new CellAddress(row.Key, column.Key);
                if (!cellMode || State.IsCellSelected(address))
                    cells.Add(address);
            }
        }
        return cells;
    }

    /// <summary>Gets whether a cell is selected: in <see cref="GridSelectionMode.Cell"/> mode the cell itself, otherwise its row.</summary>
    /// <param name="address">The cell.</param>
    /// <returns>True when the cell is selected.</returns>
    public bool IsCellSelected(CellAddress address) => SelectionMode == GridSelectionMode.Cell
        ? State.IsCellSelected(address) : State.SelectedRows.Contains(address.Row);

    /// <summary>
    /// Holds selection updates, <see cref="SelectedItems"/> writes and <see cref="SelectionChanged"/> until the
    /// matching <see cref="EndSelection"/>. Calls can be nested.
    /// </summary>
    public void BeginSelection() => _selectionBatch++;

    /// <summary>Ends a <see cref="BeginSelection"/> block and applies the held selection updates once.</summary>
    public void EndSelection()
    {
        if (_selectionBatch == 0 || --_selectionBatch > 0 || !_selectionPending)
            return;
        _selectionPending = false;
        PublishState();
    }

    /// <summary>Raises <see cref="SelectionChanged"/> when the published selection differs from the last one.</summary>
    private void RaiseSelectionChanged()
    {
        if (ReferenceEquals(_publishedBlocks, State.CellBlocks) && _publishedRows.SetEquals(State.SelectedRows))
            return;
        _publishedBlocks = State.CellBlocks;
        _publishedRows = State.SelectedRows;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ChangeCells(CellAddress start, CellAddress end, bool unselect)
    {
        int first = FindRow(start.Row), last = FindRow(end.Row);
        int left = DisplayIndex(start.ColumnKey), right = DisplayIndex(end.ColumnKey);
        if (first < 0 || last < 0 || left < 0 || right < 0)
            return;
        if (SelectionMode == GridSelectionMode.Cell)
        {
            var block = new CellBlock(DataRowKeys(first, last), ColumnKeys(left, right), unselect);
            SetCellSelection(State.CellBlocks.Add(block), unselect ? State.FocusedCell : end);
            return;
        }
        if (SelectionMode == GridSelectionMode.Single)
        {
            if (unselect)
                State = State with { SelectedRows = State.SelectedRows.Except(DataRowKeys(first, last)) };
            else
            {
                SelectCell(end);
                return;
            }
        }
        else
        {
            var rows = DataRowKeys(first, last);
            State = unselect ? State with { SelectedRows = State.SelectedRows.Except(rows) }
                : State with { SelectedRows = State.SelectedRows.Union(rows), FocusedCell = end };
        }
        PublishState();
    }

    /// <summary>Applies a click, a Ctrl+click or a Shift+click to the cell selection.</summary>
    private void SelectCellBlock(CellAddress address, bool toggle, bool extendRange)
    {
        if (!IsDataRow(address.Row))
        {
            // Group rows take focus but no cells.
            State = State with { FocusedCell = address };
            PublishState();
            return;
        }

        var blocks = State.CellBlocks;
        if (extendRange && _cellAnchor is { } anchor && IsDataRow(anchor.Row) && Between(anchor, address) is { } range)
        {
            // Shift replaces the block that started at the anchor, so Shift+arrow grows and shrinks one block; Ctrl+Shift
            // keeps it and adds another.
            blocks = toggle || blocks.Count == 0 ? blocks.Add(range) : blocks.SetItem(blocks.Count - 1, range);
        }
        else if (toggle)
        {
            blocks = blocks.Add(Single(address, State.IsCellSelected(address)));
            _cellAnchor = address;
        }
        else
        {
            blocks = [Single(address, false)];
            _cellAnchor = address;
        }
        SetCellSelection(blocks, address);
    }

    /// <summary>Toggles the focused cell (Ctrl+Space).</summary>
    private bool ToggleFocusedCell()
    {
        if (State.FocusedCell is not { } focused || !IsDataRow(focused.Row))
            return false;
        SelectCellBlock(focused, toggle: true, extendRange: false);
        return true;
    }

    private void SetCellSelection(ImmutableList<CellBlock> blocks, CellAddress? focus)
    {
        State = State with { CellBlocks = blocks, SelectedRows = RowsWithSelectedCells(blocks), FocusedCell = focus };
        PublishState();
    }

    /// <summary>Returns the rows that hold at least one cell selected by the blocks.</summary>
    private static ImmutableHashSet<RowKey> RowsWithSelectedCells(ImmutableList<CellBlock> blocks)
    {
        if (blocks.Count == 0)
            return [];
        if (blocks.All(block => !block.Unselect))
            return blocks.Count == 1 ? blocks[0].Rows : blocks.SelectMany(block => block.Rows).ToImmutableHashSet();

        var probe = new GridState { CellBlocks = blocks };
        var rows = ImmutableHashSet.CreateBuilder<RowKey>();
        foreach (var block in blocks)
        {
            if (block.Unselect)
                continue;
            foreach (var row in block.Rows)
            {
                if (rows.Contains(row))
                    continue;
                foreach (var column in block.Columns)
                    if (probe.IsCellSelected(new CellAddress(row, column)))
                    {
                        rows.Add(row);
                        break;
                    }
            }
        }
        return rows.ToImmutable();
    }

    private void OnCellModeEntered()
    {
        // Rows selected before the switch become full-row blocks, so the selection the user sees is kept.
        var blocks = State.SelectedRows.Count > 0
            ? ImmutableList.Create(new CellBlock(State.SelectedRows, ColumnKeys(0, _displayColumns.Count - 1)))
            : [];
        _cellAnchor = State.FocusedCell;
        SetCellSelection(blocks, State.FocusedCell);
    }

    /// <summary>Selects whole rows in cell mode, as when the host writes <see cref="SelectedItems"/>.</summary>
    private void SelectRowsAsCells(ImmutableHashSet<RowKey> rows, CellAddress? focus) =>
        SetCellSelection(rows.Count == 0 ? [] : [new CellBlock(rows, ColumnKeys(0, _displayColumns.Count - 1))], focus);

    private CellBlock? Between(CellAddress from, CellAddress to)
    {
        int first = FindRow(from.Row), last = FindRow(to.Row);
        int left = DisplayIndex(from.ColumnKey), right = DisplayIndex(to.ColumnKey);
        if (first < 0 || last < 0 || left < 0 || right < 0)
            return null;
        return new CellBlock(DataRowKeys(first, last), ColumnKeys(left, right));
    }

    private static CellBlock Single(CellAddress address, bool unselect) =>
        new([address.Row], [address.ColumnKey], unselect);

    private ImmutableHashSet<RowKey> DataRowKeys(int from, int to)
    {
        if (VisibleRows.Count == 0)
            return [];
        int first = Math.Clamp(Math.Min(from, to), 0, VisibleRows.Count - 1);
        int last = Math.Clamp(Math.Max(from, to), 0, VisibleRows.Count - 1);
        var keys = ImmutableHashSet.CreateBuilder<RowKey>();
        for (int index = first; index <= last; index++)
            if (VisibleRows[index].Group is null)
                keys.Add(VisibleRows[index].Key);
        return keys.ToImmutable();
    }

    private ImmutableHashSet<string> ColumnKeys(int from, int to)
    {
        if (_displayColumns.Count == 0)
            return [];
        int first = Math.Clamp(Math.Min(from, to), 0, _displayColumns.Count - 1);
        int last = Math.Clamp(Math.Max(from, to), 0, _displayColumns.Count - 1);
        var keys = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        for (int index = first; index <= last; index++)
            keys.Add(_displayColumns[index].Key);
        return keys.ToImmutable();
    }

    private int DisplayIndex(string columnKey)
    {
        for (int index = 0; index < _displayColumns.Count; index++)
            if (_displayColumns[index].Key == columnKey)
                return index;
        return -1;
    }

    private bool IsDataRow(RowKey key)
    {
        int index = FindRow(key);
        return index >= 0 && VisibleRows[index].Group is null;
    }

    /// <summary>
    /// Copies the selected cells as tab-separated text. The text covers the rows and columns that hold a selected
    /// cell, in display order; cells inside that area that are not selected stay empty, so the layout pastes as is.
    /// </summary>
    private void CopySelectedCells(bool includeHeaders)
    {
        var cells = GetSelectedCells();
        if (cells.Count == 0 && State.FocusedCell is { } focused && IsDataRow(focused.Row))
            cells = [focused];
        if (cells.Count == 0)
            return;
        var selected = cells.ToHashSet();
        var columnKeys = cells.Select(cell => cell.ColumnKey).ToHashSet(StringComparer.Ordinal);
        var columns = _displayColumns.Where(column => columnKeys.Contains(column.Key)).ToArray();
        var rowKeys = cells.Select(cell => cell.Row).ToHashSet();
        var text = new StringBuilder();
        if (includeHeaders)
            text.AppendJoin('\t', columns.Select(column => column.Header)).AppendLine();
        foreach (var row in VisibleRows)
        {
            if (row.Group is not null || !rowKeys.Contains(row.Key))
                continue;
            text.AppendJoin('\t', columns.Select(column =>
                selected.Contains(new CellAddress(row.Key, column.Key)) ? Display(row, column) : string.Empty)).AppendLine();
        }
        SetClipboardText(text.ToString().TrimEnd('\r', '\n'));
    }

    /// <summary>Wires mouse drag selection on the row list; called once when the list is created.</summary>
    private void AttachCellDrag(ListBox list)
    {
        list.PreviewMouseMove += OnCellDragMove;
        list.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (_dragAnchor is not null)
                list.ReleaseMouseCapture();
        };
        list.LostMouseCapture += (_, _) => _dragAnchor = _dragTarget = null;
    }

    /// <summary>Starts a mouse drag from the selection anchor after a click on a data cell in cell mode.</summary>
    internal void BeginCellDrag()
    {
        if (SelectionMode != GridSelectionMode.Cell || _list is null || _cellAnchor is not { } anchor
            || State.CellBlocks.Count == 0)
            return;
        _dragAnchor = anchor;
        _dragTarget = State.FocusedCell;
        _dragUnselect = State.CellBlocks[^1].Unselect;
        _list.CaptureMouse();
    }

    private void OnCellDragMove(object sender, MouseEventArgs e)
    {
        if (_dragAnchor is not { } anchor || _list is not { } list)
            return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            list.ReleaseMouseCapture();
            return;
        }

        var point = e.GetPosition(list);
        if (_bodyScroll is { } scroll)
        {
            // Dragging past an edge scrolls one step per mouse move.
            if (point.Y < 0) scroll.LineUp();
            else if (point.Y > scroll.ViewportHeight) scroll.LineDown();
            if (point.X < 0) scroll.LineLeft();
            else if (point.X > scroll.ViewportWidth) scroll.LineRight();
        }
        if (CellAtListPoint(list, point) is not { } target || target == _dragTarget || Between(anchor, target) is not { } block)
            return;
        _dragTarget = target;
        if (State.CellBlocks.Count == 0)
            return;
        SetCellSelection(State.CellBlocks.SetItem(State.CellBlocks.Count - 1, block with { Unselect = _dragUnselect }),
            State.FocusedCell);
        e.Handled = true;
    }

    /// <summary>Finds the data cell under a point of the row list; points past an edge are moved onto the nearest row or column.</summary>
    private CellAddress? CellAtListPoint(ListBox list, Point point)
    {
        double width = _bodyScroll?.ViewportWidth ?? list.ActualWidth;
        double height = _bodyScroll?.ViewportHeight ?? list.ActualHeight;
        if (width <= 2 || height <= 2)
            return null;
        var probe = new Point(Math.Clamp(point.X, 1, width - 1), Math.Clamp(point.Y, 1, height - 1));
        DependencyObject? hit = list.InputHitTest(probe) as DependencyObject;
        while (hit is not null and not GridRowView)
            hit = hit is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
        if (hit is not GridRowView { Row: { Group: null } row } view)
            return null;
        var local = list.TranslatePoint(probe, view);
        return ColumnAt(local.X) is { } column ? new CellAddress(row.Key, column.Key) : null;
    }
}
