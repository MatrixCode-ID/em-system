using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text;
using Em.Documents.Layout;
using Em.Documents.Model;
using Em.Documents.Pdf;
using Xunit;

namespace Em.Libs.Tests.Documents;

public sealed class PdfDocumentTests
{
    [Fact]
    public async Task Merge_appends_pages_in_order_and_keeps_inherited_resources()
    {
        byte[] first = PdfFixture.Classic(PdfFixture.TwoPages("A", 101, 102));
        byte[] second = PdfFixture.Compressed(PdfFixture.TwoPages("B", 201, 202));
        byte[] third = await WriterPdf(rows: 40);
        int thirdPages = PdfDocument.Open(third).PageCount;

        byte[] merged = PdfMerger.Merge([first, second, third]);

        var document = PdfDocument.Open(merged);
        Assert.Empty(document.RepairLog);
        Assert.Equal(4 + thirdPages, document.PageCount);
        Assert.Equal([101d, 102, 201, 202], document.GetPages().Take(4).Select(p => p.Width));
        Assert.Equal(90, document.GetPage(1).Rotation);
        Assert.Equal(0, document.GetPage(2).Rotation);
        string text = Encoding.Latin1.GetString(merged);
        // Content and the fonts the pages inherit from their page trees both came along.
        foreach (string marker in new[] { "(A-1)", "(A-2)", "(B-1)", "(B-2)", "/BaseFont /FontA", "/BaseFont /FontB", "/FontFile2" })
            Assert.Contains(marker, text);
        Assert.Equal(1, Count(text, "/BaseFont /FontA"));
    }

    [Fact]
    public async Task Stream_merge_matches_byte_merge_and_leaves_streams_open()
    {
        byte[] first = PdfFixture.Classic(PdfFixture.TwoPages("A", 101, 102));
        byte[] second = PdfFixture.Compressed(PdfFixture.TwoPages("B", 201, 202));
        using var a = new MemoryStream(first);
        using var b = new MemoryStream(second);
        using var output = new MemoryStream();
        PdfMerger.Merge([a, b], output);
        Assert.Equal(PdfMerger.Merge([first, second]), output.ToArray());

        using var c = new MemoryStream(first);
        using var d = new MemoryStream(second);
        using var asyncOutput = new MemoryStream();
        await PdfMerger.MergeAsync([c, d], asyncOutput);
        Assert.Equal(output.ToArray(), asyncOutput.ToArray());
        Assert.True(c.CanRead);
    }

    [Fact]
    public async Task Open_save_open_round_trip_keeps_pages_and_is_deterministic()
    {
        byte[] original = await WriterPdf(rows: 60);
        var document = PdfDocument.Open(original);
        var pages = document.GetPages();
        byte[] saved = document.ToArray();
        Assert.Equal(saved, document.ToArray());

        var reopened = await PdfDocument.OpenAsync(new MemoryStream(saved));
        Assert.Empty(reopened.RepairLog);
        Assert.Equal("1.7", reopened.Version);
        Assert.Equal(pages, reopened.GetPages());
        using var stream = new MemoryStream();
        await reopened.SaveAsync(stream);
        Assert.Equal(saved, stream.ToArray());
    }

    [Fact]
    public void Cross_reference_and_object_streams_are_read()
    {
        byte[] data = PdfFixture.Compressed(PdfFixture.TwoPages("X", 300, 310));
        Assert.DoesNotContain("\nxref", Encoding.Latin1.GetString(data));
        var document = PdfDocument.Open(data);
        Assert.Empty(document.RepairLog);
        Assert.Equal(2, document.PageCount);
        Assert.Equal(new PdfRectangle(0, 0, 310, 500), document.GetPage(1).MediaBox);
        Assert.Equal(500, document.GetPage(1).DisplayWidth);
    }

