using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Em.Controls.Write.Model;

namespace Em.Controls.Write.IO;

/// <summary>
/// Reads Rich Text Format into a <see cref="WriteDocument"/>: text, paragraphs, fonts, sizes, colors, highlight,
/// bold/italic/underline/strike, super- and subscript, alignment, indents, spacing, bullet and numbered lists, simple
/// tables, PNG and JPEG pictures, page fields, headers and footers, and page size and margins. Formatting is stored as
/// direct formatting; style sheets are not mapped. Other destinations are skipped and reported as warnings.
/// </summary>
internal sealed class RtfReader
{
    private const double TwipsToDip = 96.0 / 1440.0;

    private enum Destination
    {
        Text, Skip, FontTable, ColorTable, Picture, FieldInstruction, FieldResult, ListTable, List, ListLevel,
        ListOverrideTable, ListOverride, PnList, Header, Footer
    }

    private sealed class FieldInfo
    {
        public StringBuilder Instruction { get; } = new();
        public bool Emitted { get; set; }
    }

    private sealed class PictureInfo
    {
        public StringBuilder Hex { get; } = new();
        public string? ContentType { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double GoalWidth { get; set; }
        public double GoalHeight { get; set; }
        public double ScaleX { get; set; } = 100;
        public double ScaleY { get; set; } = 100;
    }

    private sealed class ListInfo
    {
        public int Id { get; set; }
        public WriteListKind? Kind { get; set; }
        public int Start { get; set; } = 1;
        public bool LevelSeen { get; set; }
    }

    private sealed class State
    {
        public Destination Destination { get; set; } = Destination.Text;
        public int SkipCount { get; set; } = 1;
        public int Font { get; set; } = -1;
        public double FontSize { get; set; } = 24;
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public bool Strike { get; set; }
        public bool Hidden { get; set; }
        public int ColorIndex { get; set; }
        public int HighlightIndex { get; set; }
        public WriteBaseline Baseline { get; set; }
        public FieldInfo? Field { get; set; }
        public PictureInfo? Picture { get; set; }
        public ListInfo? List { get; set; }
        public WriteStory? Story { get; set; }
        public int ListOverrideList { get; set; }
        public int ListOverrideIndex { get; set; }
        public WriteListKind? PnKind { get; set; }
        public int PnStart { get; set; } = 1;

        public State Clone() => (State)MemberwiseClone();
    }

    private sealed class ParagraphFormat
    {
        public WriteAlignment Alignment { get; set; }
        public double Left { get; set; }
        public double Right { get; set; }
        public double First { get; set; }
        public double Before { get; set; }
        public double After { get; set; }
        public double? LineSpacing { get; set; }
        public bool KeepWithNext { get; set; }
        public bool PageBreakBefore { get; set; }
        public bool InTable { get; set; }
        public int? ListOverride { get; set; }
        public WriteListKind? PnKind { get; set; }
        public int PnStart { get; set; } = 1;
        public bool HasPn { get; set; }

        public ParagraphFormat Clone() => (ParagraphFormat)MemberwiseClone();
    }

    private sealed class Story
    {
        public ImmutableArray<WriteBlock>.Builder Blocks { get; } = ImmutableArray.CreateBuilder<WriteBlock>();
        public ImmutableArray<WriteRun>.Builder Runs { get; } = ImmutableArray.CreateBuilder<WriteRun>();
        public StringBuilder Text { get; } = new();
        public WriteCharacterStyle? TextFormat { get; set; }
        public ParagraphFormat Paragraph { get; set; } = new();
        public TableBuilder? Table { get; set; }
        public ImmutableArray<WriteBlock>.Builder? Cell { get; set; }
        public int? LastPnId { get; set; }
        public WriteListKind? LastPnKind { get; set; }
    }

    private sealed class CellDefinition
    {
        public double Right { get; set; }
        public uint? Fill { get; set; }
        public bool MergeFirst { get; set; }
        public bool MergeContinue { get; set; }
        public bool HasBorder { get; set; }
    }

    private sealed class TableBuilder
    {
        public List<(List<CellDefinition> Definitions, List<ImmutableArray<WriteBlock>> Cells, bool Header)> Rows { get; } = [];
        public List<CellDefinition> Definitions { get; set; } = [];
        public List<ImmutableArray<WriteBlock>> Cells { get; set; } = [];
        public bool Header { get; set; }
    }

