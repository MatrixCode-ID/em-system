using System.Globalization;
using System.IO;

namespace Em.Documents.Pdf;

/// <summary>
/// An existing PDF document held in memory: open it from a stream or bytes, inspect its pages, reorganize them,
/// copy pages in from other documents, and save the result as a new file.
/// </summary>
/// <remarks>
/// <para>The reader accepts classic cross-reference tables, cross-reference streams, hybrid files and object
/// streams, and rebuilds damaged cross-reference data from the object headers (see <see cref="RepairLog"/>).
/// Encrypted files are refused with <see cref="PdfEncryptedException"/>.</para>
/// <para>Saving always writes a complete new file. Only objects still reachable from the document catalog are
/// written, so deleted pages and their content do not remain in the output.</para>
/// <para>Existing page content is never re-encoded or changed. Stamping text reads it to see what it leaves open and
/// adds new content streams around it. Instances are not thread-safe.</para>
/// </remarks>
public sealed class PdfDocument
{
    private readonly PdfFileReader _file;
    private readonly Dictionary<int, PdfObject> _overlay = [];
    private readonly HashSet<int> _removedPages = [];
    private List<PdfPageEntry>? _pages;
    private int _nextNumber;

    private PdfDocument(PdfFileReader file, PdfReadOptions options)
    {
        _file = file;
        Options = options;
        Version = file.Version;
        Trailer = file.Trailer.Clone();
        long size = Trailer.Integer("Size") ?? 0;
        _nextNumber = (int)Math.Clamp(Math.Max(size, file.MaxObjectNumber + 1L), 1, int.MaxValue - 1);
        // The page tree is checked once here, so a broken one fails at open time.
        if (Pages.Count == 0)
            throw new PdfFormatException("The document's page tree lists no pages.");
    }

    /// <summary>Opens a PDF document from <paramref name="data"/>. The bytes are read in place and must not change
    /// while the document is in use.</summary>
    /// <param name="data">The complete PDF file.</param>
    /// <param name="options">Reading limits, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <returns>The opened document.</returns>
    /// <exception cref="PdfFormatException">The data is not a readable PDF file.</exception>
    /// <exception cref="PdfEncryptedException">The file is encrypted.</exception>
    /// <exception cref="PdfLimitExceededException">The file exceeds a reading limit.</exception>
    public static PdfDocument Open(ReadOnlyMemory<byte> data, PdfReadOptions? options = null)
    {
        options ??= PdfReadOptions.Default;
        options.Validate();
        return new PdfDocument(PdfFileReader.Open(data, options), options);
    }

    /// <summary>Opens a PDF document from <paramref name="data"/>. The array is read in place and must not change
    /// while the document is in use.</summary>
    /// <param name="data">The complete PDF file.</param>
    /// <param name="options">Reading limits, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <returns>The opened document.</returns>
    /// <exception cref="PdfFormatException">The data is not a readable PDF file.</exception>
    /// <exception cref="PdfEncryptedException">The file is encrypted.</exception>
    /// <exception cref="PdfLimitExceededException">The file exceeds a reading limit.</exception>
    public static PdfDocument Open(byte[] data, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        return Open(new ReadOnlyMemory<byte>(data), options);
    }

