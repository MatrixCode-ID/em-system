using Em.Controls.Html.Css;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Xunit;

namespace Em.Libs.Tests.Controls.Html;

public sealed class HtmlCssTests
{
    private static (HtmlDocument Doc, HtmlStyleResolver Styles) Load(string html, string? css, string? baseCss = null,
        CssColorScheme scheme = CssColorScheme.Light)
    {
        var doc = HtmlParser.Parse(html);
        return (doc, new HtmlStyleResolver(baseCss ?? HtmlBaseCss.Light, css, scheme));
    }

    private static HtmlElement Find(HtmlDocument doc, string name, int index = 0) =>
        doc.Root.Elements().Where(e => e.Name == name).ElementAt(index);

    [Theory]
    [InlineData("red", 255, 0, 0, 255)]
    [InlineData("#0f0", 0, 255, 0, 255)]
    [InlineData("#0000ff80", 0, 0, 255, 128)]
    [InlineData("rgb(10, 20, 30)", 10, 20, 30, 255)]
    [InlineData("rgba(10,20,30,0.5)", 10, 20, 30, 128)]
    [InlineData("rgb(100% 0% 0% / 50%)", 255, 0, 0, 128)]
    [InlineData("hsl(120, 100%, 50%)", 0, 255, 0, 255)]
    [InlineData("hsla(240deg 100% 50% / 1)", 0, 0, 255, 255)]
    [InlineData("RebeccaPurple", 102, 51, 153, 255)]
    [InlineData("transparent", 0, 0, 0, 0)]
    public void Colours_parse(string text, int r, int g, int b, int a)
    {
        Assert.True(CssColor.TryParse(text, out var c));
        Assert.Equal(new CssColor((byte)r, (byte)g, (byte)b, (byte)a), c);
    }

    [Fact]
    public void Contrast_correction_keeps_hue_and_reaches_the_ratio()
    {
        var navy = CssColor.Parse("#1F3864");
        var dark = CssColor.Parse("#0C0E13");
        Assert.True(CssColor.Contrast(navy, dark) < 4.5);
        var fixedColor = CssColor.EnsureContrast(navy, dark);
        Assert.True(CssColor.Contrast(fixedColor, dark) >= 4.5);
        Assert.InRange(Math.Abs(fixedColor.ToHsl().Hue - navy.ToHsl().Hue), 0, 3);
        Assert.Equal(navy, CssColor.EnsureContrast(navy, CssColor.White));
        var yellow = CssColor.Parse("#FFFF00");
        Assert.True(CssColor.Contrast(CssColor.EnsureContrast(yellow, CssColor.White), CssColor.White) >= 4.5);
    }

    [Fact]
    public void Selectors_match_and_rank_by_specificity()
    {
        var css = "p { color: red } .note { color: green } p.note { color: blue } #x { color: purple } div > p { font-size: 20px } " +
                  "div p { font-weight: bold } td:first-child { text-align: right } tr:nth-child(even) td { background-color: #eee } " +
                  "[data-field] { font-style: italic } a[href=\"#top\"] { color: orange }";
        var (doc, styles) = Load("<div><p class=\"note\">a</p><p id=\"x\" class=\"note\">b</p><blockquote><p>c</p></blockquote></div>" +
                                 "<table><tr><td>1</td><td>2</td></tr><tr><td>3</td></tr></table><p><span data-field=\"F\">F</span><a href=\"#top\">t</a></p>", css);
        var p0 = styles.Resolve(Find(doc, "p", 0));
        Assert.Equal(CssColor.Parse("blue"), p0.Color);
        Assert.Equal(20, p0.FontSize);
        Assert.True(p0.Bold);
        Assert.Equal(CssColor.Parse("purple"), styles.Resolve(Find(doc, "p", 1)).Color);
        var p2 = styles.Resolve(Find(doc, "p", 2));
        Assert.NotEqual(20, p2.FontSize); // blockquote p is not a child of div
        Assert.True(p2.Bold); // but it is a descendant
        Assert.Equal(CssTextAlign.Right, styles.Resolve(Find(doc, "td", 0)).TextAlign);
        Assert.Equal(CssTextAlign.Left, styles.Resolve(Find(doc, "td", 1)).TextAlign);
        Assert.Equal(CssColor.Parse("#eee"), styles.Resolve(Find(doc, "td", 2)).BackgroundColor);
        Assert.True(styles.Resolve(Find(doc, "span")).Italic);
        Assert.Equal(CssColor.Parse("orange"), styles.Resolve(Find(doc, "a")).Color);
    }

    [Fact]
    public void Cascade_order_is_base_then_css_then_inline_and_important_wins()
    {
        var (doc, styles) = Load("<p style=\"color: red\">a</p><p class=\"k\" style=\"color: red\">b</p>",
            ".k { color: green !important } p { color: blue }", "p { color: gray } body { color: black }");
        Assert.Equal(CssColor.Parse("red"), styles.Resolve(Find(doc, "p", 0)).Color);
        Assert.True(styles.Resolve(Find(doc, "p", 0)).ColorFromContent);
        Assert.Equal(CssColor.Parse("green"), styles.Resolve(Find(doc, "p", 1)).Color);
        var (doc2, styles2) = Load("<p>x</p>", "p { color: blue }", "p { color: gray }");
        Assert.Equal(CssColor.Parse("blue"), styles2.Resolve(Find(doc2, "p")).Color);
        Assert.False(styles2.Resolve(Find(doc2, "p")).ColorFromContent);
    }