    private readonly string _text;
    private readonly CancellationToken _cancellation;
    private readonly Stack<State> _stack = new();
    private readonly Dictionary<int, (string Name, int CodePage)> _fonts = [];
    private readonly List<uint?> _colors = [];
    private readonly Dictionary<int, ListInfo> _lists = [];
    private readonly Dictionary<int, int> _overrides = [];
    private readonly Dictionary<int, WriteNumbering> _numbering = [];
    private readonly List<string> _warnings = [];
    private readonly List<byte> _pendingBytes = [];
    private readonly ImmutableArray<WriteSection>.Builder _sections = ImmutableArray.CreateBuilder<WriteSection>();
    private readonly Dictionary<WriteStory, ImmutableArray<WriteBlock>> _stories = [];
    private Story _body = new();
    private Story? _storyTarget;
    private WriteStory _storyKind;
    private State _state = new();
    private int _position;
    private int _defaultFont;
    private int _codePage = 1252;
    private int _skipChars;
    private int _nextPnId = 100000;
    private string _fontName = "";
    private int _fontId = -1;
    private int _fontCharset;
    private int _red, _green, _blue;
    private bool _colorSet;
    private WritePageSettings _page = new();

    static RtfReader() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    private RtfReader(string text, CancellationToken cancellation)
    {
        _text = text;
        _cancellation = cancellation;
    }

    /// <summary>Reads RTF content held as a string whose characters are the file bytes (Latin-1) or already decoded text.</summary>
    public static WriteOpenResult Read(string text, CancellationToken cancellation)
    {
        var reader = new RtfReader(text, cancellation);
        return reader.Parse();
    }

    private Story Current => _storyTarget ?? _body;

    private WriteOpenResult Parse()
    {
        string start = _text.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
        if (!start.StartsWith(@"{\rtf", StringComparison.Ordinal))
        {
            // Plain text stored where RTF was expected: one paragraph per line.
            var plain = WriteDocument.Create(_text);
            return new(plain, ["The content is not RTF; it was read as plain text."]);
        }

        while (_position < _text.Length)
        {
            if ((_position & 0xFFF) == 0)
                _cancellation.ThrowIfCancellationRequested();
            char c = _text[_position];
            switch (c)
            {
                case '{':
                    FlushBytes();
                    _skipChars = 0;
                    _position++;
                    _stack.Push(_state);
                    _state = _state.Clone();
                    break;
                case '}':
                    FlushBytes();
                    _skipChars = 0;
                    _position++;
                    EndGroup();
                    break;
                case '\\':
                    ReadControl();
                    break;
                case '\r':
                case '\n':
                    _position++;
                    break;
                default:
                    FlushBytes();
                    _position++;
                    if (_skipChars > 0)
                    {
                        _skipChars--;
                        break;
                    }
                    AddChar(c);
                    break;
            }
        }
        FlushBytes();
        FinishSection(final: true);
        var defaults = WriteDocument.Create();
        var document = new WriteDocument(_sections.ToImmutable(), defaults.Styles, _numbering.ToImmutableDictionary());
        return new(document, _warnings.Distinct().ToArray());
    }

    private void EndGroup()
    {
        var closed = _state;
        _state = _stack.Count > 0 ? _stack.Pop() : new State();
        switch (closed.Destination)
        {
            case Destination.FontTable when _fontId >= 0:
                AddFont();
                break;
            case Destination.Picture when closed.Picture is { } picture && closed.Destination != _state.Destination:
                AddPicture(picture);
                break;
            case Destination.ListLevel when closed.List is { } level && _state.Destination == Destination.List:
                level.LevelSeen = true;
                break;
            case Destination.List when closed.List is { } list && _state.Destination != Destination.List:
                _lists[list.Id] = list;
                break;
            case Destination.ListOverride when _state.Destination != Destination.ListOverride:
                if (closed.ListOverrideIndex != 0)
                    _overrides[closed.ListOverrideIndex] = closed.ListOverrideList;
                break;
            case Destination.PnList when _state.Destination != Destination.PnList:
                Current.Paragraph.HasPn = closed.PnKind is not null;
                Current.Paragraph.PnKind = closed.PnKind;
                Current.Paragraph.PnStart = closed.PnStart;
                break;
            case Destination.FieldInstruction when _state.Destination != Destination.FieldInstruction:
                break;
            case Destination.Header or Destination.Footer when _state.Destination is not (Destination.Header or Destination.Footer):
                if (_storyTarget is { } story)
                {
                    EndParagraph(story, final: true);
                    CloseTable(story);
                    _stories[_storyKind] = story.Blocks.ToImmutable();
                }
                _storyTarget = null;
                break;
        }
        // A field result that ended without text still shows the field when it was a page field.
        if (closed.Field is { } field && _state.Field != closed.Field && !field.Emitted)
            EmitField(field, closed);
    }

