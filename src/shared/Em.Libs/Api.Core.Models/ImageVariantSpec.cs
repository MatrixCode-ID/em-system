using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Em.Api.Core.Models;

/// <summary>A rectangle in coordinates relative to the original (0 to 1) after its orientation was corrected.</summary>
public sealed class ImageCrop
{
   /// <summary>Left edge, 0 to 1.</summary>
   public double X { get; set; }

   /// <summary>Top edge, 0 to 1.</summary>
   public double Y { get; set; }

   /// <summary>Width, greater than 0 and at most <c>1 - X</c>.</summary>
   public double Width { get; set; } = 1;

   /// <summary>Height, greater than 0 and at most <c>1 - Y</c>.</summary>
   public double Height { get; set; } = 1;
}

/// <summary>
/// How a variant is made from the original. The steps always run in this order: correct the orientation, crop,
/// rotate and flip, resize, strip metadata, encode.
/// </summary>
public sealed class ImageVariantSpec
{
   private static readonly JsonSerializerOptions JsonOptions = new()
   {
      PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
      PropertyNameCaseInsensitive = true,
      DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
   };

   /// <summary>Largest width or height a variant may ask for.</summary>
   public const int MaxSide = 32000;

   /// <summary>Output format.</summary>
   public ImageOutputFormat Format { get; set; } = ImageOutputFormat.Jpeg;

   /// <summary>Quality 1 to 100, used by JPEG and WebP.</summary>
   public int Quality { get; set; } = 85;

   /// <summary>Requested width in pixels; <c>null</c> follows the height or keeps the original size.</summary>
   public int? Width { get; set; }

   /// <summary>Requested height in pixels; <c>null</c> follows the width or keeps the original size.</summary>
   public int? Height { get; set; }

   /// <summary>How the image is fitted into <see cref="Width"/> and <see cref="Height"/>.</summary>
   public ImageFit Fit { get; set; } = ImageFit.Inside;

   /// <summary>Optional crop applied before resizing.</summary>
   public ImageCrop? Crop { get; set; }

   /// <summary>Clockwise rotation in degrees: 0, 90, 180 or 270.</summary>
   public int Rotate { get; set; }

   /// <summary>Mirrors the image left to right.</summary>
   public bool FlipHorizontal { get; set; }

   /// <summary>Mirrors the image top to bottom.</summary>
   public bool FlipVertical { get; set; }

   /// <summary>Removes EXIF, IPTC, XMP and comments from the result. The colour profile is kept.</summary>
   public bool StripMetadata { get; set; } = true;

   /// <summary>Checks the specification.</summary>
   /// <returns><c>null</c> when valid, otherwise a message that says what is wrong.</returns>
   public string? Validate()
   {
      if (!Enum.IsDefined(Format)) return "The variant format must be JPEG, PNG or WebP.";
      if (!Enum.IsDefined(Fit)) return "The variant fit must be Inside, Cover or Exact.";
      if (Quality is < 1 or > 100) return "The variant quality must be between 1 and 100.";
      if (Width is < 1 or > MaxSide) return $"The variant width must be between 1 and {MaxSide} pixels.";
      if (Height is < 1 or > MaxSide) return $"The variant height must be between 1 and {MaxSide} pixels.";
      if (Fit is ImageFit.Cover or ImageFit.Exact && (Width is null || Height is null))
         return "A variant with fit Cover or Exact needs both a width and a height.";
      if (Rotate is not (0 or 90 or 180 or 270)) return "The variant rotation must be 0, 90, 180 or 270 degrees.";
      if (Crop is { } c)
      {
         if (!IsUnit(c.X) || !IsUnit(c.Y) || !IsUnit(c.Width) || !IsUnit(c.Height) || c.Width <= 0 || c.Height <= 0)
            return "The variant crop must use values between 0 and 1 with a width and height greater than 0.";
         if (c.X + c.Width > 1.0000001 || c.Y + c.Height > 1.0000001)
            return "The variant crop must stay inside the image.";
      }
      return null;
   }

   /// <summary>Serializes the specification for storage.</summary>
   public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

   /// <summary>Reads a stored specification; an empty or unreadable text gives the default specification.</summary>
   /// <param name="json">Stored JSON.</param>
   public static ImageVariantSpec FromJson(string? json)
   {
      if (string.IsNullOrWhiteSpace(json)) return new ImageVariantSpec();
      try { return JsonSerializer.Deserialize<ImageVariantSpec>(json, JsonOptions) ?? new ImageVariantSpec(); }
      catch (JsonException) { return new ImageVariantSpec(); }
   }

   /// <summary>Makes an independent copy.</summary>
   public ImageVariantSpec Clone() => FromJson(ToJson());

