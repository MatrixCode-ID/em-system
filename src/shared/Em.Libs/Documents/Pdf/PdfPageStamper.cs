// Ported page stamping from PdfCraft (crates/edit/src/place.rs `stamp`, `place_tagged_sized`, `add_resources`,
// crates/edit/src/marks.rs `begin`/`END`, crates/model/src/lib.rs `display_size`, `view_matrix_for`
// @ c4a2b1b57121306e9db0ea1ea1056d16c4ac37fb), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: one line of standard-font text drawn on top of a page as a new content stream, in display space (after
// /Rotate and /UserUnit), as a pagination artifact. The original content is wrapped in q/Q streams first; graphics
// states and marked-content sequences it leaves open are closed after it when its streams can be decoded (none or
// FlateDecode), otherwise it is wrapped whole. Mark kinds, removal, replacement, behind-content placement, Type3
// and embedded fonts, and PdfCraft's full content isolation analysis are not ported.
using System.Globalization;
using System.IO;
using System.Text;

namespace Em.Documents.Pdf;

internal static class PdfPageStamper
{
    /// <summary>The private key that marks the q/Q streams this stamper wraps a page's original content in.</summary>
    private const string WrapKey = "StampWrap";
    private const string FontName = "StampHelv";

    public static void Stamp(PdfDocument document, PdfPageEntry entry, PdfPageInfo info, byte[] text, double width,
        PdfTextStamp options)
    {
        var page = (document.Get(entry.Number) as PdfDictionary ?? new PdfDictionary()).Clone();
        string font = AddFont(document, page, entry);
        var contents = ContentList(document, page);
        if (contents.Count > 0 && !IsWrapped(document, contents))
            Wrap(document, contents);
        byte[] body = Content(info, UserUnit(document, page), text, width, font, options);
        var dictionary = new PdfDictionary { ["Filter"] = new PdfName("FlateDecode") };
        contents.Add(new PdfReference(document.Add(new PdfStream(dictionary, PdfSyntaxWriter.Deflate(body)))));
        page["Contents"] = new PdfArray(contents);
        document.Set(entry.Number, page);
    }

    // ---- content -------------------------------------------------------------------------------------------

    private static byte[] Content(PdfPageInfo info, double unit, byte[] text, double width, string font,
        PdfTextStamp options)
    {
        var crop = VisibleBox(info);
        double cropWidth = (crop.Right - crop.Left) * unit, cropHeight = (crop.Top - crop.Bottom) * unit;
        bool turned = info.Rotation is 90 or 270;
        double displayWidth = turned ? cropHeight : cropWidth, displayHeight = turned ? cropWidth : cropHeight;

        double size = options.FontSize;
        double x = options.Anchor switch
        {
            PdfStampAnchor.TopLeft or PdfStampAnchor.BottomLeft => options.HorizontalOffset,
            PdfStampAnchor.TopCenter or PdfStampAnchor.BottomCenter => (displayWidth - width) / 2 + options.HorizontalOffset,
            _ => displayWidth - options.HorizontalOffset - width
        };
        bool top = options.Anchor is PdfStampAnchor.TopLeft or PdfStampAnchor.TopCenter or PdfStampAnchor.TopRight;
        double y = top
            ? displayHeight - options.VerticalOffset - PdfHelvetica.Ascent * size / 1000
            : options.VerticalOffset + PdfHelvetica.Descent * size / 1000;

        double[] m = ViewMatrix(info.Rotation, crop);
        if (unit != 1)
            for (int i = 0; i < 4; i++)
                m[i] /= unit;

        var color = options.Color;
        var output = new MemoryStream(128 + text.Length);
        void Ascii(string s) => output.Write(Encoding.ASCII.GetBytes(s));
        Ascii("q\n/Artifact <</Type /Pagination /Subtype /" + (top ? "Header" : "Footer") + ">> BDC\n");
        Ascii(string.Join(' ', m.Select(Number)) + " cm\n");
        Ascii($"{Number(color.Red)} {Number(color.Green)} {Number(color.Blue)} rg\n");
        Ascii($"BT\n/{font} {Number(size)} Tf\n{Number(x)} {Number(y)} Td\n");
        output.Write(Literal(text));
        Ascii(" Tj\nET\nEMC\nQ\n");
        return output.ToArray();
    }

    /// <summary>The crop box clipped to the media box (ISO 32000-2 §14.11.2); the media box when they do not
    /// overlap.</summary>
    private static PdfRectangle VisibleBox(PdfPageInfo info)
    {
        var (c, m) = (info.CropBox, info.MediaBox);
        var box = new PdfRectangle(Math.Max(c.Left, m.Left), Math.Max(c.Bottom, m.Bottom), Math.Min(c.Right, m.Right),
            Math.Min(c.Top, m.Top));
        return box.Right > box.Left && box.Top > box.Bottom ? box : m;
    }

