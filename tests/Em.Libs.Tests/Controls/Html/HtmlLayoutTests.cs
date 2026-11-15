using Em.Editing;
using Em.Controls.Html.Css;
using Em.Controls.Html.Layout;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Xunit;

namespace Em.Libs.Tests.Controls.Html;

public sealed class HtmlLayoutTests
{
    private const string Png1x1 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static (HtmlDocument Doc, HtmlLayout Layout) Lay(string html, double width = 400, string? css = null,
        HtmlLayoutOptions? options = null, CssColorScheme scheme = CssColorScheme.Light)
    {
        var doc = HtmlParser.Parse(html);
        var styles = new HtmlStyleResolver(scheme == CssColorScheme.Dark ? HtmlBaseCss.Dark : HtmlBaseCss.Light, css, scheme);
        var layout = new HtmlLayoutEngine(BundledFontProvider.Instance).Layout(doc, styles, width, options);
        return (doc, layout);
    }

    private static string LineText(HtmlLine line) =>
        string.Concat(line.Runs.Select(r => r is HtmlTextRun t ? t.Text : r is HtmlAtomRun { Caption: { } c } ? "[" + c + "]" : ""));

    [Fact]
    public void Paragraphs_wrap_within_the_width_and_keep_all_text()
    {
        const string text = "The quick brown fox jumps over the lazy dog and keeps running through the long grass until evening.";
        var (_, layout) = Lay($"<p>{text}</p>", 160);
        Assert.True(layout.Lines.Count >= 3);
        foreach (var line in layout.Lines)
        {
            var visible = line.Runs.OfType<HtmlTextRun>().Sum(r => r.Text.TrimEnd().Length == r.Text.Length ? r.Width : r.CaretOffsets[r.Text.TrimEnd().Length]);
            Assert.True(visible <= 160.5, $"line width {visible}");
        }
        Assert.Equal(text, string.Concat(layout.Lines.Select(LineText)).TrimEnd());
        Assert.True(layout.Lines.Zip(layout.Lines.Skip(1)).All(p => p.Second.Bounds.Y >= p.First.Bounds.Bottom - 0.01));
    }

    [Fact]
    public void White_space_collapses_except_in_pre()
    {
        var (_, layout) = Lay("<p>  a   b\n\t c  </p><div style=\"white-space:pre\">x  y\nz</div>", 400);
        Assert.Equal("a b c", LineText(layout.Lines[0]).Trim());
        Assert.Equal("x  y", LineText(layout.Lines[1]).TrimEnd('\n'));
        Assert.Equal("z", LineText(layout.Lines[2]));
    }

    [Fact]
    public void Alignment_and_justification_place_the_lines()
    {
        var (_, centered) = Lay("<p style=\"text-align:center\">mid</p>", 300);
        var run = centered.Lines[0].Runs[0];
        var content = centered.Lines[0].Bounds;
        Assert.Equal(content.X + (content.Width - run.Width) / 2, run.X, 1);

        const string text = "Justified text spreads the spaces of every wrapped line except the last line of the paragraph.";
        var (_, justified) = Lay($"<p style=\"text-align:justify\">{text}</p>", 180);
        Assert.True(justified.Lines.Count >= 3);
        for (int i = 0; i < justified.Lines.Count; i++)
        {
            var line = justified.Lines[i];
            var last = (HtmlTextRun)line.Runs[^1];
            int trimmed = last.Text.TrimEnd().Length;
            double right = last.X + last.CaretOffsets[trimmed];
            if (i < justified.Lines.Count - 1)
                Assert.Equal(line.Bounds.Right, right, 0.5);
            else
                Assert.True(right < line.Bounds.Right - 5);
        }
    }

    [Fact]
    public void Lists_get_markers_outside_the_content()
    {
        var (_, layout) = Lay("<ol start=\"3\"><li>a</li><li>b</li></ol><ul><li>c<ul><li>d</li></ul></li></ul><ol style=\"list-style-type:upper-roman\"><li>e</li></ol>");
        var items = layout.Root.Descendants().Where(b => b.Kind == HtmlBoxKind.ListItem).ToList();
        Assert.Equal(["3.", "4.", "•", "◦", "I."], items.Select(i => i.Marker));
        Assert.All(items, i => Assert.True(i.MarkerX < i.Content.X));
        Assert.True(items[3].Content.X > items[2].Content.X);
    }

