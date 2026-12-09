using System.Collections.ObjectModel;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Em.Controls.Grid;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

/// <summary>
/// A host theme switch can restyle the standard controls in the whole window (a third-party theme engine does this
/// when its theme changes). The grid body must keep its scroll viewer, panel and row layout through it.
/// </summary>
[Collection("WPF desktop")]
public sealed class GridHostRestyleTests
{
    [Fact]
    public async Task Body_keeps_header_sync_and_row_height_after_the_host_restyles_list_boxes()
    {
        await StandaloneEditorsTests.OnDesktop(async () =>
        {
            var rows = new ObservableCollection<Wide>(Enumerable.Range(0, 60).Select(index => new Wide(index)));
            var grid = new MatrixGrid { ItemsSource = rows, AutoGenerateColumns = false };
            foreach (var name in Wide.Names)
                grid.Columns.Add(new(name, name, GridValueKind.Text) { Width = 150 });
            var window = new Window { Content = grid, Width = 600, Height = 420, ShowInTaskbar = false };
            GridTheme.SetMode(window, GridThemeMode.Light);
            window.Show();
            try
            {
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                AssertBodyIntact(grid);

                // What a theme engine does on a switch: a new style for list boxes with another template and panel.
                window.Resources[typeof(ListBox)] = ForeignListStyle();
                GridTheme.SetMode(window, GridThemeMode.Dark);
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                AssertBodyIntact(grid);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void AssertBodyIntact(MatrixGrid grid)
    {
        var list = Assert.IsType<ListBox>(Find<ListBox>(grid));
        var body = Assert.IsType<ScrollViewer>(Find<ScrollViewer>(list));
        Assert.IsType<VirtualizingStackPanel>(Find<VirtualizingStackPanel>(list));
        body.ScrollToHorizontalOffset(300);
        list.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        var header = (ScrollViewer)typeof(MatrixGrid)
            .GetField("_headerScroll", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(grid)!;
        Assert.Equal(300, body.HorizontalOffset);
        Assert.Equal(body.HorizontalOffset, header.HorizontalOffset);
        var realized = FindAll<GridRowView>(list).Where(row => row.IsVisible).ToArray();
        Assert.True(realized.Length > 5, $"Only {realized.Length} rows are realized.");
        Assert.All(realized, row => Assert.Equal(MatrixGrid.StandardRowHeight, row.ActualHeight));
        body.ScrollToHorizontalOffset(0);
        list.UpdateLayout();
    }

    private static Style ForeignListStyle()
    {
        var panel = new FrameworkElementFactory(typeof(UniformGrid));
        panel.SetValue(UniformGrid.ColumnsProperty, 1);
        var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
        scroll.SetValue(ScrollViewer.CanContentScrollProperty, false);
        scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        var style = new Style(typeof(ListBox));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBox)) { VisualTree = scroll }));
        style.Setters.Add(new Setter(ItemsControl.ItemsPanelProperty, new ItemsPanelTemplate(panel)));
        return style;
    }

    private static T? Find<T>(DependencyObject root) where T : DependencyObject => FindAll<T>(root).FirstOrDefault();

    private static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T match)
            yield return match;
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
            foreach (var child in FindAll<T>(VisualTreeHelper.GetChild(root, index)))
                yield return child;
    }

    public sealed class Wide(int index)
    {
        public static readonly string[] Names = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J"];
        public string A { get; } = $"A{index}";
        public string B { get; } = $"B{index}";
        public string C { get; } = $"C{index}";
        public string D { get; } = $"D{index}";
        public string E { get; } = $"E{index}";
        public string F { get; } = $"F{index}";
        public string G { get; } = $"G{index}";
        public string H { get; } = $"H{index}";
        public string I { get; } = $"I{index}";
        public string J { get; } = $"J{index}";
    }
}
