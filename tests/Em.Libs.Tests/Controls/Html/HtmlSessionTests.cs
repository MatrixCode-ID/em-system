using System.Text;
using Em.Controls.Html.Css;
using Em.Controls.Html.Editing;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;
using Xunit;

namespace Em.Libs.Tests.Controls.Html;

public sealed class HtmlSessionTests
{
    private const string Png1x1 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static HtmlPosition At(HtmlSession s, string text, int delta = 0, int occurrence = 0)
    {
        int seen = 0;
        foreach (var t in s.Document.Root.Descendants().OfType<HtmlText>())
        {
            int i = -1;
            while ((i = t.Text.IndexOf(text, i + 1, StringComparison.Ordinal)) >= 0)
                if (seen++ == occurrence) return new HtmlPosition(t, i + delta);
        }
        throw new InvalidOperationException($"'{text}' not found in {s.Html}");
    }

    private static void Select(HtmlSession s, string text)
    {
        var start = At(s, text);
        s.Selection = new HtmlSelection(start, start with { Offset = start.Offset + text.Length });
    }

    private static void Caret(HtmlSession s, string text, int delta = 0) => s.Selection = HtmlSelection.Caret(At(s, text, delta));

    [Fact]
    public void Typing_creates_a_paragraph_and_coalesces_undo()
    {
        var s = new HtmlSession();
        foreach (var ch in "Hello") Assert.True(s.InsertText(ch.ToString()).Accepted);
        Assert.Equal("<p>Hello</p>", s.Html);
        Assert.True(s.HasChanges);
        s.Undo();
        Assert.Equal(string.Empty, s.Html);
        s.Redo();
        Assert.Equal("<p>Hello</p>", s.Html);
    }

    [Fact]
    public void Enter_splits_blocks_and_backspace_joins_them()
    {
        var s = new HtmlSession("<p>Hello <b>bold</b> world</p><h1>Title</h1>");
        Caret(s, "old", 0);
        s.InsertParagraph();
        Assert.Equal("<p>Hello <b>b</b></p><p><b>old</b> world</p><h1>Title</h1>", s.Html);
        s.DeleteBackward();
        Assert.Equal("<p>Hello <b>bold</b> world</p><h1>Title</h1>", s.Html);
        Caret(s, "Title", 5);
        s.InsertParagraph();
        s.InsertText("next");
        Assert.Equal("<p>Hello <b>bold</b> world</p><h1>Title</h1><p>next</p>", s.Html);
        Caret(s, "Title", 0);
        s.DeleteBackward();
        Assert.Equal("<p>Hello <b>bold</b> worldTitle</p><p>next</p>", s.Html);
        s.InsertLineBreak();
        Assert.Equal("<p>Hello <b>bold</b> world<br>Title</p><p>next</p>", s.Html);
    }

    [Fact]
    public void Inline_formatting_toggles_on_ranges_and_at_the_caret()
    {
        var s = new HtmlSession("<p>Hello world</p>");
        Select(s, "world");
        s.ToggleBold();
        Assert.Equal("<p>Hello <b>world</b></p>", s.Html);
        Select(s, "wor");
        s.ToggleBold();
        Assert.Equal("<p>Hello wor<b>ld</b></p>", s.Html);
        s.SelectAll();
        s.ToggleInline(HtmlCommands.Italic, "i");
        Assert.Equal("<p><i>Hello wor<b>ld</b></i></p>", s.Html);
        s.ClearFormatting();
        Assert.Equal("<p>Hello world</p>", s.Html);
        Caret(s, "world", 5);
        s.ToggleBold();
        s.InsertText("!");
        Assert.Equal("<p>Hello world<b>!</b></p>", s.Html);
        Select(s, "Hello");
        s.ToggleInline(HtmlCommands.Superscript, "sup");
        s.ToggleInline(HtmlCommands.Subscript, "sub");
        Assert.Equal("<p><sub>Hello</sub> world<b>!</b></p>", s.Html);
    }

