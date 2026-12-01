// Ported tolerant object parser from PdfCraft (crates/cos/src/parser.rs @ 059dbd6e00507cdfedd755bf6b712f883507fce0),
// MIT OR Apache-2.0. Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: objects, indirect objects and stream extents; the endstream index cache is replaced by a forward scan.
using System.Globalization;

namespace Em.Documents.Pdf;

internal sealed class PdfSyntaxException(long offset, string detail)
    : Exception(FormattableString.Invariant($"PDF syntax error at offset {offset}: {detail}"))
{
    public long Offset { get; } = offset;
}

internal sealed class PdfLexer
{
    // The upstream parser bounds every object to a fixed node count; nesting comes from the read options.
    private const int MaxNodes = 1 << 22;
    private readonly ReadOnlyMemory<byte> _memory;
    private readonly int _maxDepth;
    private int _nodes;

    public PdfLexer(ReadOnlyMemory<byte> data, int position, int maxDepth = 256)
    {
        _memory = data;
        Position = Math.Clamp(position, 0, data.Length);
        _maxDepth = maxDepth;
    }

    public int Position { get; set; }

    private ReadOnlySpan<byte> Data => _memory.Span;

    public static bool IsWhitespace(byte b) => b is 0 or (byte)'\t' or (byte)'\n' or 0x0C or (byte)'\r' or (byte)' ';

    public static bool IsDelimiter(byte b) =>
        b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    public static bool IsRegular(byte b) => !IsWhitespace(b) && !IsDelimiter(b);

    private int Peek() => Position < Data.Length ? Data[Position] : -1;

    private int PeekAt(int at) => at >= 0 && at < Data.Length ? Data[at] : -1;

    public void SkipWhitespace()
    {
        var data = Data;
        while (Position < data.Length)
        {
            byte b = data[Position];
            if (IsWhitespace(b))
                Position++;
            else if (b == '%')
            {
                while (Position < data.Length && data[Position] is not ((byte)'\n' or (byte)'\r'))
                    Position++;
            }
            else
                break;
        }
    }

    public ReadOnlySpan<byte> Token()
    {
        var data = Data;
        int start = Position;
        while (Position < data.Length && IsRegular(data[Position]))
            Position++;
        return data[start..Position];
    }

    public bool EatKeyword(ReadOnlySpan<byte> keyword)
    {
        SkipWhitespace();
        var data = Data;
        int end = Position + keyword.Length;
        if (end <= data.Length && data[Position..end].SequenceEqual(keyword) && (end == data.Length || !IsRegular(data[end])))
        {
            Position = end;
            return true;
        }
        return false;
    }

    private PdfSyntaxException Error(string what) => new(Position, what);

    public PdfObject ReadObject()
    {
        _nodes = 0;
        return ReadObject(0);
    }

    private bool OverBudget => _nodes > MaxNodes;

    private PdfObject ReadObject(int depth)
    {
        if (depth > _maxDepth)
            throw new PdfLimitExceededException(
                FormattableString.Invariant($"A PDF object nests deeper than {_maxDepth} levels (offset {Position})."));
        if (++_nodes > MaxNodes)
            throw Error("object too large");
        SkipWhitespace();
        int b = Peek();
        if (b < 0)
            throw Error("unexpected end of data");
        switch (b)
        {
            case '/':
                Position++;
                return PdfName.FromBytes(NameBody());
            case '(':
                Position++;
                return new PdfString(LiteralString(), false);
            case '<' when PeekAt(Position + 1) == '<':
                Position += 2;
                return DictionaryBody(depth);
            case '<':
                Position++;
                return new PdfString(HexString(), true);
            case '[':
                Position++;
                return ArrayBody(depth);
            case '+' or '-' or '.' or (>= '0' and <= '9'):
                return NumberOrReference();
        }

        int start = Position;
        var token = Token();
        if (token.SequenceEqual("true"u8))
            return PdfBoolean.True;
        if (token.SequenceEqual("false"u8))
            return PdfBoolean.False;
        if (token.SequenceEqual("null"u8))
            return PdfNull.Instance;
        if (token.IsEmpty)
        {
            Position = start + 1;
            throw new PdfSyntaxException(start, FormattableString.Invariant($"unexpected byte 0x{b:x2}"));
        }
        throw new PdfSyntaxException(start, "unexpected keyword");
    }

