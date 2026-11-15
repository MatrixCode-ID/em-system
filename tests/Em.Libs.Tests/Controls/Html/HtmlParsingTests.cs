using System.Diagnostics;
using System.Text;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;
using Xunit;

namespace Em.Libs.Tests.Controls.Html;

public sealed class HtmlParsingTests
{
    private const string Png1x1 =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==";

    private static string Clean(string html, HtmlSanitizerOptions? options = null) => HtmlSanitizer.Sanitize(html, options);

    [Theory]
    [InlineData("<p>Hello <b>world</b></p>")]
    [InlineData("<h1>Title</h1><p class=\"note\" id=\"n1\">x &amp; y &lt; z</p>")]
    [InlineData("<ul><li>a</li><li>b<ul><li>c</li></ul></li></ul><ol start=\"3\"><li>d</li></ol>")]
    [InlineData("<table class=\"grid\"><tbody><tr><th>A</th><td colspan=\"2\" style=\"text-align:right\">1</td></tr></tbody></table>")]
    [InlineData("<p>Line<br>break and&nbsp;space</p><hr><blockquote><p>q</p></blockquote>")]
    [InlineData("<p><a href=\"https://example.com/a?b=1&amp;c=2\" target=\"_blank\">link</a> <span data-field=\"CustomerName\">Customer Name</span></p>")]
    [InlineData("<p><i>i</i><u>u</u><s>s</s><del>d</del><sub>2</sub><sup>3</sup><code>c</code><em>e</em><strong>s</strong></p>")]
    public void Canonical_fragments_round_trip_unchanged(string html)
    {
        var once = Clean(html);
        Assert.Equal(html, once);
        Assert.Equal(once, HtmlSerializer.Serialize(HtmlParser.Parse(once)));
    }