    [Fact]
    public void Style_based_formatting_sets_and_removes_properties()
    {
        var s = new HtmlSession("<p>alpha beta gamma</p>");
        Select(s, "beta");
        s.SetFontSize("12");
        Assert.Equal("<p>alpha <span style=\"font-size:12pt\">beta</span> gamma</p>", s.Html);
        s.SetTextColor("red");
        Assert.Equal("<p>alpha <span style=\"font-size:12pt;color:#ff0000\">beta</span> gamma</p>", s.Html);
        s.SetFontFamily("Times New Roman");
        Select(s, "be");
        s.SetTextColor(null);
        Assert.Contains("<span style=\"font-size:12pt;font-family:&quot;Times New Roman&quot;\">be</span>", s.Html);
        s.SelectAll();
        s.SetFontSize(null);
        s.SetTextColor(null);
        s.SetFontFamily(null);
        Assert.Equal("<p>alpha beta gamma</p>", s.Html);
        Assert.False(s.SetTextColor("not-a-colour").Accepted);
        Select(s, "gamma");
        s.SetHighlight("#ffff00");
        Assert.Equal("<p>alpha beta <span style=\"background-color:#ffff00\">gamma</span></p>", s.Html);
    }

    [Fact]
    public void Block_styles_alignment_indent_and_paragraph_format()
    {
        var s = new HtmlSession("<p>one</p><p>two</p>");
        Caret(s, "one");
        s.SetBlockStyle("h2");
        Assert.Equal("<h2>one</h2><p>two</p>", s.Html);
        s.SelectAll();
        s.SetBlockStyle("blockquote");
        Assert.Equal("<blockquote><h2>one</h2><p>two</p></blockquote>", s.Html);
        s.SetBlockStyle("blockquote");
        Assert.Equal("<h2>one</h2><p>two</p>", s.Html);
        Caret(s, "two");
        s.Align(CssTextAlign.Center);
        Assert.Equal("<h2>one</h2><p style=\"text-align:center\">two</p>", s.Html);
        s.Align(CssTextAlign.Left);
        s.IndentStep = 24;
        s.Indent();
        s.Indent();
        Assert.Equal("<h2>one</h2><p style=\"margin-left:48px\">two</p>", s.Html);
        s.Outdent();
        s.Outdent();
        s.Outdent();
        Assert.Equal("<h2>one</h2><p>two</p>", s.Html);
        s.ApplyParagraphFormat(new HtmlParagraphFormat { LeftIndent = 30, Special = HtmlSpecialIndent.Hanging, SpecialBy = 20, SpaceAfter = 6, LineSpacing = HtmlLineSpacing.OnePointFive });
        Assert.Equal("<h2>one</h2><p style=\"margin-left:30px;text-indent:-20px;padding-left:20px;margin-bottom:6px;line-height:1.5\">two</p>", s.Html);
        var f = s.GetParagraphFormat();
        Assert.Equal((30.0, HtmlSpecialIndent.Hanging, 20.0, HtmlLineSpacing.OnePointFive), (f.LeftIndent, f.Special, f.SpecialBy, f.LineSpacing));
        s.SetClass("note");
        Assert.Contains("class=\"note\"", s.Html);
    }

    [Fact]
    public void Lists_toggle_nest_and_leave()
    {
        var s = new HtmlSession("<p>a</p><p>b</p><p>c</p>");
        s.SelectAll();
        s.ToggleList(false);
        Assert.Equal("<ul><li>a</li><li>b</li><li>c</li></ul>", s.Html);
        Caret(s, "b");
        s.Indent();
        Assert.Equal("<ul><li>a<ul><li>b</li></ul></li><li>c</li></ul>", s.Html);
        s.Outdent();
        Assert.Equal("<ul><li>a</li><li>b</li><li>c</li></ul>", s.Html);
        s.SelectAll();
        s.ToggleList(true);
        Assert.Equal("<ol><li>a</li><li>b</li><li>c</li></ol>", s.Html);
        Caret(s, "c", 1);
        s.InsertParagraph();
        s.InsertParagraph(); // Enter in an empty item leaves the list
        Assert.Equal("<ol><li>a</li><li>b</li><li>c</li></ol><p></p>", s.Html);
        s.SelectAll();
        s.ToggleList(true); // a mixed selection becomes one list
        Assert.Equal("<ol><li>a</li><li>b</li><li>c</li><li></li></ol>", s.Html);
        s.ToggleList(true); // the same list type again removes it
        Assert.Equal("<p>a</p><p>b</p><p>c</p><p></p>", s.Html);
    }

