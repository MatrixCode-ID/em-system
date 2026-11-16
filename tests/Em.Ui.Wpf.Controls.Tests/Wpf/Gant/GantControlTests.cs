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
