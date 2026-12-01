// Ported cross-reference reading, object loading and recovery from PdfCraft (crates/cos/src/document/reader.rs,
// crates/cos/src/document/open.rs, crates/cos/src/document/objects.rs, crates/cos/src/document/xref.rs
// @ 059dbd6e00507cdfedd755bf6b712f883507fce0), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: classic tables, cross-reference streams, hybrid files, the /Prev chain, object streams, header scans for
// damaged offsets and full reconstruction from object headers. Encryption is refused instead of authenticated, and
// the compact index, revision tracking and caches for copy-on-write clones are not ported.
using System.Globalization;
using System.Text;

namespace Em.Documents.Pdf;

internal enum PdfXrefKind
{
    Free,
    InFile,
    InStream
}

internal readonly record struct PdfXrefEntry(PdfXrefKind Kind, long Offset, int Generation, int Stream, int Index)
{
    public static PdfXrefEntry Free() => new(PdfXrefKind.Free, 0, 0, 0, 0);
    public static PdfXrefEntry InFile(long offset, int generation) => new(PdfXrefKind.InFile, offset, generation, 0, 0);
    public static PdfXrefEntry InStream(int stream, int index) => new(PdfXrefKind.InStream, 0, 0, stream, index);
}

/// <summary>The objects of one PDF file, loaded on demand from its bytes.</summary>
internal sealed class PdfFileReader
{
    private static readonly string[] XrefOnlyKeys = ["Prev", "XRefStm", "Type", "W", "Index", "Filter", "DecodeParms", "Length"];
    private readonly ReadOnlyMemory<byte> _data;
    private readonly PdfReadOptions _options;
    private readonly int _headerOffset;
    private readonly List<string> _log = [];
    private readonly Dictionary<int, PdfObject> _cache = [];
    private readonly Dictionary<int, ObjectStream?> _objectStreams = [];
    private readonly HashSet<int> _loading = [];
    private Dictionary<int, PdfXrefEntry> _entries = [];
    private Dictionary<int, long>? _located;

    private sealed record ObjectStream(byte[] Data, (int Number, int Offset)[] Members);

    private PdfFileReader(ReadOnlyMemory<byte> data, PdfReadOptions options)
    {
        _data = data;
        _options = options;
        var bytes = data.Span;
        int header = bytes[..Math.Min(1024, bytes.Length)].IndexOf("%PDF-"u8);
        if (header < 0 && bytes[..Math.Min(4096, bytes.Length)].IndexOf(" obj"u8) < 0)
            throw new PdfFormatException("The data is not a PDF file: no %PDF- header and no objects were found.");
        _headerOffset = Math.Max(0, header);
        if (header < 0)
        {
            Version = "1.4";
            _log.Add("the %PDF- header is missing; reading the file as PDF 1.4");
        }
        else
        {
            int start = header + 5;
            Version = Encoding.ASCII.GetString(bytes.Slice(start, Math.Min(3, bytes.Length - start))).Trim();
        }
    }

    public string Version { get; }
    public PdfDictionary Trailer { get; private set; } = new();
    public IReadOnlyList<string> RepairLog => _log;
    public int MaxObjectNumber => _entries.Count == 0 ? 0 : _entries.Keys.Max();

    public static PdfFileReader Open(ReadOnlyMemory<byte> data, PdfReadOptions options)
    {
        if (data.Length > options.MaxInputBytes)
            throw new PdfLimitExceededException(string.Create(CultureInfo.InvariantCulture,
                $"The PDF input is {data.Length} bytes; the limit is {options.MaxInputBytes}."));
        var file = new PdfFileReader(data, options);
        bool ok;
        try
        {
            file.ReadXrefChain();
            file.CheckEncryption();
            ok = file.RootIsCatalog();
            if (!ok)
                file._log.Add("cross-reference data does not lead to a valid catalog; rebuilding from object headers");
        }
        catch (Exception e) when (e is PdfSyntaxException or PdfFormatException)
        {
            file._log.Add($"cross-reference data unreadable ({e.Message}); rebuilding from object headers");
            ok = false;
        }
        if (!ok)
        {
            file.Reconstruct();
            file.CheckEncryption();
        }
        return file;
    }

    private void CheckEncryption()
    {
        if (Trailer["Encrypt"] is not { } encrypt)
            return;
        if (encrypt is PdfReference reference && Load(reference.Number) is not PdfDictionary)
        {
            // A dangling /Encrypt: viewers read the file as unencrypted, and so does the reader.
            _log.Add("the trailer names an /Encrypt dictionary that does not exist; reading the file as unencrypted");
            Trailer.Remove("Encrypt");
            return;
        }
        throw new PdfEncryptedException();
    }

