using System.Globalization;
using System.Text;
using System.Xml;
using Em.Api.Core.Models;
using Em.Shared;

namespace Em.Api.Core.ImageStorage;

/// <summary>What <see cref="ImageInspector"/> found in an uploaded file.</summary>
/// <param name="Format">Format detected from the content.</param>
/// <param name="Mime">Media type of the format.</param>
/// <param name="Width">Width in pixels after the orientation is corrected.</param>
/// <param name="Height">Height in pixels after the orientation is corrected.</param>
/// <param name="Warning">Warning to show with the image, or <c>null</c>.</param>
internal sealed record ImageInspection(ImageFormat Format, string Mime, int Width, int Height, string? Warning);

/// <summary>
/// Decides what an uploaded file is from its content, never from its name: detects the format, refuses anything
/// outside the accepted list with 415, reads the dimensions without decoding the pixels and scans SVG files for
/// active or external content.
/// </summary>
internal static class ImageInspector
{
   private const string Unsupported =
      "This file is not an accepted image. Accepted formats: TIFF, JPEG, PNG, WebP, BMP, GIF, HEIC/HEIF, PSD and SVG.";
   private static readonly string[] HeicBrands = ["heic", "heix", "hevc", "hevx", "heim", "heis", "hevm", "hevs"];

   /// <summary>Inspects a seekable stream; the position is restored to the start.</summary>
   /// <exception cref="ActionException">415 when the content is not an accepted image, 400 when it cannot be read.</exception>
   public static ImageInspection Inspect(Stream content) {
      ArgumentNullException.ThrowIfNull(content);
      if (!content.CanSeek) throw new ArgumentException("The stream must be seekable.", nameof(content));
      content.Position = 0;
      var head = new byte[64];
      var read = content.ReadAtLeast(head, head.Length, false);
      content.Position = 0;
      var format = Detect(head.AsSpan(0, read));
      if (format is null) {
         var svg = InspectSvg(content) ?? throw new ActionException(Unsupported, 415);
         content.Position = 0;
         return svg;
      }
      (int Width, int Height) size;
      try { size = ImageProcessor.ReadSize(content, format.Value); }
      catch (Exception ex) when (ImageProcessor.IsImageError(ex)) {
         throw new ActionException("The image could not be read. The file may be damaged.", 400);
      }
      finally { content.Position = 0; }
      if (size.Width <= 0 || size.Height <= 0) throw new ActionException("The image could not be read. The file may be damaged.", 400);
      return new ImageInspection(format.Value, ImageNames.MimeOf(format.Value), size.Width, size.Height, null);
   }

