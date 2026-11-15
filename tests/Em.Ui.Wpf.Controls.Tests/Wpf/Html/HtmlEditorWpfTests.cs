using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Html.Layout;
using Em.Controls.Html.Model;
using Em.Controls.Html.IO;
using Em.Ui.Wpf.Controls.Tests.Wpf;
using Em.Ui.Wpf.Controls;
using Xunit;

namespace Em.Ui.Wpf.Controls.Tests.Wpf;

public sealed class HtmlEditorWpfTests
{
    private const string Png1x1 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private sealed class Model : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;
        public string? Text
        {
            get;
            set { field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); Changes++; }
        }
        public int Changes { get; private set; }
    }

    private static HtmlEditor Create(string html = "<p>Hello world</p>", double width = 900)
    {
        var editor = new HtmlEditor { HtmlSource = html };
        editor.EnsureBuilt();
        editor.Measure(new Size(width, 500));
        editor.Arrange(new Rect(0, 0, width, 500));
        editor.UpdateLayout();
        return editor;
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = time };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static HtmlPosition At(HtmlEditor e, string text, int delta = 0)
    {
        foreach (var t in e.Session.Document.Root.Descendants().OfType<HtmlText>())
            if (t.Text.IndexOf(text, StringComparison.Ordinal) is var i and >= 0) return new HtmlPosition(t, i + delta);
        throw new InvalidOperationException(text);
    }

    [Fact]
    public Task Binding_pushes_after_the_idle_delay_and_on_flush() => SheetToolbarTests.OnSta(() =>
    {
        var model = new Model { Text = "<p>a</p>" };
        var editor = new HtmlEditor();
        editor.SetBinding(HtmlEditor.HtmlSourceProperty, new Binding(nameof(Model.Text)) { Source = model });
        editor.EnsureBuilt();
        Assert.Equal("<p>a</p>", editor.Session.Html);
        Assert.False(editor.HasChanges);
        int before = model.Changes;
        editor.Session.Selection = HtmlSelection.Caret(At(editor, "a", 1));
        editor.Session.InsertText("b");
        Assert.True(editor.HasChanges);
        Assert.Equal(before, model.Changes); // not yet: debounced
        Pump(TimeSpan.FromMilliseconds(500));
        Assert.Equal("<p>ab</p>", model.Text);
        editor.Session.InsertText("c");
        editor.Flush();
        Assert.Equal("<p>abc</p>", model.Text);
        Assert.Equal("<p>abc</p>", editor.Session.Html); // pushing does not reload the session
        Assert.True(editor.HasChanges);
        model.Text = "<p>new</p>";
        Assert.Equal("<p>new</p>", editor.Session.Html);
        Assert.False(editor.HasChanges);
        model.Text = null;
        Assert.Equal(string.Empty, editor.Session.Html);
    });

    [Fact]
    public Task Flush_and_picture_insertion_are_safe_from_background_threads() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create("<p>x</p>");
        editor.Session.Selection = HtmlSelection.Caret(At(editor, "x", 1));
        editor.Session.InsertText("y");
        var path = Path.Combine(Path.GetTempPath(), $"mg-html-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(path, Convert.FromBase64String(Png1x1));
        try
        {
            var flush = Task.Run(editor.Flush);
            var insert = Task.Run(() => editor.InsertPictureFileAsync(path));
            var frame = new DispatcherFrame();
            Task.WhenAll(flush, insert).ContinueWith(_ => frame.Continue = false, TaskScheduler.Default);
            Dispatcher.PushFrame(frame);
            Assert.True(flush.IsCompletedSuccessfully);
            Assert.Null(insert.Result);
            Assert.Contains("<img src=\"data:image/png;base64,", editor.Session.Html);
            Assert.StartsWith("<p>xy", editor.HtmlSource);
        }
        finally
        {
            File.Delete(path);
        }
    });

    [Fact]
    public Task Read_only_keeps_non_mutating_tools_and_rejects_shortcuts() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create();
        editor.IsReadOnly = true;
        Assert.True(editor.Session.IsReadOnly);
        Assert.Equal(new[] { HtmlCommands.Copy, HtmlCommands.Find, HtmlCommands.Source, HtmlCommands.PaperView }, editor.Toolbar!.VisibleCommandIds.ToArray());
        editor.Session.SelectAll();
        editor.HandleKey(Key.B, ModifierKeys.Control);
        editor.HandleKey(Key.Back, ModifierKeys.None);
        Assert.Equal("<p>Hello world</p>", editor.Session.Html);
        Assert.True(editor.CanRun(HtmlCommands.Copy));
        Assert.False(editor.CanRun(HtmlCommands.Bold));
    });

    [Fact]
    public Task Tools_and_ShowToolbar_control_the_bar_and_the_shortcuts() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create();
        editor.Tools = HtmlEditorTools.History | HtmlEditorTools.TextStyle | HtmlEditorTools.List;
        var ids = editor.Toolbar!.Groups.SelectMany(g => g.Ids).ToHashSet();
        Assert.Contains(HtmlCommands.Bold, ids);
        Assert.DoesNotContain(HtmlCommands.Picture, ids);
        Assert.DoesNotContain(HtmlCommands.FontFamily, ids);
        editor.Session.SelectAll();
        editor.HandleKey(Key.K, ModifierKeys.Control); // Link is hidden: nothing happens
        editor.HandleKey(Key.E, ModifierKeys.Control); // Alignment is hidden
        Assert.Equal("<p>Hello world</p>", editor.Session.Html);
        editor.ShowToolbar = false;
        Assert.Equal(Visibility.Collapsed, editor.Toolbar.Visibility);
        editor.HandleKey(Key.B, ModifierKeys.Control);
        Assert.Equal("<p><b>Hello world</b></p>", editor.Session.Html);
    });

    [Fact]
    public Task Narrow_widths_move_trailing_groups_into_more() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create();
        editor.Toolbar!.Fit(1600);
        Assert.Empty(editor.Toolbar.OverflowCommandIds);
        editor.Toolbar.Fit(480);
        var overflow = editor.Toolbar.OverflowCommandIds.ToList();
        Assert.Contains(HtmlCommands.PaperView, overflow);
        Assert.Contains(HtmlCommands.Undo, editor.Toolbar.VisibleCommandIds);
    });

    [Fact]
    public Task Theme_and_paper_view_select_base_css_and_contrast_correction() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create("<p><span style=\"color:#1F3864\">navy</span></p>");
        Assert.Equal(CssColorScheme.Light, editor.Styles.Scheme);
        GridTheme.SetMode(editor, GridThemeMode.Dark);
        Assert.True(editor.IsDark);
        Assert.Equal(CssColorScheme.Dark, editor.Styles.Scheme);
        editor.Measure(new Size(900, 500));
        editor.Arrange(new Rect(0, 0, 900, 500));
        var run = editor.Surface!.Layout!.Lines[0].Runs.OfType<HtmlTextRun>().First();
        Assert.True(CssColor.Contrast(run.Color, HtmlBaseCss.DarkColors.Canvas) >= 4.5);
        editor.PaperView = true;
        editor.Measure(new Size(900, 500));
        editor.Arrange(new Rect(0, 0, 900, 500));
        Assert.Equal(CssColorScheme.Light, editor.Styles.Scheme);
        Assert.Equal(CssColor.Parse("#1F3864"), editor.Surface.Layout!.Lines[0].Runs.OfType<HtmlTextRun>().First().Color);
        Assert.Equal("<p><span style=\"color:#1F3864\">navy</span></p>", editor.Session.Html); // the theme never changes the content
    });

    [Fact]
    public Task Editor_follows_the_palette_of_its_parent_without_changing_the_content() => SheetToolbarTests.OnSta(() =>
    {
        // A host that writes its own palette brushes (GridTheme.UseHostPalette) keeps GridTheme.Mode at Light.
        const string html = "<p><span style=\"color:#1F3864\">navy</span> note</p>";
        var host = new System.Windows.Controls.Border();
        host.Resources[GridTheme.SurfaceKey] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1E, 0x1E, 0x1E));
        var editor = new HtmlEditor { HtmlSource = html };
        host.Child = editor;
        editor.EnsureBuilt();
        Assert.Equal(GridThemeMode.Light, GridTheme.GetMode(editor));
        Assert.True(editor.IsDark);
        Assert.Equal(CssColorScheme.Dark, editor.Styles.Scheme);

        host.Resources[GridTheme.SurfaceKey] = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Colors.White);
        Assert.False(editor.IsDark);
        Assert.Equal(CssColorScheme.Light, editor.Styles.Scheme);

        // The base CSS and the contrast correction style the view only; HtmlSource keeps the fragment as it was.
        editor.Flush();
        Assert.Equal(html, editor.HtmlSource);
        Assert.Equal(html, editor.Session.Html);
        Assert.DoesNotContain("background-color", editor.HtmlSource, StringComparison.Ordinal);
    });

    [Fact]
    public Task Max_source_length_stops_typing_at_the_limit_and_keeps_longer_bound_values() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create("<p>ab</p>");
        editor.MaxSourceLength = 12;
        editor.Session.Selection = HtmlSelection.Caret(At(editor, "ab", 2));
        Assert.True(editor.Session.InsertText("cde").Accepted);   // <p>abcde</p> = 12
        Assert.False(editor.Session.InsertText("f").Accepted);
        editor.Flush();
        Assert.Equal("<p>abcde</p>", editor.HtmlSource);
        editor.HtmlSource = "<p>" + new string('x', 30) + "</p>";
        Assert.Equal(editor.HtmlSource, editor.Session.Html);
        Assert.Throws<ArgumentException>(() => editor.MaxSourceLength = -1);
    });

    [Fact]
    public Task Source_mode_edits_the_fragment_as_one_undo_step() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create("<h1>T</h1><p>a</p>");
        editor.ViewMode = HtmlViewMode.Source;
        Assert.Equal("<h1>T</h1>\n<p>a</p>", editor.SourceView!.Text);
        Assert.False(editor.CanRun(HtmlCommands.Bold));
        Assert.True(editor.CanRun(HtmlCommands.Source));
        editor.SourceView.Text = "<h1>T</h1>\n<p onclick=\"x()\">b<script>alert(1)</script></p>";
        editor.ViewMode = HtmlViewMode.Design;
        Assert.Equal("<h1>T</h1><p>b</p>", editor.Session.Html);
        editor.Session.Undo();
        Assert.Equal("<h1>T</h1><p>a</p>", editor.Session.Html);
        var kinds = HtmlSourceView.Tokenize("<p class=\"x\">a&amp;b</p>").Select(t => t.Kind).ToArray();
        Assert.Equal(new[] { 2, 3, 4, 5, 6, 2, 5 }, kinds);
    });

    [Fact]
    public Task Keyboard_editing_and_class_styles_from_css() => SheetToolbarTests.OnSta(() =>
    {
        var editor = Create("<table><tr><td>a</td><td>b</td></tr></table><p>x</p>");
        editor.Css = ".note { color: green } td.num { text-align: right }";
        Assert.Contains(HtmlCommands.ClassStyle, editor.Toolbar!.Groups.SelectMany(g => g.Ids));
        editor.Session.Selection = HtmlSelection.Caret(At(editor, "a", 1));
        editor.HandleKey(Key.Tab, ModifierKeys.None);
        Assert.Equal("b", editor.Session.GetSelectedText());
        editor.HandleKey(Key.Tab, ModifierKeys.None); // last cell: new row
        Assert.Equal(4, editor.Session.Document.Root.Elements().Count(e => e.Name == "td"));
        editor.Session.Selection = HtmlSelection.Caret(At(editor, "x", 1));
        editor.HandleKey(Key.Enter, ModifierKeys.None);
        editor.Session.InsertText("y");
        editor.HandleKey(Key.Tab, ModifierKeys.None);
        Assert.EndsWith("<p>x</p><p style=\"margin-left:40px\">y</p>", editor.Session.Html);
        editor.HandleKey(Key.Left, ModifierKeys.Shift);
        Assert.Equal("y", editor.Session.GetSelectedText());
    });

    [Fact]
    public Task Clipboard_html_offsets_frame_the_fragment() => SheetToolbarTests.OnSta(() =>
    {
        var block = HtmlEditor.ClipboardHtml("<p>é <b>x</b></p>");
        Assert.Equal("<p>é <b>x</b></p>", HtmlPasteCleaner.Clean(block));
        var bytes = System.Text.Encoding.UTF8.GetBytes(block);
        int start = int.Parse(System.Text.RegularExpressions.Regex.Match(block, @"StartFragment:(\d+)").Groups[1].Value);
        int end = int.Parse(System.Text.RegularExpressions.Regex.Match(block, @"EndFragment:(\d+)").Groups[1].Value);
        Assert.Equal("<p>é <b>x</b></p>", System.Text.Encoding.UTF8.GetString(bytes, start, end - start));
    });
}