    [Fact]
    public void Tables_insert_navigate_and_restructure()
    {
        var s = new HtmlSession("<p>x</p>");
        Caret(s, "x", 1);
        s.InsertTable(2, 2);
        Assert.Contains("<table style=\"border-collapse:collapse;width:100%\"><tbody><tr><td style=", s.Html);
        s.InsertText("A1");
        s.MoveToCell(false);
        s.InsertText("B1");
        s.MoveToCell(false);
        s.MoveToCell(false);
        s.MoveToCell(false); // last cell: adds a row
        var cells = () => s.Document.Root.Elements().Where(e => e.Name == "td").ToList();
        Assert.Equal(6, cells().Count);
        Caret(s, "A1");
        s.InsertColumn(true);
        Assert.Equal(9, cells().Count);
        s.DeleteColumn();
        Assert.Equal(6, cells().Count);
        Caret(s, "A1");
        s.MergeCells();
        Assert.Equal("2", cells()[0].GetAttribute("colspan"));
        Assert.Equal("A1<br>B1", HtmlSerializer.SerializeChildren(cells()[0]));
        s.SplitCell();
        Assert.Equal(6, cells().Count);
        s.SetColumnWidth(120);
        Assert.Contains("width:120px", cells()[0].GetAttribute("style"));
        s.SetCellShading("#eeeeee");
        Assert.Contains("background-color:#eeeeee", cells()[0].GetAttribute("style"));
        s.DeleteRow();
        Assert.Equal(4, cells().Count);
        s.DeleteTable();
        Assert.DoesNotContain("table", s.Html);
    }

    [Fact]
    public void Links_fields_and_pictures()
    {
        var s = new HtmlSession("<p>see docs here</p>");
        Select(s, "docs");
        Assert.False(s.InsertLink("javascript:alert(1)").Accepted);
        s.InsertLink("https://example.com/docs");
        Assert.Equal("<p>see <a href=\"https://example.com/docs\">docs</a> here</p>", s.Html);
        Caret(s, "docs", 2);
        s.RemoveLink();
        Assert.Equal("<p>see docs here</p>", s.Html);
        Caret(s, "here", 4);
        s.InsertField("CustomerName", "Customer Name");
        Assert.Equal("<p>see docs here<span data-field=\"CustomerName\">Customer Name</span></p>", s.Html);
        s.DeleteBackward();
        Assert.Equal("<p>see docs here</p>", s.Html);
        var png = Convert.FromBase64String(Png1x1);
        Assert.True(s.InsertImage(png, "dot").Accepted);
        Assert.Contains($"<img src=\"data:image/png;base64,{Png1x1}\" alt=\"dot\">", s.Html);
        Assert.False(s.InsertImage("<svg/>"u8.ToArray()).Accepted);
        s.MaxImageBytes = 10;
        Assert.False(s.InsertImage(png).Accepted);
        var img = s.Document.Root.Elements().Single(e => e.Name == "img");
        s.SetImageSize(img, 40, 30);
        Assert.Equal(("40", "30"), (img.GetAttribute("width"), img.GetAttribute("height")));
    }

    [Fact]
    public void Read_only_and_hidden_tools_reject_changes()
    {
        var s = new HtmlSession("<p>text</p>") { IsReadOnly = true };
        Assert.False(s.InsertText("x").Accepted);
        s.SelectAll();
        Assert.False(s.ToggleBold().Accepted);
        Assert.False(s.DeleteBackward().Accepted);
        Assert.Equal("<p>text</p>", s.GetSelectedHtml());
        Assert.True(s.CanExecute(HtmlCommands.Copy).Accepted);
        Assert.True(s.CanExecute(HtmlCommands.Find).Accepted);
        Assert.Equal("<p>text</p>", s.Html);

        var t = new HtmlSession("<p>text</p>") { Tools = HtmlEditorTools.All & ~HtmlEditorTools.TextStyle & ~HtmlEditorTools.Picture };
        t.SelectAll();
        Assert.False(t.ToggleBold().Accepted);
        Assert.False(t.InsertImage(Convert.FromBase64String(Png1x1)).Accepted);
        Caret(t, "text", 4);
        t.PasteHtml($"<b>bold</b><img src=\"data:image/png;base64,{Png1x1}\">");
        Assert.Equal("<p>textbold</p>", t.Html);
    }