   /// <summary>Short text for lists, for example <c>JPEG 1600 × auto, inside, q85</c>.</summary>
   public string Describe()
   {
      var text = new StringBuilder(Format switch { ImageOutputFormat.Jpeg => "JPEG", ImageOutputFormat.Png => "PNG", _ => "WebP" });
      if (Width is not null || Height is not null)
      {
         text.Append(' ').Append(Width?.ToString(CultureInfo.InvariantCulture) ?? "auto").Append(" × ")
            .Append(Height?.ToString(CultureInfo.InvariantCulture) ?? "auto").Append(", ").Append(Fit.ToString().ToLowerInvariant());
      }
      else text.Append(" original size");
      if (Format != ImageOutputFormat.Png) text.Append(", q").Append(Quality.ToString(CultureInfo.InvariantCulture));
      if (Crop is not null) text.Append(", crop");
      if (Rotate != 0) text.Append(", rotate ").Append(Rotate.ToString(CultureInfo.InvariantCulture));
      if (FlipHorizontal || FlipVertical) text.Append(", flip");
      return text.ToString();
   }

   private static bool IsUnit(double value) => !double.IsNaN(value) && value >= 0 && value <= 1;
}

/// <summary>Naming rules of Image Storage: variant names, public folders and public file names.</summary>
public static class ImageNames
{
   /// <summary>Name that stands for the original; it cannot be used as a variant name.</summary>
   public const string Original = "original";

   /// <summary>Longest public path (folder, slash and file name).</summary>
   public const int MaxPathLength = 400;

   /// <summary>Longest public folder segment or file name.</summary>
   public const int MaxSegmentLength = 100;

