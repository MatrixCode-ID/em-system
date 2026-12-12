using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Em.Controls.Html.Editing;
using Em.Ui.Wpf.Controls.Tests.Wpf;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

public sealed class HtmlViewTests
{
    private const string TwoParagraphs = "<p>First paragraph</p><p><b>Second</b> paragraph</p>";

    private static HtmlView Create(string html, double width, double height = 400, double zoom = 1)
    {
        var view = new HtmlView { HtmlSource = html, Zoom = zoom, PaperView = true };
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
        return view;
    }

    [Fact]
    public Task Lays_out_at_the_width_and_reports_the_content_height() => SheetToolbarTests.OnSta(() =>
    {
        var view = Create(TwoParagraphs, 200);
        Assert.NotNull(view.Layout);
        Assert.Equal(200, view.Layout!.Width, 3);
        Assert.True(view.ContentHeight > 0);
        Assert.Equal(view.Layout.Height, view.ContentHeight, 3);
        Assert.Equal(HtmlView.MeasureHeight(TwoParagraphs, 200), view.ContentHeight, 3);
    });

    [Fact]
    public Task Zoom_scales_the_layout_instead_of_relaying_out() => SheetToolbarTests.OnSta(() =>
    {
        var normal = Create(TwoParagraphs, 200);
        var zoomed = Create(TwoParagraphs, 400, 800, zoom: 2);
        Assert.Equal(200, zoomed.Layout!.Width, 3);
        Assert.Equal(normal.ContentHeight * 2, zoomed.ContentHeight, 3);
        Assert.Throws<ArgumentException>(() => zoomed.Zoom = 0);
    });

    [Fact]
    public Task Content_height_follows_the_source_and_the_width() => SheetToolbarTests.OnSta(() =>
    {
        var view = Create("<p>a</p>", 300);
        double one = view.ContentHeight;
        view.HtmlSource = "<p>a</p><p>b</p><p>c</p>";
        view.Measure(new Size(300, 400));
        view.Arrange(new Rect(0, 0, 300, 400));
        Assert.True(view.ContentHeight > one * 2);
        string longText = "<p>" + string.Join(' ', Enumerable.Repeat("word", 60)) + "</p>";
        double wide = Create(longText, 600).ContentHeight;
        double narrow = Create(longText, 150).ContentHeight;
        Assert.True(narrow > wide);
    });

    [Fact]
    public Task Draws_inside_its_bounds_only() => SheetToolbarTests.OnSta(() =>
    {
        string tall = string.Concat(Enumerable.Repeat("<p>Line of text</p>", 20));
        var view = Create(tall, 120, 40);
        Assert.True(view.ContentHeight > 40);
        var host = new Border { Width = 120, Height = 80, Background = Brushes.White, Child = new Canvas { Children = { view } } };
        view.Width = 120;
        view.Height = 40;
        host.Measure(new Size(120, 80));
        host.Arrange(new Rect(0, 0, 120, 80));
        host.UpdateLayout();
        var bitmap = new RenderTargetBitmap(120, 80, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(host);
        var pixels = new byte[120 * 80 * 4];
        bitmap.CopyPixels(pixels, 120 * 4, 0);
        bool Ink(int y0, int y1)
        {
            for (int y = y0; y < y1; y++)
                for (int x = 0; x < 120; x++)
                {
                    int i = (y * 120 + x) * 4;
                    if (pixels[i] < 200 || pixels[i + 1] < 200 || pixels[i + 2] < 200) return true;
                }
            return false;
        }
        Assert.True(Ink(0, 40));
        Assert.False(Ink(42, 80));
    });

    [Fact]
    public Task Text_resolver_localizes_the_toolbar_and_messages() => SheetToolbarTests.OnSta(() =>
    {
        var editor = new HtmlEditor
        {
            HtmlSource = "<p>Hello</p>",
            TextResolver = key => key switch
            {
                "Command.Bold" => "Tebal",
                "Toolbar.ShortcutTip" => "{0} [{1}]",
                "Message.NothingToUndo" => "Tidak ada yang dibatalkan.",
                _ => null
            }
        };
        editor.EnsureBuilt();
        editor.Measure(new Size(900, 500));
        editor.Arrange(new Rect(0, 0, 900, 500));
        editor.UpdateLayout();
        var bold = Descendants(editor).OfType<Button>().Single(b => Equals(b.Tag, HtmlCommands.Bold));
        Assert.Equal("Tebal [Ctrl+B]", bold.ToolTip);
        Assert.Equal("Tebal", System.Windows.Automation.AutomationProperties.GetName(bold));
        var italic = Descendants(editor).OfType<Button>().Single(b => Equals(b.Tag, HtmlCommands.Italic));
        Assert.Equal("Italic [Ctrl+I]", italic.ToolTip);
        Assert.Equal("Tidak ada yang dibatalkan.", editor.Reason("Nothing to undo."));
        Assert.Equal("Something else.", editor.Reason("Something else."));
        editor.TextResolver = null;
        bold = Descendants(editor).OfType<Button>().Single(b => Equals(b.Tag, HtmlCommands.Bold));
        Assert.Equal("Bold (Ctrl+B)", bold.ToolTip);
    });

    [Fact]
    public void Catalog_has_a_key_for_every_command_and_known_message()
    {
        foreach (var command in HtmlCommands.All)
            Assert.Equal(command.Label, HtmlEditorText.Defaults[HtmlEditorText.CommandKey(command.Id)]);
        Assert.Equal("Command.InsertRowAbove", HtmlEditorText.CommandKey(HtmlCommands.InsertRowAbove));
        Assert.Equal("Nothing to undo.", HtmlEditorText.Defaults["Message.NothingToUndo"]);
        Assert.All(HtmlEditorText.Defaults, pair => Assert.False(string.IsNullOrWhiteSpace(pair.Value)));
        Assert.All(HtmlEditorText.Defaults.Keys, key => Assert.Matches("^[A-Z][A-Za-z0-9]*(\\.[A-Z][A-Za-z0-9]*)+$", key));
    }

    [Fact]
    public Task Popup_scale_scales_menus_and_rejects_invalid_values() => SheetToolbarTests.OnSta(() =>
    {
        var editor = new HtmlEditor { PopupScale = 1.5 };
        var menu = new ContextMenu();
        editor.ScalePopup(menu);
        var transform = Assert.IsType<ScaleTransform>(menu.LayoutTransform);
        Assert.Equal(1.5, transform.ScaleX);
        editor.PopupScale = 1;
        editor.ScalePopup(menu);
        Assert.Same(Transform.Identity, menu.LayoutTransform);
        Assert.Throws<ArgumentException>(() => editor.PopupScale = 0);
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child)) yield return d;
        }
    }
}
