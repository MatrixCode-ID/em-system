using System.Globalization;
using Em.Editing;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Editing;

public sealed partial class HtmlSession
{
    /// <summary>The style written on new tables.</summary>
    public const string NewTableStyle = "border-collapse:collapse;width:100%";

    /// <summary>The style written on the cells of new tables.</summary>
    public const string NewCellStyle = "border:1px solid #999999;padding:4px";

    private sealed record TableCell(HtmlElement Cell, int Row, int Col, int RowSpan, int ColSpan);

    private sealed class TableMap
    {
        public HtmlElement Table = null!;
        public List<HtmlElement> Rows = [];
        public List<TableCell> Cells = [];
        public int Columns;
        public TableCell? At(int row, int col) =>
            Cells.FirstOrDefault(c => row >= c.Row && row < c.Row + c.RowSpan && col >= c.Col && col < c.Col + c.ColSpan);
        public TableCell Of(HtmlElement cell) => Cells.First(c => c.Cell == cell);
    }

    private static int Span(HtmlElement cell, string name) =>
        int.TryParse(cell.GetAttribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v > 1 ? v : 1;

    private static TableMap Map(HtmlElement table)
    {
        var map = new TableMap { Table = table };
        map.Rows = table.Elements().Where(e => e.Name == "tr" && HtmlTree.Ancestor(e.Parent!, x => x.Name == "table") == table).ToList();
        var occupied = new HashSet<(int, int)>();
        for (int r = 0; r < map.Rows.Count; r++)
        {
            int c = 0;
            foreach (var cell in map.Rows[r].Children.OfType<HtmlElement>().Where(e => e.Name is "td" or "th"))
            {
                while (occupied.Contains((r, c))) c++;
                int cs = Span(cell, "colspan"), rs = Math.Min(Span(cell, "rowspan"), map.Rows.Count - r);
                map.Cells.Add(new TableCell(cell, r, c, rs, cs));
                for (int dr = 0; dr < rs; dr++)
                    for (int dc = 0; dc < cs; dc++)
                        occupied.Add((r + dr, c + dc));
                c += cs;
                map.Columns = Math.Max(map.Columns, c);
            }
        }
        return map;
    }

    private HtmlElement? CurrentCell(HtmlPosition? at = null) =>
        HtmlTree.Ancestor(HtmlTree.Normalize(at ?? _selection.Focus).Node, e => e.Name is "td" or "th");

    private static HtmlElement NewCell(HtmlElement? like, string name = "td")
    {
        var cell = new HtmlElement(like?.Name ?? name);
        if (like is not null)
            foreach (var a in like.Attributes.Where(a => a.Name is "style" or "class"))
                cell.SetAttribute(a.Name, a.Value);
        return cell;
    }

    private static void InsertCellAt(HtmlElement row, TableMap map, int rowIndex, int col, HtmlElement cell)
    {
        var after = map.Cells.Where(c => c.Row == rowIndex && c.Col >= col).OrderBy(c => c.Col).FirstOrDefault();
        if (after is null) row.Append(cell);
        else row.Insert(after.Cell.Index, cell);
    }

    private CommandResult TableEdit(string commandId, Func<HtmlElement, TableMap, CommandResult> edit) => Mutate(commandId, () =>
    {
        var cell = CurrentCell();
        if (cell is null) return CommandResult.Rejected("Place the caret in a table first.");
        var table = HtmlTree.Ancestor(cell, e => e.Name == "table")!;
        return edit(cell, Map(table));
    });

    /// <summary>Inserts an empty table at the caret and puts the caret in its first cell.</summary>
    /// <param name="rows">The number of rows, 1 to 100.</param>
    /// <param name="columns">The number of columns, 1 to 30.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertTable(int rows, int columns)
    {
        if (rows is < 1 or > 100 || columns is < 1 or > 30) return CommandResult.Rejected("The table size is out of range.");
        return Mutate(HtmlCommands.InsertTable, () =>
        {
            DeleteSelectionCore();
            var table = new HtmlElement("table");
            table.SetAttribute("style", NewTableStyle);
            var body = table.Append(new HtmlElement("tbody"));
            for (int r = 0; r < rows; r++)
            {
                var tr = body.Append(new HtmlElement("tr"));
                for (int c = 0; c < columns; c++)
                    tr.Append(new HtmlElement("td")).SetAttribute("style", NewCellStyle);
            }
            var holder = new HtmlElement("body");
            holder.Append(table);
            InsertFragment(holder);
            if (table.NextSibling is null && table.Parent is { } parent && parent.Name is "body" or "blockquote" or "div")
                parent.Insert(table.Index + 1, new HtmlElement("p"));
            SetCaret(new HtmlPosition(table.Elements().First(e => e.Name == "td"), 0));
            return CommandResult.Success;
        });
    }

    /// <summary>Inserts a row above or below the current row. Cells that span across the new row grow instead.</summary>
    /// <param name="below">True to insert below.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertRow(bool below) => TableEdit(below ? HtmlCommands.InsertRowBelow : HtmlCommands.InsertRowAbove, (cell, map) =>
    {
        var newRow = InsertRowCore(cell, map, below);
        var first = newRow.Children.OfType<HtmlElement>().FirstOrDefault();
        if (first is not null) SetCaret(new HtmlPosition(first, 0));
        return CommandResult.Success;
    });