    private PdfArray ArrayBody(int depth)
    {
        var items = new List<PdfObject>();
        while (true)
        {
            SkipWhitespace();
            int b = Peek();
            if (b < 0)
                throw Error("unterminated array");
            if (b == ']')
            {
                Position++;
                return new PdfArray(items);
            }
            int before = Position;
            try
            {
                items.Add(ReadObject(depth + 1));
            }
            catch (PdfSyntaxException) when (!OverBudget && Position == before)
            {
                // A stray byte inside an array is skipped, as viewers do.
                Position++;
            }
        }
    }

    private PdfDictionary DictionaryBody(int depth)
    {
        var dictionary = new PdfDictionary();
        while (true)
        {
            SkipWhitespace();
            int b = Peek();
            if (b < 0)
                throw Error("unterminated dictionary");
            if (b == '>' && PeekAt(Position + 1) == '>')
            {
                Position += 2;
                return dictionary;
            }
            if (b == '/')
            {
                Position++;
                string key = PdfName.FromBytes(NameBody()).Value;
                SkipWhitespace();
                if (Peek() == '>' && PeekAt(Position + 1) == '>')
                {
                    dictionary[key] = PdfNull.Instance;
                    continue;
                }
                dictionary[key] = ReadObject(depth + 1);
                continue;
            }

            // A value without a key is skipped.
            int before = Position;
            try
            {
                ReadObject(depth + 1);
            }
            catch (PdfSyntaxException)
            {
                if (OverBudget)
                    throw;
            }
            if (Position == before)
                Position++;
        }
    }

    private byte[] NameBody()
    {
        var data = Data;
        var output = new List<byte>();
        while (Position < data.Length && IsRegular(data[Position]))
        {
            byte b = data[Position++];
            if (b == '#' && HexValue(PeekAt(Position)) is int high && HexValue(PeekAt(Position + 1)) is int low)
            {
                output.Add((byte)(high << 4 | low));
                Position += 2;
                continue;
            }
            output.Add(b);
        }
        return [.. output];
    }

    private byte[] LiteralString()
    {
        var data = Data;
        var output = new List<byte>();
        int depth = 1;
        while (Position < data.Length)
        {
            byte b = data[Position++];
            switch (b)
            {
                case (byte)'(':
                    depth++;
                    output.Add(b);
                    break;
                case (byte)')':
                    if (--depth == 0)
                        return [.. output];
                    output.Add(b);
                    break;
                case (byte)'\\':
                    if (Position >= data.Length)
                        throw Error("unterminated string");
                    byte e = data[Position++];
                    switch (e)
                    {
                        case (byte)'n': output.Add((byte)'\n'); break;
                        case (byte)'r': output.Add((byte)'\r'); break;
                        case (byte)'t': output.Add((byte)'\t'); break;
                        case (byte)'b': output.Add(8); break;
                        case (byte)'f': output.Add(12); break;
                        case (byte)'\r':
                            if (Peek() == '\n')
                                Position++;
                            break;
                        case (byte)'\n':
                            break;
                        case >= (byte)'0' and <= (byte)'7':
                            int value = e - '0';
                            for (int i = 0; i < 2 && Peek() is >= '0' and <= '7'; i++)
                                value = value * 8 + (data[Position++] - '0');
                            output.Add((byte)(value & 0xFF));
                            break;
                        default:
                            output.Add(e);
                            break;
                    }
                    break;
                case (byte)'\r':
                    if (Peek() == '\n')
                        Position++;
                    output.Add((byte)'\n');
                    break;
                default:
                    output.Add(b);
                    break;
            }
        }
        throw Error("unterminated string");
    }

