using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Controls.Grid;
using Em.Editors;
using Em.Controls.Grid.Query;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

[Collection("WPF desktop")]
public sealed class GridControlTests
{
    [Fact]
    public async Task Grid_binds_sorts_selects_and_updates_the_same_object_from_a_cell_editor()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var first = new Entry { Name = "Cedar", Count = 4 };
            var second = new Entry { Name = "Blue", Count = 2 };
            var model = new ObservableCollection<Entry> { first, second, new() { Name = "Orchid", Count = 6 } };
            var grid = new MatrixGrid { ItemsSource = model, AutoGenerateColumns = false };
            grid.Columns.Add(new("Name", "Name", GridValueKind.Text) { Editor = new TextSettings { MaxLength = 10 } });
            grid.Columns.Add(new("Count", "Count", GridValueKind.Number)
            {
                Editor = new NumericSettings { Minimum = 1, Maximum = 10 }
            });
            GridCellValueChangedEventArgs? changed = null;
            grid.CellValueChanged += (_, args) => changed = args;
            var window = new Window { Content = grid, Width = 440, Height = 260, ShowInTaskbar = false };
            GridTheme.SetMode(window, GridThemeMode.Light);
            window.Show();
            window.Activate();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(3, grid.VisibleRows.Count);
                var blue = grid.VisibleRows[1].Key;
                grid.SortBy("Name");
                Assert.Equal(blue, grid.VisibleRows[0].Key);
                grid.SelectCell(new(blue, "Name"));
                grid.Focus();
                Press(grid, Key.Right);
                Assert.Equal(new CellAddress(blue, "Count"), grid.State.FocusedCell);
                Assert.True(grid.BeginEdit());
                var editor = Assert.IsType<Em.Ui.Wpf.Controls.SpinEditor>(Find<Em.Ui.Wpf.Controls.SpinEditor>(grid));
                var input = Assert.IsType<TextBox>(Find<TextBox>(editor));
                input.Text = "22";
                Assert.False(grid.CommitEdit());
                Assert.Equal(2, second.Count);
                Assert.NotNull(grid.EditingCell);
                input.Text = "7";
                Assert.Null(changed);
                Assert.True(grid.CommitEdit());
                Assert.Equal(7, second.Count);
                Assert.Null(grid.EditingCell);
                Assert.NotNull(changed);
                Assert.Same(second, changed.Item);
                Assert.Equal("Count", changed.Column.Key);
                Assert.Equal(new CellAddress(blue, "Count"), changed.Address);

                grid.Query = grid.Query with
                {
                    Filter = new FilterCondition("Count", FilterOperator.GreaterOrEqual, GridValue.From(6))
                };
                Assert.Equal(2, grid.VisibleRows.Count);
                Assert.Contains(blue, grid.State.SelectedRows);
                model.Add(new Entry { Name = "Pine", Count = 8 });
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(3, grid.VisibleRows.Count);
                Assert.True(grid.ResizeColumn("Count", 170));
                Assert.True(grid.MoveColumn("Count", "Name"));
                Assert.Equal("Count", grid.Columns[0].Key);

