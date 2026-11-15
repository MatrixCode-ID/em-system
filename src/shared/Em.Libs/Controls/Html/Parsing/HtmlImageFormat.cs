namespace Em.Controls.Html.Parsing;

/// <summary>The picture formats the HTML editor embeds.</summary>
public enum HtmlImageKind
{
    /// <summary>Not a supported picture.</summary>
    None,
    /// <summary>Portable Network Graphics.</summary>
    Png,
    /// <summary>JPEG.</summary>
    Jpeg,
    /// <summary>Graphics Interchange Format.</summary>
    Gif,
}

/// <summary>Detects embedded picture formats by their file signature and reads their pixel size.</summary>
public static class HtmlImageFormat
{
    /// <summary>Detects the format from the first bytes of the file, ignoring any file name or declared type.</summary>
    /// <param name="data">The file bytes.</param>
    /// <returns>The format, or <see cref="HtmlImageKind.None"/> for anything else.</returns>
    public static HtmlImageKind Detect(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
            data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return HtmlImageKind.Png;
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return HtmlImageKind.Jpeg;
        if (data.Length >= 6 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F' && data[3] == '8' &&
            (data[4] == '7' || data[4] == '9') && data[5] == 'a')
            return HtmlImageKind.Gif;
        return HtmlImageKind.None;
    }

    /// <summary>Gets the MIME type of a format.</summary>
    /// <param name="kind">The format.</param>
    /// <returns>The MIME type, or null for <see cref="HtmlImageKind.None"/>.</returns>
    public static string? MimeType(HtmlImageKind kind) => kind switch
    {
        HtmlImageKind.Png => "image/png",
        HtmlImageKind.Jpeg => "image/jpeg",
        HtmlImageKind.Gif => "image/gif",
        _ => null
    };

    /// <summary>Builds a data URI for a picture after checking its signature.</summary>
    /// <param name="data">The file bytes.</param>
    /// <returns>The data URI.</returns>
    /// <exception cref="NotSupportedException">The bytes are not a PNG, JPEG or GIF file.</exception>
    public static string ToDataUri(ReadOnlySpan<byte> data)
    {
        var kind = Detect(data);
        if (kind == HtmlImageKind.None)
            throw new NotSupportedException("Only PNG, JPEG and GIF pictures can be inserted.");
        return "data:" + MimeType(kind) + ";base64," + Convert.ToBase64String(data);
    }

    /// <summary>Decodes a base64 data URI of a supported picture.</summary>
    /// <param name="uri">The data URI.</param>
    /// <param name="data">The decoded bytes.</param>
    /// <param name="kind">The format found by signature.</param>
    /// <returns>True when the URI is a base64 data URI whose bytes are a PNG, JPEG or GIF file.</returns>
    public static bool TryDecodeDataUri(string? uri, out byte[] data, out HtmlImageKind kind)
    {
        data = [];
        kind = HtmlImageKind.None;
        if (uri is null || !uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return false;
        int comma = uri.IndexOf(',');
        if (comma < 0) return false;
        string header = uri[5..comma];
        if (!header.EndsWith(";base64", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            data = Convert.FromBase64String(uri[(comma + 1)..].Trim());
        }
        catch (FormatException)
        {
            return false;
        }
        kind = Detect(data);
        return kind != HtmlImageKind.None;
    }

    /// <summary>Reads the pixel size stored in a PNG, JPEG or GIF header.</summary>
    /// <param name="data">The file bytes.</param>
    /// <param name="width">The width in pixels.</param>
    /// <param name="height">The height in pixels.</param>
    /// <returns>True when the size was found.</returns>
    public static bool TryGetSize(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = height = 0;
        switch (Detect(data))
        {
            case HtmlImageKind.Png when data.Length >= 24:
                width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
                height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
                return width > 0 && height > 0;
            case HtmlImageKind.Gif when data.Length >= 10:
                width = data[6] | (data[7] << 8);
                height = data[8] | (data[9] << 8);
                return width > 0 && height > 0;
            case HtmlImageKind.Jpeg:
                int i = 2;
                while (i + 9 < data.Length)
                {
                    if (data[i] != 0xFF) { i++; continue; }
                    byte marker = data[i + 1];
                    if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) { i += 2; continue; }
                    int len = (data[i + 2] << 8) | data[i + 3];
                    if (marker is >= 0xC0 and <= 0xCF && marker is not 0xC4 and not 0xC8 and not 0xCC)
                    {
                        height = (data[i + 5] << 8) | data[i + 6];
                        width = (data[i + 7] << 8) | data[i + 8];
                        return width > 0 && height > 0;
                    }
                    if (len < 2) return false;
                    i += 2 + len;
                }
                return false;
            default:
                return false;
        }
    }
}