    private static HtmlElement InsertRowCore(HtmlElement cell, TableMap map, bool below)
    {
        var current = map.Of(cell);
        int r = below ? current.Row + current.RowSpan - 1 : current.Row;
        var row = map.Rows[r];
        var newRow = row.CloneShallow(false);
        int boundary = below ? r + 1 : r; // the new row goes before this row index
        for (int col = 0; col < map.Columns;)
        {
            var c = map.At(r, col);
            if (c is null) { col++; continue; }
            bool spansAcross = c.Row < boundary && c.Row + c.RowSpan > boundary;
            if (spansAcross)
            {
                if (col == c.Col) c.Cell.SetAttribute("rowspan", (c.RowSpan + 1).ToString(CultureInfo.InvariantCulture));
            }
            else if (col == c.Col)
            {
                var nc = NewCell(c.Cell);
                if (c.ColSpan > 1) nc.SetAttribute("colspan", c.ColSpan.ToString(CultureInfo.InvariantCulture));
                newRow.Append(nc);
            }
            col = c.Col + c.ColSpan;
        }
        row.Parent!.Insert(below ? row.Index + 1 : row.Index, newRow);
        return newRow;
    }

    /// <summary>Enter in a cell: an empty last row leaves the table, any other row gets a new row below it.</summary>
    private void EnterInCell(HtmlElement cell)
    {
        var table = HtmlTree.Ancestor(cell, e => e.Name == "table")!;
        var map = Map(table);
        var current = map.Of(cell);
        int last = map.Rows.Count - 1;
        bool inLastRow = current.Row + current.RowSpan - 1 == last;
        bool lastRowEmpty = map.Cells.All(c => c.Row + c.RowSpan - 1 < last || c.Row == last && c.RowSpan == 1 && IsEmptyBlock(c.Cell));
        if (inLastRow && map.Rows.Count > 1 && lastRowEmpty)
        {
            map.Rows[last].Remove();
            var parent = table.Parent!;
            int index = table.Index + 1;
            if (Neighbour(table, true) is HtmlElement next && HtmlTree.IsTextBlock(next) && !IsLeavableBlock(next))
                SetCaret(FirstCaretIn(next));
            else
            {
                var p = new HtmlElement("p");
                parent.Insert(index, p);
                SetCaret(new HtmlPosition(p, 0));
            }
            return;
        }
        var newRow = InsertRowCore(cell, map, true);
        var after = Map(table);
        int rowIndex = after.Rows.IndexOf(newRow);
        var target = after.At(rowIndex, current.Col);
        var caretCell = target is not null && target.Row == rowIndex ? target.Cell : newRow.Children.OfType<HtmlElement>().FirstOrDefault();
        if (caretCell is not null) SetCaret(new HtmlPosition(caretCell, 0));
    }

    /// <summary>Gets the nearest sibling on one side, skipping whitespace-only text; null when there is none.</summary>
    private static HtmlNode? Neighbour(HtmlNode node, bool after)
    {
        var parent = node.Parent;
        if (parent is null) return null;
        for (int i = node.Index + (after ? 1 : -1); i >= 0 && i < parent.Children.Count; i += after ? 1 : -1)
        {
            var n = parent.Children[i];
            if (n is HtmlText t && string.IsNullOrWhiteSpace(t.Text)) continue;
            return n;
        }
        return null;
    }