    [Fact]
    public void Script_style_handlers_and_javascript_urls_are_removed()
    {
        var html = "<p onclick=\"alert(1)\" style=\"color:red;behavior:url(x.htc);width:expression(alert(1))\">a<script>alert(1)</script>" +
                   "<style>p{color:red}</style><a href=\"javascript:alert(1)\">b</a><a href=\" JaVaScRiPt:alert(1)\">c</a>" +
                   "<a href=\"java&#09;script:alert(1)\">d</a><img src=\"x\" onerror=\"alert(1)\"><iframe src=\"https://x\">e</iframe></p>";
        var result = Clean(html);
        Assert.Equal("<p style=\"color:red\">abcd</p>", result);
        Assert.DoesNotContain("script", result, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Unsupported_tags_are_dropped_and_their_text_kept()
    {
        Assert.Equal("<p>one two</p>", Clean("<p>one <foo>two</foo></p>"));
        Assert.Equal("<div>first</div><div>second</div>", Clean("<section>first</section><article>second</article>"));
        Assert.Equal("<p>text</p>", Clean("<p><o:p>text</o:p></p>"));
    }

    [Fact]
    public void Full_document_keeps_only_the_body()
    {
        var html = "<!DOCTYPE html><html><head><title>t</title><style>p{}</style><script>x()</script></head>" +
                   "<body class=\"b\"><p>content</p></body></html>";
        Assert.Equal("<p>content</p>", Clean(html));
    }

    [Fact]
    public void Legacy_markup_is_mapped_to_styles()
    {
        Assert.Equal("<p><span style=\"font-family:Arial;font-size:large;color:#ff0000\">x</span></p>",
            Clean("<p><font face=\"Arial\" size=\"4\" color=\"#ff0000\">x</font></p>"));
        Assert.Equal("<div style=\"text-align:center\">c</div>", Clean("<center>c</center>"));
        Assert.Equal("<p style=\"text-align:justify\">j</p>", Clean("<p align=\"justify\">j</p>"));
        Assert.Equal("<table style=\"background-color:#eee;width:100%\"><tr><td style=\"padding:4px;vertical-align:top\">a</td></tr></table>",
            Clean("<table bgcolor=\"#eee\" width=\"100%\" cellpadding=\"4\"><tr><td valign=\"top\">a</td></tr></table>"));
        Assert.Equal("<p><s>old</s></p>", Clean("<p><strike>old</strike></p>"));
    }

    [Fact]
    public void Unclosed_and_misnested_tags_are_tolerated()
    {
        Assert.Equal("<p>a</p><p>b</p>", Clean("<p>a<p>b"));
        Assert.Equal("<ul><li>1</li><li>2</li></ul>", Clean("<ul><li>1<li>2</ul>"));
        Assert.Equal("<table><tr><td>a</td><td>b</td></tr><tr><td>c</td></tr></table>", Clean("<table><tr><td>a<td>b<tr><td>c</table>"));
        Assert.Equal("<p><b>bold<i>both</i></b>italic</p>", Clean("<p><b>bold<i>both</b>italic</i></p>"));
        Assert.Equal("<p>x</p>", Clean("<p>x</div></span></p></p>"));
    }

    [Fact]
    public void Pictures_must_be_embedded_png_jpeg_or_gif()
    {
        var ok = $"<p><img src=\"data:image/png;base64,{Png1x1}\" alt=\"dot\" width=\"10\"></p>";
        Assert.Equal(ok, Clean(ok));
        // declared as jpeg but bytes are png: the type is corrected from the signature
        Assert.Contains("data:image/png;base64,", Clean($"<img src=\"data:image/jpeg;base64,{Png1x1}\">"));
        // not a picture
        var text = Convert.ToBase64String(Encoding.ASCII.GetBytes("<svg onload=alert(1)>"));
        Assert.Equal(string.Empty, Clean($"<img src=\"data:image/svg+xml;base64,{text}\">"));
        Assert.Equal(string.Empty, Clean("<img src=\"https://tracker.example/p.gif\">"));
        Assert.Equal("<img src=\"cid:logo\">", Clean("<img src=\"cid:logo\">"));
        Assert.Equal("<img src=\"https://cdn.example/p.png\">",
            Clean("<img src=\"https://cdn.example/p.png\">", new HtmlSanitizerOptions { AllowImageUrl = u => u.StartsWith("https://cdn.example/", StringComparison.Ordinal) }));
        Assert.Equal("<p></p>", Clean(ok, new HtmlSanitizerOptions { MaxImageBytes = 10 }));
        Assert.Equal("<p></p>", Clean(ok, new HtmlSanitizerOptions { AllowImages = false }));
    }

    [Fact]
    public void Image_headers_give_the_pixel_size()
    {
        var png = Convert.FromBase64String(Png1x1);
        Assert.Equal(HtmlImageKind.Png, HtmlImageFormat.Detect(png));
        Assert.True(HtmlImageFormat.TryGetSize(png, out int w, out int h));
        Assert.Equal((1, 1), (w, h));
        byte[] gif = [.. "GIF89a"u8, 3, 0, 2, 0, 0, 0, 0];
        Assert.True(HtmlImageFormat.TryGetSize(gif, out w, out h));
        Assert.Equal((3, 2), (w, h));
        Assert.Throws<NotSupportedException>(() => HtmlImageFormat.ToDataUri("BM...."u8));
    }

    [Fact]
    public void Hidden_tools_flatten_their_content()
    {
        var html = "<p><a href=\"https://x.test\">l</a><span data-field=\"A\">A</span></p><table><tr><td>c</td></tr></table>";
        var options = new HtmlSanitizerOptions { AllowLinks = false, AllowFields = false, AllowTables = false };
        Assert.Equal("<p>lA</p><p>c</p>", Clean(html, options));
    }

    [Fact]
    public void Entities_are_decoded_once_and_reencoded()
    {
        var doc = HtmlParser.Parse("<p>&lt;b&gt; &amp;amp; &#169; &#x2014; &copy &unknown;</p>");
        Assert.Equal("<b> &amp; © — © &unknown;", doc.Root.TextContent);
        Assert.Equal("<p>&lt;b&gt; &amp;amp; © — © &amp;unknown;</p>", HtmlSerializer.Serialize(doc));
    }

    [Fact]
    public void Deep_nesting_and_large_input_finish_quickly()
    {
        var deep = string.Concat(Enumerable.Repeat("<div><span>", 5000)) + "x";
        var sw = Stopwatch.StartNew();
        var doc = HtmlParser.Parse(deep);
        Assert.Equal("x", doc.Root.TextContent.Trim());
        var big = string.Concat(Enumerable.Repeat("<p>Lorem <b>ipsum</b> dolor <i>sit</i> amet &amp; more.</p>", 20000));
        var result = HtmlSanitizer.Sanitize(big);
        Assert.Equal(big, result);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), sw.Elapsed.ToString());
    }

    [Fact]
    public void Junk_input_never_throws()
    {
        string[] junk = ["<", "<<>>", "</", "<p", "<p class=", "<p class=\"x", "&#", "&#x;", "&#99999999;", "<!--", "<![CDATA[x",
            "<a href='javascript:x'", "<table><td>", "</li></ul>", "<img/src=x onerror=alert(1)>", "\0\u0001<p>\u0002</p>"];
        foreach (var s in junk)
        {
            var result = HtmlSanitizer.Sanitize(s);
            Assert.DoesNotContain("javascript", result, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("onerror", result, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Model_edits_keep_parents_consistent()
    {
        var doc = HtmlParser.Parse("<p>a<b>b</b>c</p>");
        var p = (HtmlElement)doc.Root.Children[0];
        var b = (HtmlElement)p.Children[1];
        b.Unwrap();
        Assert.Equal("<p>abc</p>", HtmlSerializer.Serialize(doc).Replace("</p>", "</p>"));
        Assert.All(p.Children, c => Assert.Same(p, c.Parent));
        var span = new HtmlElement("span");
        span.SetAttribute("data-field", "X");
        p.Append(span);
        Assert.True(span.IsField);
        Assert.Throws<InvalidOperationException>(() => span.Append(p));
    }
}