                GridTheme.SetMode(window, GridThemeMode.Dark);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(0x0c, Assert.IsType<SolidColorBrush>(grid.Background).Color.R);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            return match;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (Find<T>(VisualTreeHelper.GetChild(root, index)) is { } result)
                return result;
        return null;
    }

    private static void Press(UIElement target, Key key) =>
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target)!,
            Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });

    [Fact]
    public async Task Dotted_column_keys_read_and_edit_nested_properties()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var rows = new ObservableCollection<Holder> { new() { Inner = new Entry { Name = "Pine", Count = 3 } }, new() };
            var grid = new MatrixGrid { ItemsSource = rows, AutoGenerateColumns = false };
            grid.Columns.Add(new("Label", "Label", GridValueKind.Text));
            grid.Columns.Add(new("Inner.Count", "Count", GridValueKind.Number) { Editor = new NumericSettings { Minimum = 0, Maximum = 10 } });
            var window = new Window { Content = grid, Width = 440, Height = 260, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var pine = grid.GetRowKey(rows[0])!.Value;
                Assert.Equal("3", grid.GetDisplayText(pine, "Inner.Count"));
                Assert.Equal("", grid.GetDisplayText(grid.GetRowKey(rows[1])!.Value, "Inner.Count") ?? "");

                grid.Columns.Add(new("Inner.Name", "Name", GridValueKind.Text));
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("Pine", grid.GetDisplayText(grid.GetRowKey(rows[0])!.Value, "Inner.Name"));

                grid.SelectCell(new(grid.GetRowKey(rows[0])!.Value, "Inner.Count"));
                Assert.True(grid.BeginEdit());
                var editor = Assert.IsType<Em.Ui.Wpf.Controls.SpinEditor>(Find<Em.Ui.Wpf.Controls.SpinEditor>(grid));
                var input = Assert.IsType<TextBox>(Find<TextBox>(editor));
                input.Text = "8";
                Assert.True(grid.CommitEdit());
                Assert.Equal(8, rows[0].Inner!.Count);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Cell_mode_selects_blocks_toggles_cells_and_reports_their_rows()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var model = new ObservableCollection<Entry>
            {
                new() { Name = "Ash", Count = 1 }, new() { Name = "Birch", Count = 2 },
                new() { Name = "Cedar", Count = 3 }, new() { Name = "Dogwood", Count = 4 }
            };
            var selectedItems = new ObservableCollection<object>();
            var grid = new MatrixGrid
            {
                ItemsSource = model, AutoGenerateColumns = false, SelectionMode = GridSelectionMode.Cell,
                SelectedItems = selectedItems
            };
            grid.Columns.Add(new("Name", "Name", GridValueKind.Text));
            grid.Columns.Add(new("Count", "Count", GridValueKind.Number));
            int changes = 0;
            grid.SelectionChanged += (_, _) => changes++;
            var window = new Window { Content = grid, Width = 440, Height = 260, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                RowKey Key(int index) => grid.GetRowKey(model[index])!.Value;

                grid.SelectCell(new(Key(1), "Name"));
                Assert.Equal(new[] { new CellAddress(Key(1), "Name") }, grid.GetSelectedCells());
                Assert.Equal(new object[] { model[1] }, selectedItems);
                Assert.Same(model[1], grid.SelectedItem);

                // Shift+click selects the block from the anchor; the rows between are reported once.
                grid.SelectCell(new(Key(2), "Count"), extendRange: true);
                Assert.Equal(4, grid.GetSelectedCells().Count);
                Assert.Equal(new object[] { model[1], model[2] }, selectedItems);
                Assert.Equal(new CellAddress(Key(2), "Count"), grid.State.FocusedCell);

                // Ctrl+click removes a selected cell and keeps the rest of the block.
                grid.SelectCell(new(Key(1), "Count"), toggle: true);
                Assert.False(grid.IsCellSelected(new(Key(1), "Count")));
                Assert.True(grid.IsCellSelected(new(Key(1), "Name")));
                Assert.Equal(3, grid.GetSelectedCells().Count);

                // Ctrl+click on another cell adds a second block.
                grid.SelectCell(new(Key(3), "Count"), toggle: true);
                Assert.Equal(new object[] { model[1], model[2], model[3] }, selectedItems);

                // Removing every cell of a row drops the row from the selected items.
                grid.UnselectCells(new(Key(1), "Name"), new(Key(1), "Count"));
                Assert.Equal(new object[] { model[2], model[3] }, selectedItems);

                int before = changes;
                grid.BeginSelection();
                grid.UnselectAll();
                grid.SelectCells(new(Key(0), "Name"), new(Key(0), "Count"));
                Assert.Equal(before, changes);
                grid.EndSelection();
                Assert.Equal(before + 1, changes);
                Assert.Equal(new object[] { model[0] }, selectedItems);

                grid.SelectAll();
                Assert.Equal(8, grid.GetSelectedCells().Count);
                Assert.Equal(4, selectedItems.Count);

                // Rows written by the host are selected whole.
                selectedItems.Clear();
                selectedItems.Add(model[2]);
                Assert.Equal(new[] { new CellAddress(Key(2), "Name"), new CellAddress(Key(2), "Count") }, grid.GetSelectedCells());

                // Leaving cell mode keeps the rows and drops the cell blocks.
                grid.SelectionMode = GridSelectionMode.Multiple;
                Assert.Empty(grid.State.CellBlocks);
                Assert.Contains(Key(2), grid.State.SelectedRows);
            }
            finally
            {
                window.Close();
            }
        });
    }

    public sealed class Holder
    {
        public string Label { get; set; } = "row";
        public Entry? Inner { get; set; }
    }

    public sealed class Entry
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }
}
