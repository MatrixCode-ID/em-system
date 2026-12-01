// Ported COS object model from PdfCraft (crates/cos/src/object.rs @ 059dbd6e00507cdfedd755bf6b712f883507fce0),
// MIT OR Apache-2.0. Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: the value kinds, references and stream data needed to read, copy and rewrite objects.
using System.Text;

namespace Em.Documents.Pdf;

/// <summary>A PDF value (ISO 32000-2 §7.3). Instances held by a document are treated as immutable.</summary>
internal abstract class PdfObject
{
    public static PdfObject Null => PdfNull.Instance;
}

internal sealed class PdfNull : PdfObject
{
    public static readonly PdfNull Instance = new();

    private PdfNull()
    {
    }
}

internal sealed class PdfBoolean(bool value) : PdfObject
{
    public static readonly PdfBoolean True = new(true), False = new(false);
    public bool Value { get; } = value;
}

internal sealed class PdfInteger(long value) : PdfObject
{
    public long Value { get; } = value;
}

internal sealed class PdfReal(double value) : PdfObject
{
    public double Value { get; } = value;
}

internal sealed class PdfString(byte[] bytes, bool hex) : PdfObject
{
    public byte[] Bytes { get; } = bytes;
    public bool Hex { get; } = hex;
}

/// <summary>A name; its bytes are kept one-to-one as Latin-1 characters.</summary>
internal sealed class PdfName(string value) : PdfObject
{
    public string Value { get; } = value;

    public static PdfName FromBytes(ReadOnlySpan<byte> bytes) => new(Encoding.Latin1.GetString(bytes));
}

internal sealed class PdfArray : PdfObject
{
    public PdfArray(List<PdfObject> items) => Items = items;

    public static PdfArray Of(params PdfObject[] items) => new([.. items]);

    public List<PdfObject> Items { get; }
}

/// <summary>An object number and generation.</summary>
internal readonly record struct PdfObjectId(int Number, int Generation)
{
    public override string ToString() => $"{Number} {Generation} R";
}

internal sealed class PdfReference(PdfObjectId id) : PdfObject
{
    public PdfReference(int number) : this(new PdfObjectId(number, 0))
    {
    }

    public PdfObjectId Id { get; } = id;
    public int Number => Id.Number;
}

/// <summary>A dictionary that keeps its keys in file order.</summary>
internal sealed class PdfDictionary : PdfObject
{
    private readonly OrderedDictionary<string, PdfObject> _entries;

    public PdfDictionary() => _entries = new OrderedDictionary<string, PdfObject>(StringComparer.Ordinal);

    private PdfDictionary(OrderedDictionary<string, PdfObject> entries) => _entries = entries;

    public int Count => _entries.Count;

    public IEnumerable<KeyValuePair<string, PdfObject>> Entries => _entries;

    public PdfObject? this[string key]
    {
        get => _entries.TryGetValue(key, out var value) ? value : null;
        set
        {
            if (value is null)
                _entries.Remove(key);
            else
                _entries[key] = value;
        }
    }

    public bool Contains(string key) => _entries.ContainsKey(key);

    public bool Remove(string key) => _entries.Remove(key);

    public string? Name(string key) => this[key] is PdfName name ? name.Value : null;

    public long? Integer(string key) => this[key] is PdfInteger n ? n.Value : null;

    public PdfReference? Reference(string key) => this[key] as PdfReference;

    /// <summary>A copy whose own entries can change without touching this dictionary.</summary>
    public PdfDictionary Clone() => new(new OrderedDictionary<string, PdfObject>(_entries, StringComparer.Ordinal));
}

/// <summary>A stream: its dictionary and its encoded data, as stored in the file.</summary>
internal sealed class PdfStream(PdfDictionary dictionary, ReadOnlyMemory<byte> data) : PdfObject
{
    public PdfDictionary Dictionary { get; } = dictionary;
    public ReadOnlyMemory<byte> Data { get; } = data;
}
