using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Em.Documents.Pdf;
using Xunit;

namespace Em.Libs.Tests.Documents;

public sealed class PdfStampTests
{
    private const string Line = "Attachment L2 · 01231226 · page 1/2";

    private static PdfDocument Four() =>
        PdfDocument.Open(PdfMerger.Merge([
            PdfFixture.Classic(PdfFixture.TwoPages("A", 101, 102)),
            PdfFixture.Compressed(PdfFixture.TwoPages("B", 103, 104))
        ]));

    [Fact]
    public void Stamps_appended_pages_and_keeps_pages_and_original_content()
    {
        var document = Four();
        document.StampText([2, 3], i => i == 2 ? Line : "Attachment L2 · 01231226 · page 2/2");

        byte[] saved = document.ToArray();
        var reopened = PdfDocument.Open(saved);
        Assert.Empty(reopened.RepairLog);
        Assert.Equal(4, reopened.PageCount);
        Assert.Equal([101d, 102, 103, 104], reopened.GetPages().Select(p => p.Width));

        string text = Encoding.Latin1.GetString(saved);
        foreach (string marker in new[] { "(A-1)", "(A-2)", "(B-1)", "(B-2)", "/BaseFont /FontA", "/BaseFont /FontB" })
            Assert.Contains(marker, text);
        // One shared Helvetica object, in WinAnsi, not embedded.
        Assert.Equal(1, Count(text, "/BaseFont /Helvetica"));
        Assert.Contains("/Encoding /WinAnsiEncoding", text);
        Assert.DoesNotContain("/FontFile", text, StringComparison.Ordinal);

        var stamps = StampStreams(saved);
        Assert.Equal(2, stamps.Count);
        Assert.Contains(stamps, s => s.Contains("(Attachment L2 · 01231226 · page 1/2) Tj", StringComparison.Ordinal));
        Assert.Contains(stamps, s => s.Contains("(Attachment L2 · 01231226 · page 2/2) Tj", StringComparison.Ordinal));
        foreach (string stamp in stamps)
        {
            Assert.StartsWith("q\n/Artifact <</Type /Pagination /Subtype /Header>> BDC\n", stamp, StringComparison.Ordinal);
            Assert.EndsWith("ET\nEMC\nQ\n", stamp, StringComparison.Ordinal);
            Assert.Contains("/StampHelv 7 Tf", stamp, StringComparison.Ordinal);
            Assert.Contains("0.25 0.25 0.25 rg", stamp, StringComparison.Ordinal);
        }
        // Only the two stamped pages were wrapped.
        Assert.Equal(2, Count(text, "/StampWrap /Open"));
        Assert.Equal(2, Count(text, "/StampWrap /Close"));
    }