    private bool RootIsCatalog() =>
        Trailer.Reference("Root") is { } root && Load(root.Number) is PdfDictionary catalog &&
        (catalog.Name("Type") == "Catalog" || catalog.Contains("Pages"));

    private void CheckObjectCount(long count)
    {
        if (count > _options.MaxObjectCount)
            throw new PdfLimitExceededException(string.Create(CultureInfo.InvariantCulture,
                $"The PDF file lists more than {_options.MaxObjectCount} objects."));
    }

    // ---- cross-reference chain -------------------------------------------------------------------------------

    private void ReadXrefChain()
    {
        var bytes = _data.Span;
        int tail = Math.Max(0, bytes.Length - 4096);
        int startxref = bytes[tail..].LastIndexOf("startxref"u8);
        if (startxref < 0)
            throw new PdfFormatException("The file has no startxref.");
        var lexer = new PdfLexer(_data, tail + startxref + 9);
        if (lexer.ReadObject() is not PdfInteger { Value: >= 0 } first)
            throw new PdfFormatException("The startxref value is not an offset.");

        var entries = new Dictionary<int, PdfXrefEntry>();
        var visited = new HashSet<long>();
        PdfDictionary? trailer = null;
        long? next = first.Value;
        while (next is long offset)
        {
            next = null;
            if (!visited.Add(offset))
            {
                _log.Add($"cross-reference chain loops at offset {offset}; stopped");
                break;
            }
            if (visited.Count > _options.MaxCrossReferenceSections)
                throw new PdfLimitExceededException(string.Create(CultureInfo.InvariantCulture,
                    $"The PDF file has more than {_options.MaxCrossReferenceSections} cross-reference sections."));

            Dictionary<int, PdfXrefEntry> section;
            PdfDictionary sectionTrailer;
            try
            {
                (section, sectionTrailer) = ReadSection(offset);
            }
            catch (Exception e) when (_headerOffset > 0 && e is PdfSyntaxException or PdfFormatException)
            {
                _log.Add($"xref at {offset} unreadable ({e.Message}); retrying relative to the header");
                (section, sectionTrailer) = ReadSection(offset + _headerOffset);
            }

            if (sectionTrailer.Integer("XRefStm") is long hybrid and >= 0)
            {
                try
                {
                    var (streamSection, _) = ReadSection(hybrid);
                    foreach (var (number, entry) in streamSection)
                        if (!section.TryGetValue(number, out var old) || old.Kind == PdfXrefKind.Free)
                            section[number] = entry;
                }
                catch (Exception e) when (e is PdfSyntaxException or PdfFormatException)
                {
                    _log.Add($"hybrid /XRefStm at {hybrid} unreadable: {e.Message}");
                }
            }

            // Newer sections come first in the chain and win.
            foreach (var (number, entry) in section)
                entries.TryAdd(number, entry);
            CheckObjectCount(entries.Count);
            trailer ??= sectionTrailer;
            next = PreviousOffset(sectionTrailer, offset);
        }

        var result = (trailer ?? throw new PdfFormatException("The file has no trailer.")).Clone();
        foreach (string key in XrefOnlyKeys)
            result.Remove(key);
        _entries = entries;
        Trailer = result;
        if (entries.TryGetValue(0, out var zero) && zero.Kind == PdfXrefKind.InFile)
            _log.Add("the cross-reference table lists object 0 as in use; objects are located by their headers when needed");
    }

    private long? PreviousOffset(PdfDictionary trailer, long offset)
    {
        switch (trailer["Prev"])
        {
            case PdfInteger { Value: >= 0 } p:
                return p.Value;
            case PdfReference r:
                _log.Add($"the trailer at {offset} gives /Prev as the reference {r.Id}; reading it as offset {r.Number}");
                return r.Number;
            case null:
                return null;
            default:
                _log.Add($"the trailer at {offset} has a /Prev that is not an offset; the sections before it are unreachable");
                return null;
        }
    }

    private (Dictionary<int, PdfXrefEntry> Entries, PdfDictionary Trailer) ReadSection(long offset)
    {
        if (offset < 0 || offset >= _data.Length)
            throw new PdfFormatException(string.Create(CultureInfo.InvariantCulture, $"The cross-reference offset {offset} is outside the file."));
        var lexer = new PdfLexer(_data, (int)offset, _options.MaxNestingDepth);
        return lexer.EatKeyword("xref"u8) ? ReadTable(lexer) : ReadStreamSection((int)offset);
    }

