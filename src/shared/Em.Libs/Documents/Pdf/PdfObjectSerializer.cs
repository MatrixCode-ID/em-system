// Ported object serialization and full save from PdfCraft (crates/cos/src/writer.rs
// @ 059dbd6e00507cdfedd755bf6b712f883507fce0), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: a full save of the objects reachable from the trailer, renumbered from 1, with stream data copied in its
// encoded form and a classic cross-reference table. Incremental save, object streams, encryption and /ID
// generation are not ported; an existing /ID is kept.
using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;

namespace Em.Documents.Pdf;

internal static class PdfObjectSerializer
{
    public static void Save(PdfDocument document, Stream destination)
    {
        var trailer = document.Trailer;
        if (trailer.Reference("Root") is not { } root)
            throw new PdfFormatException("The document has no catalog reference.");

        // Number objects in the order a breadth-first walk from the trailer reaches them.
        var numbers = new Dictionary<int, int>();
        var order = new List<int>();
        var pending = new Queue<PdfObject>();
        int Number(int old)
        {
            if (!numbers.TryGetValue(old, out int assigned))
            {
                assigned = order.Count + 1;
                numbers[old] = assigned;
                order.Add(old);
                pending.Enqueue(document.Get(old));
            }
            return assigned;
        }

        bool Written(PdfReference reference) =>
            !document.IsRemovedPage(reference.Number) && document.Get(reference.Number) is not PdfNull;

        void Visit(PdfObject value)
        {
            switch (value)
            {
                case PdfReference r when Written(r):
                    Number(r.Number);
                    break;
                case PdfArray a:
                    foreach (var item in a.Items)
                        Visit(item);
                    break;
                case PdfDictionary d:
                    foreach (var (_, item) in d.Entries)
                        Visit(item);
                    break;
                case PdfStream s:
                    Visit(s.Dictionary);
                    break;
            }
        }

        Number(root.Number);
        if (trailer["Info"] is { } info)
            Visit(info);
        while (pending.Count > 0)
            Visit(pending.Dequeue());

        var writer = new PdfSyntaxWriter(destination, order.Count + 1, document.Version);
        var buffer = new ArrayBufferWriter<byte>(4096);
        for (int i = 0; i < order.Count; i++)
        {
            buffer.ResetWrittenCount();
            var value = document.Get(order[i]);
            if (value is PdfStream stream)
            {
                var dictionary = stream.Dictionary.Clone();
                dictionary["Length"] = new PdfInteger(stream.Data.Length);
                Write(buffer, dictionary, numbers, Written);
                writer.RawStream(i + 1, buffer.WrittenSpan, stream.Data.Span);
            }
            else
            {
                Write(buffer, value, numbers, Written);
                writer.Object(i + 1, buffer.WrittenSpan);
            }
        }

        buffer.ResetWrittenCount();
        Ascii(buffer, string.Create(CultureInfo.InvariantCulture, $"/Root {numbers[root.Number]} 0 R"));
        if (trailer["Info"] is { } infoValue)
        {
            Ascii(buffer, " /Info ");
            Write(buffer, infoValue, numbers, Written);
        }
        if (trailer["ID"] is PdfArray { Items.Count: 2 } id && id.Items.TrueForAll(x => x is PdfString))
        {
            Ascii(buffer, " /ID ");
            Write(buffer, id, numbers, Written);
        }
        writer.Finish(buffer.WrittenSpan);
    }

    private static void Ascii(IBufferWriter<byte> output, string text) => output.Write(Encoding.ASCII.GetBytes(text));

    private static void Write(IBufferWriter<byte> output, PdfObject value, Dictionary<int, int> numbers,
        Func<PdfReference, bool> written)
    {
        switch (value)
        {
            case PdfNull:
                Ascii(output, "null");
                break;
            case PdfBoolean b:
                Ascii(output, b.Value ? "true" : "false");
                break;
            case PdfInteger n:
                Ascii(output, n.Value.ToString(CultureInfo.InvariantCulture));
                break;
            case PdfReal r:
                Ascii(output, FormatReal(r.Value));
                break;
            case PdfName name:
                WriteName(output, name.Value);
                break;
            case PdfString s:
                WriteString(output, s);
                break;
            case PdfReference reference:
                Ascii(output, written(reference) && numbers.TryGetValue(reference.Number, out int number)
                    ? string.Create(CultureInfo.InvariantCulture, $"{number} 0 R")
                    : "null");
                break;
            case PdfArray array:
                Ascii(output, "[");
                for (int i = 0; i < array.Items.Count; i++)
                {
                    if (i > 0)
                        Ascii(output, " ");
                    Write(output, array.Items[i], numbers, written);
                }
                Ascii(output, "]");
                break;
            case PdfDictionary dictionary:
                Ascii(output, "<<");
                bool firstEntry = true;
                foreach (var (key, item) in dictionary.Entries)
                {
                    if (!firstEntry)
                        Ascii(output, " ");
                    firstEntry = false;
                    WriteName(output, key);
                    Ascii(output, " ");
                    Write(output, item, numbers, written);
                }
                Ascii(output, ">>");
                break;
            case PdfStream:
                // A stream can only be an indirect object; a direct one (invalid) is written as null.
                Ascii(output, "null");
                break;
        }
    }

    internal static string FormatReal(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return "0";
        // PDF has no exponent notation.
        string text = value.ToString("0.##########", CultureInfo.InvariantCulture);
        return text == "-0" ? "0" : text;
    }

    private static void WriteName(IBufferWriter<byte> output, string name)
    {
        var bytes = new List<byte>(name.Length + 1) { (byte)'/' };
        foreach (char c in name)
        {
            byte b = (byte)c;
            if (b is < 0x21 or > 0x7E || b == '#' || PdfLexer.IsDelimiter(b))
            {
                bytes.Add((byte)'#');
                bytes.AddRange(Encoding.ASCII.GetBytes(b.ToString("X2", CultureInfo.InvariantCulture)));
            }
            else
                bytes.Add(b);
        }
        output.Write(bytes.ToArray());
    }

    private static void WriteString(IBufferWriter<byte> output, PdfString s)
    {
        if (s.Hex)
        {
            Ascii(output, "<" + Convert.ToHexString(s.Bytes) + ">");
            return;
        }
        var bytes = new List<byte>(s.Bytes.Length + 2) { (byte)'(' };
        foreach (byte b in s.Bytes)
        {
            switch (b)
            {
                case (byte)'(' or (byte)')' or (byte)'\\':
                    bytes.Add((byte)'\\');
                    bytes.Add(b);
                    break;
                case (byte)'\r':
                    bytes.AddRange("\\r"u8);
                    break;
                default:
                    bytes.Add(b);
                    break;
            }
        }
        bytes.Add((byte)')');
        output.Write(bytes.ToArray());
    }
}
