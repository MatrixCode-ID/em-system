// Ported FlateDecode and predictor decoding from PdfCraft (crates/filters/src/flate.rs,
// crates/filters/src/predictor.rs @ 059dbd6e00507cdfedd755bf6b712f883507fce0), MIT OR Apache-2.0.
// Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// Subset: the tolerant inflate (no Adler-32 check, raw-deflate fallback, trailing data ignored) and the
// TIFF/PNG predictors. Decoding is used for cross-reference and object
// streams, and to inspect page content before a text stamp.
using System.Globalization;
using System.IO;
using System.IO.Compression;

namespace Em.Documents.Pdf;

internal static class PdfFlate
{
    /// <summary>Decodes a stream whose filters are none or FlateDecode, applying its predictor.</summary>
    public static byte[] Decode(PdfStream stream, Func<PdfObject, PdfObject> resolve, int maxBytes)
    {
        var dictionary = stream.Dictionary;
        var filter = resolve(dictionary["Filter"] ?? PdfNull.Instance);
        var parms = resolve(dictionary["DecodeParms"] ?? PdfNull.Instance);
        string? name = filter switch
        {
            PdfName n => n.Value,
            PdfArray { Items.Count: 0 } => null,
            PdfArray { Items.Count: 1 } a when resolve(a.Items[0]) is PdfName n => n.Value,
            PdfNull => null,
            _ => throw new PdfFormatException("A cross-reference or object stream uses a filter chain that is not supported.")
        };
        if (parms is PdfArray { Items.Count: > 0 } list)
            parms = resolve(list.Items[0]);

        if (name is null)
        {
            if (stream.Data.Length > maxBytes)
                throw Limit(maxBytes);
            return stream.Data.ToArray();
        }
        if (name is not ("FlateDecode" or "Fl"))
            throw new PdfFormatException($"A cross-reference or object stream uses the unsupported filter /{name}.");

        byte[] inflated = Inflate(stream.Data.Span, maxBytes);
        return parms is PdfDictionary p ? Unpredict(p, resolve, inflated) : inflated;
    }

    private static PdfLimitExceededException Limit(int maxBytes) =>
        new(string.Create(CultureInfo.InvariantCulture, $"A PDF stream decodes to more than {maxBytes} bytes."));

    private static bool ZlibHeader(ReadOnlySpan<byte> data, out bool presetDictionary)
    {
        presetDictionary = false;
        if (data.Length < 2)
            return false;
        byte cmf = data[0], flg = data[1];
        bool ok = (cmf & 0x0F) == 8 && cmf >> 4 <= 7 && ((cmf << 8) | flg) % 31 == 0;
        presetDictionary = ok && (flg & 0x20) != 0;
        return ok;
    }

    public static byte[] Inflate(ReadOnlySpan<byte> data, int maxBytes)
    {
        if (ZlibHeader(data, out bool preset))
        {
            if (preset)
                throw new PdfFormatException("A zlib preset dictionary is not allowed in PDF.");
            byte[]? result = InflateRaw(data[2..], maxBytes, out bool corrupt);
            if (!corrupt || result!.Length > 0)
                return result!;
            // A header that only looked valid: the whole input is read as raw deflate.
            byte[]? again = InflateRaw(data, maxBytes, out bool corruptAgain);
            if (!corruptAgain || again!.Length > 0)
                return again!;
            throw new PdfFormatException("A Flate stream is damaged.");
        }
        byte[]? raw = InflateRaw(data, maxBytes, out bool damaged);
        if (damaged && raw!.Length == 0)
            throw new PdfFormatException("A Flate stream is damaged.");
        return raw!;
    }