    private (Dictionary<int, PdfXrefEntry>, PdfDictionary) ReadTable(PdfLexer lexer)
    {
        var entries = new Dictionary<int, PdfXrefEntry>();
        while (true)
        {
            lexer.SkipWhitespace();
            if (lexer.EatKeyword("trailer"u8))
            {
                if (lexer.ReadObject() is not PdfDictionary trailer)
                    throw new PdfFormatException("The trailer is not a dictionary.");
                return (entries, trailer);
            }
            if (lexer.ReadObject() is not PdfInteger start || lexer.ReadObject() is not PdfInteger count ||
                start.Value < 0 || count.Value < 0 || start.Value + count.Value > int.MaxValue)
                throw new PdfFormatException("A cross-reference subsection header is invalid.");
            CheckObjectCount(entries.Count + count.Value);
            for (long i = 0; i < count.Value; i++)
            {
                lexer.SkipWhitespace();
                long? field = PdfLexer.ParseInt(lexer.Token());
                lexer.SkipWhitespace();
                long? generation = PdfLexer.ParseInt(lexer.Token());
                lexer.SkipWhitespace();
                var kind = lexer.Token();
                int number = (int)(start.Value + i);
                if (kind.SequenceEqual("n"u8) && field is long position)
                {
                    if (position != 0)
                        entries.TryAdd(number, PdfXrefEntry.InFile(position, (int)Math.Min(generation ?? 0, ushort.MaxValue)));
                }
                else if (kind.SequenceEqual("f"u8))
                    entries.TryAdd(number, PdfXrefEntry.Free());
                else
                    throw new PdfFormatException("A cross-reference table entry is invalid.");
            }
        }
    }

    private (Dictionary<int, PdfXrefEntry>, PdfDictionary) ReadStreamSection(int offset)
    {
        var (_, value) = PdfLexer.ReadIndirect(_data, offset, _ => null, _options.MaxNestingDepth);
        if (value is not PdfStream stream || stream.Dictionary.Name("Type") != "XRef")
            throw new PdfFormatException("The startxref offset leads to neither a cross-reference table nor a stream.");
        var dictionary = stream.Dictionary;
        if (dictionary["W"] is not PdfArray { Items.Count: >= 3 } w)
            throw new PdfFormatException("A cross-reference stream has an invalid /W.");
        int[] widths = [.. w.Items.Take(3).Select(x => x is PdfInteger n ? (int)Math.Clamp(n.Value, 0, 8) : 0)];
        int row = widths.Sum();
        if (row == 0)
            throw new PdfFormatException("A cross-reference stream has rows of width 0.");
        long size = Math.Max(0, dictionary.Integer("Size") ?? 0);
        List<long> index = dictionary["Index"] is PdfArray ranges
            ? [.. ranges.Items.OfType<PdfInteger>().Select(n => n.Value)]
            : [0, size];

        byte[] raw = PdfFlate.Decode(stream, o => o, _options.MaxDecodedStreamBytes);
        var entries = new Dictionary<int, PdfXrefEntry>();
        int at = 0;
        for (int pair = 0; pair + 1 < index.Count; pair += 2)
        {
            long start = index[pair], count = index[pair + 1];
            if (start < 0 || count < 0 || start + count > int.MaxValue)
                throw new PdfFormatException("A cross-reference stream has an invalid /Index.");
            CheckObjectCount(entries.Count + count);
            for (long i = 0; i < count && at + row <= raw.Length; i++, at += row)
            {
                long Field(int from, int width, long fallback)
                {
                    if (width == 0)
                        return fallback;
                    long value = 0;
                    for (int k = 0; k < width; k++)
                        value = value << 8 | raw[at + from + k];
                    return value;
                }

                long type = Field(0, widths[0], 1);
                long second = Field(widths[0], widths[1], 0);
                long third = Field(widths[0] + widths[1], widths[2], 0);
                int number = (int)(start + i);
                switch (type)
                {
                    case 0:
                        entries.TryAdd(number, PdfXrefEntry.Free());
                        break;
                    case 1 when second != 0:
                        entries.TryAdd(number, PdfXrefEntry.InFile(second, (int)Math.Min(third, ushort.MaxValue)));
                        break;
                    case 2 when second is > 0 and <= int.MaxValue && third <= int.MaxValue:
                        entries.TryAdd(number, PdfXrefEntry.InStream((int)second, (int)third));
                        break;
                }
            }
        }
        return (entries, dictionary);
    }

    // ---- object loading --------------------------------------------------------------------------------------

    public IEnumerable<int> ObjectNumbers => _entries.Where(e => e.Value.Kind != PdfXrefKind.Free).Select(e => e.Key);