    [Fact]
    public void Damaged_cross_reference_data_is_rebuilt_from_object_headers()
    {
        byte[] data = PdfFixture.Classic(PdfFixture.TwoPages("D", 120, 130));
        string text = Encoding.Latin1.GetString(data);
        int value = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10;
        // The startxref offset points into the middle of the body.
        string damaged = text[..value] + "17\n%%EOF\n";
        var document = PdfDocument.Open(Encoding.Latin1.GetBytes(damaged));
        Assert.NotEmpty(document.RepairLog);
        Assert.Equal(2, document.PageCount);
        Assert.Equal(130, document.GetPage(1).Width);

        // A wrong offset for a single object is corrected by locating the object's header.
        int entry = text.IndexOf("xref\n0 8\n", StringComparison.Ordinal) + "xref\n0 8\n".Length + 4 * 20;
        string shifted = text[..entry] + "0000000001" + text[(entry + 10)..];
        var located = PdfDocument.Open(Encoding.Latin1.GetBytes(shifted));
        Assert.Equal(2, located.PageCount);
        Assert.Contains(located.RepairLog, line => line.Contains("object 4", StringComparison.Ordinal));
    }

    [Fact]
    public void Input_that_is_not_pdf_or_has_no_catalog_is_refused()
    {
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open("hello, world"u8.ToArray()));
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open("%PDF-1.7\n1 0 obj\n<< /A 1 >>\nendobj\n"u8.ToArray()));
        Assert.Throws<PdfFormatException>(() => PdfDocument.Open(Array.Empty<byte>()));
    }

    [Fact]
    public void Encrypted_files_are_refused_and_a_dangling_encrypt_entry_is_ignored()
    {
        var objects = PdfFixture.TwoPages("E", 100, 100);
        objects.Add("<< /Filter /Standard /V 1 /R 2 /O <00> /U <00> /P -4 >>");
        int encrypt = objects.Count;
        Assert.Throws<PdfEncryptedException>(() => PdfDocument.Open(PdfFixture.Classic(objects, $"/Encrypt {encrypt} 0 R")));
        Assert.Throws<PdfEncryptedException>(() => PdfDocument.Open(PdfFixture.Compressed(objects, $"/Encrypt {encrypt} 0 R")));

        var dangling = PdfDocument.Open(PdfFixture.Classic(PdfFixture.TwoPages("E", 100, 100), "/Encrypt 99 0 R"));
        Assert.Equal(2, dangling.PageCount);
        Assert.Contains(dangling.RepairLog, line => line.Contains("/Encrypt", StringComparison.Ordinal));
    }

    [Fact]
    public void Reading_limits_are_enforced()
    {
        byte[] data = PdfFixture.Classic(PdfFixture.TwoPages("L", 100, 100));
        Assert.Throws<PdfLimitExceededException>(() =>
            PdfDocument.Open(data, new PdfReadOptions { MaxInputBytes = data.Length - 1 }));
        Assert.Throws<PdfLimitExceededException>(() =>
            PdfDocument.Open(new MemoryStream(data), new PdfReadOptions { MaxInputBytes = 100 }));
        Assert.Throws<PdfLimitExceededException>(() =>
            PdfDocument.Open(data, new PdfReadOptions { MaxObjectCount = 3 }));

        var deep = PdfFixture.TwoPages("N", 100, 100);
        deep[2] = deep[2].Replace(">>", " /Deep " + new string('[', 40) + new string(']', 40) + " >>", StringComparison.Ordinal);
        byte[] nested = PdfFixture.Classic(deep);
        Assert.Equal(2, PdfDocument.Open(nested).PageCount);
        Assert.Throws<PdfLimitExceededException>(() => PdfDocument.Open(nested, new PdfReadOptions { MaxNestingDepth = 16 }));

        byte[] compressed = PdfFixture.Compressed(PdfFixture.TwoPages("S", 100, 100));
        Assert.Throws<PdfLimitExceededException>(() => PdfDocument.Open(compressed, new PdfReadOptions { MaxDecodedStreamBytes = 8 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => PdfDocument.Open(data, new PdfReadOptions { MaxNestingDepth = 0 }));
    }

    [Fact]
    public void Imported_form_page_keeps_its_inherited_size_and_drops_widgets()
    {
        var document = PdfDocument.Open(PdfFixture.Classic(PdfFixture.TwoPages("F", 100, 100)));
        var form = PdfDocument.Open(PdfCraftFixtures.Form);
        Assert.Equal(1, form.PageCount);
        document.AppendPages(form);
        byte[] saved = document.ToArray();
        string text = Encoding.Latin1.GetString(saved);
        Assert.DoesNotContain("/Widget", text);
        Assert.DoesNotContain("/AcroForm", text);
        var reopened = PdfDocument.Open(saved);
        Assert.Equal(3, reopened.PageCount);
        Assert.Equal(new PdfRectangle(0, 0, 300, 400), reopened.GetPage(2).MediaBox);
    }

    [Fact]
    public void Links_follow_copied_pages_and_are_dropped_for_pages_left_behind()
    {
        var objects = PdfFixture.TwoPages("K", 100, 100);
        // A link on page 1 to page 2, and one through a named destination.
        objects[2] = objects[2].Replace(">>", " /Annots [8 0 R 9 0 R] >>", StringComparison.Ordinal);
        objects[0] = "<< /Type /Catalog /Pages 2 0 R /Dests << /Second [4 0 R /Fit] >> >>";
        objects.Add("<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /Dest [4 0 R /Fit] /P 3 0 R >>");
        objects.Add("<< /Type /Annot /Subtype /Link /Rect [0 0 10 10] /A << /S /GoTo /D /Second >> >>");
        var source = PdfDocument.Open(PdfFixture.Classic(objects));

        var both = PdfDocument.Open(PdfFixture.Classic(PdfFixture.TwoPages("T", 100, 100)));
        both.AppendPages(source);
        string all = Encoding.Latin1.GetString(both.ToArray());
        Assert.Equal(2, Count(all, "/Subtype /Link"));
        Assert.Equal(1, Count(all, "/Dest ["));
        Assert.Contains("/S /GoTo /D [", all);

        var one = PdfDocument.Open(PdfFixture.Classic(PdfFixture.TwoPages("T", 100, 100)));
        one.ImportPages(source, [0], 0);
        string first = Encoding.Latin1.GetString(one.ToArray());
        Assert.Equal(2, Count(first, "/Subtype /Link"));
        Assert.DoesNotContain("/Dest", first);
        Assert.DoesNotContain("/GoTo", first);
        Assert.Equal(100, PdfDocument.Open(one.ToArray()).GetPage(0).Width);
    }

    private static int Count(string text, string value)
    {
        int count = 0;
        for (int at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
            count++;
        return count;
    }

    internal static async Task<byte[]> WriterPdf(int rows)
    {
        var document = new Document("Merge sample", [
            new DocumentSection(new PageSetup(Width: 280, Height: 340, Left: 20, Top: 18, Right: 20, Bottom: 18),
                [new DocumentTable([new DocumentColumn("Name", 110), new DocumentColumn("Amount", 64)], token => Rows(rows, token))])
        ]);
        using var stream = new MemoryStream();
        await new PdfDocumentWriter().WriteAsync(document, stream);
        return stream.ToArray();
    }

    private static async IAsyncEnumerable<DocumentRow> Rows(int count, [EnumeratorCancellation] CancellationToken token)
    {
        await Task.Yield();
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            yield return new DocumentRow([DocumentCell.Text("Row " + i.ToString(CultureInfo.InvariantCulture)), DocumentCell.Number(i)]);
        }
    }
}

/// <summary>Builds small PDF files from object bodies, with a classic table or with object and cross-reference streams.</summary>
internal static class PdfFixture
{
    /// <summary>Two pages whose font and resources are inherited from the page tree; the second page is rotated.</summary>
    public static List<string> TwoPages(string tag, double firstWidth, double secondWidth) =>
    [
        "<< /Type /Catalog /Pages 2 0 R >>",
        "<< /Type /Pages /Kids [3 0 R 4 0 R] /Count 2 /Resources << /Font << /F1 5 0 R >> >> >>",
        Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {firstWidth} 500] /Contents 6 0 R >>"),
        Invariant($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {secondWidth} 500] /Rotate 90 /Contents 7 0 R >>"),
        $"<< /Type /Font /Subtype /Type1 /BaseFont /Font{tag} >>",
        Stream($"BT /F1 12 Tf ({tag}-1) Tj ET"),
        Stream($"BT /F1 12 Tf ({tag}-2) Tj ET")
    ];

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);

    public static string Stream(string content) => $"<< /Length {content.Length} >>\nstream\n{content}\nendstream";

    public static byte[] Classic(IReadOnlyList<string> objects, string trailer = "")
    {
        var output = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Length);
            output.Append(CultureInfo.InvariantCulture, $"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        int xref = output.Length;
        output.Append(CultureInfo.InvariantCulture, $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
            output.Append(CultureInfo.InvariantCulture, $"{offset:D10} 00000 n \n");
        output.Append(CultureInfo.InvariantCulture,
            $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R {trailer} >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.Latin1.GetBytes(output.ToString());
    }

    /// <summary>Non-stream objects go into one object stream; the file has a cross-reference stream with a PNG predictor.</summary>
    public static byte[] Compressed(IReadOnlyList<string> objects, string trailer = "")
    {
        int objectStream = objects.Count + 1, xrefStream = objects.Count + 2;
        var members = new List<int>();
        var header = new StringBuilder();
        var bodies = new StringBuilder();
        for (int i = 0; i < objects.Count; i++)
        {
            if (objects[i].Contains("stream\n", StringComparison.Ordinal))
                continue;
            members.Add(i + 1);
            header.Append(CultureInfo.InvariantCulture, $"{i + 1} {bodies.Length} ");
            bodies.Append(objects[i]).Append('\n');
        }
        byte[] objectData = Deflate(Encoding.Latin1.GetBytes(header.ToString() + bodies));

        using var file = new MemoryStream();
        void Text(string s) => file.Write(Encoding.Latin1.GetBytes(s));
        Text("%PDF-1.7\n");
        var offsets = new Dictionary<int, long>();
        for (int i = 0; i < objects.Count; i++)
        {
            if (members.Contains(i + 1))
                continue;
            offsets[i + 1] = file.Position;
            Text($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        offsets[objectStream] = file.Position;
        Text(Invariant($"{objectStream} 0 obj\n<< /Type /ObjStm /N {members.Count} /First {header.Length} /Filter /FlateDecode /Length {objectData.Length} >>\nstream\n"));
        file.Write(objectData);
        Text("\nendstream\nendobj\n");
        offsets[xrefStream] = file.Position;

        // Rows of type (1 byte), field 2 (4 bytes), field 3 (2 bytes), PNG Up predictor.
        const int Row = 7;
        var rows = new List<byte[]>();
        for (int number = 0; number <= xrefStream; number++)
        {
            byte[] row = new byte[Row];
            if (number == 0)
                row = [0, 0, 0, 0, 0, 0xFF, 0xFF];
            else if (members.IndexOf(number) is int index and >= 0)
                row = [2, .. BigEndian(objectStream, 4), .. BigEndian(index, 2)];
            else
                row = [1, .. BigEndian(offsets[number], 4), 0, 0];
            rows.Add(row);
        }
        var predicted = new List<byte>();
        byte[] previous = new byte[Row];
        foreach (byte[] row in rows)
        {
            predicted.Add(2);
            for (int i = 0; i < Row; i++)
                predicted.Add((byte)(row[i] - previous[i]));
            previous = row;
        }
        byte[] xrefData = Deflate([.. predicted]);
        Text(Invariant($"{xrefStream} 0 obj\n<< /Type /XRef /Size {xrefStream + 1} /W [1 4 2] /Root 1 0 R {trailer} /Filter /FlateDecode /DecodeParms << /Predictor 12 /Columns {Row} >> /Length {xrefData.Length} >>\nstream\n"));
        file.Write(xrefData);
        Text(Invariant($"\nendstream\nendobj\nstartxref\n{offsets[xrefStream]}\n%%EOF\n"));
        return file.ToArray();
    }

    private static byte[] BigEndian(long value, int width)
    {
        byte[] bytes = new byte[width];
        for (int i = width - 1; i >= 0; i--, value >>= 8)
            bytes[i] = (byte)value;
        return bytes;
    }

    private static byte[] Deflate(byte[] data)
    {
        using var memory = new MemoryStream();
        using (var zlib = new ZLibStream(memory, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(data);
        return memory.ToArray();
    }
}
