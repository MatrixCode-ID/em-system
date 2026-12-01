using System.IO;

namespace Em.Documents.Pdf;

/// <summary>Combines PDF files into one, entirely in memory.</summary>
/// <remarks>
/// The first source is the base document: its catalog entries (outline, form, page labels, metadata) are kept,
/// and the pages of every later source are appended after its pages, in order. Pages are copied as described for
/// <see cref="PdfDocument.ImportPages"/>. No temporary files are used.
/// </remarks>
public static class PdfMerger
{
    /// <summary>Merges the PDF files read from <paramref name="sources"/> and writes the result to
    /// <paramref name="destination"/>. The streams are not closed.</summary>
    /// <param name="sources">One or more readable streams, each positioned at the start of a PDF file.</param>
    /// <param name="destination">A writable stream for the merged file. A seekable stream must be at position zero.</param>
    /// <param name="options">Reading limits applied to every source, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <exception cref="ArgumentException"><paramref name="sources"/> is empty or holds a null stream.</exception>
    /// <exception cref="PdfException">A source cannot be read; the specific type tells why.</exception>
    public static void Merge(IEnumerable<Stream> sources, Stream destination, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(destination);
        PdfDocument? result = null;
        foreach (var source in sources)
        {
            if (source is null)
                throw new ArgumentException("A source stream is null.", nameof(sources));
            var document = PdfDocument.Open(source, options);
            if (result is null)
                result = document;
            else
                result.AppendPages(document);
        }
        (result ?? throw new ArgumentException("At least one source is required.", nameof(sources))).Save(destination);
    }

    /// <summary>Merges the PDF files read asynchronously from <paramref name="sources"/> and writes the result to
    /// <paramref name="destination"/>. The streams are not closed.</summary>
    /// <param name="sources">One or more readable streams, each positioned at the start of a PDF file.</param>
    /// <param name="destination">A writable stream for the merged file.</param>
    /// <param name="options">Reading limits applied to every source, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <param name="cancellationToken">Cancels reading the sources and writing the result.</param>
    /// <returns>A task that completes when the merged file is written.</returns>
    /// <exception cref="ArgumentException"><paramref name="sources"/> is empty or holds a null stream.</exception>
    /// <exception cref="PdfException">A source cannot be read; the specific type tells why.</exception>
    public static async ValueTask MergeAsync(IEnumerable<Stream> sources, Stream destination, PdfReadOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(destination);
        PdfDocument? result = null;
        foreach (var source in sources)
        {
            if (source is null)
                throw new ArgumentException("A source stream is null.", nameof(sources));
            var document = await PdfDocument.OpenAsync(source, options, cancellationToken).ConfigureAwait(false);
            if (result is null)
                result = document;
            else
                result.AppendPages(document);
        }
        await (result ?? throw new ArgumentException("At least one source is required.", nameof(sources)))
            .SaveAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Merges the given PDF files and returns the merged file.</summary>
    /// <param name="sources">One or more complete PDF files.</param>
    /// <param name="options">Reading limits applied to every source, or null for <see cref="PdfReadOptions.Default"/>.</param>
    /// <returns>The merged file's bytes.</returns>
    /// <exception cref="ArgumentException"><paramref name="sources"/> is empty.</exception>
    /// <exception cref="PdfException">A source cannot be read; the specific type tells why.</exception>
    public static byte[] Merge(IEnumerable<ReadOnlyMemory<byte>> sources, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        PdfDocument? result = null;
        foreach (var source in sources)
        {
            var document = PdfDocument.Open(source, options);
            if (result is null)
                result = document;
            else
                result.AppendPages(document);
        }
        return (result ?? throw new ArgumentException("At least one source is required.", nameof(sources))).ToArray();
    }
}