    /// <summary>Loads object <paramref name="number"/>; a missing or unreadable object reads as null.</summary>
    public PdfObject Load(int number)
    {
        if (_cache.TryGetValue(number, out var cached))
            return cached;
        if (!_loading.Add(number))
            return PdfNull.Instance;
        try
        {
            var value = LoadUncached(number);
            _cache[number] = value;
            return value;
        }
        finally
        {
            _loading.Remove(number);
        }
    }

    private PdfObject LoadUncached(int number)
    {
        if (!_entries.TryGetValue(number, out var entry))
            return LoadLocated(number, "is not in the cross-reference data") ?? PdfNull.Instance;
        switch (entry.Kind)
        {
            case PdfXrefKind.InFile:
                if (entry.Offset < _data.Length && TryReadAt((int)entry.Offset, number) is { } value)
                    return value;
                return LoadLocated(number, "is not at its cross-reference offset") ?? Unreadable(number);
            case PdfXrefKind.InStream:
                return LoadFromObjectStream(entry.Stream, entry.Index, number) ??
                       LoadLocated(number, "is not in its object stream") ?? Unreadable(number);
            default:
                return PdfNull.Instance;
        }
    }

    private PdfObject Unreadable(int number)
    {
        _log.Add($"object {number} is unreadable; it reads as null");
        return PdfNull.Instance;
    }

    private PdfObject? TryReadAt(int offset, int expected)
    {
        try
        {
            var (id, value) = PdfLexer.ReadIndirect(_data, offset, ResolveLength, _options.MaxNestingDepth);
            return id.Number == expected ? value : null;
        }
        catch (PdfSyntaxException)
        {
            return null;
        }
    }

    private long? ResolveLength(PdfReference reference) => Load(reference.Number) is PdfInteger n ? n.Value : null;

    private PdfObject? LoadLocated(int number, string why)
    {
        _located ??= ObjectHeaders().GroupBy(h => h.Number).ToDictionary(g => g.Key, g => g.Last().Offset);
        if (!_located.TryGetValue(number, out long offset) || TryReadAt((int)offset, number) is not { } value)
            return null;
        _log.Add($"object {number} {why}; located it by its object header");
        return value;
    }

    private PdfObject? LoadFromObjectStream(int streamNumber, int index, int number)
    {
        var objectStream = ObjectStreamOf(streamNumber);
        if (objectStream is null)
            return null;
        // The index is a hint: a member listed elsewhere in the stream is found by its number.
        var members = objectStream.Members;
        int at = -1;
        if (index < members.Length && members[index].Number == number)
            at = members[index].Offset;
        else
            foreach (var member in members)
                if (member.Number == number)
                {
                    at = member.Offset;
                    break;
                }
        if (at < 0 || at >= objectStream.Data.Length)
            return null;
        try
        {
            return new PdfLexer(objectStream.Data, at, _options.MaxNestingDepth).ReadObject();
        }
        catch (PdfSyntaxException)
        {
            return null;
        }
    }

    private ObjectStream? ObjectStreamOf(int number)
    {
        if (_objectStreams.TryGetValue(number, out var known))
            return known;
        ObjectStream? result = null;
        if (Load(number) is PdfStream stream)
        {
            var dictionary = stream.Dictionary;
            int count = (int)Math.Clamp(dictionary.Integer("N") ?? 0, 0, 1_000_000);
            long first = Math.Max(0, dictionary.Integer("First") ?? 0);
            byte[] data = PdfFlate.Decode(stream, Resolve, _options.MaxDecodedStreamBytes);
            var lexer = new PdfLexer(data, 0, _options.MaxNestingDepth);
            var members = new List<(int, int)>(Math.Min(count, 65_536));
            for (int i = 0; i < count; i++)
            {
                try
                {
                    if (lexer.ReadObject() is not PdfInteger member || lexer.ReadObject() is not PdfInteger offset)
                        break;
                    long at = first + offset.Value;
                    members.Add(member.Value is >= 0 and <= int.MaxValue && at <= data.Length
                        ? ((int)member.Value, (int)at)
                        : (-1, -1));
                }
                catch (PdfSyntaxException)
                {
                    break;
                }
            }
            result = new ObjectStream(data, [.. members]);
        }
        _objectStreams[number] = result;
        return result;
    }

    public PdfObject Resolve(PdfObject value) => value is PdfReference r ? Load(r.Number) : value;

    // ---- reconstruction -------------------------------------------------------------------------------------