    /// <summary>Whether an element is a table or a quote: a container the caret can be trapped in when nothing follows or
    /// precedes it.</summary>
    internal static bool IsLeavableBlock(HtmlElement e) => e.Name is "table" or "blockquote";

    /// <summary>Whether the caret has no place on one side of a table or quote: nothing is there, or only another table or
    /// quote.</summary>
    internal static bool IsClosedSide(HtmlElement container, bool after) =>
        Neighbour(container, after) is not { } n || n is HtmlElement e && IsLeavableBlock(e);

    /// <summary>Moves the caret out of the innermost table or quote at the caret that has nothing on that side, into a new
    /// empty paragraph after or before it. It is meant for a table or quote that is the last or first element, or that
    /// touches another one, where no caret position exists outside it. The paragraph is a normal, undoable change.</summary>
    /// <param name="after">True to leave below the block, false to leave above it.</param>
    /// <returns>The result; rejected when the caret is not in a table or quote that is closed on that side, or when the
    /// content is read-only.</returns>
    public CommandResult LeaveBlock(bool after)
    {
        var node = HtmlTree.Normalize(_selection.Focus).Node;
        var container = node.Ancestors().FirstOrDefault(a => IsLeavableBlock(a) && IsClosedSide(a, after));
        return container is null ? CommandResult.Rejected("The caret is not in a table or quote that can be left on that side.")
            : LeaveBlock(container, after);
    }

    /// <summary>Starts a new empty paragraph beside a given table or quote that contains the caret.</summary>
    internal CommandResult LeaveBlock(HtmlElement container, bool after)
    {
        if (!IsLeavableBlock(container) || !IsClosedSide(container, after))
            return CommandResult.Rejected("The block already has content on that side.");
        return Mutate(HtmlCommands.Paste, () =>
        {
            var p = new HtmlElement("p");
            container.Parent!.Insert(after ? container.Index + 1 : container.Index, p);
            SetCaret(new HtmlPosition(p, 0));
            return CommandResult.Success;
        });
    }

