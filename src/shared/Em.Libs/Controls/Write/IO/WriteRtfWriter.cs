using System.Globalization;
using System.Text;
using Em.Controls.Write.Model;

namespace Em.Controls.Write.IO;

/// <summary>
/// Writes a <see cref="WriteDocument"/> as Rich Text Format. Styles are flattened into direct formatting; lists become
/// RTF list tables with list text for older readers; tables, PNG and JPEG pictures, page fields, headers, footers and
/// page settings are written. Preserved DOCX content (opaque runs and blocks) has no RTF form and is left out.
/// </summary>
internal sealed class RtfWriter
{
    private const double DipToTwips = 1440.0 / 96.0;

    private readonly WriteDocument _document;
    private readonly CancellationToken _cancellation;
    private readonly List<string> _fonts = [];
    private readonly List<uint> _colors = [];
    private readonly Dictionary<int, int> _lists = [];
    private readonly StringBuilder _body = new();
    private readonly Dictionary<int, int> _listCounters = [];

    private RtfWriter(WriteDocument document, CancellationToken cancellation)
    {
        _document = document;
        _cancellation = cancellation;
    }

    /// <summary>Returns the RTF text of a document. Every character is ASCII, so any single-byte encoding stores it.</summary>
    public static string Write(WriteDocument document, CancellationToken cancellation)
    {
        var writer = new RtfWriter(document, cancellation);
        return writer.Build();
    }

    private string Build()
    {
        _fonts.Add("Noto Sans");
        for (int index = 0; index < _document.Sections.Length; index++)
        {
            var section = _document.Sections[index];
            if (index > 0)
                _body.Append(@"\sect");
            _body.Append(@"\sectd");
            Page(section.Page);
            foreach (var (story, keyword) in new[]
                     {
                         (WriteStory.Header, "header"), (WriteStory.Footer, "footer"), (WriteStory.FirstHeader, "headerf"),
                         (WriteStory.FirstFooter, "footerf"), (WriteStory.EvenHeader, "headerl"), (WriteStory.EvenFooter, "footerl")
                     })
            {
                if (!section.Stories.TryGetValue(story, out var blocks) || blocks.IsEmpty)
                    continue;
                _body.Append('{').Append('\\').Append(keyword);
                Blocks(blocks, inTable: false, last: true);
                _body.Append('}');
            }
            Blocks(section.Blocks, inTable: false, last: index == _document.Sections.Length - 1);
        }

        var text = new StringBuilder(@"{\rtf1\ansi\ansicpg1252\deff0\uc1");
        text.Append(@"{\fonttbl");
        for (int index = 0; index < _fonts.Count; index++)
            text.Append(@"{\f").Append(index).Append(@"\fnil\fcharset0 ").Append(Escape(_fonts[index])).Append(";}");
        text.Append('}');
        text.Append(@"{\colortbl ;");
        foreach (uint color in _colors)
            text.Append(@"\red").Append((color >> 16) & 0xFF).Append(@"\green").Append((color >> 8) & 0xFF)
                .Append(@"\blue").Append(color & 0xFF).Append(';');
        text.Append('}');
        if (_lists.Count > 0)
        {
            text.Append(@"{\*\listtable");
            foreach (var (id, listId) in _lists)
            {
                var numbering = _document.Numbering[id];
                bool bullet = numbering.Kind == WriteListKind.Bullet;
                text.Append(@"{\list\listtemplateid").Append(listId).Append(@"\listsimple{\listlevel\levelnfc")
                    .Append(bullet ? 23 : 0).Append(@"\leveljc0\levelfollow0\levelstartat").Append(numbering.Start)
                    .Append(bullet ? @"{\leveltext\'01\u8226 ?;}{\levelnumbers;}" : @"{\leveltext\'02\'00.;}{\levelnumbers\'01;}")
                    .Append(@"\fi-360\li720}{\listname ;}\listid").Append(listId).Append('}');
            }
            text.Append('}');
            text.Append(@"{\*\listoverridetable");
            foreach (var (id, listId) in _lists)
                text.Append(@"{\listoverride\listid").Append(listId).Append(@"\listoverridecount0\ls").Append(ListIndex(id)).Append('}');
            text.Append('}');
        }
        text.Append(_body).Append('}');
        return text.ToString();
    }

    private int ListIndex(int numberingId) => _lists.Keys.ToList().IndexOf(numberingId) + 1;

    private void Page(WritePageSettings page)
    {
        _body.Append(@"\paperw").Append(Twips(page.Width)).Append(@"\paperh").Append(Twips(page.Height))
            .Append(@"\margl").Append(Twips(page.Left)).Append(@"\margr").Append(Twips(page.Right))
            .Append(@"\margt").Append(Twips(page.Top)).Append(@"\margb").Append(Twips(page.Bottom))
            .Append(@"\headery").Append(Twips(page.HeaderDistance)).Append(@"\footery").Append(Twips(page.FooterDistance));
        if (page.DifferentFirstPage)
            _body.Append(@"\titlepg");
        if (page.DifferentEvenPages)
            _body.Append(@"\facingp");
        _body.Append(' ');
    }