    [Fact]
    public void Tables_size_columns_span_cells_and_align_rows()
    {
        var (doc, layout) = Lay("<table style=\"border-collapse:collapse\"><tr><td style=\"border:1px solid\">short</td><td style=\"border:1px solid\">a much longer cell text</td></tr>" +
                                "<tr><td colspan=\"2\" style=\"border:1px solid\">spanning cell</td></tr><tr><td>x</td><td rowspan=\"1\">y</td></tr></table>", 300);
        var table = layout.Root.Descendants().Single(b => b.Kind == HtmlBoxKind.Table);
        Assert.True(table.Bounds.Width <= 300.01);
        var cells = table.Children.Where(c => c.Kind == HtmlBoxKind.TableCell).ToList();
        Assert.Equal(6 - 1, cells.Count);
        Assert.Equal(cells[0].Bounds.Y, cells[1].Bounds.Y, 3);
        Assert.Equal(cells[0].Bounds.Height, cells[1].Bounds.Height, 3);
        Assert.True(cells[1].Bounds.Width > cells[0].Bounds.Width);
        Assert.Equal(cells[0].Bounds.X, cells[2].Bounds.X, 3);
        Assert.Equal(cells[1].Bounds.Right, cells[2].Bounds.Right, 3);
        Assert.Equal(cells[0].Bounds.Right - 1, cells[1].Bounds.X, 3); // collapsed borders overlap
        // narrow: the long cell wraps instead of overflowing
        var (_, narrow) = Lay("<table><tr><td>one two three four five six seven</td><td>x</td></tr></table>", 120);
        Assert.True(narrow.Root.Descendants().Single(b => b.Kind == HtmlBoxKind.Table).Bounds.Width <= 120.01);
    }

    [Fact]
    public void Fixed_and_percent_widths_are_respected()
    {
        var (_, layout) = Lay("<table style=\"width:100%;table-layout:fixed;border-spacing:0\"><tr><td style=\"width:100px;padding:0\">a</td><td style=\"padding:0\">b</td></tr></table>", 400);
        var cells = layout.Root.Descendants().Where(b => b.Kind == HtmlBoxKind.TableCell).ToList();
        Assert.Equal(100, cells[0].Bounds.Width, 1);
        Assert.Equal(300, cells[1].Bounds.Width, 1);
    }

    [Fact]
    public void Pictures_and_fields_are_atomic_runs()
    {
        var known = new HashSet<string> { "Customer" };
        var (_, layout) = Lay($"<p>a<img src=\"data:image/png;base64,{Png1x1}\" width=\"10\">b<img src=\"cid:x\"><span data-field=\"Customer\">Customer Name</span>" +
                              "<span data-field=\"Old\">Old</span></p>", 600, options: new HtmlLayoutOptions { KnownFields = known });
        var atoms = layout.Lines.SelectMany(l => l.Runs).OfType<HtmlAtomRun>().ToList();
        Assert.Equal(4, atoms.Count);
        Assert.Equal((10.0, 10.0), (atoms[0].Width, atoms[0].Height));
        Assert.NotNull(atoms[0].ImageData);
        Assert.Equal(24, atoms[1].Width);
        Assert.Null(atoms[1].ImageData);
        Assert.Equal("Customer Name", atoms[2].Caption);
        Assert.False(atoms[2].IsInvalidField);
        Assert.True(atoms[3].IsInvalidField);
        Assert.True(atoms[2].Width > atoms[2].CaptionGlyphs.Sum(g => g.Advance));
        Assert.Equal(HtmlBaseCss.LightColors.ChipFill, atoms[2].Background);
    }

