using System.Collections.Immutable;
using Em.Controls.Grid.Query;

namespace Em.Controls.Grid;

/// <summary>Identifies one cell by row key and column key.</summary>
/// <param name="Row">The row key.</param>
/// <param name="ColumnKey">The column key.</param>
public readonly record struct CellAddress(RowKey Row, string ColumnKey);

/// <summary>
/// A rectangular block of cells in cell selection mode: every combination of its rows and columns. The rows and columns
/// are taken from the display order when the block is made, so the block keeps the same cells after a sort or a
/// column move. A block with <see cref="Unselect"/> set removes its cells from the blocks before it.
/// </summary>
/// <param name="Rows">The keys of the rows in the block.</param>
/// <param name="Columns">The keys of the columns in the block.</param>
/// <param name="Unselect">True when the block removes its cells from the selection instead of adding them.</param>
public sealed record CellBlock(ImmutableHashSet<RowKey> Rows, ImmutableHashSet<string> Columns, bool Unselect = false)
{
    /// <summary>Gets whether a cell lies inside the block.</summary>
    /// <param name="address">The cell.</param>
    /// <returns>True when the row and the column both belong to the block.</returns>
    public bool Contains(CellAddress address) => Rows.Contains(address.Row) && Columns.Contains(address.ColumnKey);
}

/// <summary>Immutable selection and query state of a grid view.</summary>
public sealed record GridState
{
    /// <summary>Gets the active query.</summary>
    public GridQuery Query { get; init; } = GridQuery.Empty;
    /// <summary>
    /// Gets the keys of the selected rows. In cell selection mode these are the rows that contain at least one selected
    /// cell.
    /// </summary>
    public ImmutableHashSet<RowKey> SelectedRows { get; init; } = [];
    /// <summary>Gets the focused cell, or null when no cell has focus.</summary>
    public CellAddress? FocusedCell { get; init; }
    /// <summary>
    /// Gets the cell blocks of cell selection mode, oldest first. The last block that contains a cell decides whether
    /// the cell is selected. Empty outside cell selection mode.
    /// </summary>
    public ImmutableList<CellBlock> CellBlocks { get; init; } = [];

    /// <summary>Gets whether a cell is selected by <see cref="CellBlocks"/>.</summary>
    /// <param name="address">The cell.</param>
    /// <returns>True when the last block that contains the cell adds it.</returns>
    public bool IsCellSelected(CellAddress address)
    {
        for (int index = CellBlocks.Count - 1; index >= 0; index--)
            if (CellBlocks[index].Contains(address))
                return !CellBlocks[index].Unselect;
        return false;
    }

    /// <summary>Focuses a cell and updates the row selection.</summary>
    /// <param name="address">The cell to focus.</param>
    /// <param name="extend">When true, toggles the row in the current selection; otherwise the row becomes the only selected row.</param>
    /// <returns>The new state.</returns>
    public GridState Select(CellAddress address, bool extend)
    {
        var selection = !extend ? ImmutableHashSet.Create(address.Row)
            : SelectedRows.Contains(address.Row) ? SelectedRows.Remove(address.Row)
            : SelectedRows.Add(address.Row);
        return this with { FocusedCell = address, SelectedRows = selection };
    }
}