    [Fact]
    public void Paste_cleans_word_and_plain_text()
    {
        const string word = "<html xmlns:o=\"urn:schemas-microsoft-com:office:office\"><head><style>p.MsoNormal{margin:0cm;font-family:Calibri} .red{color:red}</style></head><body>" +
                            "<!--StartFragment--><p class=MsoNormal><span class=red>Hello<o:p></o:p></span></p>" +
                            "<p class=MsoListParagraph style='mso-list:l0 level1 lfo1'><![if !supportLists]><span>·<span>&nbsp;&nbsp;</span></span><![endif]>first</p>" +
                            "<p class=MsoListParagraph style='mso-list:l0 level1 lfo1'><![if !supportLists]><span>·<span>&nbsp;</span></span><![endif]>second</p><!--EndFragment--></body></html>";
        var s = new HtmlSession();
        s.PasteHtml(word);
        Assert.Equal("<p style=\"font-family:Calibri\"><span style=\"color:red\">Hello</span></p><ul><li>first</li><li>second</li></ul>", s.Html);
        var p = new HtmlSession("<p>start</p>");
        Caret(p, "start", 5);
        p.PastePlainText("one\ntwo\n\nthree <b>");
        Assert.Equal("<p>start</p><p>one<br>two</p><p>three &lt;b&gt;</p>", p.Html);
        var cf = "Version:0.9\r\nStartHTML:0000000105\r\nEndHTML:0000000200\r\nStartFragment:0000000141\r\nEndFragment:0000000180\r\n<html><body><!--StartFragment--><i>x</i><!--EndFragment--></body></html>";
        Assert.Equal("<i>x</i>", HtmlPasteCleaner.Clean(cf));
    }

    [Fact]
    public void Selection_html_find_and_replace()
    {
        var s = new HtmlSession("<p>Alpha <b>beta</b> gamma</p><p>beta again</p>");
        s.Selection = new HtmlSelection(At(s, "ha", 1), At(s, "gam", 1));
        Assert.Equal("<p>a <b>beta</b> g</p>", s.GetSelectedHtml());
        Assert.Equal(2, s.FindAll("BETA").Count);
        Assert.Single(s.FindAll("BETA", matchCase: false, wholeWord: true).Where(m => m.Start.Node.Parent!.Name == "b"));
        Assert.Equal(2, s.ReplaceAll("beta", "delta"));
        Assert.Equal("<p>Alpha <b>delta</b> gamma</p><p>delta again</p>", s.Html);
        s.Undo();
        Assert.Equal("<p>Alpha <b>beta</b> gamma</p><p>beta again</p>", s.Html);
    }

