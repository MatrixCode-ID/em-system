// Standard-14 Helvetica advance widths and WinAnsiEncoding, as used by PdfCraft's standard-font text
// (crates/fonts/src/lib.rs `helvetica_width`, `win_ansi_encodable` @ c4a2b1b57121306e9db0ea1ea1056d16c4ac37fb),
// MIT OR Apache-2.0. Copyright (c) 2026 ArtCraft Team and the PdfCraft contributors.
// The widths are the published Helvetica metrics of the standard 14 fonts (Adobe Core14 AFM, ISO 32000-2 Annex D)
// and the code table is WinAnsiEncoding (ISO 32000-2 Annex D.2). Subset: Helvetica only, no kerning.
namespace Em.Documents.Pdf;

/// <summary>The standard Helvetica font in WinAnsiEncoding: character codes and advance widths.</summary>
internal static class PdfHelvetica
{
    /// <summary>The ascender and descender, in thousandths of the font size.</summary>
    public const double Ascent = 718, Descent = 207;

    // Advance widths in thousandths of an em for WinAnsi codes 0x20..0xFF; 0 marks a code WinAnsi leaves undefined.
    private static readonly short[] Widths =
    [
        // 0x20 - 0x3F
        278, 278, 355, 556, 556, 889, 667, 191, 333, 333, 389, 584, 278, 333, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 556, 556, 556, 278, 278, 584, 584, 584, 556,
        // 0x40 - 0x5F
        1015, 667, 667, 722, 722, 667, 611, 778, 722, 278, 500, 667, 556, 833, 722, 778,
        667, 778, 722, 667, 611, 722, 667, 944, 667, 667, 611, 278, 278, 278, 469, 556,
        // 0x60 - 0x7F (0x7F is undefined)
        333, 556, 556, 500, 556, 556, 278, 556, 556, 222, 222, 500, 222, 833, 556, 556,
        556, 556, 333, 500, 278, 556, 500, 722, 500, 500, 500, 334, 260, 334, 584, 0,
        // 0x80 - 0x9F
        556, 0, 222, 556, 333, 1000, 556, 556, 333, 1000, 667, 333, 1000, 0, 611, 0,
        0, 222, 222, 333, 333, 350, 556, 1000, 333, 1000, 500, 333, 944, 0, 500, 667,
        // 0xA0 - 0xBF
        278, 333, 556, 556, 556, 556, 260, 556, 333, 737, 370, 556, 584, 333, 737, 333,
        400, 584, 333, 333, 333, 556, 537, 278, 333, 333, 365, 556, 834, 834, 834, 611,
        // 0xC0 - 0xDF
        667, 667, 667, 667, 667, 667, 1000, 722, 667, 667, 667, 667, 278, 278, 278, 278,
        722, 722, 778, 778, 778, 778, 778, 584, 778, 722, 722, 722, 722, 667, 667, 611,
        // 0xE0 - 0xFF
        556, 556, 556, 556, 556, 556, 889, 500, 556, 556, 556, 556, 278, 278, 278, 278,
        556, 556, 556, 556, 556, 556, 556, 584, 611, 556, 556, 556, 556, 500, 556, 500
    ];

    // The characters WinAnsi places at 0x80..0x9F; '\0' marks an undefined code.
    private const string High =
        "€\0‚ƒ„…†‡ˆ‰Š‹Œ\0Ž\0" +
        "\0‘’“”•–—˜™š›œ\0žŸ";

    /// <summary>The WinAnsi code of <paramref name="c"/>, or -1 when Helvetica in WinAnsi cannot draw it.</summary>
    public static int Encode(char c)
    {
        if (c is >= ' ' and <= '~' || c is >= ' ' and <= 'ÿ')
            return c;
        int index = c == '\0' ? -1 : High.IndexOf(c, StringComparison.Ordinal);
        return index < 0 ? -1 : 0x80 + index;
    }

    /// <summary>The advance width of WinAnsi <paramref name="code"/> in thousandths of the font size.</summary>
    public static int Width(int code) => code is >= 0x20 and <= 0xFF ? Widths[code - 0x20] : 0;

    /// <summary>The first character of <paramref name="text"/> that cannot be drawn, or null when all can.</summary>
    public static char? FirstUndrawable(string text)
    {
        foreach (char c in text)
            if (Encode(c) < 0)
                return c;
        return null;
    }

    /// <summary>Encodes <paramref name="text"/>, which must hold only drawable characters.</summary>
    public static byte[] EncodeAll(string text)
    {
        byte[] bytes = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
            bytes[i] = (byte)Encode(text[i]);
        return bytes;
    }

    /// <summary>The advance width of <paramref name="text"/> in points at <paramref name="fontSize"/>; characters
    /// that cannot be drawn count as zero.</summary>
    public static double Measure(string text, double fontSize)
    {
        long total = 0;
        foreach (char c in text)
        {
            int code = Encode(c);
            if (code >= 0)
                total += Width(code);
        }
        return total * fontSize / 1000.0;
    }
}