    /// <summary>Opens a PDF document by reading <paramref name="stream"/> from its current position to its end into
    /// memory. The stream is not closed.</summary>
    /// <param name="stream">A readable stream positioned at the start of the PDF file.</param>
    /// <param name="options">Reading limits, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <returns>The opened document.</returns>
    /// <exception cref="PdfFormatException">The data is not a readable PDF file.</exception>
    /// <exception cref="PdfEncryptedException">The file is encrypted.</exception>
    /// <exception cref="PdfLimitExceededException">The stream holds more than
    /// <see cref="PdfReadOptions.MaxInputBytes"/> bytes, or the file exceeds another reading limit.</exception>
    public static PdfDocument Open(Stream stream, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= PdfReadOptions.Default;
        options.Validate();
        using var buffer = CreateBuffer(stream, options);
        byte[] chunk = new byte[81920];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
            Append(buffer, chunk, read, options);
        return Open(new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length), options);
    }

    /// <summary>Opens a PDF document by reading <paramref name="stream"/> asynchronously from its current position to
    /// its end into memory, then parsing it. The stream is not closed.</summary>
    /// <param name="stream">A readable stream positioned at the start of the PDF file.</param>
    /// <param name="options">Reading limits, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The opened document.</returns>
    /// <exception cref="PdfFormatException">The data is not a readable PDF file.</exception>
    /// <exception cref="PdfEncryptedException">The file is encrypted.</exception>
    /// <exception cref="PdfLimitExceededException">The stream holds more than
    /// <see cref="PdfReadOptions.MaxInputBytes"/> bytes, or the file exceeds another reading limit.</exception>
    public static async ValueTask<PdfDocument> OpenAsync(Stream stream, PdfReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= PdfReadOptions.Default;
        options.Validate();
        using var buffer = CreateBuffer(stream, options);
        byte[] chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
            Append(buffer, chunk, read, options);
        return Open(new ReadOnlyMemory<byte>(buffer.GetBuffer(), 0, (int)buffer.Length), options);
    }

    private static MemoryStream CreateBuffer(Stream stream, PdfReadOptions options)
    {
        long known = 0;
        if (stream.CanSeek)
        {
            known = Math.Max(0, stream.Length - stream.Position);
            if (known > options.MaxInputBytes)
                throw InputLimit(options);
        }
        return new MemoryStream((int)Math.Min(known, int.MaxValue - 64));
    }

    private static void Append(MemoryStream buffer, byte[] chunk, int read, PdfReadOptions options)
    {
        if (buffer.Length + read > Math.Min(options.MaxInputBytes, int.MaxValue - 64))
            throw InputLimit(options);
        buffer.Write(chunk, 0, read);
    }

    private static PdfLimitExceededException InputLimit(PdfReadOptions options) =>
        new(string.Create(CultureInfo.InvariantCulture, $"The PDF input is larger than {options.MaxInputBytes} bytes."));

    /// <summary>The PDF version written in the file header, for example <c>1.7</c>. Copying pages from a newer
    /// document raises it to that document's version.</summary>
    public string Version { get; private set; }

    /// <summary>What the reader repaired while opening the file, one line per repair; empty for a sound file.</summary>
    public IReadOnlyList<string> RepairLog => _file.RepairLog;

    /// <summary>The number of pages.</summary>
    public int PageCount => Pages.Count;

    internal PdfReadOptions Options { get; }
    internal PdfDictionary Trailer { get; }

    /// <summary>The object number of the standard Helvetica font shared by every text stamp, once one is drawn.</summary>
    internal int? StampFont { get; set; }

    private List<PdfPageEntry> Pages => _pages ??= PdfPageTree.Walk(this);

    /// <summary>Returns the geometry of the page at <paramref name="index"/>.</summary>
    /// <param name="index">The 0-based page index.</param>
    /// <returns>The page's boxes and rotation.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is not a page of the document.</exception>
    public PdfPageInfo GetPage(int index)
    {
        var pages = Pages;
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, pages.Count);
        return PdfPageTree.Info(this, index, pages[index]);
    }

    /// <summary>Returns the geometry of every page, in order.</summary>
    /// <returns>One entry per page.</returns>
    public IReadOnlyList<PdfPageInfo> GetPages()
    {
        var pages = Pages;
        var result = new PdfPageInfo[pages.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = PdfPageTree.Info(this, i, pages[i]);
        return result;
    }

    /// <summary>Copies every page of <paramref name="source"/> to the end of this document.</summary>
    /// <param name="source">The document to copy from. It is not changed and may be discarded afterwards.</param>
    /// <remarks>See <see cref="ImportPages"/> for what a copied page brings along.</remarks>
    public void AppendPages(PdfDocument source)
    {
        ArgumentNullException.ThrowIfNull(source);
        ImportPages(source, Enumerable.Range(0, source.PageCount), PageCount);
    }

    /// <summary>
    /// Copies pages of <paramref name="source"/> into this document, inserting them before the page at
    /// <paramref name="insertAt"/> (or at the end when it equals <see cref="PageCount"/>).
    /// </summary>
    /// <param name="source">The document to copy from; it may be this document. It is not changed.</param>
    /// <param name="sourcePageIndices">The 0-based source pages to copy, in the order they are inserted. A page listed
    /// twice is copied twice.</param>
    /// <param name="insertAt">The 0-based position of the first inserted page, from 0 to <see cref="PageCount"/>.</param>
    /// <remarks>
    /// A page is copied with everything it refers to: content, resources (including those inherited from its page
    /// tree), fonts, images and annotations. Objects shared between the copied pages are copied once. Links and
    /// destinations to copied pages point at the copies; those to pages that were not copied are removed, and named
    /// destinations become explicit ones. Form-field widgets, the source's form, outline, page labels and structure
    /// tree are not copied. This document's own catalog entries are kept.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">A source page or <paramref name="insertAt"/> is out of range.</exception>
    public void ImportPages(PdfDocument source, IEnumerable<int> sourcePageIndices, int insertAt)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sourcePageIndices);
        var indices = sourcePageIndices.ToList();
        ArgumentOutOfRangeException.ThrowIfNegative(insertAt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(insertAt, PageCount);
        if (indices.Count == 0)
            return;
        Edit(() => PdfPageCopier.Import(this, source, indices, insertAt));
        if (CompareVersion(source.Version, Version) > 0)
            Version = source.Version;
    }

    /// <summary>Deletes the pages at <paramref name="pageIndices"/>. Their content is not written when the document
    /// is saved; bookmarks and links that pointed at them lead nowhere.</summary>
    /// <param name="pageIndices">The 0-based pages to delete.</param>
    /// <exception cref="ArgumentOutOfRangeException">An index is not a page of the document.</exception>
    /// <exception cref="InvalidOperationException">Every page would be deleted.</exception>
    public void DeletePages(params int[] pageIndices)
    {
        ArgumentNullException.ThrowIfNull(pageIndices);
        if (pageIndices.Length == 0)
            return;
        Edit(() => _removedPages.UnionWith(PdfPageTree.DeletePages(this, pageIndices)));
    }

    /// <summary>Moves the pages at <paramref name="pageIndices"/>, kept in their relative order, so that they start at
    /// position <paramref name="targetIndex"/> of the resulting order.</summary>
    /// <param name="targetIndex">Where the first moved page ends up, counted among the pages that are not moved;
    /// values beyond the end place the pages last.</param>
    /// <param name="pageIndices">The 0-based pages to move.</param>
    /// <exception cref="ArgumentOutOfRangeException">An index is not a page of the document.</exception>
    public void MovePages(int targetIndex, params int[] pageIndices)
    {
        ArgumentNullException.ThrowIfNull(pageIndices);
        ArgumentOutOfRangeException.ThrowIfNegative(targetIndex);
        if (pageIndices.Length == 0)
            return;
        Edit(() => PdfPageTree.MovePages(this, pageIndices, targetIndex));
    }

    /// <summary>Rotates the pages at <paramref name="pageIndices"/> clockwise by <paramref name="degrees"/>, adding to
    /// their current rotation.</summary>
    /// <param name="degrees">A multiple of 90; negative values rotate counter-clockwise.</param>
    /// <param name="pageIndices">The 0-based pages to rotate.</param>
    /// <exception cref="ArgumentException"><paramref name="degrees"/> is not a multiple of 90.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An index is not a page of the document.</exception>
    public void RotatePages(int degrees, params int[] pageIndices)
    {
        ArgumentNullException.ThrowIfNull(pageIndices);
        if (degrees % 90 != 0)
            throw new ArgumentException("Rotation must be a multiple of 90 degrees.", nameof(degrees));
        if (pageIndices.Length == 0)
            return;
        Edit(() => PdfPageTree.RotatePages(this, pageIndices, degrees));
    }

    /// <summary>Inserts an empty page of the given size before the page at <paramref name="insertAt"/>.</summary>
    /// <param name="insertAt">The 0-based position of the new page, from 0 to <see cref="PageCount"/>.</param>
    /// <param name="width">The page width in points (1/72 inch), for example 595 for A4.</param>
    /// <param name="height">The page height in points, for example 842 for A4.</param>
    /// <exception cref="ArgumentOutOfRangeException">The position is out of range, or the size is not positive.</exception>
    public void InsertBlankPage(int insertAt, double width, double height)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(insertAt);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(insertAt, PageCount);
        Edit(() => PdfPageTree.InsertBlankPage(this, insertAt, width, height));
    }

    /// <summary>
    /// Draws one line of <paramref name="text"/> on top of the page at <paramref name="pageIndex"/>, placed and styled
    /// by <paramref name="options"/>, for example a reference and page number in a corner of an attached document.
    /// </summary>
    /// <param name="pageIndex">The 0-based page to stamp.</param>
    /// <param name="text">One line of text. It may hold printable ASCII and the other characters of WinAnsiEncoding
    /// (see <see cref="PdfTextStamp.CanDraw"/>); an empty string stamps nothing.</param>
    /// <param name="options">Placement, font size and colour, or null for <see cref="PdfTextStamp.Default"/>.</param>
    /// <remarks>
    /// <para>The text is drawn in standard Helvetica (not embedded) as a new content stream appended to the page and
    /// marked as a pagination artifact. The page's existing content streams are kept unchanged: before the first stamp
    /// they are wrapped in <c>q</c>/<c>Q</c> streams so the graphics state they leave behind does not affect the
    /// stamp. Later stamps on the same page reuse that wrapping. The position follows the page as it is displayed,
    /// including its rotation.</para>
    /// <para>Resources the page shares with other pages are copied to the page before the font is added.</para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="pageIndex"/> is not a page of the document, or an
    /// option is out of range.</exception>
    /// <exception cref="ArgumentException"><paramref name="text"/> holds a character the standard font cannot draw.</exception>
    public void StampText(int pageIndex, string text, PdfTextStamp? options = null)
    {
        ArgumentNullException.ThrowIfNull(text);
        var pages = Pages;
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(pageIndex, pages.Count);
        StampText([pageIndex], _ => text, options);
    }

    /// <summary>
    /// Draws one line of text on top of each page in <paramref name="pageIndices"/>; <paramref name="textForPage"/>
    /// gives the text of each page from its 0-based index, for example <c>i =&gt; $"page {i - first + 1}/{count}"</c>.
    /// </summary>
    /// <param name="pageIndices">The 0-based pages to stamp. A page listed twice is stamped twice.</param>
    /// <param name="textForPage">Returns the line for a page index; an empty string leaves that page unstamped.</param>
    /// <param name="options">Placement, font size and colour, or null for <see cref="PdfTextStamp.Default"/>.</param>
    /// <remarks>Every index and text is checked before any page changes, so a bad entry leaves the document as it
    /// was. See <see cref="StampText(int, string, PdfTextStamp?)"/> for how a stamp is drawn.</remarks>
    /// <exception cref="ArgumentOutOfRangeException">An index is not a page of the document, or an option is out of
    /// range.</exception>
    /// <exception cref="ArgumentException">A text holds a character the standard font cannot draw.</exception>
    public void StampText(IEnumerable<int> pageIndices, Func<int, string> textForPage, PdfTextStamp? options = null)
    {
        ArgumentNullException.ThrowIfNull(pageIndices);
        ArgumentNullException.ThrowIfNull(textForPage);
        options ??= PdfTextStamp.Default;
        options.Validate();
        var pages = Pages;
        var work = new List<(int Index, string Text)>();
        foreach (int index in pageIndices)
        {
            PdfPageTree.Check([index], pages.Count);
            string text = textForPage(index) ?? throw new ArgumentNullException(nameof(textForPage), "The text of a page is null.");
            if (PdfHelvetica.FirstUndrawable(text) is char c)
                throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                    $"The standard font cannot draw '{c}' (U+{(int)c:X4}) in the stamp for page {index}."), nameof(textForPage));
            if (text.Length > 0)
                work.Add((index, text));
        }
        foreach (var (index, text) in work)
            PdfPageStamper.Stamp(this, pages[index], PdfPageTree.Info(this, index, pages[index]), PdfHelvetica.EncodeAll(text),
                PdfHelvetica.Measure(text, options.FontSize), options);
    }

    /// <summary>Writes the document as a complete PDF file to <paramref name="destination"/>, from its current
    /// position. The stream is not closed.</summary>
    /// <param name="destination">A writable stream. A seekable stream must be at position zero.</param>
    public void Save(Stream destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        PdfObjectSerializer.Save(this, destination);
    }

    /// <summary>Writes the document as a complete PDF file to <paramref name="destination"/>. The file is built in
    /// memory and then copied to the stream asynchronously. The stream is not closed.</summary>
    /// <param name="destination">A writable stream.</param>
    /// <param name="cancellationToken">Cancels the copy to the stream.</param>
    /// <returns>A task that completes when the file is written.</returns>
    public async ValueTask SaveAsync(Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        using var buffer = new MemoryStream();
        PdfObjectSerializer.Save(this, buffer);
        await destination.WriteAsync(buffer.GetBuffer().AsMemory(0, (int)buffer.Length), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the document as a complete PDF file.</summary>
    /// <returns>The file's bytes.</returns>
    public byte[] ToArray()
    {
        using var buffer = new MemoryStream();
        PdfObjectSerializer.Save(this, buffer);
        return buffer.ToArray();
    }

    // ---- object store used by the internal engine ------------------------------------------------------------

    internal PdfObject Get(int number) => _overlay.TryGetValue(number, out var value) ? value : _file.Load(number);

    internal PdfObject Resolve(PdfObject value) => value is PdfReference r ? Get(r.Number) : value;

    internal void Set(int number, PdfObject value) => _overlay[number] = value;

    internal int Add(PdfObject value)
    {
        if (_nextNumber >= Options.MaxObjectCount + _file.MaxObjectNumber + 1L || _nextNumber == int.MaxValue)
            throw new PdfLimitExceededException("The document has too many objects.");
        int number = _nextNumber++;
        _overlay[number] = value;
        return number;
    }

    internal bool IsRemovedPage(int number) => _removedPages.Contains(number);

    /// <summary>Runs a page-tree edit and refreshes the cached page list, also when the edit fails halfway.</summary>
    private void Edit(Action edit)
    {
        try
        {
            edit();
        }
        finally
        {
            _pages = null;
        }
    }

    private static int CompareVersion(string a, string b)
    {
        static (int, int) Parse(string v)
        {
            var parts = v.Split('.');
            return (parts.Length > 0 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major) ? major : 1,
                parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor) ? minor : 0);
        }

        return Parse(a).CompareTo(Parse(b));
    }
}