    /// <summary>Inflates raw deflate data. Damaged data keeps what was decoded before the damage.</summary>
    private static byte[] InflateRaw(ReadOnlySpan<byte> input, int maxBytes, out bool corrupt)
    {
        corrupt = false;
        using var source = new MemoryStream(input.ToArray(), writable: false);
        using var deflate = new DeflateStream(source, CompressionMode.Decompress);
        using var output = new MemoryStream((int)Math.Min(Math.Max(4096L, input.Length * 3L), maxBytes));
        byte[] buffer = new byte[16 * 1024];
        try
        {
            int read;
            while ((read = deflate.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (output.Length + read > maxBytes)
                    throw Limit(maxBytes);
                output.Write(buffer, 0, read);
            }
        }
        catch (InvalidDataException)
        {
            corrupt = true;
        }
        return output.ToArray();
    }

    private static int IntParameter(PdfDictionary p, Func<PdfObject, PdfObject> resolve, string key, int fallback) =>
        p[key] is { } value && resolve(value) is PdfInteger n ? (int)Math.Clamp(n.Value, int.MinValue, int.MaxValue) : fallback;

    private static byte[] Unpredict(PdfDictionary p, Func<PdfObject, PdfObject> resolve, byte[] data)
    {
        int predictor = IntParameter(p, resolve, "Predictor", 1);
        if (predictor == 1)
            return data;
        int bpc = IntParameter(p, resolve, "BitsPerComponent", 8);
        int colors = IntParameter(p, resolve, "Colors", 1);
        int columns = IntParameter(p, resolve, "Columns", 1);
        if (bpc is not (1 or 2 or 4 or 8 or 16) || colors is < 1 or > 255 || columns < 1)
            throw new PdfFormatException("A stream has invalid predictor parameters.");
        long samples = (long)columns * colors;
        long bits = samples * bpc;
        if (bits > int.MaxValue)
            throw new PdfFormatException("A stream predictor row is too large.");
        int bytesPerPixel = (colors * bpc + 7) / 8;
        int row = (int)((bits + 7) / 8);
        return predictor switch
        {
            2 => TiffDecode(data, row, colors, bpc, (int)samples),
            >= 10 and <= 15 => PngDecode(data, row, bytesPerPixel),
            _ => throw new PdfFormatException($"A stream has the invalid predictor {predictor}.")
        };
    }

    private static int Get(ReadOnlySpan<byte> row, int i, int bpc) => bpc switch
    {
        16 => row[2 * i] << 8 | row[2 * i + 1],
        8 => row[i],
        _ => (row[i * bpc / 8] >> (8 - bpc - i * bpc % 8)) & ((1 << bpc) - 1)
    };

    private static void Set(Span<byte> row, int i, int bpc, int v)
    {
        switch (bpc)
        {
            case 16:
                row[2 * i] = (byte)(v >> 8);
                row[2 * i + 1] = (byte)v;
                break;
            case 8:
                row[i] = (byte)v;
                break;
            default:
                int bit = i * bpc;
                int shift = 8 - bpc - bit % 8;
                byte mask = (byte)(((1 << bpc) - 1) << shift);
                row[bit / 8] = (byte)((row[bit / 8] & ~mask) | ((v << shift) & mask));
                break;
        }
    }

    private static byte[] TiffDecode(byte[] data, int rowLength, int colors, int bpc, int samples)
    {
        int mask = bpc == 16 ? 0xFFFF : (1 << bpc) - 1;
        for (int start = 0; start < data.Length; start += rowLength)
        {
            var row = data.AsSpan(start, Math.Min(rowLength, data.Length - start));
            int count = Math.Min(row.Length * 8 / bpc, samples);
            for (int i = colors; i < count; i++)
                Set(row, i, bpc, (Get(row, i, bpc) + Get(row, i - colors, bpc)) & mask);
        }
        return data;
    }

    private static byte Paeth(byte a, byte b, byte c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static byte[] PngDecode(byte[] data, int rowLength, int bytesPerPixel)
    {
        var output = new List<byte>(data.Length);
        byte[] up = new byte[Math.Min(rowLength, data.Length)];
        for (int start = 0; start < data.Length; start += rowLength + 1)
        {
            int length = Math.Min(rowLength + 1, data.Length - start);
            byte tag = data[start];
            if (tag > 4)
                throw new PdfFormatException($"A stream has the invalid PNG filter type {tag}.");
            int rowStart = output.Count;
            for (int i = 0; i < length - 1; i++)
            {
                byte a = i >= bytesPerPixel ? output[rowStart + i - bytesPerPixel] : (byte)0;
                byte b = up[i];
                byte c = i >= bytesPerPixel ? up[i - bytesPerPixel] : (byte)0;
                byte prediction = tag switch
                {
                    1 => a,
                    2 => b,
                    3 => (byte)((a + b) / 2),
                    4 => Paeth(a, b, c),
                    _ => 0
                };
                output.Add((byte)(data[start + 1 + i] + prediction));
            }
            for (int i = 0; i < length - 1; i++)
                up[i] = output[rowStart + i];
        }
        return [.. output];
    }
}
