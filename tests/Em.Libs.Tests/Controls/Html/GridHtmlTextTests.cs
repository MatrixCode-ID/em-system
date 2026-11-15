using Em.Controls.Grid;
using Em.Controls.Html.IO;
using Xunit;

namespace Em.Libs.Tests.Controls.Html;

public sealed class GridHtmlTextTests
{
    [Theory]
    [InlineData("<p>Hello</p>", true)]
    [InlineData("Line one<br>line two", true)]
    [InlineData("Tom &amp; Jerry", true)]
    [InlineData("<!-- note -->", true)]
    [InlineData("a < b and c > d", false)]
    [InlineData("R&D budget", false)]
    [InlineData("plain\nmulti-line", false)]
    [InlineData("", false)]
    public void Markup_detection_separates_html_from_plain_text(string text, bool expected) =>
        Assert.Equal(expected, GridHtmlText.IsMarkup(text));

    [Fact]
    public void Html_text_converts_to_plain_text_and_columns_default_to_plain()
    {
        Assert.Equal("Rush order\n\n• Pack", GridHtmlText.ToPlainText("<p><b>Rush</b> order</p><ul><li>Pack</li></ul>"));
        Assert.Equal("a < b", GridHtmlText.ToPlainText("a < b"));
        Assert.Equal("", GridHtmlText.ToPlainText(null));
        Assert.Equal(GridTextFormat.Plain, new GridColumn("Note", "Note", GridValueKind.Text).TextFormat);

        // The neutral column format keeps the value; the WPF grid converts HTML columns itself.
        var html = new GridColumn("Note", "Note", GridValueKind.Text) { TextFormat = GridTextFormat.Html };
        Assert.Equal("<p>x</p>", html.Format(GridValue.From("<p>x</p>"), System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void Plain_text_becomes_paragraphs_with_line_breaks_for_rendering()
    {
        Assert.Equal("<p>one<br>two</p>", GridHtmlText.ToHtml("one\ntwo"));
        Assert.Equal("<p>kept</p>", GridHtmlText.ToHtml("<p>kept</p>"));
        Assert.Equal("", GridHtmlText.ToHtml(null));
    }
}
