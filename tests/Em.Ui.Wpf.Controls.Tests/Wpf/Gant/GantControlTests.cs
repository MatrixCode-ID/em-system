using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Em.Controls.Gant;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf.Gant;

public sealed class GantControlTests
{
    [Fact]
    public Task Binds_dates_and_uses_one_row_scrollbar_for_both_panes() => SheetToolbarTests.OnSta(() =>
    {
        _ = Application.ResourceAssembly;
        var styles = new ResourceDictionary { Source = new Uri("/Em.Ui.Wpf.Controls;component/Themes/Generic.xaml", UriKind.Relative) };
        var source = new Source();
        var edits = new CaptureEdit();
        var gant = new MatrixGant { Style = (Style)styles[typeof(MatrixGant)], DateEditCommand = edits };
        gant.SetBinding(MatrixGant.ProjectProperty, new Binding(nameof(Source.Project)) { Source = source });
        gant.SetBinding(MatrixGant.SelectedTaskIdProperty, new Binding(nameof(Source.Selection)) { Source = source });
        gant.Measure(new Size(620, 340));
        gant.Arrange(new Rect(0, 0, 620, 340));
        gant.ApplyTemplate();
        Assert.Equal(22, gant.VisibleTaskCount);
        var scrollbar = Assert.IsType<ScrollBar>(gant.Template.FindName("PART_Vertical", gant));
        Assert.True(gant.BringTaskIntoView("leaf20"));
        Assert.Equal(scrollbar.Maximum, scrollbar.Value);
        Assert.True(gant.SetExpanded("root", false));
        Assert.Equal(1, gant.VisibleTaskCount);
        Assert.Equal(0, scrollbar.Value);
        Assert.False(gant.BringTaskIntoView("leaf20"));
        Assert.True(gant.SetExpanded("root", true));
        gant.SetCurrentValue(MatrixGant.SelectedTaskIdProperty, "leaf5");
        Assert.Equal("leaf5", source.Selection);
        var day = Source.Start;
        Assert.False(gant.RequestDates("root", day, day.AddDays(3)));
        Assert.False(gant.RequestDates("leaf5", day, day));
        Assert.True(gant.RequestDates("leaf5", day.AddDays(4), day.AddDays(6)));
        Assert.Equal(2, edits.Edit!.Value.After.Duration);
        Assert.Same(source.Project, gant.Project);
        Assert.Equal(nameof(MatrixGant), UIElementAutomationPeer.CreatePeerForElement(gant)?.GetClassName());
    });

    [Fact]
    public Task Outline_columns_widen_the_outline_and_summary_row_reserves_space() => SheetToolbarTests.OnSta(() =>
    {
        _ = Application.ResourceAssembly;
        var styles = new ResourceDictionary { Source = new Uri("/Em.Ui.Wpf.Controls;component/Themes/Generic.xaml", UriKind.Relative) };
        var source = new Source();
        var gant = new MatrixGant { Style = (Style)styles[typeof(MatrixGant)], Project = source.Project };
        Layout(gant, 1018, 340);
        var horizontal = Assert.IsType<ScrollBar>(gant.Template.FindName("PART_Horizontal", gant));
        var vertical = Assert.IsType<ScrollBar>(gant.Template.FindName("PART_Vertical", gant));
        Assert.Equal(260, gant.OutlineWidth);
        double rowsHeight = gant.RowViewportHeight;

        gant.NameColumnWidth = 200;
        gant.Columns = [new GantColumn("Pairs", 70, row => row.Depth.ToString(), GantColumnAlignment.Right),
            GantColumn.Start(), GantColumn.Finish("Due")];
        Assert.Equal(200 + 70 + 92 + 92, gant.OutlineWidth);
        Assert.Equal(gant.OutlineWidth, horizontal.Margin.Left);

        Layout(gant, 418, 340);
        Assert.Equal(400 * .7, gant.OutlineWidth, 6);
        Assert.Equal(gant.OutlineWidth, horizontal.Margin.Left, 6);

        gant.ShowTotalSummary = true;
        Assert.Equal(rowsHeight - 32, gant.RowViewportHeight);
        Assert.Equal(32, vertical.Margin.Bottom);
        gant.TodayDate = Source.Start.AddDays(3);
        gant.Columns = [GantColumn.Duration() with { Summary = rows => rows.Count.ToString() }];
        Layout(gant, 1018, 340);
        Assert.Equal(200 + 72, gant.OutlineWidth);
        // Draw the columns, the today line and the summary row once.
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(1018, 340, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(gant);
        Assert.True(gant.BringTaskIntoView("leaf20"));
        Assert.Equal(vertical.Maximum, vertical.Value);

        gant.Columns = null;
        gant.ShowTotalSummary = false;
        Assert.Equal(200, gant.OutlineWidth);
        Assert.Equal(rowsHeight, gant.RowViewportHeight);
    });

    private static void Layout(MatrixGant gant, double width, double height)
    {
        gant.Measure(new Size(width, height));
        gant.Arrange(new Rect(0, 0, width, height));
        gant.ApplyTemplate();
        gant.UpdateLayout();
    }

    private sealed class Source
    {
        internal static readonly DateOnly Start = new(2026, 11, 17);
        public GantProject Project { get; } = new(
            Enumerable.Range(0, 21).Select(i => new GantTask($"leaf{i}", $"Leaf {i}", Start.AddDays(i), Start.AddDays(i + 2), ParentId: "root"))
                .Prepend(new("root", "Root", Start, Start)));
        public string? Selection { get; set; }
    }

    private sealed class CaptureEdit : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public GantDateEdit? Edit { get; private set; }
        public bool CanExecute(object? parameter) => parameter is GantDateEdit;
        public void Execute(object? parameter) => Edit = (GantDateEdit?)parameter;
    }
}