    private byte[] HexString()
    {
        var data = Data;
        var output = new List<byte>();
        int high = -1;
        while (Position < data.Length)
        {
            byte b = data[Position++];
            if (b == '>')
            {
                if (high >= 0)
                    output.Add((byte)(high << 4));
                return [.. output];
            }
            if (IsWhitespace(b))
                continue;
            int value = HexValue(b) ?? throw Error("invalid hex digit");
            if (high < 0)
                high = value;
            else
            {
                output.Add((byte)(high << 4 | value));
                high = -1;
            }
        }
        throw Error("unterminated hex string");
    }

    private PdfObject NumberOrReference()
    {
        var first = Number();
        if (first is PdfInteger { Value: >= 0 } n)
        {
            int save = Position;
            SkipWhitespace();
            if (Peek() is >= '0' and <= '9')
            {
                var generation = Token();
                if (AllDigits(generation) && EatKeyword("R"u8) && n.Value <= int.MaxValue)
                {
                    int g = ParseInt(generation) is long v ? (int)Math.Min(v, ushort.MaxValue) : 0;
                    return new PdfReference(new PdfObjectId((int)n.Value, g));
                }
            }
            Position = save;
        }
        return first;
    }

    private PdfObject Number()
    {
        int start = Position;
        string text = System.Text.Encoding.Latin1.GetString(Token());
        if (text.Contains('.'))
        {
            string trimmed = text.TrimStart('+');
            int doubled = trimmed.IndexOf("--", StringComparison.Ordinal);
            if (doubled >= 0)
                trimmed = trimmed.Remove(doubled, 1);
            int length = RealPrefixLength(trimmed);
            return new PdfReal(length > 0 && double.TryParse(trimmed.AsSpan(0, length), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double real) ? real : 0);
        }
        string integer = text.TrimStart('+');
        if (integer.StartsWith("--", StringComparison.Ordinal))
            integer = integer[1..];
        if (long.TryParse(integer, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long value))
            return new PdfInteger(value);
        if (double.TryParse(integer, NumberStyles.Float, CultureInfo.InvariantCulture, out double large))
            return new PdfReal(large);
        throw new PdfSyntaxException(start, "bad number");
    }

    private static int RealPrefixLength(string s)
    {
        int Digits(int from)
        {
            int count = 0;
            while (from + count < s.Length && char.IsAsciiDigit(s[from + count]))
                count++;
            return count;
        }

        int at = s.Length > 0 && s[0] is '+' or '-' ? 1 : 0;
        int whole = Digits(at);
        at += whole;
        int fraction = 0;
        if (at < s.Length && s[at] == '.')
        {
            fraction = Digits(at + 1);
            at += 1 + fraction;
        }
        if (whole + fraction == 0)
            return 0;
        if (at < s.Length && s[at] is 'e' or 'E')
        {
            int sign = at + 1 < s.Length && s[at + 1] is '+' or '-' ? 1 : 0;
            int exponent = Digits(at + 1 + sign);
            if (exponent > 0)
                at += 1 + sign + exponent;
        }
        return at;
    }

    public static bool AllDigits(ReadOnlySpan<byte> token)
    {
        if (token.IsEmpty)
            return false;
        foreach (byte b in token)
            if (b is < (byte)'0' or > (byte)'9')
                return false;
        return true;
    }

    public static long? ParseInt(ReadOnlySpan<byte> token) =>
        AllDigits(token) && token.Length <= 18 ? long.Parse(System.Text.Encoding.Latin1.GetString(token), CultureInfo.InvariantCulture) : null;

    private static int? HexValue(int b) => b switch
    {
        >= '0' and <= '9' => b - '0',
        >= 'a' and <= 'f' => b - 'a' + 10,
        >= 'A' and <= 'F' => b - 'A' + 10,
        _ => null
    };

