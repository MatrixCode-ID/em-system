using System.IO;
using System.Text;
using Em.Controls.Write.Model;

namespace Em.Controls.Write.IO;

public static partial class WriteFiles
{
    /// <summary>
    /// Reads Rich Text Format. Text, paragraphs, fonts, sizes, colors, highlight, bold, italic, underline, strike,
    /// super- and subscript, alignment, indents, spacing, bullet and numbered lists, simple tables (including horizontal
    /// and vertical merges and cell fills), PNG and JPEG pictures, page number fields, headers, footers and page settings
    /// are read; styles become direct formatting. Other content is skipped and listed in the warnings. Content that does
    /// not start with <c>{\rtf</c> is read as plain text, one paragraph per line.
    /// </summary>
    /// <param name="rtf">The RTF text. Characters above 127 that are not escaped are read as Latin-1 bytes.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The document and any warnings.</returns>
    public static WriteOpenResult ReadRtf(string rtf, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(rtf);
        return RtfReader.Read(rtf, cancellation);
    }

    /// <summary>Opens an RTF file. See <see cref="ReadRtf(string, CancellationToken)"/> for what is read.</summary>
    /// <param name="source">The stream to read; it is not closed.</param>
    /// <param name="cancellation">Cancels the read.</param>
    /// <returns>The document and any warnings.</returns>
    public static WriteOpenResult OpenRtf(Stream source, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var reader = new StreamReader(source, Encoding.Latin1, detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        return RtfReader.Read(reader.ReadToEnd(), cancellation);
    }

    /// <summary>
    /// Returns a document as Rich Text Format text. Styles are written as direct formatting, lists as RTF list tables,
    /// and only PNG and JPEG pictures are kept. Content preserved from DOCX files that has no RTF form is left out.
    /// The text contains ASCII characters only.
    /// </summary>
    /// <param name="document">The document to write.</param>
    /// <param name="cancellation">Cancels the write.</param>
    /// <returns>The RTF text.</returns>
    public static string WriteRtf(WriteDocument document, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        return RtfWriter.Write(document, cancellation);
    }

    /// <summary>Saves a document as an RTF file. See <see cref="WriteRtf(WriteDocument, CancellationToken)"/>.</summary>
    /// <param name="document">The document to write.</param>
    /// <param name="target">The stream to write to; it is flushed but not closed.</param>
    /// <param name="cancellation">Cancels the write.</param>
    public static void SaveRtf(WriteDocument document, Stream target, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        byte[] bytes = Encoding.ASCII.GetBytes(WriteRtf(document, cancellation));
        target.Write(bytes);
        target.Flush();
    }
}