    /// <summary>Inserts a column left or right of the current cell. Cells that span across the new column grow instead.</summary>
    /// <param name="right">True to insert on the right.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertColumn(bool right) => TableEdit(right ? HtmlCommands.InsertColumnRight : HtmlCommands.InsertColumnLeft, (cell, map) =>
    {
        var current = map.Of(cell);
        int boundary = right ? current.Col + current.ColSpan : current.Col;
        HtmlElement? caretCell = null;
        for (int r = 0; r < map.Rows.Count; r++)
        {
            var spanning = map.Cells.FirstOrDefault(c => c.Col < boundary && c.Col + c.ColSpan > boundary && r >= c.Row && r < c.Row + c.RowSpan);
            if (spanning is not null)
            {
                if (spanning.Row == r) spanning.Cell.SetAttribute("colspan", (spanning.ColSpan + 1).ToString(CultureInfo.InvariantCulture));
                continue;
            }
            var neighbour = map.At(r, right ? boundary - 1 : boundary) ?? map.At(r, Math.Max(0, boundary - 1));
            var nc = NewCell(neighbour?.Cell, neighbour?.Cell.Name ?? "td");
            InsertCellAt(map.Rows[r], map, r, boundary, nc);
            if (r == current.Row) caretCell = nc;
        }
        if (caretCell is not null) SetCaret(new HtmlPosition(caretCell, 0));
        return CommandResult.Success;
    });

    /// <summary>Deletes the current row. Deleting the last row deletes the table.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteRow() => TableEdit(HtmlCommands.DeleteRow, (cell, map) =>
    {
        int r = map.Of(cell).Row;
        if (map.Rows.Count == 1) return RemoveTable(map.Table);
        foreach (var c in map.Cells.Where(c => c.RowSpan > 1 && r >= c.Row && r < c.Row + c.RowSpan))
        {
            if (c.Row == r && r + 1 < map.Rows.Count)
            {
                // A spanning cell that starts here moves down to the next row.
                c.Cell.SetAttribute("rowspan", c.RowSpan - 1 > 1 ? (c.RowSpan - 1).ToString(CultureInfo.InvariantCulture) : null);
                InsertCellAt(map.Rows[r + 1], map, r + 1, c.Col, c.Cell);
            }
            else if (c.Row != r)
                c.Cell.SetAttribute("rowspan", c.RowSpan - 1 > 1 ? (c.RowSpan - 1).ToString(CultureInfo.InvariantCulture) : null);
        }
        var target = r + 1 < map.Rows.Count ? map.Rows[r + 1] : map.Rows[r - 1];
        map.Rows[r].Remove();
        var caretCell = target.Children.OfType<HtmlElement>().FirstOrDefault(e => e.Name is "td" or "th");
        SetCaret(caretCell is not null ? new HtmlPosition(caretCell, 0) : FirstCaret());
        return CommandResult.Success;
    });

    /// <summary>Deletes the current column. Deleting the last column deletes the table.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteColumn() => TableEdit(HtmlCommands.DeleteColumn, (cell, map) =>
    {
        var current = map.Of(cell);
        int col = current.Col;
        if (map.Columns <= 1) return RemoveTable(map.Table);
        foreach (var c in map.Cells.Where(c => col >= c.Col && col < c.Col + c.ColSpan).ToList())
        {
            if (c.ColSpan > 1) c.Cell.SetAttribute("colspan", c.ColSpan - 1 > 1 ? (c.ColSpan - 1).ToString(CultureInfo.InvariantCulture) : null);
            else c.Cell.Remove();
        }
        foreach (var row in map.Rows.Where(r => !r.Children.OfType<HtmlElement>().Any()).ToList()) row.Remove();
        var after = Map(map.Table);
        var next = after.At(current.Row < after.Rows.Count ? current.Row : 0, Math.Min(col, after.Columns - 1));
        SetCaret(next is not null ? new HtmlPosition(next.Cell, 0) : FirstCaret());
        return CommandResult.Success;
    });

    /// <summary>Merges the selected cells into one, or the current cell with its right neighbour. The cells must form a
    /// rectangle.</summary>
    /// <returns>The result.</returns>
    public CommandResult MergeCells() => TableEdit(HtmlCommands.MergeCells, (cell, map) =>
    {
        var selected = new List<TableCell>();
        var startCell = CurrentCell(_selection.Start);
        var endCell = CurrentCell(_selection.End);
        if (_selection.IsCollapsed || startCell is null || endCell is null || startCell == endCell)
        {
            var c = map.Of(cell);
            var right = map.At(c.Row, c.Col + c.ColSpan);
            if (right is null || right.Row != c.Row || right.RowSpan != c.RowSpan) return CommandResult.Rejected("There is no cell to merge with.");
            selected.Add(c);
            selected.Add(right);
        }
        else
        {
            var a = map.Of(startCell);
            var b = map.Of(endCell);
            int r0 = Math.Min(a.Row, b.Row), r1 = Math.Max(a.Row + a.RowSpan, b.Row + b.RowSpan);
            int c0 = Math.Min(a.Col, b.Col), c1 = Math.Max(a.Col + a.ColSpan, b.Col + b.ColSpan);
            selected = map.Cells.Where(x => x.Row < r1 && x.Row + x.RowSpan > r0 && x.Col < c1 && x.Col + x.ColSpan > c0).ToList();
            if (selected.Any(x => x.Row < r0 || x.Row + x.RowSpan > r1 || x.Col < c0 || x.Col + x.ColSpan > c1))
                return CommandResult.Rejected("The selected cells do not form a rectangle.");
        }
        var first = selected.OrderBy(x => x.Row).ThenBy(x => x.Col).First();
        int rows = selected.Max(x => x.Row + x.RowSpan) - first.Row;
        int cols = selected.Max(x => x.Col + x.ColSpan) - first.Col;
        foreach (var other in selected.Where(x => x != first))
        {
            bool hasContent = other.Cell.Descendants().Any(n => n is HtmlText t && t.Text.Trim().Length > 0 || n is HtmlElement e && HtmlTree.IsAtom(e) && e.Name != "br");
            if (hasContent)
            {
                if (first.Cell.Children.Count > 0) first.Cell.Append(new HtmlElement("br"));
                foreach (var ch in other.Cell.Children.ToArray()) first.Cell.Append(ch);
            }
            other.Cell.Remove();
        }
        first.Cell.SetAttribute("colspan", cols > 1 ? cols.ToString(CultureInfo.InvariantCulture) : null);
        first.Cell.SetAttribute("rowspan", rows > 1 ? rows.ToString(CultureInfo.InvariantCulture) : null);
        HtmlTree.MergeText(first.Cell);
        SetCaret(new HtmlPosition(first.Cell, first.Cell.Children.Count));
        return CommandResult.Success;
    });

    /// <summary>Splits a merged cell back into single cells.</summary>
    /// <returns>The result.</returns>
    public CommandResult SplitCell() => TableEdit(HtmlCommands.SplitCell, (cell, map) =>
    {
        var c = map.Of(cell);
        if (c.ColSpan == 1 && c.RowSpan == 1) return CommandResult.Rejected("The cell is not merged.");
        cell.SetAttribute("colspan", null);
        cell.SetAttribute("rowspan", null);
        for (int i = 1; i < c.ColSpan; i++)
            cell.Parent!.Insert(cell.Index + i, NewCell(cell));
        for (int r = c.Row + 1; r < c.Row + c.RowSpan; r++)
            for (int i = 0; i < c.ColSpan; i++)
                InsertCellAt(map.Rows[r], map, r, c.Col, NewCell(cell));
        return CommandResult.Success;
    });

    /// <summary>Sets the width of the current column on each of its single-column cells.</summary>
    /// <param name="width">The width in CSS pixels; zero or less removes it.</param>
    /// <returns>The result.</returns>
    public CommandResult SetColumnWidth(double width) => TableEdit(HtmlCommands.ColumnWidth, (cell, map) =>
    {
        int col = map.Of(cell).Col;
        foreach (var c in map.Cells.Where(c => c.Col == col && c.ColSpan == 1))
            HtmlTree.SetStyle(c.Cell, "width", width > 0 ? Px(width) : null);
        return CommandResult.Success;
    });

    /// <summary>Sets the shading of the selected cells; null removes it.</summary>
    /// <param name="color">A CSS colour.</param>
    /// <returns>The result.</returns>
    public CommandResult SetCellShading(string? color)
    {
        if (color is not null && !CssColor.TryParse(color, out _)) return CommandResult.Rejected("The colour is not valid.");
        return TableEdit(HtmlCommands.CellShading, (cell, map) =>
        {
            var cells = new HashSet<HtmlElement> { cell };
            if (!_selection.IsCollapsed)
                foreach (var leaf in HtmlTree.Leaves(_selection.Start, _selection.End))
                    if (CurrentCell(new HtmlPosition(leaf.Parent!, leaf.Index)) is { } c && map.Cells.Any(x => x.Cell == c)) cells.Add(c);
            foreach (var c in cells) HtmlTree.SetStyle(c, "background-color", Canonical(color));
            return CommandResult.Success;
        });
    }

    /// <summary>Deletes the table at the caret.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteTable() => TableEdit(HtmlCommands.DeleteTable, (_, map) => RemoveTable(map.Table));

    private CommandResult RemoveTable(HtmlElement table)
    {
        var parent = table.Parent!;
        int index = table.Index;
        table.Remove();
        if (index < parent.Children.Count && parent.Children[index] is HtmlElement next && HtmlTree.IsTextBlock(next))
            SetCaret(FirstCaretIn(next));
        else
        {
            var p = new HtmlElement("p");
            parent.Insert(index, p);
            SetCaret(new HtmlPosition(p, 0));
        }
        return CommandResult.Success;
    }

    /// <summary>Moves the caret to the next or previous cell (Tab and Shift+Tab). Tab in the last cell adds a row.</summary>
    /// <param name="backwards">True for the previous cell.</param>
    /// <returns>The result; rejected when the caret is not in a table.</returns>
    public CommandResult MoveToCell(bool backwards)
    {
        var cell = CurrentCell();
        if (cell is null) return CommandResult.Rejected("The caret is not in a table.");
        var map = Map(HtmlTree.Ancestor(cell, e => e.Name == "table")!);
        var ordered = map.Cells.OrderBy(c => c.Row).ThenBy(c => c.Col).ToList();
        int i = ordered.FindIndex(c => c.Cell == cell);
        if (backwards)
        {
            if (i > 0) Selection = SelectCellContent(ordered[i - 1].Cell);
            return CommandResult.Success;
        }
        if (i + 1 < ordered.Count)
        {
            Selection = SelectCellContent(ordered[i + 1].Cell);
            return CommandResult.Success;
        }
        if (IsReadOnly || !Tools.HasFlag(HtmlEditorTools.Table)) return CommandResult.Success;
        return InsertRow(true);
    }

    private static HtmlSelection SelectCellContent(HtmlElement cell)
    {
        var start = FirstCaretIn(cell);
        var end = LastCaretIn(cell);
        return new HtmlSelection(start, end);
    }
}