    private void ReadControl()
    {
        _position++;
        if (_position >= _text.Length)
            return;
        char c = _text[_position];
        if (!char.IsAsciiLetter(c))
        {
            _position++;
            ReadSymbol(c);
            return;
        }

        int wordStart = _position;
        while (_position < _text.Length && char.IsAsciiLetter(_text[_position]))
            _position++;
        string word = _text[wordStart.._position];
        int? parameter = null;
        if (_position < _text.Length && (_text[_position] == '-' || char.IsAsciiDigit(_text[_position])))
        {
            int numberStart = _position;
            _position++;
            while (_position < _text.Length && char.IsAsciiDigit(_text[_position]))
                _position++;
            if (int.TryParse(_text.AsSpan(numberStart, _position - numberStart), NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture, out int value))
                parameter = value;
        }
        if (_position < _text.Length && _text[_position] == ' ')
            _position++;

        if (word != "u")
        {
            FlushBytes();
            if (_skipChars > 0)
            {
                // A control word that stands in for the fallback of a preceding \u is skipped like a character.
                _skipChars--;
                return;
            }
        }
        Keyword(word, parameter);
    }

    private void ReadSymbol(char c)
    {
        switch (c)
        {
            case '\'':
                if (_position + 2 <= _text.Length &&
                    byte.TryParse(_text.AsSpan(_position, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte value))
                {
                    _position += 2;
                    if (_skipChars > 0)
                    {
                        _skipChars--;
                        return;
                    }
                    _pendingBytes.Add(value);
                }
                return;
            case '*':
                // The next control word names an ignorable destination; known ones are handled by Keyword.
                FlushBytes();
                if (!StartsKnownDestination())
                    _state.Destination = Destination.Skip;
                return;
            case '~':
                FlushBytes();
                AddChar('\u00A0');
                return;
            case '-':
                FlushBytes();
                return;
            case '_':
                FlushBytes();
                AddChar('\u2011');
                return;
            case '\r':
            case '\n':
                FlushBytes();
                EndParagraph(Current, false);
                return;
            case '\\':
            case '{':
            case '}':
                FlushBytes();
                if (_skipChars > 0)
                {
                    _skipChars--;
                    return;
                }
                AddChar(c);
                return;
            default:
                FlushBytes();
                return;
        }
    }

    private bool StartsKnownDestination()
    {
        int index = _position;
        while (index < _text.Length && char.IsWhiteSpace(_text[index]))
            index++;
        if (index >= _text.Length || _text[index] != '\\')
            return false;
        int start = ++index;
        while (index < _text.Length && char.IsAsciiLetter(_text[index]))
            index++;
        return _text[start..index] is "shppict" or "pn" or "listtable" or "listoverridetable" or "fldinst" or "pict";
    }

    private void Keyword(string word, int? parameter)
    {
        int value = parameter ?? 1;
        bool on = parameter is not 0;
        var state = _state;
        switch (word)
        {
            // Document
            case "rtf": return;
            case "ansicpg": _codePage = value; return;
            case "deff": _defaultFont = value; return;
            case "uc": state.SkipCount = Math.Max(0, value); return;
            case "u":
                FlushBytes();
                if (_skipChars > 0)
                {
                    _skipChars--;
                    return;
                }
                AddChar((char)(value < 0 ? value + 65536 : value));
                _skipChars = state.SkipCount;
                return;

            // Destinations
            case "fonttbl": state.Destination = Destination.FontTable; return;
            case "colortbl": state.Destination = Destination.ColorTable; ResetColor(); return;
            case "stylesheet" or "info" or "generator" or "xmlnstbl" or "rsidtbl" or "mmathPr" or "themedata"
                or "colorschememapping" or "latentstyles" or "datastore" or "pgdsctbl" or "listtext" or "pntext":
                state.Destination = Destination.Skip;
                return;
            case "nonshppict" or "bkmkstart" or "bkmkend" or "annotation" or "atnid" or "atnauthor" or "comment"
                or "footnote" or "object" or "objdata" or "shp" or "shpinst" or "do" or "revtbl" or "filetbl"
                or "template" or "userprops" or "docvar" or "xe" or "tc" or "falt" or "panose" or "fname":
                if (word is "footnote" or "object" or "shp" or "do" or "annotation")
                    _warnings.Add($"RTF '{word}' content was skipped.");
                state.Destination = Destination.Skip;
                return;
            case "shppict": return;
            case "pict":
                state.Destination = Destination.Picture;
                state.Picture = new PictureInfo();
                return;
            case "field":
                state.Field = new FieldInfo();
                return;
            case "fldinst":
                state.Destination = Destination.FieldInstruction;
                return;
            case "fldrslt":
                if (state.Field is { } field && PageField(field) is not null)
                {
                    EmitField(field, state);
                    state.Destination = Destination.Skip;
                }
                return;
            case "listtable": state.Destination = Destination.ListTable; return;
            case "list" when state.Destination is Destination.ListTable or Destination.List:
                state.Destination = Destination.List;
                state.List = new ListInfo();
                return;
            case "listlevel" when state.Destination == Destination.List:
                state.Destination = Destination.ListLevel;
                return;
            case "levelnfc" or "levelnfcn" when state.Destination == Destination.ListLevel && state.List is { LevelSeen: false } list:
                list.Kind = value == 23 || value == 255 ? WriteListKind.Bullet : WriteListKind.Decimal;
                return;
            case "levelstartat" when state.Destination == Destination.ListLevel && state.List is { LevelSeen: false } list:
                list.Start = value;
                return;
            case "leveltext" or "levelnumbers" when state.Destination == Destination.ListLevel:
                // The marker text is computed from the list kind, so the level text is not read.
                return;
            case "listid" when state.Destination == Destination.List && state.List is { } list:
                list.Id = value;
                return;
            case "listid" when state.Destination == Destination.ListOverride:
                state.ListOverrideList = value;
                return;
            case "listoverridetable": state.Destination = Destination.ListOverrideTable; return;
            case "listoverride": state.Destination = Destination.ListOverride; return;
            case "ls" when state.Destination == Destination.ListOverride:
                state.ListOverrideIndex = value;
                return;
            case "pn":
                state.Destination = Destination.PnList;
                state.PnKind = WriteListKind.Decimal;
                state.PnStart = 1;
                return;
            case "pnlvlblt" when state.Destination == Destination.PnList: state.PnKind = WriteListKind.Bullet; return;
            case "pnlvlbody" or "pndec" or "pnlvlcont" when state.Destination == Destination.PnList:
                if (word != "pnlvlcont")
                    state.PnKind = WriteListKind.Decimal;
                return;
            case "pnstart" when state.Destination == Destination.PnList: state.PnStart = value; return;
            case "header" or "headerr" or "headerl" or "headerf" or "footer" or "footerr" or "footerl" or "footerf":
                StartStory(word);
                return;

            // Font table entries and color table entries
            case "f" when state.Destination == Destination.FontTable:
                if (_fontId >= 0)
                    AddFont();
                _fontId = value;
                _fontName = "";
                _fontCharset = 0;
                return;
            case "fcharset" when state.Destination == Destination.FontTable: _fontCharset = value; return;
            case "red" when state.Destination == Destination.ColorTable: _red = value; _colorSet = true; return;
            case "green" when state.Destination == Destination.ColorTable: _green = value; _colorSet = true; return;
            case "blue" when state.Destination == Destination.ColorTable: _blue = value; _colorSet = true; return;

            // Pictures
            case "pngblip" when state.Picture is { } picture: picture.ContentType = "image/png"; return;
            case "jpegblip" when state.Picture is { } picture: picture.ContentType = "image/jpeg"; return;
            case "emfblip" or "wmetafile" or "dibitmap" or "wbitmap" or "macpict" when state.Picture is not null:
                _warnings.Add($"RTF picture format '{word}' is not supported and was skipped.");
                return;
            case "picw" when state.Picture is { } picture: picture.Width = value; return;
            case "pich" when state.Picture is { } picture: picture.Height = value; return;
            case "picwgoal" when state.Picture is { } picture: picture.GoalWidth = value * TwipsToDip; return;
            case "pichgoal" when state.Picture is { } picture: picture.GoalHeight = value * TwipsToDip; return;
            case "picscalex" when state.Picture is { } picture: picture.ScaleX = value; return;
            case "picscaley" when state.Picture is { } picture: picture.ScaleY = value; return;
            case "bin" when parameter is > 0:
                // Binary picture data: skip the bytes, the picture cannot be read.
                _position = Math.Min(_text.Length, _position + parameter.Value);
                _warnings.Add("RTF binary picture data was skipped.");
                return;
        }

        if (state.Destination is Destination.Skip or Destination.FontTable or Destination.ColorTable or Destination.Picture
            or Destination.FieldInstruction or Destination.ListTable or Destination.List or Destination.ListLevel
            or Destination.ListOverrideTable or Destination.ListOverride or Destination.PnList)
            return;

        var story = Current;
        var paragraph = story.Paragraph;
        switch (word)
        {
            // Characters
            case "plain":
                state.Font = -1; state.FontSize = 24; state.Bold = state.Italic = state.Underline = state.Strike = false;
                state.Hidden = false; state.ColorIndex = state.HighlightIndex = 0; state.Baseline = WriteBaseline.Normal;
                return;
            case "f": state.Font = value; return;
            case "fs": state.FontSize = Math.Max(1, value); return;
            case "b": state.Bold = on; return;
            case "i": state.Italic = on; return;
            case "ul" or "uld" or "uldb" or "uldash" or "uldashd" or "uldashdd" or "ulth" or "ulw" or "ulwave" or "uldb0":
                state.Underline = on;
                return;
            case "ulnone": state.Underline = false; return;
            case "strike" or "striked": state.Strike = on; return;
            case "v": state.Hidden = on; return;
            case "cf": state.ColorIndex = value; return;
            case "highlight" or "cb" or "chcbpat": state.HighlightIndex = value; return;
            case "super": state.Baseline = on ? WriteBaseline.Superscript : WriteBaseline.Normal; return;
            case "sub": state.Baseline = on ? WriteBaseline.Subscript : WriteBaseline.Normal; return;
            case "nosupersub": state.Baseline = WriteBaseline.Normal; return;
            case "up" when value > 0: state.Baseline = WriteBaseline.Superscript; return;
            case "dn" when value > 0: state.Baseline = WriteBaseline.Subscript; return;

            // Special characters
            case "par": EndParagraph(story, false); return;
            case "line": AddChar('\n'); return;
            case "tab": AddChar('\t'); return;
            case "page": EndParagraph(story, false, pageBreak: true); return;
            case "sect": EndParagraph(story, false); FinishSection(final: false); return;
            case "emdash": AddChar('\u2014'); return;
            case "endash": AddChar('\u2013'); return;
            case "emspace": AddChar('\u2003'); return;
            case "enspace": AddChar('\u2002'); return;
            case "bullet": AddChar('\u2022'); return;
            case "lquote": AddChar('\u2018'); return;
            case "rquote": AddChar('\u2019'); return;
            case "ldblquote": AddChar('\u201C'); return;
            case "rdblquote": AddChar('\u201D'); return;
            case "chpgn": AddRun(story, new WriteRun("", CharacterFormat(), Field: WriteField.Page)); return;

            // Paragraphs
            case "pard":
                story.Paragraph = new ParagraphFormat();
                return;
            case "ql": paragraph.Alignment = WriteAlignment.Left; return;
            case "qc": paragraph.Alignment = WriteAlignment.Center; return;
            case "qr": paragraph.Alignment = WriteAlignment.Right; return;
            case "qj" or "qd": paragraph.Alignment = WriteAlignment.Justify; return;
            case "li": paragraph.Left = value * TwipsToDip; return;
            case "ri": paragraph.Right = value * TwipsToDip; return;
            case "fi": paragraph.First = value * TwipsToDip; return;
            case "sb": paragraph.Before = value * TwipsToDip; return;
            case "sa": paragraph.After = value * TwipsToDip; return;
            case "sl": paragraph.LineSpacing = value == 0 ? null : Math.Abs(value) / 240.0; return;
            case "keepn": paragraph.KeepWithNext = on; return;
            case "pagebb": paragraph.PageBreakBefore = on; return;
            case "intbl": paragraph.InTable = true; return;
            case "ls": paragraph.ListOverride = value; return;
            case "itap" when value > 1:
                _warnings.Add("Nested RTF tables were flattened into the outer table.");
                return;

            // Tables
            case "trowd":
                story.Table ??= new TableBuilder();
                story.Table.Definitions = [];
                // Word repeats the row definition just before \row, after the cells of that row.
                if (story.Table.Cells.Count == 0 && story.Cell is null)
                    story.Table.Header = false;
                _pendingCell = new CellDefinition();
                return;
            case "trhdr": if (story.Table is not null) story.Table.Header = true; return;
            case "clcbpat" when _pendingCell is not null: _pendingCell.Fill = Color(value); return;
            case "clvmgf" when _pendingCell is not null: _pendingCell.MergeFirst = true; return;
            case "clvmrg" when _pendingCell is not null: _pendingCell.MergeContinue = true; return;
            case "clbrdrt" or "clbrdrb" or "clbrdrl" or "clbrdrr" when _pendingCell is not null: _pendingCell.HasBorder = true; return;
            case "cellx" when story.Table is not null && _pendingCell is not null:
                _pendingCell.Right = value * TwipsToDip;
                story.Table.Definitions.Add(_pendingCell);
                _pendingCell = new CellDefinition();
                return;
            case "cell" or "nestcell":
                paragraph.InTable = true;
                EndParagraph(story, false);
                story.Table ??= new TableBuilder();
                story.Table.Cells.Add(story.Cell?.ToImmutable() ?? [new WriteParagraph()]);
                story.Cell = null;
                return;
            case "row" or "nestrow":
                EndRow(story);
                return;

            // Sections and pages
            case "paperw": _page = _page with { Width = value * TwipsToDip }; return;
            case "paperh": _page = _page with { Height = value * TwipsToDip }; return;
            case "margl": _page = _page with { Left = value * TwipsToDip }; return;
            case "margr": _page = _page with { Right = value * TwipsToDip }; return;
            case "margt": _page = _page with { Top = value * TwipsToDip }; return;
            case "margb": _page = _page with { Bottom = value * TwipsToDip }; return;
            case "headery": _page = _page with { HeaderDistance = value * TwipsToDip }; return;
            case "footery": _page = _page with { FooterDistance = value * TwipsToDip }; return;
            case "titlepg": _page = _page with { DifferentFirstPage = on }; return;
            case "facingp": _page = _page with { DifferentEvenPages = on }; return;
        }
    }

    private CellDefinition? _pendingCell;

    private void StartStory(string word)
    {
        _state.Destination = word.StartsWith("header", StringComparison.Ordinal) ? Destination.Header : Destination.Footer;
        bool header = _state.Destination == Destination.Header;
        _storyKind = word[^1] switch
        {
            'l' => header ? WriteStory.EvenHeader : WriteStory.EvenFooter,
            'f' => header ? WriteStory.FirstHeader : WriteStory.FirstFooter,
            _ => header ? WriteStory.Header : WriteStory.Footer
        };
        _storyTarget = new Story();
    }

    private void ResetColor()
    {
        _red = _green = _blue = 0;
        _colorSet = false;
    }

    private void AddFont()
    {
        string name = _fontName.Trim().TrimEnd(';').Trim();
        if (name.Length > 0)
            _fonts[_fontId] = (name, CodePageOf(_fontCharset));
        _fontId = -1;
        _fontName = "";
    }

    private static int CodePageOf(int charset) => charset switch
    {
        128 => 932, 129 => 949, 134 => 936, 136 => 950, 161 => 1253, 162 => 1254, 163 => 1258, 177 => 1255,
        178 => 1256, 186 => 1257, 204 => 1251, 222 => 874, 238 => 1250, _ => 0
    };

    private uint? Color(int index) => index > 0 && index < _colors.Count ? _colors[index] : null;

    private WriteCharacterStyle CharacterFormat()
    {
        var state = _state;
        int font = state.Font >= 0 ? state.Font : _defaultFont;
        return new WriteCharacterStyle
        {
            FontFamily = _fonts.TryGetValue(font, out var entry) ? entry.Name : null,
            FontSize = Math.Round(state.FontSize / 2 * 96 / 72, 3),
            Bold = state.Bold ? true : null,
            Italic = state.Italic ? true : null,
            Underline = state.Underline ? true : null,
            Strike = state.Strike ? true : null,
            Color = Color(state.ColorIndex),
            Highlight = Color(state.HighlightIndex),
            Baseline = state.Baseline == WriteBaseline.Normal ? null : state.Baseline
        };
    }

    private Encoding TextEncoding()
    {
        int font = _state.Font >= 0 ? _state.Font : _defaultFont;
        int codePage = _fonts.TryGetValue(font, out var entry) && entry.CodePage != 0 ? entry.CodePage : _codePage;
        try
        {
            return Encoding.GetEncoding(codePage);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    private void FlushBytes()
    {
        if (_pendingBytes.Count == 0)
            return;
        string decoded = TextEncoding().GetString(_pendingBytes.ToArray());
        _pendingBytes.Clear();
        foreach (char c in decoded)
            AddChar(c);
    }

    private void AddChar(char c)
    {
        switch (_state.Destination)
        {
            case Destination.FontTable:
                if (c == ';')
                    AddFont();
                else
                    _fontName += c;
                return;
            case Destination.ColorTable:
                if (c == ';')
                {
                    _colors.Add(_colorSet ? (uint)((_red & 0xFF) << 16 | (_green & 0xFF) << 8 | (_blue & 0xFF)) : null);
                    ResetColor();
                }
                return;
            case Destination.Picture:
                if (_state.Picture is { } picture && Uri.IsHexDigit(c))
                    picture.Hex.Append(c);
                return;
            case Destination.FieldInstruction:
                _state.Field?.Instruction.Append(c);
                return;
            case Destination.Text or Destination.FieldResult or Destination.Header or Destination.Footer:
                if (_state.Hidden)
                    return;
                var story = Current;
                var format = CharacterFormat();
                if (story.TextFormat is not null && story.TextFormat != format)
                    FlushText(story);
                story.TextFormat = format;
                story.Text.Append(c);
                return;
        }
    }

    private static void FlushText(Story story)
    {
        if (story.Text.Length > 0)
            story.Runs.Add(new WriteRun(story.Text.ToString(), story.TextFormat));
        story.Text.Clear();
        story.TextFormat = null;
    }

    private void AddRun(Story story, WriteRun run)
    {
        FlushText(story);
        story.Runs.Add(run);
    }

    private static WriteField? PageField(FieldInfo field)
    {
        string instruction = field.Instruction.ToString().Trim();
        string name = instruction.Split(' ', 2)[0].ToUpperInvariant();
        return name switch { "PAGE" => WriteField.Page, "NUMPAGES" or "SECTIONPAGES" => WriteField.PageCount, _ => null };
    }

    private void EmitField(FieldInfo field, State state)
    {
        if (field.Emitted || PageField(field) is not { } kind)
            return;
        field.Emitted = true;
        var saved = _state;
        _state = state;
        AddRun(Current, new WriteRun("", CharacterFormat(), Field: kind));
        _state = saved;
    }

    private void AddPicture(PictureInfo picture)
    {
        if (picture.ContentType is null || picture.Hex.Length < 2)
            return;
        var bytes = Convert.FromHexString(picture.Hex.Length % 2 == 0 ? picture.Hex.ToString() : picture.Hex.ToString(0, picture.Hex.Length - 1));
        double width = picture.GoalWidth > 0 ? picture.GoalWidth : picture.Width;
        double height = picture.GoalHeight > 0 ? picture.GoalHeight : picture.Height;
        width = Math.Max(1, width * picture.ScaleX / 100);
        height = Math.Max(1, height * picture.ScaleY / 100);
        AddRun(Current, new WriteRun("", CharacterFormat(), Image: new WriteImage([.. bytes], picture.ContentType, width, height)));
    }

    private void EndParagraph(Story story, bool final, bool pageBreak = false)
    {
        FlushText(story);
        var format = story.Paragraph;
        if (final && story.Runs.Count == 0)
            return;

        int? numbering = null;
        if (format.ListOverride is { } index)
        {
            int listId = _overrides.TryGetValue(index, out int id) ? id : 0;
            var list = _lists.GetValueOrDefault(listId);
            if (!_numbering.ContainsKey(index))
                _numbering[index] = new WriteNumbering(index, list?.Kind ?? WriteListKind.Bullet, list?.Start ?? 1);
            numbering = index;
        }
        else if (format.HasPn && format.PnKind is { } kind)
        {
            if (story.LastPnId is { } last && story.LastPnKind == kind)
                numbering = last;
            else
            {
                numbering = _nextPnId++;
                _numbering[numbering.Value] = new WriteNumbering(numbering.Value, kind, format.PnStart);
            }
        }
        story.LastPnId = format.HasPn ? numbering : null;
        story.LastPnKind = format.HasPn ? format.PnKind : null;

        var paragraphFormat = new WriteParagraphStyle
        {
            Alignment = format.Alignment == WriteAlignment.Left ? null : format.Alignment,
            LeftIndent = format.Left == 0 ? null : format.Left,
            RightIndent = format.Right == 0 ? null : format.Right,
            FirstLineIndent = format.First == 0 ? null : format.First,
            SpaceBefore = format.Before,
            SpaceAfter = format.After,
            LineSpacing = format.LineSpacing,
            KeepWithNext = format.KeepWithNext ? true : null,
            PageBreakBefore = format.PageBreakBefore ? true : null
        };
        var runs = story.Runs.ToImmutable();
        story.Runs.Clear();
        var paragraph = new WriteParagraph(runs, "Normal", paragraphFormat, numbering,
            runs.IsEmpty ? CharacterFormat() : null);

        if (format.InTable)
        {
            story.Cell ??= ImmutableArray.CreateBuilder<WriteBlock>();
            story.Cell.Add(paragraph);
        }
        else
        {
            CloseTable(story);
            story.Blocks.Add(paragraph);
            if (pageBreak)
                story.Blocks.Add(new WritePageBreak());
        }
    }

    private static void EndRow(Story story)
    {
        if (story.Table is not { } table)
            return;
        if (story.Cell is { Count: > 0 } open)
        {
            table.Cells.Add(open.ToImmutable());
            story.Cell = null;
        }
        if (table.Cells.Count > 0)
            table.Rows.Add((table.Definitions, table.Cells, table.Header));
        table.Cells = [];
        // A row may reuse the previous definitions when the next row omits \trowd.
        table.Definitions = [.. table.Definitions.Select(item => new CellDefinition
        {
            Right = item.Right, Fill = item.Fill, HasBorder = item.HasBorder
        })];
    }

    private void CloseTable(Story story)
    {
        if (story.Table is not { } table)
            return;
        story.Table = null;
        if (table.Cells.Count > 0)
            EndRow(new Story { Table = table });
        if (table.Rows.Count == 0)
            return;

        var bounds = table.Rows.SelectMany(row => Bounds(row.Definitions, row.Cells.Count))
            .Select(value => Math.Round(value, 1)).Where(value => value > 0).Distinct().Order().ToList();
        if (bounds.Count == 0)
            bounds.Add(624);
        var widths = ImmutableArray.CreateBuilder<double>();
        double previous = 0;
        foreach (double bound in bounds)
        {
            widths.Add(Math.Max(8, bound - previous));
            previous = bound;
        }

        var rows = new List<List<(WriteTableCell Cell, int Column, bool First)>>();
        foreach (var (definitions, cells, _) in table.Rows)
        {
            var rowBounds = Bounds(definitions, cells.Count).Select(value => Math.Round(value, 1)).ToList();
            var row = new List<(WriteTableCell, int, bool)>();
            double left = 0;
            for (int index = 0; index < cells.Count; index++)
            {
                double right = index < rowBounds.Count ? rowBounds[index] : left + 96;
                int column = bounds.FindIndex(bound => bound > left + 0.05);
                int last = bounds.FindIndex(bound => bound >= right - 0.05);
                if (column < 0) column = bounds.Count - 1;
                if (last < column) last = column;
                var definition = index < definitions.Count ? definitions[index] : new CellDefinition();
                row.Add((new WriteTableCell(cells[index].IsEmpty ? [new WriteParagraph()] : cells[index], last - column + 1,
                    definition.Fill, ContinuesMerge: definition.MergeContinue), column, definition.MergeFirst));
                left = right;
            }
            rows.Add(row);
        }

        // Vertical merges: count the continuing cells below each first cell in the same grid column.
        for (int rowIndex = 0; rowIndex < rows.Count; rowIndex++)
            for (int cellIndex = 0; cellIndex < rows[rowIndex].Count; cellIndex++)
            {
                var (cell, column, first) = rows[rowIndex][cellIndex];
                if (!first)
                    continue;
                int span = 1;
                while (rowIndex + span < rows.Count &&
                       rows[rowIndex + span].Any(item => item.Column == column && item.Cell.ContinuesMerge))
                    span++;
                rows[rowIndex][cellIndex] = (cell with { RowSpan = span }, column, first);
            }

        var tableRows = ImmutableArray.CreateBuilder<WriteTableRow>();
        for (int index = 0; index < rows.Count; index++)
            tableRows.Add(new WriteTableRow([.. rows[index].Select(item => item.Cell)], table.Rows[index].Header));
        story.Blocks.Add(new WriteTable(widths.ToImmutable(), tableRows.ToImmutable()));
    }

    private static IEnumerable<double> Bounds(List<CellDefinition> definitions, int cells)
    {
        if (definitions.Count > 0)
            return definitions.Select(item => item.Right);
        return Enumerable.Range(1, Math.Max(1, cells)).Select(index => index * 624.0 / Math.Max(1, cells));
    }

    private void FinishSection(bool final)
    {
        var story = _body;
        EndParagraph(story, final: true);
        CloseTable(story);
        if (final && story.Blocks.Count == 0 && _sections.Count > 0)
            return;
        if (story.Blocks.Count == 0)
            story.Blocks.Add(new WriteParagraph());
        // The editor needs a paragraph after a table at the end of a section.
        if (story.Blocks[^1] is WriteTable)
            story.Blocks.Add(new WriteParagraph());
        _sections.Add(new WriteSection(story.Blocks.ToImmutable(), _page)
        {
            Stories = _stories.ToImmutableDictionary()
        });
        _body = new Story();
    }
}
