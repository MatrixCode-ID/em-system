namespace Em.Documents.Pdf;

/// <summary>The corner or edge of the displayed page that a text stamp is placed against.</summary>
public enum PdfStampAnchor
{
    /// <summary>The top-left corner: the text starts at the horizontal offset from the left edge.</summary>
    TopLeft,

    /// <summary>The middle of the top edge: the text is centred, then moved right by the horizontal offset.</summary>
    TopCenter,

    /// <summary>The top-right corner: the text ends at the horizontal offset from the right edge.</summary>
    TopRight,

    /// <summary>The bottom-left corner: the text starts at the horizontal offset from the left edge.</summary>
    BottomLeft,

    /// <summary>The middle of the bottom edge: the text is centred, then moved right by the horizontal offset.</summary>
    BottomCenter,

    /// <summary>The bottom-right corner: the text ends at the horizontal offset from the right edge.</summary>
    BottomRight
}

/// <summary>An RGB colour with components from 0 (none) to 1 (full intensity).</summary>
/// <param name="Red">The red component, from 0 to 1.</param>
/// <param name="Green">The green component, from 0 to 1.</param>
/// <param name="Blue">The blue component, from 0 to 1.</param>
public readonly record struct PdfRgbColor(double Red, double Green, double Blue)
{
    /// <summary>Black (0, 0, 0).</summary>
    public static PdfRgbColor Black => new(0, 0, 0);

    /// <summary>A dark grey (0.25, 0.25, 0.25), readable on white without competing with the page content.</summary>
    public static PdfRgbColor DarkGray => new(0.25, 0.25, 0.25);

    /// <summary>Creates a colour from 8-bit components, for example <c>FromRgb(64, 64, 64)</c>.</summary>
    /// <param name="red">The red component, from 0 to 255.</param>
    /// <param name="green">The green component, from 0 to 255.</param>
    /// <param name="blue">The blue component, from 0 to 255.</param>
    /// <returns>The colour with each component divided by 255.</returns>
    public static PdfRgbColor FromRgb(byte red, byte green, byte blue) => new(red / 255.0, green / 255.0, blue / 255.0);
}

/// <summary>
/// How <see cref="PdfDocument.StampText(int, string, PdfTextStamp?)"/> draws one line of text on an existing page:
/// where it goes, its size and its colour. The text is drawn in the standard Helvetica font with WinAnsiEncoding,
/// which every PDF reader provides, so no font is embedded.
/// </summary>
/// <remarks>
/// Positions are measured on the page as it is displayed: inside the crop box (clipped to the media box), after the
/// page's <c>/Rotate</c> and <c>/UserUnit</c>, in points. The text box of a line runs from the font's descender to its
/// ascender (0.207 and 0.718 of the font size), so <see cref="VerticalOffset"/> is the gap between that box and the
/// anchored edge. The defaults put a small dark-grey line 14 points from the right edge and 7 points from the top.
/// </remarks>
public sealed class PdfTextStamp
{
    /// <summary>The default stamp: <see cref="PdfStampAnchor.TopRight"/>, 14 points from the right edge, 7 points
    /// from the top edge, 7-point text in <see cref="PdfRgbColor.DarkGray"/>.</summary>
    public static PdfTextStamp Default { get; } = new();

    /// <summary>The corner or edge the text is placed against. The default is <see cref="PdfStampAnchor.TopRight"/>.</summary>
    public PdfStampAnchor Anchor { get; init; } = PdfStampAnchor.TopRight;

    /// <summary>For left and right anchors, the distance in points between the anchored side edge and the text;
    /// for centre anchors, how far right of centre the text is moved (negative moves it left). The default is 14.</summary>
    public double HorizontalOffset { get; init; } = 14;

    /// <summary>The distance in points between the anchored top or bottom edge and the text box (ascender for top
    /// anchors, descender for bottom anchors). Negative values move the text past the edge. The default is 7.</summary>
    public double VerticalOffset { get; init; } = 7;

    /// <summary>The font size in points; must be positive and finite. The default is 7.</summary>
    public double FontSize { get; init; } = 7;

    /// <summary>The fill colour of the text. The default is <see cref="PdfRgbColor.DarkGray"/>.</summary>
    public PdfRgbColor Color { get; init; } = PdfRgbColor.DarkGray;

    /// <summary>Returns the advance width of <paramref name="text"/> in points when drawn in Helvetica at
    /// <paramref name="fontSize"/>, as a stamp would draw it (no kerning).</summary>
    /// <param name="text">The text to measure. Characters Helvetica in WinAnsiEncoding cannot draw count as zero.</param>
    /// <param name="fontSize">The font size in points.</param>
    /// <returns>The width in points.</returns>
    public static double MeasureWidth(string text, double fontSize)
    {
        ArgumentNullException.ThrowIfNull(text);
        return PdfHelvetica.Measure(text, fontSize);
    }

    /// <summary>Returns whether a stamp can draw every character of <paramref name="text"/>: printable ASCII and the
    /// other characters of WinAnsiEncoding (Latin-1 letters and signs, the euro sign, typographic quotes and dashes,
    /// the bullet and the middle dot). Control characters, including line breaks, cannot be drawn.</summary>
    /// <param name="text">The text to check.</param>
    /// <returns>True when every character can be drawn.</returns>
    public static bool CanDraw(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return PdfHelvetica.FirstUndrawable(text) is null;
    }

    internal void Validate()
    {
        if (!(FontSize > 0) || !double.IsFinite(FontSize))
            throw new ArgumentOutOfRangeException(nameof(FontSize), FontSize, "The font size must be positive and finite.");
        if (!double.IsFinite(HorizontalOffset) || !double.IsFinite(VerticalOffset))
            throw new ArgumentOutOfRangeException(nameof(HorizontalOffset), "The stamp offsets must be finite.");
        if (!Enum.IsDefined(Anchor))
            throw new ArgumentOutOfRangeException(nameof(Anchor), Anchor, "Unknown stamp anchor.");
        foreach (double component in (ReadOnlySpan<double>)[Color.Red, Color.Green, Color.Blue])
            if (!(component >= 0 && component <= 1))
                throw new ArgumentOutOfRangeException(nameof(Color), Color, "Colour components must be between 0 and 1.");
    }
}