    [Fact]
    public void Caret_positions_round_trip_through_hit_testing()
    {
        var (doc, layout) = Lay("<p>Hello <b>bold</b> world, wrapping onto a second line here.</p><p></p><p>x<br>y</p>", 150);
        foreach (var text in doc.Root.Descendants().OfType<HtmlText>())
        {
            for (int i = 0; i <= text.Text.Length; i++)
            {
                var pos = new HtmlPosition(text, i);
                var rect = layout.CaretRect(pos);
                if (rect is null) continue;
                var hit = layout.HitTest(rect.Value.X, rect.Value.Y + rect.Value.Height / 2);
                Assert.NotNull(hit);
                var back = layout.CaretRect(hit.Value)!.Value;
                Assert.Equal(rect.Value.X, back.X, 0.5);
                Assert.Equal(rect.Value.Y, back.Y, 0.5);
            }
        }
        var empty = (HtmlElement)doc.Root.Children[1];
        var emptyRect = layout.CaretRect(new HtmlPosition(empty, 0));
        Assert.NotNull(emptyRect);
        Assert.True(emptyRect.Value.Height > 0);
        Assert.Equal(new HtmlPosition(empty, 0), layout.HitTest(5, emptyRect.Value.Y + 2));
    }

    [Fact]
    public void Selection_rectangles_cover_the_range_per_line()
    {
        var (doc, layout) = Lay("<p>first line of text that wraps around</p>", 120);
        var t = doc.Root.Descendants().OfType<HtmlText>().Single();
        var rects = layout.SelectionRects(new HtmlPosition(t, 2), new HtmlPosition(t, t.Text.Length - 2));
        Assert.Equal(layout.Lines.Count, rects.Count);
        Assert.Empty(layout.SelectionRects(new HtmlPosition(t, 3), new HtmlPosition(t, 3)));
    }

    [Fact]
    public void Hidden_elements_indents_and_page_breaks()
    {
        var (_, layout) = Lay("<p style=\"display:none\">gone</p><p style=\"text-indent:-20px;padding-left:20px\">hanging indent text that wraps to the next line</p>" +
                              "<p style=\"page-break-before:always\">after</p>", 150);
        Assert.DoesNotContain(layout.Lines, l => LineText(l).Contains("gone", StringComparison.Ordinal));
        var hanging = layout.Lines.Where(l => l.Block.Element?.GetAttribute("style")?.Contains("hanging") != true).Take(2).ToList();
        Assert.True(layout.Lines[0].Runs[0].X < layout.Lines[1].Runs[0].X - 15);
        Assert.Contains(layout.Root.Descendants(), b => b.PageBreakBefore);
    }

    [Fact]
    public void Explicit_dark_text_is_corrected_only_in_the_dark_view()
    {
        const string html = "<p><span style=\"color:#1F3864\">navy</span> plain</p>";
        var options = new HtmlLayoutOptions { ContrastCorrection = true };
        var (_, dark) = Lay(html, options: options, scheme: CssColorScheme.Dark);
        var runs = dark.Lines[0].Runs.OfType<HtmlTextRun>().ToList();
        Assert.True(CssColor.Contrast(runs[0].Color, HtmlBaseCss.DarkColors.Canvas) >= 4.5);
        Assert.Equal(HtmlBaseCss.DarkColors.Text, runs[1].Color);
        var (_, light) = Lay(html, options: options);
        Assert.Equal(CssColor.Parse("#1F3864"), light.Lines[0].Runs.OfType<HtmlTextRun>().First().Color);
    }

    [Fact]
    public void Intrinsic_widths_measure_the_longest_word_and_the_whole_line()
    {
        var doc = HtmlParser.Parse("<p>short longestword tiny</p>");
        var styles = new HtmlStyleResolver(HtmlBaseCss.Light, null, CssColorScheme.Light);
        var (min, max) = new HtmlLayoutEngine(BundledFontProvider.Instance).MeasureIntrinsic(doc, styles);
        Assert.True(min > 0 && max > min);
        var full = Lay("<p>short longestword tiny</p>", 2000).Layout;
        Assert.Single(full.Lines);
    }
}
