using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Controls.Grid;
using Em.Controls.Grid.Data;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

[Collection("WPF desktop")]
public sealed class GridHtmlCellTests
{
    private const string Long = "<p><b>Special</b> condition</p><ul><li>Deliver before noon</li><li>Call the buyer first</li><li>Keep the invoice</li></ul>";

    public sealed record Order(string Number, string? Note);

    private static MatrixGrid CreateGrid(params Order[] orders)
    {
        var grid = new MatrixGrid { AutoGenerateColumns = false, ItemsSource = orders };
        grid.Columns.Add(new("Number", "Number", GridValueKind.Text) { Width = 100 });
        grid.Columns.Add(new("Note", "Note", GridValueKind.Text) { Width = 260, TextFormat = GridTextFormat.Html });
        return grid;
    }

    [Fact]
    public async Task Html_cells_grow_their_rows_and_use_plain_text_for_display_sorting_and_editing()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var grid = CreateGrid(new("SO-2", Long), new("SO-1", "<p>Short <i>note</i></p>"), new("SO-3", "Plain\nsecond line"), new("SO-4", null));
            var window = new Window { Content = grid, Width = 640, Height = 600, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var rows = grid.VisibleRows.ToDictionary(row => row.Values["Number"].Text!);
                Assert.Equal("Short note", grid.GetDisplayText(rows["SO-1"].Key, "Note"));
                Assert.Equal("Special condition\n\n• Deliver before noon\n• Call the buyer first\n• Keep the invoice",
                    grid.GetDisplayText(rows["SO-2"].Key, "Note"));
                // The row values hold the plain text, so filtering, grouping and exports never see the tags.
                Assert.Equal("Short note", rows["SO-1"].Values["Note"].Text);

                var heights = RowViews(grid).ToDictionary(view => ((GridRow)view.DataContext).Values["Number"].Text!, view => view.ActualHeight);
                Assert.Equal(36, heights["SO-1"], 1);
                Assert.Equal(36, heights["SO-4"], 1);
                Assert.True(heights["SO-2"] > 80, $"Tall row was {heights["SO-2"]}.");
                Assert.True(heights["SO-3"] > 36, $"Two-line plain row was {heights["SO-3"]}.");

                grid.SortBy("Note");
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(["SO-4", "SO-3", "SO-1", "SO-2"], grid.VisibleRows.Select(row => row.Values["Number"].Text!).ToArray());

                grid.SelectCell(new CellAddress(rows["SO-2"].Key, "Note"));
                Assert.False(grid.BeginEdit());

                grid.RowMaxHeight = 60;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal(60, RowViews(grid).Max(view => view.ActualHeight), 1);
                // An auto-height cell cut by RowMaxHeight offers the whole content through the more button too.
                var capped = (GridRowView)RowViews(grid).Single(view => ((GridRow)view.DataContext).Values["Number"].Text == "SO-2");
                Assert.True(capped.TryOpenMore(new Point(100 + 260 - 18, 18)));
                Assert.NotNull(grid.HtmlPopup);
                grid.HtmlPopup!.IsOpen = false;
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Clipped_html_cells_offer_the_whole_fragment_as_a_rendered_tooltip()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var grid = CreateGrid(new Order("SO-1", Long));
            grid.RowMaxHeight = 40;
            var window = new Window { Content = grid, Width = 640, Height = 400, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var tip = new HtmlCellToolTip(grid, Long);
                Assert.InRange(tip.Layout.Width, 40, HtmlCellToolTip.MaxContentWidth);
                Assert.True(tip.Layout.Height > 80);
                Assert.Equal(grid.GetBrush("SurfaceContainerLowest"), tip.Background);
                Assert.NotNull(RowViews(grid).Single().ToolTip);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Clip_overflow_keeps_the_row_height_and_opens_the_whole_content_from_the_more_button()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var grid = new MatrixGrid { AutoGenerateColumns = false, ItemsSource = new[] { new Order("SO-1", Long), new Order("SO-2", "<p>Short</p>") } };
            grid.Columns.Add(new("Number", "Number", GridValueKind.Text) { Width = 100 });
            grid.Columns.Add(new("Note", "Note", GridValueKind.Text) { Width = 260, TextFormat = GridTextFormat.Html, Overflow = GridCellOverflow.Clip });
            var window = new Window { Content = grid, Width = 640, Height = 400, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var views = RowViews(grid).ToDictionary(view => ((GridRow)view.DataContext).Values["Number"].Text!);
                Assert.All(views.Values, view => Assert.Equal(36, view.ActualHeight, 1));

                var clipped = (GridRowView)views["SO-1"];
                // The more button sits at the trailing edge of the Note cell (100 + 260 - 30 .. +24).
                Assert.False(clipped.TryOpenMore(new Point(200, 18)));
                Assert.Null(grid.HtmlPopup);
                Assert.True(clipped.TryOpenMore(new Point(100 + 260 - 18, 18)));
                Assert.NotNull(grid.HtmlPopup);
                Assert.True(grid.HtmlPopup!.IsOpen);
                grid.HtmlPopup.IsOpen = false;
                Assert.False(((GridRowView)views["SO-2"]).TryOpenMore(new Point(100 + 260 - 18, 18)));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Plain_text_shows_one_line_unless_the_column_wraps_and_wrapped_rows_grow()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            const string text = "3399 REG. ONGKIR\nPRABUMULIH KM 12\nKIRIM ONGKOS DITANGGUNG PEMBELI";
            var grid = new MatrixGrid { AutoGenerateColumns = false, ItemsSource = new[] { new Order("SO-1", text), new Order("SO-2", "Short") } };
            grid.Columns.Add(new("Number", "Number", GridValueKind.Text) { Width = 100 });
            grid.Columns.Add(new("Note", "Note", GridValueKind.Text) { Width = 200 });
            var window = new Window { Content = grid, Width = 640, Height = 400, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                // A plain column keeps one line per row.
                Assert.All(RowViews(grid), view => Assert.Equal(36, view.ActualHeight, 1));

                grid.Columns[1] = grid.Columns[1] with { TextWrapping = true };
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var heights = RowViews(grid).ToDictionary(view => ((GridRow)view.DataContext).Values["Number"].Text!, view => view.ActualHeight);
                Assert.True(heights["SO-1"] > 60, $"Wrapped row was {heights["SO-1"]}.");
                Assert.Equal(36, heights["SO-2"], 1);

                grid.Columns[1] = grid.Columns[1] with { Overflow = GridCellOverflow.Clip };
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                var clipped = (GridRowView)RowViews(grid).Single(view => ((GridRow)view.DataContext).Values["Number"].Text == "SO-1");
                Assert.Equal(36, clipped.ActualHeight, 1);
                Assert.True(clipped.TryOpenMore(new Point(100 + 200 - 18, 18)));
                Assert.NotNull(grid.HtmlPopup);
                grid.HtmlPopup!.IsOpen = false;
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Changing_a_column_to_html_rebuilds_the_rows_with_plain_text()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var grid = new MatrixGrid { AutoGenerateColumns = false, ItemsSource = new[] { new Order("SO-1", "<p>A <b>b</b></p>") } };
            grid.Columns.Add(new("Note", "Note", GridValueKind.Text));
            var window = new Window { Content = grid, Width = 400, Height = 300, ShowInTaskbar = false };
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("<p>A <b>b</b></p>", grid.VisibleRows[0].Values["Note"].Text);
                grid.Columns[0] = grid.Columns[0] with { TextFormat = GridTextFormat.Html };
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.Equal("A b", grid.VisibleRows[0].Values["Note"].Text);
            }
            finally { window.Close(); }
        });
    }

    private static IEnumerable<FrameworkElement> RowViews(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is FrameworkElement { DataContext: GridRow { Group: null } } element && element.GetType().Name == "GridRowView")
                yield return element;
            else
                foreach (var nested in RowViews(child))
                    yield return nested;
        }
    }
}