   /// <summary>Detects a raster format from the first bytes; <c>null</c> when none matches.</summary>
   internal static ImageFormat? Detect(ReadOnlySpan<byte> head) {
      if (head.Length >= 3 && head[0] == 0xFF && head[1] == 0xD8 && head[2] == 0xFF) return ImageFormat.Jpeg;
      if (head.Length >= 8 && head[..8].SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return ImageFormat.Png;
      if (head.Length >= 6 && (head[..6].SequenceEqual("GIF87a"u8) || head[..6].SequenceEqual("GIF89a"u8))) return ImageFormat.Gif;
      if (head.Length >= 12 && head[..4].SequenceEqual("RIFF"u8) && head.Slice(8, 4).SequenceEqual("WEBP"u8)) return ImageFormat.WebP;
      if (head.Length >= 4 && (head[..4].SequenceEqual<byte>([0x49, 0x49, 0x2A, 0x00]) || head[..4].SequenceEqual<byte>([0x4D, 0x4D, 0x00, 0x2A])
                               || head[..4].SequenceEqual<byte>([0x49, 0x49, 0x2B, 0x00]) || head[..4].SequenceEqual<byte>([0x4D, 0x4D, 0x00, 0x2B])))
         return ImageFormat.Tiff;
      if (head.Length >= 6 && head[..4].SequenceEqual("8BPS"u8) && head[4] == 0 && head[5] is 1 or 2) return ImageFormat.Psd;
      if (head.Length >= 18 && head[0] == (byte)'B' && head[1] == (byte)'M' && head[14] is 12 or 40 or 52 or 56 or 64 or 108 or 124
          && head[15] == 0 && head[16] == 0 && head[17] == 0) return ImageFormat.Bmp;
      if (head.Length >= 12 && head.Slice(4, 4).SequenceEqual("ftyp"u8)) {
         var major = Encoding.ASCII.GetString(head.Slice(8, 4));
         if (HeicBrands.Contains(major)) return ImageFormat.Heic;
         if (major is "mif1" or "msf1" or "heif") {
            // A generic HEIF container: accepted only when a compatible brand says the pictures are HEVC coded.
            for (var offset = 16; offset + 4 <= head.Length; offset += 4)
               if (HeicBrands.Contains(Encoding.ASCII.GetString(head.Slice(offset, 4)))) return ImageFormat.Heic;
         }
      }
      return null;
   }

   /// <summary>
   /// Reads the stream as XML with DTD processing and external resolution turned off. Returns <c>null</c> when the
   /// document is not an SVG.
   /// </summary>
   internal static ImageInspection? InspectSvg(Stream content) {
      content.Position = 0;
      var settings = new XmlReaderSettings {
         DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = true,
         MaxCharactersInDocument = 256L * 1024 * 1024, MaxCharactersFromEntities = 0, CloseInput = false
      };
      var findings = new SortedSet<string>(StringComparer.Ordinal);
      double? width = null, height = null;
      var isSvg = false;
      try {
         using var reader = XmlReader.Create(content, settings);
         while (reader.Read()) {
            switch (reader.NodeType) {
               case XmlNodeType.DocumentType:
                  if (!string.IsNullOrWhiteSpace(reader.Value)) findings.Add("a document type with its own declarations");
                  break;
               case XmlNodeType.Element:
                  if (!isSvg) {
                     if (reader.LocalName != "svg") return null;
                     isSvg = true;
                     (width, height) = SvgSize(reader);
                  }
                  var element = reader.LocalName;
                  if (element.Equals("script", StringComparison.OrdinalIgnoreCase)) findings.Add("a script element");
                  if (element.Equals("foreignObject", StringComparison.OrdinalIgnoreCase)) findings.Add("a foreignObject element");
                  var isStyle = element.Equals("style", StringComparison.OrdinalIgnoreCase);
                  if (reader.HasAttributes) {
                     while (reader.MoveToNextAttribute()) {
                        var name = reader.LocalName;
                        var value = reader.Value;
                        if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase) && name.Length > 2) findings.Add("event attributes");
                        if (name.Equals("href", StringComparison.OrdinalIgnoreCase) && IsExternal(value)) findings.Add("links to outside the file");
                        if (HasExternalUrl(value)) findings.Add("references to outside the file");
                     }
                     reader.MoveToElement();
                  }
                  if (isStyle && !reader.IsEmptyElement) {
                     var css = reader.ReadElementContentAsString();
                     if (HasExternalUrl(css) || css.Contains("@import", StringComparison.OrdinalIgnoreCase)) findings.Add("references to outside the file");
                     // ReadElementContentAsString moved to the next node; handle it without another Read.
                     if (reader.NodeType == XmlNodeType.Element) continue;
                  }
                  break;
            }
         }
      }
      catch (XmlException) {
         if (!isSvg) return null;
         findings.Add("content that could not be checked completely");
      }
      if (!isSvg) return null;
      if (HasInternalSubset(content)) findings.Add("a document type with its own declarations");
      var warning = findings.Count == 0
         ? null
         : "This SVG contains " + string.Join(", ", findings) + ". It is stored as uploaded; open its public link only where that is acceptable.";
      var w = (int)Math.Clamp(Math.Ceiling(width ?? 300), 1, 100000);
      var h = (int)Math.Clamp(Math.Ceiling(height ?? 150), 1, 100000);
      return new ImageInspection(ImageFormat.Svg, ImageNames.MimeOf(ImageFormat.Svg), w, h, warning);
   }

   /// <summary>
   /// Whether the document type carries declarations of its own (<c>&lt;!DOCTYPE svg [ ... ]&gt;</c>). The reader skips the
   /// document type entirely, so the start of the text is looked at directly; a document type must come before the root element.
   /// </summary>
   private static bool HasInternalSubset(Stream content) {
      content.Position = 0;
      var buffer = new byte[64 * 1024];
      var read = content.ReadAtLeast(buffer, buffer.Length, false);
      // UTF-16 text has a zero byte next to each ASCII character; dropping them makes one search fit both encodings.
      var text = Encoding.Latin1.GetString(buffer, 0, read).Replace(" ", "");
      var at = text.IndexOf("<!DOCTYPE", StringComparison.OrdinalIgnoreCase);
      if (at < 0) return false;
      var end = text.IndexOfAny(['[', '>'], at);
      return end < 0 || text[end] == '[';
   }

   private static (double? Width, double? Height) SvgSize(XmlReader reader) {
      var width = Length(reader.GetAttribute("width"));
      var height = Length(reader.GetAttribute("height"));
      if (width is null || height is null) {
         var box = (reader.GetAttribute("viewBox") ?? "").Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
         if (box.Length == 4 && double.TryParse(box[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var bw)
                             && double.TryParse(box[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var bh) && bw > 0 && bh > 0) {
            if (width is null && height is null) (width, height) = (bw, bh);
            else if (width is null) width = height * bw / bh;
            else height = width * bh / bw;
         }
      }
      return (width, height);
   }

   private static double? Length(string? text) {
      if (string.IsNullOrWhiteSpace(text)) return null;
      text = text.Trim();
      if (text.EndsWith('%')) return null;
      var end = 0;
      while (end < text.Length && (char.IsAsciiDigit(text[end]) || text[end] is '.' or '+' or '-' or 'e' or 'E')) end++;
      if (end > 0 && end < text.Length && text[end - 1] is 'e' or 'E') end--; // "1em": the 'e' belongs to the unit
      if (end <= 0 || !double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0) return null;
      var factor = text[end..].Trim().ToLowerInvariant() switch {
         "" or "px" => 1d, "pt" => 96d / 72, "pc" => 16d, "in" => 96d, "cm" => 96d / 2.54, "mm" => 96d / 25.4, _ => double.NaN
      };
      return double.IsNaN(factor) ? null : value * factor;
   }

   private static bool IsExternal(string? value) {
      var text = (value ?? "").Trim();
      if (text.Length == 0 || text[0] == '#') return false;
      return !text.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase);
   }

   private static bool HasExternalUrl(string? value) {
      if (string.IsNullOrEmpty(value)) return false;
      var index = 0;
      while ((index = value.IndexOf("url(", index, StringComparison.OrdinalIgnoreCase)) >= 0) {
         index += 4;
         var end = value.IndexOf(')', index);
         var target = (end < 0 ? value[index..] : value[index..end]).Trim().Trim('"', '\'').Trim();
         if (IsExternal(target)) return true;
      }
      return false;
   }
}
