namespace Em.Documents.Pdf;

/// <summary>A rectangle in PDF user space, in points (1/72 inch), given by its lower-left and upper-right corners.</summary>
/// <param name="Left">The x coordinate of the lower-left corner.</param>
/// <param name="Bottom">The y coordinate of the lower-left corner.</param>
/// <param name="Right">The x coordinate of the upper-right corner.</param>
/// <param name="Top">The y coordinate of the upper-right corner.</param>
public readonly record struct PdfRectangle(double Left, double Bottom, double Right, double Top)
{
    /// <summary>The width in points.</summary>
    public double Width => Math.Abs(Right - Left);

    /// <summary>The height in points.</summary>
    public double Height => Math.Abs(Top - Bottom);
}

/// <summary>The geometry of one page, with attributes inherited from the page tree already applied.</summary>
/// <param name="Index">The 0-based position of the page in the document.</param>
/// <param name="MediaBox">The page's media box. A page without one reports US Letter (612 × 792 points).</param>
/// <param name="CropBox">The visible region of the page; the media box when the page sets none.</param>
/// <param name="Rotation">The clockwise display rotation in degrees: 0, 90, 180 or 270.</param>
public readonly record struct PdfPageInfo(int Index, PdfRectangle MediaBox, PdfRectangle CropBox, int Rotation)
{
    /// <summary>The width of the visible region in points, before rotation.</summary>
    public double Width => CropBox.Width;

    /// <summary>The height of the visible region in points, before rotation.</summary>
    public double Height => CropBox.Height;

    /// <summary>The displayed width in points, after rotation.</summary>
    public double DisplayWidth => Rotation is 90 or 270 ? Height : Width;

    /// <summary>The displayed height in points, after rotation.</summary>
    public double DisplayHeight => Rotation is 90 or 270 ? Width : Height;
}