    /// <summary>The matrix from display space (origin at the bottom-left of the page as shown, y up) to user space,
    /// for a page shown turned clockwise by <paramref name="rotation"/>.</summary>
    private static double[] ViewMatrix(int rotation, PdfRectangle crop) => rotation switch
    {
        90 => [0, 1, -1, 0, crop.Right, crop.Bottom],
        180 => [-1, 0, 0, -1, crop.Right, crop.Top],
        270 => [0, -1, 1, 0, crop.Left, crop.Top],
        _ => [1, 0, 0, 1, crop.Left, crop.Bottom]
    };

    private static double UserUnit(PdfDocument document, PdfDictionary page) =>
        page["UserUnit"] is { } value
            ? document.Resolve(value) switch
            {
                PdfInteger n when n.Value > 0 => n.Value,
                PdfReal r when r.Value > 0 && double.IsFinite(r.Value) => r.Value,
                _ => 1
            }
            : 1;

    private static string Number(double value)
    {
        string text = Math.Round(value, 4).ToString("0.####", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    /// <summary>Bytes as a PDF literal string, with delimiters and line ends escaped.</summary>
    private static byte[] Literal(byte[] bytes)
    {
        var output = new List<byte>(bytes.Length + 2) { (byte)'(' };
        foreach (byte b in bytes)
        {
            switch (b)
            {
                case (byte)'(' or (byte)')' or (byte)'\\':
                    output.Add((byte)'\\');
                    output.Add(b);
                    break;
                case (byte)'\r':
                    output.AddRange("\\r"u8);
                    break;
                case (byte)'\n':
                    output.AddRange("\\n"u8);
                    break;
                default:
                    output.Add(b);
                    break;
            }
        }
        output.Add((byte)')');
        return [.. output];
    }

    // ---- resources -----------------------------------------------------------------------------------------

    /// <summary>Adds standard Helvetica to the page's own font resources and returns its resource name. Shared
    /// resource dictionaries are copied, never changed.</summary>
    private static string AddFont(PdfDocument document, PdfDictionary page, PdfPageEntry entry)
    {
        var resources = (document.Resolve(page["Resources"] ?? entry.Inherited["Resources"] ?? PdfNull.Instance)
            as PdfDictionary ?? new PdfDictionary()).Clone();
        var fonts = (document.Resolve(resources["Font"] ?? PdfNull.Instance) as PdfDictionary ?? new PdfDictionary()).Clone();
        int fontObject = document.StampFont ??= document.Add(new PdfDictionary
        {
            ["Type"] = new PdfName("Font"),
            ["Subtype"] = new PdfName("Type1"),
            ["BaseFont"] = new PdfName("Helvetica"),
            ["Encoding"] = new PdfName("WinAnsiEncoding")
        });
        // A name the page already uses for another font keeps that font; the stamp takes the next free name.
        string name = FontName;
        for (int i = 1; fonts[name] is { } existing && !(existing is PdfReference r && r.Number == fontObject); i++)
            name = FontName + i.ToString(CultureInfo.InvariantCulture);
        fonts[name] = new PdfReference(fontObject);
        resources["Font"] = fonts;
        page["Resources"] = resources;
        return name;
    }

    // ---- isolation of the original content -----------------------------------------------------------------

    /// <summary>The page's content streams as a list of references; a direct stream (invalid) is made indirect.</summary>
    private static List<PdfObject> ContentList(PdfDocument document, PdfDictionary page)
    {
        var value = page["Contents"];
        if (value is null)
            return [];
        var resolved = document.Resolve(value);
        return resolved switch
        {
            PdfArray array => [.. array.Items],
            PdfStream when value is PdfReference => [value],
            PdfStream stream => [new PdfReference(document.Add(stream))],
            _ => []
        };
    }

    /// <summary>Whether an earlier stamp already wrapped the original content: the list opens with a wrap stream
    /// and closes it later, so later stamps stay outside the original's graphics state.</summary>
    private static bool IsWrapped(PdfDocument document, List<PdfObject> contents) =>
        WrapRole(document, contents[0]) == "Open" && contents.Skip(1).Any(c => WrapRole(document, c) == "Close");

    private static string? WrapRole(PdfDocument document, PdfObject item) =>
        document.Resolve(item) is PdfStream stream ? stream.Dictionary.Name(WrapKey) : null;

    private static void Wrap(PdfDocument document, List<PdfObject> contents)
    {
        var (unclosed, marked, inText, underflow) = OpenState(document, contents);
        var close = new StringBuilder("\n");
        if (inText)
            close.Append("ET\n");
        for (int i = 0; i < marked; i++)
            close.Append("EMC\n");
        for (int i = 0; i < unclosed; i++)
            close.Append("Q\n");
        close.Append("Q\n");
        // One extra q for every Q the original issues beyond its own q, so the closing Q still ends at our level.
        contents.Insert(0, WrapStream(document, "Open", string.Concat(Enumerable.Repeat("q\n", 1 + Math.Min(underflow, 256)))));
        contents.Add(WrapStream(document, "Close", close.ToString()));
    }

    private static PdfReference WrapStream(PdfDocument document, string role, string body) =>
        new(document.Add(new PdfStream(new PdfDictionary { [WrapKey] = new PdfName(role) }, Encoding.ASCII.GetBytes(body))));

    /// <summary>What the original content leaves open at its end: saved graphics states, marked-content sequences
    /// and a text object. Content that cannot be decoded counts as leaving nothing open.</summary>
    private static (int Unclosed, int Marked, bool InText, int Underflow) OpenState(PdfDocument document, List<PdfObject> contents)
    {
        var scanner = new ContentScanner();
        long budget = document.Options.MaxDecodedStreamBytes;
        foreach (var item in contents)
        {
            if (document.Resolve(item) is not PdfStream stream)
                continue;
            byte[] data;
            try
            {
                data = PdfFlate.Decode(stream, document.Resolve, (int)Math.Min(budget, int.MaxValue));
            }
            catch (PdfException)
            {
                return (0, 0, false, 0);
            }
            budget -= data.Length;
            scanner.Scan(data);
        }
        return (scanner.Depth, scanner.Marked, scanner.InText, scanner.Underflow);
    }

    /// <summary>Counts the operators that open and close graphics states, marked content and text objects, skipping
    /// strings, names, comments, dictionaries and inline image data.</summary>
    private sealed class ContentScanner
    {
        public int Depth { get; private set; }
        public int Marked { get; private set; }
        public bool InText { get; private set; }
        public int Underflow { get; private set; }

        public void Scan(ReadOnlySpan<byte> data)
        {
            int i = 0;
            while (i < data.Length)
            {
                byte b = data[i];
                if (PdfLexer.IsWhitespace(b))
                {
                    i++;
                }
                else if (b == '%')
                {
                    while (i < data.Length && data[i] is not ((byte)'\n' or (byte)'\r'))
                        i++;
                }
                else if (b == '(')
                {
                    i = SkipLiteral(data, i);
                }
                else if (b == '<')
                {
                    if (i + 1 < data.Length && data[i + 1] == '<')
                        i += 2;
                    else
                    {
                        int end = data[(i + 1)..].IndexOf((byte)'>');
                        i = end < 0 ? data.Length : i + end + 2;
                    }
                }
                else if (b == '/')
                {
                    i++;
                    while (i < data.Length && PdfLexer.IsRegular(data[i]))
                        i++;
                }
                else if (PdfLexer.IsDelimiter(b))
                {
                    i++;
                }
                else
                {
                    int start = i;
                    while (i < data.Length && PdfLexer.IsRegular(data[i]))
                        i++;
                    i = Operator(data, data[start..i], i);
                }
            }
        }

        private int Operator(ReadOnlySpan<byte> data, ReadOnlySpan<byte> token, int next)
        {
            if (token.SequenceEqual("q"u8))
                Depth++;
            else if (token.SequenceEqual("Q"u8))
            {
                if (Depth == 0)
                    Underflow++;
                else
                    Depth--;
            }
            else if (token.SequenceEqual("BMC"u8) || token.SequenceEqual("BDC"u8))
                Marked++;
            else if (token.SequenceEqual("EMC"u8))
                Marked = Math.Max(0, Marked - 1);
            else if (token.SequenceEqual("BT"u8))
                InText = true;
            else if (token.SequenceEqual("ET"u8))
                InText = false;
            else if (token.SequenceEqual("ID"u8))
                return SkipInlineImage(data, next);
            return next;
        }

        /// <summary>Skips inline image data up to the <c>EI</c> that stands between white space (or the end).</summary>
        private static int SkipInlineImage(ReadOnlySpan<byte> data, int i)
        {
            for (i++; i + 1 < data.Length; i++)
            {
                if (data[i] == 'E' && data[i + 1] == 'I' && PdfLexer.IsWhitespace(data[i - 1])
                    && (i + 2 == data.Length || PdfLexer.IsWhitespace(data[i + 2])))
                    return i + 2;
            }
            return data.Length;
        }

        private static int SkipLiteral(ReadOnlySpan<byte> data, int i)
        {
            int depth = 0;
            for (; i < data.Length; i++)
            {
                switch (data[i])
                {
                    case (byte)'\\':
                        i++;
                        break;
                    case (byte)'(':
                        depth++;
                        break;
                    case (byte)')':
                        if (--depth == 0)
                            return i + 1;
                        break;
                }
            }
            return data.Length;
        }
    }
}
