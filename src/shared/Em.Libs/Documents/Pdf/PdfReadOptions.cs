namespace Em.Documents.Pdf;

/// <summary>
/// Limits applied while a PDF file is read, so that untrusted input cannot exhaust memory or the stack.
/// Exceeding a limit raises <see cref="PdfLimitExceededException"/>.
/// </summary>
public sealed class PdfReadOptions
{
    /// <summary>The options used when none are given.</summary>
    public static PdfReadOptions Default { get; } = new();

    /// <summary>The largest accepted input, in bytes. The default is 512 MB.</summary>
    public long MaxInputBytes { get; init; } = 512L * 1024 * 1024;

    /// <summary>The largest number of objects the cross-reference data may list. The default is 2,000,000.</summary>
    public int MaxObjectCount { get; init; } = 2_000_000;

    /// <summary>
    /// The largest number of bytes one stream may decode to (cross-reference and object streams). The default is
    /// 256 MB. Page content is copied in its encoded form and is never decoded.
    /// </summary>
    public int MaxDecodedStreamBytes { get; init; } = 256 * 1024 * 1024;

    /// <summary>
    /// How deeply arrays and dictionaries may nest within one object, and how deep a page copy may follow
    /// references. The default is 256.
    /// </summary>
    public int MaxNestingDepth { get; init; } = 256;

    /// <summary>How many cross-reference sections the <c>/Prev</c> chain may hold. The default is 64.</summary>
    public int MaxCrossReferenceSections { get; init; } = 64;

    internal void Validate()
    {
        if (MaxInputBytes <= 0 || MaxObjectCount <= 0 || MaxDecodedStreamBytes <= 0 || MaxNestingDepth <= 0 ||
            MaxCrossReferenceSections <= 0)
            throw new ArgumentOutOfRangeException(nameof(PdfReadOptions), "Every PDF reading limit must be positive.");
    }
}