    // Reads `n g obj … endobj` at offset, including stream data; resolveLength resolves an indirect /Length or
    // returns null when it is unknown.
    public static (PdfObjectId Id, PdfObject Value) ReadIndirect(ReadOnlyMemory<byte> data, int offset,
        Func<PdfReference, long?> resolveLength, int maxDepth)
    {
        var lexer = new PdfLexer(data, offset, maxDepth);
        lexer.SkipWhitespace();
        long? number = ParseInt(lexer.Token());
        lexer.SkipWhitespace();
        long? generation = ParseInt(lexer.Token());
        if (number is null || generation is null)
            throw new PdfSyntaxException(offset, "expected object header");
        if (!lexer.EatKeyword("obj"u8))
            throw new PdfSyntaxException(lexer.Position, "expected 'obj'");
        var id = new PdfObjectId((int)Math.Min(number.Value, int.MaxValue), (int)Math.Min(generation.Value, ushort.MaxValue));

        PdfObject value;
        try
        {
            value = lexer.ReadObject();
        }
        catch (PdfSyntaxException) when (lexer.EatKeyword("endobj"u8))
        {
            return (id, PdfNull.Instance);
        }

        lexer.SkipWhitespace();
        if (value is not PdfDictionary dictionary || !lexer.EatKeyword("stream"u8))
            return (id, value);

        var bytes = data.Span;
        int eol = lexer.Position;
        while (eol < bytes.Length && bytes[eol] is (byte)' ' or (byte)'\t')
            eol++;
        if (eol < bytes.Length && bytes[eol] is (byte)'\r' or (byte)'\n')
            lexer.Position = eol;
        if (lexer.PeekAt(lexer.Position) == '\r' && lexer.PeekAt(lexer.Position + 1) == '\n')
            lexer.Position += 2;
        else if (lexer.PeekAt(lexer.Position) is '\r' or '\n')
            lexer.Position++;

        int start = lexer.Position;
        long? declared = dictionary["Length"] switch
        {
            PdfInteger n => n.Value,
            PdfReference r => resolveLength(r),
            _ => null
        };
        int? fits = declared is long l && l >= 0 && start + l <= bytes.Length ? (int)l : null;
        int length;
        if (fits is int known && AtStreamEnd(data, start + known))
            length = known;
        else if (FindEndstream(bytes, start) is int end)
            length = end - start;
        else
            length = fits ?? throw new PdfSyntaxException(start, "stream without endstream");

        var copy = dictionary.Clone();
        copy["Length"] = new PdfInteger(length);
        return (id, new PdfStream(copy, data.Slice(start, length)));
    }

    private static bool AtStreamEnd(ReadOnlyMemory<byte> data, int at)
    {
        var lexer = new PdfLexer(data, at);
        lexer.SkipWhitespace();
        if (lexer.EatKeyword("endstream"u8))
            return true;
        bool misspelt = lexer.EatKeyword("endstrea"u8);
        bool endobj = lexer.EatKeyword("endobj"u8);
        lexer.SkipWhitespace();
        if (lexer.Position >= data.Length)
            return true;
        if (!(misspelt || endobj))
            return false;
        int position = lexer.Position;
        foreach (var keyword in new[] { "xref"u8.ToArray(), "trailer"u8.ToArray(), "startxref"u8.ToArray() })
            if (new PdfLexer(data, position).EatKeyword(keyword))
                return true;
        bool Number()
        {
            lexer.SkipWhitespace();
            return AllDigits(lexer.Token());
        }
        return Number() && Number() && lexer.EatKeyword("obj"u8);
    }

    private static int? FindEndstream(ReadOnlySpan<byte> data, int from)
    {
        var rest = data[from..];
        int searched = 0;
        while (true)
        {
            int found = rest[searched..].IndexOf("endstream"u8);
            if (found < 0)
                return null;
            int at = from + searched + found;
            if (at + 9 >= data.Length || !IsRegular(data[at + 9]))
            {
                int end = at;
                if (end > from && data[end - 1] == '\n')
                    end--;
                if (end > from && data[end - 1] == '\r')
                    end--;
                return end;
            }
            searched += found + 9;
        }
    }
}