   /// <summary>Checks a variant or profile variant name: 1 to 50 lowercase letters, digits and hyphens, not <c>original</c>.</summary>
   /// <param name="name">Name to check.</param>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public static string? ValidateVariantName(string? name)
   {
      if (string.IsNullOrEmpty(name) || name.Length > 50) return "A variant name has 1 to 50 characters.";
      foreach (var ch in name)
         if (!(ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            return "A variant name may only contain lowercase letters, digits and hyphens.";
      return name == Original ? "The variant name 'original' is reserved." : null;
   }

   /// <summary>Checks a profile name: 1 to 100 lowercase letters, digits and hyphens.</summary>
   /// <param name="name">Name to check.</param>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public static string? ValidateProfileName(string? name)
   {
      if (string.IsNullOrEmpty(name) || name.Length > 100) return "A profile name has 1 to 100 characters.";
      foreach (var ch in name)
         if (!(ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-'))
            return "A profile name may only contain lowercase letters, digits and hyphens.";
      return null;
   }

   /// <summary>
   /// Normalizes a public folder: backslashes become slashes, leading, trailing and repeated slashes are removed and
   /// letters become lowercase. The result is empty for the root.
   /// </summary>
   /// <param name="folder">Folder as typed.</param>
   public static string NormalizeFolder(string? folder)
   {
      if (string.IsNullOrWhiteSpace(folder)) return "";
      var parts = folder.Trim().Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      return string.Join('/', parts).ToLowerInvariant();
   }

   /// <summary>Normalizes a public file name: trimmed and in lowercase.</summary>
   /// <param name="fileName">File name as typed.</param>
   public static string NormalizeFileName(string? fileName) => (fileName ?? "").Trim().ToLowerInvariant();

   /// <summary>Checks one folder segment or a file name of a public path (already normalized).</summary>
   /// <param name="segment">Segment to check.</param>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public static string? ValidateSegment(string? segment)
   {
      if (string.IsNullOrEmpty(segment) || segment.Length > MaxSegmentLength)
         return $"Each part of a public path has 1 to {MaxSegmentLength} characters.";
      foreach (var ch in segment)
         if (!(ch is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_' or '.'))
            return "A public path may only contain lowercase letters, digits, '-', '_' and '.'.";
      if (segment[0] == '.' || segment[^1] == '.') return "A part of a public path cannot start or end with a dot.";
      return null;
   }

   /// <summary>Checks a normalized public folder (empty is the root).</summary>
   /// <param name="folder">Normalized folder.</param>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public static string? ValidateFolder(string folder)
   {
      if (folder.Length == 0) return null;
      foreach (var segment in folder.Split('/'))
         if (ValidateSegment(segment) is { } error) return error;
      return folder.Length > MaxPathLength ? $"A public path has at most {MaxPathLength} characters." : null;
   }

   /// <summary>
   /// Checks a normalized public folder and file name together: the segment rules, the total length, the reserved
   /// names at the root and that the extension matches <paramref name="mime"/>.
   /// </summary>
   /// <param name="folder">Normalized folder (empty is the root).</param>
   /// <param name="fileName">Normalized file name.</param>
   /// <param name="mime">Media type of the file the link serves.</param>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public static string? ValidateLink(string folder, string fileName, string mime)
   {
      if (ValidateFolder(folder) is { } folderError) return folderError;
      if (ValidateSegment(fileName) is { } nameError) return nameError;
      if (CombinePath(folder, fileName).Length > MaxPathLength) return $"A public path has at most {MaxPathLength} characters.";
      if (folder.Length == 0 && IsReservedRootName(fileName)) return $"The file name '{fileName}' is reserved.";
      var allowed = ExtensionsOf(mime);
      var dot = fileName.LastIndexOf('.');
      var extension = dot < 0 ? "" : fileName[dot..];
      if (allowed.Length == 0 || !allowed.Contains(extension))
         return allowed.Length == 0
            ? "This file type cannot have a public link."
            : $"The file name must end with {string.Join(" or ", allowed)} to match the file format.";
      return null;
   }

   /// <summary>Whether a file name is reserved at the root of the public path: <c>sitemap.xml</c>, <c>sitemap-&lt;n&gt;.xml</c> and <c>robots.txt</c>.</summary>
   /// <param name="fileName">Normalized file name.</param>
   public static bool IsReservedRootName(string fileName) => fileName is "sitemap.xml" or "robots.txt"
      || (fileName.StartsWith("sitemap-", StringComparison.Ordinal) && fileName.EndsWith(".xml", StringComparison.Ordinal));

   /// <summary>Joins a public folder and a file name.</summary>
   /// <param name="folder">Normalized folder (empty is the root).</param>
   /// <param name="fileName">Normalized file name.</param>
   public static string CombinePath(string folder, string fileName) => folder.Length == 0 ? fileName : folder + "/" + fileName;

   /// <summary>Media type of an original format.</summary>
   /// <param name="format">Format of the original.</param>
   public static string MimeOf(ImageFormat format) => format switch
   {
      ImageFormat.Jpeg => "image/jpeg",
      ImageFormat.Png => "image/png",
      ImageFormat.WebP => "image/webp",
      ImageFormat.Tiff => "image/tiff",
      ImageFormat.Bmp => "image/bmp",
      ImageFormat.Gif => "image/gif",
      ImageFormat.Heic => "image/heic",
      ImageFormat.Psd => "image/vnd.adobe.photoshop",
      ImageFormat.Svg => "image/svg+xml",
      _ => "application/octet-stream"
   };

   /// <summary>Media type of a variant format.</summary>
   /// <param name="format">Output format.</param>
   public static string MimeOf(ImageOutputFormat format) => format switch
   {
      ImageOutputFormat.Jpeg => "image/jpeg",
      ImageOutputFormat.Png => "image/png",
      ImageOutputFormat.WebP => "image/webp",
      _ => "application/octet-stream"
   };

   /// <summary>File extensions (with the dot, preferred first) a public file name may use for a media type.</summary>
   /// <param name="mime">Media type.</param>
   public static string[] ExtensionsOf(string? mime) => mime switch
   {
      "image/jpeg" => [".jpg", ".jpeg"],
      "image/png" => [".png"],
      "image/webp" => [".webp"],
      "image/tiff" => [".tif", ".tiff"],
      "image/bmp" => [".bmp"],
      "image/gif" => [".gif"],
      "image/heic" => [".heic", ".heif"],
      "image/vnd.adobe.photoshop" => [".psd"],
      "image/svg+xml" => [".svg"],
      _ => []
   };

   /// <summary>Turns a display name into a public file name part: lowercase letters, digits and hyphens.</summary>
   /// <param name="name">Display name; a file extension at the end is dropped.</param>
   public static string Slug(string? name)
   {
      var text = (name ?? "").Trim();
      var dot = text.LastIndexOf('.');
      if (dot > 0 && text.Length - dot <= 6) text = text[..dot];
      var builder = new StringBuilder(text.Length);
      foreach (var ch in text.Normalize(NormalizationForm.FormD))
      {
         if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
         var lower = char.ToLowerInvariant(ch);
         if (lower is >= 'a' and <= 'z' or >= '0' and <= '9') builder.Append(lower);
         else if (builder.Length > 0 && builder[^1] != '-') builder.Append('-');
      }
      var slug = builder.ToString().Trim('-');
      if (slug.Length > 80) slug = slug[..80].Trim('-');
      return slug.Length == 0 ? "image" : slug;
   }

   /// <summary>Suggested public file name: <c>&lt;image-name&gt;-&lt;variant&gt;.&lt;ext&gt;</c>, without the variant part for the original.</summary>
   /// <param name="imageName">Display name of the image.</param>
   /// <param name="variantName">Variant name, or <c>null</c> for the original.</param>
   /// <param name="mime">Media type of the file.</param>
   public static string SuggestFileName(string? imageName, string? variantName, string? mime)
   {
      var extensions = ExtensionsOf(mime);
      var stem = Slug(imageName);
      if (!string.IsNullOrEmpty(variantName) && variantName != Original) stem += "-" + variantName;
      return stem + (extensions.Length == 0 ? "" : extensions[0]);
   }

   /// <summary>Normalizes a tag: trimmed, single spaces, lowercase.</summary>
   /// <param name="tag">Tag as typed.</param>
   public static string NormalizeTag(string? tag) =>
      string.Join(' ', (tag ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
}