    [Fact]
    public void Inheritance_units_and_shorthands_compute()
    {
        var (doc, styles) = Load("<div><p><i>t</i></p><ul><li>x</li></ul></div>",
            "div { font-size: 10pt; line-height: 1.5; color: #123456; margin: 1px 2px 3px; border: 2px dashed red; padding: 5% }" +
            " p { font-size: 1.5em; text-indent: -2em; padding-left: 2em } li { list-style: square inside }");
        var div = styles.Resolve(Find(doc, "div"));
        Assert.Equal(96.0 / 72 * 10, div.FontSize, 3);
        Assert.Equal(div.FontSize * 1.5, div.LineHeight!.Value, 3);
        Assert.Equal(new CssLength(CssLengthKind.Pixels, 2), div.Margin.Right);
        Assert.Equal(new CssLength(CssLengthKind.Pixels, 2), div.Margin.Left);
        Assert.Equal(new CssLength(CssLengthKind.Pixels, 3), div.Margin.Bottom);
        Assert.Equal(CssBorderStyle.Dashed, div.Border.Left.Style);
        Assert.Equal(2, div.Border.Top.Width);
        Assert.Equal(CssLengthKind.Percent, div.Padding.Top.Kind);
        var p = styles.Resolve(Find(doc, "p"));
        Assert.Equal(div.FontSize * 1.5, p.FontSize, 3);
        Assert.Equal(p.FontSize * 1.5, p.LineHeight!.Value, 3); // the factor is inherited, not the pixels
        Assert.Equal(-2 * p.FontSize, p.TextIndent.Value, 3);
        Assert.Equal(CssColor.Parse("#123456"), styles.Resolve(Find(doc, "i")).Color);
        Assert.Equal(CssBorderStyle.None, styles.Resolve(Find(doc, "i")).Border.Top.Style);
        var li = styles.Resolve(Find(doc, "li"));
        Assert.Equal("square", li.ListStyleType);
        Assert.True(li.ListStyleInside);
        Assert.Equal(CssDisplay.ListItem, li.Display);
    }

    [Fact]
    public void Media_queries_select_the_colour_scheme()
    {
        const string css = "p { color: black } @media (prefers-color-scheme: dark) { p { color: white } } @media print { p { color: red } }" +
                           " @font-face { font-family: x; src: url(x.woff) } @import url(y.css);";
        var (doc, light) = Load("<p>x</p>", css);
        Assert.Equal(CssColor.Black, light.Resolve(Find(doc, "p")).Color);
        var dark = new HtmlStyleResolver(HtmlBaseCss.Dark, css, CssColorScheme.Dark);
        Assert.Equal(CssColor.White, dark.Resolve(Find(doc, "p")).Color);
    }

    [Fact]
    public void Unsupported_selectors_drop_their_rule_and_unknown_properties_are_kept()
    {
        var sheet = CssStylesheet.Parse("p::before { content: 'x' } p + p { color: red } a:hover { color: red } .ok { color: red; transform: rotate(3deg) }");
        Assert.Single(sheet.Rules);
        var (doc, styles) = Load("<p class=\"ok\">x</p>", ".ok { color: red; transform: rotate(3deg) }");
        Assert.Equal("rotate(3deg)", styles.Resolve(Find(doc, "p")).Declared["transform"]);
    }

    [Fact]
    public void Class_styles_are_listed_for_the_toolbar()
    {
        var sheet = CssStylesheet.Parse(".note { } td.num { } table.grid td { } .a.b { } p, .warning { } .note { }");
        Assert.Equal([("note", (string?)null), ("num", "td"), ("warning", null)], sheet.ClassStyles());
    }

    [Fact]
    public void User_agent_defaults_and_base_css_apply()
    {
        var (doc, styles) = Load("<h1>t</h1><p>a <b>b</b> <a href=\"https://x.test\">l</a> <sub>s</sub></p><span data-field=\"F\">F</span>", null);
        var h1 = styles.Resolve(Find(doc, "h1"));
        Assert.True(h1.Bold);
        Assert.Equal(2 * (96.0 / 72 * 10), h1.FontSize, 3);
        Assert.Equal(CssDisplay.Block, h1.Display);
        Assert.Equal(new[] { "Segoe UI", "Arial", "sans-serif" }, styles.Resolve(doc.Root).FontFamilies);
        Assert.Equal(HtmlBaseCss.LightColors.Link, styles.Resolve(Find(doc, "a")).Color);
        Assert.True(styles.Resolve(Find(doc, "a")).EffectiveDecoration.HasFlag(CssTextDecoration.Underline));
        Assert.Equal(CssVerticalAlign.Sub, styles.Resolve(Find(doc, "sub")).VerticalAlign);
        Assert.Equal(HtmlBaseCss.LightColors.ChipFill, styles.Resolve(Find(doc, "span")).BackgroundColor);
        Assert.Equal(CssDisplay.Inline, styles.Resolve(Find(doc, "b")).Display);
    }
}
