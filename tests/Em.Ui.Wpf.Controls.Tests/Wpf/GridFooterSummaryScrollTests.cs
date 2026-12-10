using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Controls.Grid;
using Em.Controls.Grid.Menus;
using Em.Controls.Grid.Query;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

/// <summary>
/// Adding or removing a footer summary from the footer menu changes only the query summaries. The horizontal
/// scroll position of the body must stay where the user left it.
/// </summary>
[Collection("WPF desktop")]
public sealed class GridFooterSummaryScrollTests
{
    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 300)]
    [InlineData(true, 0)]
    [InlineData(true, 300)]
    public async Task Footer_summary_keeps_the_horizontal_offset(bool selectRow, double offset)
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var rows = new ObservableCollection<GridHostRestyleTests.Wide>(
                Enumerable.Range(0, 60).Select(index => new GridHostRestyleTests.Wide(index)));
            var grid = new MatrixGrid { ItemsSource = rows, AutoGenerateColumns = false, SelectionMode = GridSelectionMode.Single };
            foreach (var name in GridHostRestyleTests.Wide.Names)
                grid.Columns.Add(new(name, name, GridValueKind.Text) { Width = 150 });
            var window = new Window { Content = grid, Width = 600, Height = 420, ShowInTaskbar = false };
            GridTheme.SetMode(window, GridThemeMode.Light);
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var body = Body(grid);
                if (selectRow)
                {
                    // A row selected on the far right column, then scrolled back: the focused cell is out of view.
                    grid.SelectedItem = rows[3];
                    grid.SelectCell(new CellAddress(grid.GetRowKey(rows[3])!.Value, "J"));
                    await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                }
                body.ScrollToHorizontalOffset(offset);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(offset, body.HorizontalOffset);

                var execute = typeof(MatrixGrid).GetMethod("ExecuteGridMenu", BindingFlags.Instance | BindingFlags.NonPublic)!;
                execute.Invoke(grid, ["summary:Count", new MenuHit(MenuRegion.TotalFooter, "B")]);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await Task.Delay(200);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);

                Assert.Contains(grid.Query.Summaries, item => item.ColumnKey == "B" && item.Scope == SummaryScope.Total);
                Assert.Equal(offset, body.HorizontalOffset);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static ScrollViewer Body(MatrixGrid grid)
    {
        var list = Assert.IsType<ListBox>(Find<ListBox>(grid));
        return Assert.IsType<ScrollViewer>(Find<ScrollViewer>(list));
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            return match;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            if (Find<T>(VisualTreeHelper.GetChild(root, index)) is { } found)
                return found;
        return null;
    }
}