    [Fact]
    public void Top_right_stamp_is_right_aligned_on_an_upright_page()
    {
        var document = Four();
        document.StampText(0, Line);
        string stamp = Assert.Single(StampStreams(document.ToArray()));

        double width = PdfTextStamp.MeasureWidth(Line, 7);
        Assert.Contains("1 0 0 1 0 0 cm\n", stamp, StringComparison.Ordinal);
        // 101 x 500 page: 14 pt from the right edge, ascender 7 pt below the top edge.
        Assert.Contains($"{N(101 - 14 - width)} {N(500 - 7 - 0.718 * 7)} Td", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void Stamp_follows_page_rotation()
    {
        var document = Four();
        Assert.Equal(90, document.GetPage(1).Rotation);
        document.StampText(1, Line);
        string stamp = Assert.Single(StampStreams(document.ToArray()));

        // 102 x 500 page turned 90 degrees displays 500 wide and 102 high; display space maps to user space.
        double width = PdfTextStamp.MeasureWidth(Line, 7);
        Assert.Contains("0 1 -1 0 102 0 cm\n", stamp, StringComparison.Ordinal);
        Assert.Contains($"{N(500 - 14 - width)} {N(102 - 7 - 0.718 * 7)} Td", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void Bottom_left_stamp_uses_options()
    {
        var document = Four();
        document.StampText(0, "x", new PdfTextStamp
        {
            Anchor = PdfStampAnchor.BottomLeft,
            HorizontalOffset = 20,
            VerticalOffset = 10,
            FontSize = 10,
            Color = PdfRgbColor.FromRgb(255, 0, 0)
        });
        string stamp = Assert.Single(StampStreams(document.ToArray()));
        Assert.Contains("/Subtype /Footer", stamp, StringComparison.Ordinal);
        Assert.Contains("1 0 0 rg", stamp, StringComparison.Ordinal);
        Assert.Contains("/StampHelv 10 Tf", stamp, StringComparison.Ordinal);
        Assert.Contains($"20 {N(10 + 0.207 * 10)} Td", stamp, StringComparison.Ordinal);
    }

    [Fact]
    public void Content_left_open_is_closed_before_the_stamp()
    {
        byte[] pdf = PdfFixture.Classic([
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 200 300] /Contents [4 0 R 5 0 R] /Resources << /Font << /StampHelv 6 0 R >> >> >>",
            PdfFixture.Stream("Q q 2 0 0 2 0 0 cm /OC /L1 BDC (q Q) Tj % Q comment\n"),
            PdfFixture.Stream("q BT /StampHelv 9 Tf (open) Tj"),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Courier >>"
        ]);
        var document = PdfDocument.Open(pdf);
        document.StampText(0, "stamp");
        document.StampText(0, "second");
        byte[] saved = document.ToArray();
        string text = Encoding.Latin1.GetString(saved);

        // One stray Q gets an extra q; the open text object, marked content and two q are closed, then ours.
        Assert.Equal(1, Count(text, "/StampWrap /Open"));
        Assert.Contains("stream\nq\nq\n\nendstream", text, StringComparison.Ordinal);
        Assert.Contains("stream\n\nET\nEMC\nQ\nQ\nQ\n\nendstream", text, StringComparison.Ordinal);
        // The page's own /StampHelv (Courier) keeps its name; the stamp takes the next one.
        var stamps = StampStreams(saved);
        Assert.Equal(2, stamps.Count);
        Assert.All(stamps, s => Assert.Contains("/StampHelv1 7 Tf", s, StringComparison.Ordinal));
        Assert.Contains("(q Q) Tj", text, StringComparison.Ordinal);
        Assert.Equal(1, PdfDocument.Open(saved).PageCount);
    }

    [Fact]
    public void Invalid_stamps_leave_the_document_unchanged()
    {
        var document = Four();
        byte[] before = document.ToArray();
        Assert.Throws<ArgumentException>(() => document.StampText([0, 1], i => i == 1 ? "→" : "ok"));
        Assert.Throws<ArgumentException>(() => document.StampText(0, "two\nlines"));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.StampText(4, "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.StampText([0, 9], _ => "x"));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.StampText(0, "x", new PdfTextStamp { FontSize = 0 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => document.StampText(0, "x", new PdfTextStamp { Color = new PdfRgbColor(2, 0, 0) }));
        document.StampText(0, "");
        Assert.Equal(before, document.ToArray());
    }

    [Fact]
    public void Measures_and_checks_with_standard_helvetica_metrics()
    {
        Assert.Equal(6.67, PdfTextStamp.MeasureWidth("A", 10), 6);
        Assert.Equal(2.78, PdfTextStamp.MeasureWidth("·", 10), 6);
        Assert.Equal(5.56 + 10, PdfTextStamp.MeasureWidth("€—", 10), 6);
        Assert.True(PdfTextStamp.CanDraw(Line));
        Assert.True(PdfTextStamp.CanDraw("éü“”•"));
        Assert.False(PdfTextStamp.CanDraw("→"));
        Assert.False(PdfTextStamp.CanDraw("a\tb"));
    }

    private static string N(double value)
    {
        string text = Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    /// <summary>The inflated data of every Flate stream in the file that draws text in the stamp font.</summary>
    private static List<string> StampStreams(byte[] pdf)
    {
        string text = Encoding.Latin1.GetString(pdf);
        var result = new List<string>();
        for (int start = text.IndexOf("stream\n", StringComparison.Ordinal); start >= 0;
             start = text.IndexOf("stream\n", start + 1, StringComparison.Ordinal))
        {
            if (start >= 3 && text.AsSpan(start - 3, 3).SequenceEqual("end"))
                continue;
            int dataStart = start + "stream\n".Length;
            int end = text.IndexOf("\nendstream", dataStart, StringComparison.Ordinal);
            if (end < 0)
                break;
            try
            {
                using var input = new MemoryStream(pdf, dataStart, end - dataStart);
                using var zlib = new ZLibStream(input, CompressionMode.Decompress);
                using var output = new MemoryStream();
                zlib.CopyTo(output);
                string data = Encoding.Latin1.GetString(output.ToArray());
                if (data.Contains("/StampHelv", StringComparison.Ordinal) && data.Contains("/Artifact", StringComparison.Ordinal))
                    result.Add(data);
            }
            catch (InvalidDataException)
            {
            }
        }
        return result;
    }
}
