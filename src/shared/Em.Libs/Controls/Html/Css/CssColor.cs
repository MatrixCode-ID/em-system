using System.Globalization;

namespace Em.Controls.Html.Css;

/// <summary>An sRGB colour with alpha, as used by CSS.</summary>
/// <param name="R">Red, 0 to 255.</param>
/// <param name="G">Green, 0 to 255.</param>
/// <param name="B">Blue, 0 to 255.</param>
/// <param name="A">Alpha, 0 (transparent) to 255 (opaque).</param>
public readonly record struct CssColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>Gets opaque black.</summary>
    public static CssColor Black => new(0, 0, 0);
    /// <summary>Gets opaque white.</summary>
    public static CssColor White => new(255, 255, 255);
    /// <summary>Gets fully transparent black.</summary>
    public static CssColor Transparent => new(0, 0, 0, 0);

    /// <summary>Gets whether the colour is fully transparent.</summary>
    public bool IsTransparent => A == 0;

    /// <summary>Writes the colour as #rrggbb, or #rrggbbaa when it is not opaque.</summary>
    /// <returns>The hexadecimal text.</returns>
    public string ToHex() => A == 255 ? $"#{R:x2}{G:x2}{B:x2}" : $"#{R:x2}{G:x2}{B:x2}{A:x2}";

    /// <inheritdoc/>
    public override string ToString() => ToHex();

    /// <summary>Parses a CSS colour: a name, #rgb, #rgba, #rrggbb, #rrggbbaa, rgb(), rgba(), hsl() or hsla().</summary>
    /// <param name="text">The colour text.</param>
    /// <param name="color">The parsed colour.</param>
    /// <returns>True when the text is a colour. "currentColor" is not a colour value and returns false.</returns>
    public static bool TryParse(string? text, out CssColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim().ToLowerInvariant();
        if (s == "transparent") { color = Transparent; return true; }
        if (s.StartsWith('#')) return TryHex(s[1..], out color);
        if (s.StartsWith("rgb", StringComparison.Ordinal)) return TryRgb(s, out color);
        if (s.StartsWith("hsl", StringComparison.Ordinal)) return TryHsl(s, out color);
        if (CssNamedColors.TryGet(s, out uint rgb))
        {
            color = new CssColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }
        // Legacy HTML attributes sometimes omit the '#'.
        return s.Length is 6 or 3 && s.All(char.IsAsciiHexDigit) && TryHex(s, out color);
    }

    /// <summary>Parses a colour, throwing on invalid text.</summary>
    /// <param name="text">The colour text.</param>
    /// <returns>The colour.</returns>
    /// <exception cref="FormatException">The text is not a colour.</exception>
    public static CssColor Parse(string text) =>
        TryParse(text, out var c) ? c : throw new FormatException($"'{text}' is not a CSS colour.");

    private static bool TryHex(string h, out CssColor c)
    {
        c = default;
        if (!h.All(char.IsAsciiHexDigit)) return false;
        static byte D(char x) => (byte)Convert.ToInt32(x.ToString(), 16);
        switch (h.Length)
        {
            case 3: c = new((byte)(D(h[0]) * 17), (byte)(D(h[1]) * 17), (byte)(D(h[2]) * 17)); return true;
            case 4: c = new((byte)(D(h[0]) * 17), (byte)(D(h[1]) * 17), (byte)(D(h[2]) * 17), (byte)(D(h[3]) * 17)); return true;
            case 6: c = new(Byte(h, 0), Byte(h, 2), Byte(h, 4)); return true;
            case 8: c = new(Byte(h, 0), Byte(h, 2), Byte(h, 4), Byte(h, 6)); return true;
            default: return false;
        }
    }

    private static byte Byte(string h, int i) => byte.Parse(h.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    private static string[]? Args(string s)
    {
        int open = s.IndexOf('('), close = s.LastIndexOf(')');
        if (open < 0 || close < open) return null;
        var inner = s[(open + 1)..close];
        string? alpha = null;
        int slash = inner.IndexOf('/');
        if (slash >= 0)
        {
            alpha = inner[(slash + 1)..].Trim();
            inner = inner[..slash];
        }
        var parts = (inner.Contains(',')
            ? inner.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            : inner.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)).ToList();
        if (alpha is not null) parts.Add(alpha);
        return parts.Count is 3 or 4 ? [.. parts] : null;
    }

    private static bool Number(string s, double scale, out double v)
    {
        bool pct = s.EndsWith('%');
        if (pct) s = s[..^1];
        if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return false;
        if (pct) v = v / 100 * scale;
        return true;
    }

    private static bool Alpha(string[] a, out byte alpha)
    {
        alpha = 255;
        if (a.Length < 4) return true;
        if (!Number(a[3], 1, out double v)) return false;
        alpha = (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return true;
    }

    private static bool TryRgb(string s, out CssColor c)
    {
        c = default;
        var a = Args(s);
        if (a is null || !Number(a[0], 255, out var r) || !Number(a[1], 255, out var g) || !Number(a[2], 255, out var b) || !Alpha(a, out var al))
            return false;
        c = new CssColor(Clamp(r), Clamp(g), Clamp(b), al);
        return true;
    }

    private static bool TryHsl(string s, out CssColor c)
    {
        c = default;
        var a = Args(s);
        if (a is null) return false;
        var hText = a[0].Replace("deg", string.Empty, StringComparison.Ordinal);
        if (!double.TryParse(hText, NumberStyles.Float, CultureInfo.InvariantCulture, out double h) ||
            !Number(a[1], 1, out double sat) || !Number(a[2], 1, out double l) || !Alpha(a, out var al))
            return false;
        if (!a[1].EndsWith('%')) sat /= 100;
        if (!a[2].EndsWith('%')) l /= 100;
        c = FromHsl(h, sat, l, al);
        return true;
    }

    private static byte Clamp(double v) => (byte)Math.Round(Math.Clamp(v, 0, 255));

    /// <summary>Creates a colour from hue, saturation and lightness.</summary>
    /// <param name="hue">The hue in degrees.</param>
    /// <param name="saturation">The saturation, 0 to 1.</param>
    /// <param name="lightness">The lightness, 0 to 1.</param>
    /// <param name="alpha">The alpha, 0 to 255.</param>
    /// <returns>The colour.</returns>
    public static CssColor FromHsl(double hue, double saturation, double lightness, byte alpha = 255)
    {
        hue = ((hue % 360) + 360) % 360 / 360;
        saturation = Math.Clamp(saturation, 0, 1);
        lightness = Math.Clamp(lightness, 0, 1);
        double q = lightness < 0.5 ? lightness * (1 + saturation) : lightness + saturation - lightness * saturation;
        double p = 2 * lightness - q;
        static double T(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        return new CssColor(Clamp(T(p, q, hue + 1.0 / 3) * 255), Clamp(T(p, q, hue) * 255), Clamp(T(p, q, hue - 1.0 / 3) * 255), alpha);
    }

    /// <summary>Converts the colour to hue (degrees), saturation and lightness (0 to 1).</summary>
    /// <returns>The HSL components.</returns>
    public (double Hue, double Saturation, double Lightness) ToHsl()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, h = 0, s = 0;
        if (max != min)
        {
            double d = max - min;
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            h *= 60;
        }
        return (h, s, l);
    }

    /// <summary>Gets the relative luminance (WCAG 2.x).</summary>
    public double Luminance
    {
        get
        {
            static double C(byte v)
            {
                double x = v / 255.0;
                return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * C(R) + 0.7152 * C(G) + 0.0722 * C(B);
        }
    }

    /// <summary>Blends this colour over an opaque background.</summary>
    /// <param name="background">The background.</param>
    /// <returns>The opaque result.</returns>
    public CssColor Over(CssColor background)
    {
        if (A == 255) return this;
        double a = A / 255.0;
        return new CssColor(Clamp(R * a + background.R * (1 - a)), Clamp(G * a + background.G * (1 - a)), Clamp(B * a + background.B * (1 - a)));
    }

    /// <summary>Computes the WCAG contrast ratio between two opaque colours.</summary>
    /// <param name="a">The first colour.</param>
    /// <param name="b">The second colour.</param>
    /// <returns>The ratio, from 1 to 21.</returns>
    public static double Contrast(CssColor a, CssColor b)
    {
        double la = a.Luminance, lb = b.Luminance;
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Adjusts the lightness of a text colour, keeping its hue and saturation, until it reaches a contrast ratio
    /// against a background. A colour that already passes is returned unchanged.</summary>
    /// <param name="foreground">The text colour.</param>
    /// <param name="background">The opaque background colour.</param>
    /// <param name="ratio">The required ratio; 4.5 is WCAG AA for body text.</param>
    /// <returns>The corrected colour.</returns>
    public static CssColor EnsureContrast(CssColor foreground, CssColor background, double ratio = 4.5)
    {
        var fg = foreground.Over(background);
        if (Contrast(fg, background) >= ratio) return foreground;
        var (h, s, l) = fg.ToHsl();
        bool lighten = background.Luminance < 0.5;
        for (int step = 1; step <= 100; step++)
        {
            double nl = lighten ? l + (1 - l) * step / 100.0 : l * (1 - step / 100.0);
            var candidate = FromHsl(h, s, nl, foreground.A);
            if (Contrast(candidate.Over(background), background) >= ratio) return candidate;
        }
        return lighten ? new CssColor(255, 255, 255, foreground.A) : new CssColor(0, 0, 0, foreground.A);
    }
}

internal static class CssNamedColors
{
    private const string Table =
        "aliceblue f0f8ff antiquewhite faebd7 aqua 00ffff aquamarine 7fffd4 azure f0ffff beige f5f5dc bisque ffe4c4 black 000000 " +
        "blanchedalmond ffebcd blue 0000ff blueviolet 8a2be2 brown a52a2a burlywood deb887 cadetblue 5f9ea0 chartreuse 7fff00 " +
        "chocolate d2691e coral ff7f50 cornflowerblue 6495ed cornsilk fff8dc crimson dc143c cyan 00ffff darkblue 00008b " +
        "darkcyan 008b8b darkgoldenrod b8860b darkgray a9a9a9 darkgreen 006400 darkgrey a9a9a9 darkkhaki bdb76b darkmagenta 8b008b " +
        "darkolivegreen 556b2f darkorange ff8c00 darkorchid 9932cc darkred 8b0000 darksalmon e9967a darkseagreen 8fbc8f " +
        "darkslateblue 483d8b darkslategray 2f4f4f darkslategrey 2f4f4f darkturquoise 00ced1 darkviolet 9400d3 deeppink ff1493 " +
        "deepskyblue 00bfff dimgray 696969 dimgrey 696969 dodgerblue 1e90ff firebrick b22222 floralwhite fffaf0 forestgreen 228b22 " +
        "fuchsia ff00ff gainsboro dcdcdc ghostwhite f8f8ff gold ffd700 goldenrod daa520 gray 808080 green 008000 greenyellow adff2f " +
        "grey 808080 honeydew f0fff0 hotpink ff69b4 indianred cd5c5c indigo 4b0082 ivory fffff0 khaki f0e68c lavender e6e6fa " +
        "lavenderblush fff0f5 lawngreen 7cfc00 lemonchiffon fffacd lightblue add8e6 lightcoral f08080 lightcyan e0ffff " +
        "lightgoldenrodyellow fafad2 lightgray d3d3d3 lightgreen 90ee90 lightgrey d3d3d3 lightpink ffb6c1 lightsalmon ffa07a " +
        "lightseagreen 20b2aa lightskyblue 87cefa lightslategray 778899 lightslategrey 778899 lightsteelblue b0c4de lightyellow ffffe0 " +
        "lime 00ff00 limegreen 32cd32 linen faf0e6 magenta ff00ff maroon 800000 mediumaquamarine 66cdaa mediumblue 0000cd " +
        "mediumorchid ba55d3 mediumpurple 9370db mediumseagreen 3cb371 mediumslateblue 7b68ee mediumspringgreen 00fa9a " +
        "mediumturquoise 48d1cc mediumvioletred c71585 midnightblue 191970 mintcream f5fffa mistyrose ffe4e1 moccasin ffe4b5 " +
        "navajowhite ffdead navy 000080 oldlace fdf5e6 olive 808000 olivedrab 6b8e23 orange ffa500 orangered ff4500 orchid da70d6 " +
        "palegoldenrod eee8aa palegreen 98fb98 paleturquoise afeeee palevioletred db7093 papayawhip ffefd5 peachpuff ffdab9 " +
        "peru cd853f pink ffc0cb plum dda0dd powderblue b0e0e6 purple 800080 rebeccapurple 663399 red ff0000 rosybrown bc8f8f " +
        "royalblue 4169e1 saddlebrown 8b4513 salmon fa8072 sandybrown f4a460 seagreen 2e8b57 seashell fff5ee sienna a0522d " +
        "silver c0c0c0 skyblue 87ceeb slateblue 6a5acd slategray 708090 slategrey 708090 snow fffafa springgreen 00ff7f " +
        "steelblue 4682b4 tan d2b48c teal 008080 thistle d8bfd8 tomato ff6347 turquoise 40e0d0 violet ee82ee wheat f5deb3 " +
        "white ffffff whitesmoke f5f5f5 yellow ffff00 yellowgreen 9acd32 windowtext 000000 window ffffff";

    private static readonly Dictionary<string, uint> Map = Build();

    private static Dictionary<string, uint> Build()
    {
        var parts = Table.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var map = new Dictionary<string, uint>(parts.Length / 2, StringComparer.Ordinal);
        for (int i = 0; i + 1 < parts.Length; i += 2)
            map[parts[i]] = uint.Parse(parts[i + 1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return map;
    }

    public static bool TryGet(string name, out uint rgb) => Map.TryGetValue(name, out rgb);
}