    private static int Twips(double dip) => (int)Math.Round(dip * DipToTwips);

    private void Blocks(IReadOnlyList<WriteBlock> blocks, bool inTable, bool last)
    {
        for (int index = 0; index < blocks.Count; index++)
        {
            _cancellation.ThrowIfCancellationRequested();
            bool final = index == blocks.Count - 1;
            switch (blocks[index])
            {
                case WriteParagraph paragraph:
                    Paragraph(paragraph, inTable, ending: inTable ? (final ? "" : @"\par") : (final && last ? "" : @"\par"));
                    break;
                case WritePageBreak:
                    _body.Append(@"\pard\plain\page ");
                    break;
                case WriteTable table when !inTable:
                    Table(table);
                    break;
                case WriteTable table:
                    // Nested tables have no simple RTF form here; their text is kept as paragraphs of the cell.
                    foreach (var paragraph in table.Rows.SelectMany(row => row.Cells).SelectMany(cell => cell.Blocks).OfType<WriteParagraph>())
                        Paragraph(paragraph, true, @"\par");
                    break;
            }
        }
    }

    private void Paragraph(WriteParagraph paragraph, bool inTable, string ending)
    {
        var (format, characters) = _document.Resolve(paragraph);
        _body.Append(@"\pard\plain");
        if (inTable)
            _body.Append(@"\intbl");
        _body.Append(format.Alignment switch
        {
            WriteAlignment.Center => @"\qc",
            WriteAlignment.Right => @"\qr",
            WriteAlignment.Justify => @"\qj",
            _ => @"\ql"
        });
        double left = format.LeftIndent ?? 0, first = format.FirstLineIndent ?? 0;
        if (paragraph.NumberingId is { } listId && _document.Numbering.ContainsKey(listId) && format.LeftIndent is null)
        {
            left = 48;
            first = -24;
        }
        Append(@"\li", Twips(left));
        Append(@"\ri", Twips(format.RightIndent ?? 0));
        Append(@"\fi", Twips(first));
        Append(@"\sb", Twips(format.SpaceBefore ?? 0));
        Append(@"\sa", Twips(format.SpaceAfter ?? 0));
        if (format.LineSpacing is { } spacing && Math.Abs(spacing - 1) > 0.001)
            _body.Append(@"\sl").Append((int)Math.Round(spacing * 240)).Append(@"\slmult1");
        if (format.KeepWithNext == true)
            _body.Append(@"\keepn");
        if (format.PageBreakBefore == true)
            _body.Append(@"\pagebb");

        if (paragraph.NumberingId is { } numberingId && _document.Numbering.TryGetValue(numberingId, out var numbering))
        {
            if (!_lists.ContainsKey(numberingId))
                _lists[numberingId] = 1000 + _lists.Count;
            _body.Append(@"\ls").Append(ListIndex(numberingId)).Append(@"\ilvl0 ");
            int position = _listCounters.TryGetValue(numberingId, out int count) ? count : 0;
            _listCounters[numberingId] = position + 1;
            _body.Append(@"{\listtext");
            Characters(characters);
            _body.Append(' ');
            Text(numbering.Format(position));
            _body.Append(@"\tab}");
        }
        else
            _body.Append(' ');

        foreach (var run in paragraph.Runs)
        {
            if (run.OpaqueXml is not null)
                continue;
            _body.Append('{');
            Characters(_document.Resolve(paragraph, run));
            if (run.Field is { } field)
                _body.Append(@"{\field{\*\fldinst ").Append(field == WriteField.Page ? "PAGE" : "NUMPAGES")
                    .Append(@"}{\fldrslt 1}}");
            else if (run.Image is { } image)
                Picture(image);
            else
            {
                _body.Append(' ');
                Text(run.Text);
            }
            _body.Append('}');
        }

        if (paragraph.Runs.IsEmpty && ending.Length > 0)
        {
            // An empty paragraph keeps the size of its mark.
            _body.Append('{');
            Characters(characters.Overlay(paragraph.Mark ?? new()));
            _body.Append(ending).Append('}');
        }
        else
            _body.Append(ending);
    }

    private void Append(string keyword, int value)
    {
        if (value != 0)
            _body.Append(keyword).Append(value);
    }