    /// <summary>Every <c>n g obj</c> header in file order.</summary>
    private List<(int Number, long Offset, int Body)> ObjectHeaders()
    {
        var bytes = _data.Span;
        var headers = new List<(int, long, int)>();
        int i = 0;
        while (i < bytes.Length)
        {
            bool atStart = i == 0 || PdfLexer.IsWhitespace(bytes[i - 1]) || bytes[i - 1] == '>';
            if (atStart && bytes[i] is >= (byte)'0' and <= (byte)'9')
            {
                var lexer = new PdfLexer(_data, i);
                var number = lexer.Token();
                lexer.SkipWhitespace();
                var generation = lexer.Token();
                if (PdfLexer.AllDigits(number) && PdfLexer.AllDigits(generation) && lexer.EatKeyword("obj"u8))
                {
                    if (PdfLexer.ParseInt(number) is long n && n <= int.MaxValue)
                        headers.Add(((int)n, i, lexer.Position));
                    i = lexer.Position;
                    continue;
                }
            }
            i++;
        }
        return headers;
    }

    private void Reconstruct()
    {
        var bytes = _data.Span;
        var headers = ObjectHeaders();
        if (headers.Count == 0)
            throw new PdfFormatException("The file contains no PDF objects.");
        CheckObjectCount(headers.Count);
        var entries = new Dictionary<int, PdfXrefEntry>();
        foreach (var (number, offset, _) in headers)
            entries[number] = PdfXrefEntry.InFile(offset, 0);
        _entries = entries;
        _cache.Clear();
        _objectStreams.Clear();
        _located = headers.GroupBy(h => h.Number).ToDictionary(g => g.Key, g => g.Last().Offset);

        var inStreams = new Dictionary<int, PdfXrefEntry>();
        var xrefStreams = new List<int>();
        foreach (int number in entries.Keys.ToList())
        {
            if (Load(number) is not PdfStream stream)
                continue;
            string? type = stream.Dictionary.Name("Type");
            if (type == "XRef")
                xrefStreams.Add((int)entries[number].Offset);
            if (type != "ObjStm")
                continue;
            try
            {
                if (ObjectStreamOf(number) is { } objectStream)
                    for (int index = 0; index < objectStream.Members.Length; index++)
                        if (objectStream.Members[index].Number > 0)
                            inStreams.TryAdd(objectStream.Members[index].Number, PdfXrefEntry.InStream(number, index));
            }
            catch (PdfFormatException e)
            {
                _log.Add($"object stream {number} is unreadable ({e.Message})");
            }
        }
        foreach (var (number, entry) in inStreams)
            entries.TryAdd(number, entry);
        CheckObjectCount(entries.Count);
        _cache.Clear();

        // The trailer: the last `trailer` or cross-reference stream dictionary whose /Root is a catalog wins over
        // one whose /Root is another dictionary; with none, the catalog itself.
        (bool Catalog, int At)? best = null;
        PdfDictionary? trailer = null;
        void Consider(int at, PdfDictionary candidate)
        {
            if (candidate.Reference("Root") is not { } root || Load(root.Number) is not PdfDictionary catalog)
                return;
            var rank = (catalog.Name("Type") == "Catalog" || catalog.Contains("Pages"), at);
            if (best is null || rank.CompareTo(best.Value) > 0)
            {
                best = rank;
                trailer = candidate;
            }
        }

        int from = 0;
        while (from < bytes.Length && bytes[from..].IndexOf("trailer"u8) is var found and >= 0)
        {
            int at = from + found;
            from = at + 7;
            try
            {
                if (new PdfLexer(_data, from, _options.MaxNestingDepth).ReadObject() is PdfDictionary candidate)
                    Consider(at, candidate);
            }
            catch (PdfSyntaxException)
            {
            }
        }
        foreach (int at in xrefStreams)
        {
            try
            {
                if (PdfLexer.ReadIndirect(_data, at, ResolveLength, _options.MaxNestingDepth).Value is PdfStream s)
                    Consider(at, s.Dictionary);
            }
            catch (PdfSyntaxException)
            {
            }
        }

        if (trailer is null)
        {
            int catalog = entries.Keys.Order().FirstOrDefault(n => Load(n) is PdfDictionary d && d.Name("Type") == "Catalog");
            if (catalog == 0)
                throw new PdfFormatException("The file has no document catalog.");
            trailer = new PdfDictionary { ["Root"] = new PdfReference(catalog) };
        }
        trailer = trailer.Clone();
        foreach (string key in XrefOnlyKeys)
            trailer.Remove(key);
        Trailer = trailer;
        _log.Add($"rebuilt cross-reference index from {headers.Count} object headers");
    }
}