    [Fact]
    public void Inliner_profiles_and_output_helpers()
    {
        const string css = "body { font-family: Arial } .note { color: #336699; margin: 0 } td.num { text-align: right; background-color: #eeeeee } table { border-collapse: collapse; width: 100% } td { border: 1px solid #999999; padding: 4px }";
        const string html = "<p class=\"note\">Hi <span data-field=\"Name\">Name</span></p><table><tr><td class=\"num\">1</td></tr></table>";
        var standard = HtmlCssInliner.Inline(html, css);
        Assert.StartsWith("<div style=\"font-family:Arial\">", standard);
        Assert.Contains("<p class=\"note\" style=\"color:#336699;margin:0\">", standard);
        var report = HtmlCssInliner.Inline(html, css, HtmlInlineProfile.Report);
        Assert.DoesNotContain("class=", report);
        Assert.Contains("align=\"right\"", report);
        Assert.Contains("<font face=\"Arial\">", report);
        var email = HtmlCssInliner.Inline(html, css, HtmlInlineProfile.Email);
        Assert.Contains("<table style=\"border-collapse:collapse;width:100%\" width=\"100%\" border=\"1\" cellpadding=\"4\" cellspacing=\"0\">", email);
        Assert.Contains("bgcolor=\"#eeeeee\"", email);

        Assert.Equal("<p>Hi [Name] &amp; [Other]</p>", HtmlFieldTokens.Convert("<p>Hi <span data-field=\"Name\">N</span> &amp; <span data-field=\"Other\">O</span></p>", n => $"[{n}]"));
        Assert.Equal("<p>Hi &lt;Ann&gt; O</p>", HtmlFieldTokens.Resolve("<p>Hi <span data-field=\"Name\">N</span> <span data-field=\"Other\">O</span></p>", n => n == "Name" ? "<Ann>" : null));
        Assert.Equal(["Name", "Other"], HtmlFieldTokens.Names("<p><span data-field=\"Name\">a</span><span data-field=\"Other\">b</span><span data-field=\"Name\">c</span></p>"));

        Assert.Equal("Title\n\nLine one\nline two\n\n• a\n• b\n\n1\t2", HtmlPlainText.ToPlainText("<h1>Title</h1><p>Line   one<br>line two</p><ul><li>a</li><li>b</li></ul><table><tr><td>1</td><td>2</td></tr></table>"));
        Assert.Equal("<p>a &amp; b<br>c</p><p>d &nbsp;e</p>", HtmlPlainText.FromPlainText("a & b\nc\n\nd  e"));

        var (mail, parts) = HtmlImages.ExtractEmbedded($"<p><img src=\"data:image/png;base64,{Png1x1}\"><img src=\"data:image/png;base64,{Png1x1}\"></p>");
        Assert.Single(parts);
        Assert.Equal("image/png", parts[0].MimeType);
        Assert.Equal("<p><img src=\"cid:image1@html.local\"><img src=\"cid:image1@html.local\"></p>", mail);
    }

    [Fact]
    public void Format_state_reports_the_caret_context()
    {
        var s = new HtmlSession("<ul><li><b>bold</b> <a href=\"https://x.test\">link</a></li></ul><table><tr><td>c</td></tr></table>");
        Caret(s, "bold", 2);
        var state = s.GetFormatState(new HtmlStyleResolver(HtmlBaseCss.Light, null, CssColorScheme.Light));
        Assert.True(state.Bold);
        Assert.Equal("ul", state.List);
        Caret(s, "link", 1);
        Assert.Equal("https://x.test", s.GetFormatState().LinkHref);
        Caret(s, "c");
        Assert.True(s.GetFormatState().InTable);
    }

    [Fact]
    public void Max_source_length_rejects_edits_that_lengthen_the_fragment_past_the_limit()
    {
        var s = new HtmlSession("<p>abc</p>") { MaxSourceLength = 14 };
        int beeps = 0;
        s.SourceLengthExceeded += (_, _) => beeps++;
        s.Selection = HtmlSelection.Caret(At(s, "abc", 3));
        Assert.True(s.InsertText("de").Accepted);   // <p>abcde</p> = 12
        Assert.True(s.InsertText("fg").Accepted);   // 14, at the limit
        var rejected = s.InsertText("h");
        Assert.False(rejected.Accepted);
        Assert.Equal("<p>abcdefg</p>", s.Html);
        Assert.Equal(1, beeps);
        Select(s, "abc");
        Assert.False(s.ToggleBold().Accepted);       // formatting that adds markup is rejected too
        Assert.Equal("<p>abcdefg</p>", s.Html);
        Assert.True(s.DeleteSelection().Accepted);   // deleting stays allowed
        Assert.True(s.Undo().Accepted);
        Assert.Equal("<p>abcdefg</p>", s.Html);

        s.Load("<p>" + new string('x', 40) + "</p>");  // longer stored content is shown as it is
        Assert.Equal(47, s.Html.Length);
        s.Selection = HtmlSelection.Caret(At(s, "x", 40));
        Assert.False(s.InsertText("y").Accepted);
        Assert.True(s.DeleteBackward().Accepted);
        s.MaxSourceLength = 0;
        Assert.True(s.InsertText("yy").Accepted);
    }
}