    private void Characters(WriteCharacterStyle style)
    {
        _body.Append(@"\f").Append(Font(style.FontFamily ?? "Noto Sans"));
        _body.Append(@"\fs").Append((int)Math.Round((style.FontSize ?? 14.667) * 72 / 96 * 2));
        if (style.Bold == true) _body.Append(@"\b");
        if (style.Italic == true) _body.Append(@"\i");
        if (style.Underline == true) _body.Append(@"\ul");
        if (style.Strike == true) _body.Append(@"\strike");
        if (style.Color is { } color) _body.Append(@"\cf").Append(Color(color));
        if (style.Highlight is { } highlight) _body.Append(@"\highlight").Append(Color(highlight));
        if (style.Baseline == WriteBaseline.Superscript) _body.Append(@"\super");
        if (style.Baseline == WriteBaseline.Subscript) _body.Append(@"\sub");
    }

    private int Font(string name)
    {
        int index = _fonts.FindIndex(font => string.Equals(font, name, StringComparison.OrdinalIgnoreCase));
        if (index >= 0)
            return index;
        _fonts.Add(name);
        return _fonts.Count - 1;
    }

    private int Color(uint color)
    {
        int index = _colors.IndexOf(color & 0xFFFFFF);
        if (index < 0)
        {
            _colors.Add(color & 0xFFFFFF);
            index = _colors.Count - 1;
        }
        return index + 1;
    }

    private void Picture(WriteImage image)
    {
        string? blip = image.ContentType.ToLowerInvariant() switch
        {
            "image/png" => "pngblip",
            "image/jpeg" or "image/jpg" => "jpegblip",
            _ => null
        };
        if (blip is null)
            return;
        _body.Append(@"{\pict\").Append(blip)
            .Append(@"\picw").Append((int)Math.Round(image.Width)).Append(@"\pich").Append((int)Math.Round(image.Height))
            .Append(@"\picwgoal").Append(Twips(image.Width)).Append(@"\pichgoal").Append(Twips(image.Height)).Append('\n');
        var bytes = image.Bytes.AsSpan();
        for (int offset = 0; offset < bytes.Length; offset += 64)
            _body.Append(Convert.ToHexString(bytes.Slice(offset, Math.Min(64, bytes.Length - offset)))).Append('\n');
        _body.Append('}');
    }

    private void Text(string text)
    {
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': _body.Append(@"\\"); break;
                case '{': _body.Append(@"\{"); break;
                case '}': _body.Append(@"\}"); break;
                case '\t': _body.Append(@"\tab "); break;
                case '\n': _body.Append(@"\line "); break;
                case '\r': break;
                case '\u00A0': _body.Append(@"\~"); break;
                case '\uFFFC': break;
                default:
                    if (c >= 0x20 && c < 0x80)
                        _body.Append(c);
                    else if (c >= 0x20 || c == '\u0009')
                        _body.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
                    break;
            }
        }
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder();
        foreach (char c in text)
        {
            if (c is '\\' or '{' or '}' or ';')
                continue;
            if (c < 0x80)
                builder.Append(c);
            else
                builder.Append(@"\u").Append(((short)c).ToString(CultureInfo.InvariantCulture)).Append('?');
        }
        return builder.ToString();
    }

    private void Table(WriteTable table)
    {
        var bounds = new List<double>();
        double total = 0;
        foreach (double width in table.ColumnWidths)
            bounds.Add(total += width);

        foreach (var row in table.Rows)
        {
            _cancellation.ThrowIfCancellationRequested();
            _body.Append(@"\trowd\trgaph108\trleft0");
            if (row.RepeatHeader)
                _body.Append(@"\trhdr");
            int column = 0;
            foreach (var cell in row.Cells)
            {
                if (cell.ContinuesMerge)
                    _body.Append(@"\clvmrg");
                else if (cell.RowSpan > 1)
                    _body.Append(@"\clvmgf");
                if (!cell.NoBorder)
                {
                    string border = cell.Border is { } color ? @"\brdrcf" + Color(color) : "";
                    foreach (string side in new[] { "t", "l", "b", "r" })
                        _body.Append(@"\clbrdr").Append(side).Append(@"\brdrs\brdrw10").Append(border);
                }
                if (cell.Fill is { } fill)
                    _body.Append(@"\clcbpat").Append(Color(fill));
                column = Math.Min(bounds.Count, column + Math.Max(1, cell.ColumnSpan));
                _body.Append(@"\cellx").Append(Twips(bounds.Count == 0 ? 624 : bounds[Math.Max(0, column - 1)]));
            }
            _body.Append(' ');
            foreach (var cell in row.Cells)
            {
                var blocks = cell.Blocks.IsEmpty ? [new WriteParagraph()] : cell.Blocks;
                Blocks(blocks, inTable: true, last: true);
                if (blocks[^1] is not WriteParagraph)
                    _body.Append(@"\pard\intbl");
                _body.Append(@"\cell ");
            }
            _body.Append(@"\row ");
        }
        _body.Append(@"\pard ");
    }
}
