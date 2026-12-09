using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Em.Api.Core.Models;

/// <summary>File format of an uploaded original, detected from the file content.</summary>
public enum ImageFormat
{
   /// <summary>JPEG.</summary>
   Jpeg = 1,

   /// <summary>PNG.</summary>
   Png = 2,

   /// <summary>WebP.</summary>
   WebP = 3,

   /// <summary>TIFF.</summary>
   Tiff = 4,

   /// <summary>Windows bitmap.</summary>
   Bmp = 5,

   /// <summary>GIF; only the first frame is used for variants.</summary>
   Gif = 6,

   /// <summary>HEIC or HEIF.</summary>
   Heic = 7,

   /// <summary>Photoshop document; the flattened composite is used for variants.</summary>
   Psd = 8,

   /// <summary>SVG, stored as uploaded and rasterized for variants.</summary>
   Svg = 9
}

/// <summary>File format a variant is written in.</summary>
public enum ImageOutputFormat
{
   /// <summary>JPEG.</summary>
   Jpeg = 1,

   /// <summary>PNG.</summary>
   Png = 2,

   /// <summary>WebP.</summary>
   WebP = 3
}

/// <summary>How a variant is fitted into its requested width and height.</summary>
public enum ImageFit
{
   /// <summary>Fits inside the box, keeps the aspect ratio and never enlarges.</summary>
   Inside = 0,

   /// <summary>Fills the box and cuts off what does not fit, keeping the focus point of the image in view.</summary>
   Cover = 1,

   /// <summary>Resizes to exactly the requested size, ignoring the aspect ratio.</summary>
   Exact = 2
}

/// <summary>State of an image.</summary>
public enum ImageState
{
   /// <summary>The image is listed and its public links are served.</summary>
   Active = 0,

   /// <summary>The image is deleted: hidden from lists and public links until it is restored or purged.</summary>
   Deleted = -1
}

/// <summary>State of a variant.</summary>
public enum ImageVariantState
{
   /// <summary>Waiting to be generated for the first time.</summary>
   Pending = 0,

   /// <summary>Being generated.</summary>
   Processing = 1,

   /// <summary>Generated; the result matches the specification.</summary>
   Ready = 2,

   /// <summary>Generation failed after the configured number of attempts.</summary>
   Failed = 3,

   /// <summary>Waiting to be generated again; the previous result stays available until the new one is written.</summary>
   Outdated = 4
}

/// <summary>Where the specification of a variant comes from.</summary>
public enum ImageVariantSource
{
   /// <summary>Defined on the image itself.</summary>
   Manual = 0,

   /// <summary>Copied from the profile of the image and kept in step with it.</summary>
   Profile = 1
}

/// <summary>State of an image profile.</summary>
public enum ImageProfileState
{
   /// <summary>The profile can be chosen for new images.</summary>
   Active = 0,

   /// <summary>The profile is kept for its images but cannot be chosen for new ones.</summary>
   Inactive = -1
}

/// <summary>State of a public link.</summary>
public enum ImageLinkState
{
   /// <summary>The link is served.</summary>
   Active = 0,

   /// <summary>The link keeps its path but answers 404.</summary>
   Disabled = -1
}

/// <summary>Row of table <c>ta_ImageProfile</c>: a named set of variants applied to new images.</summary>
[Table("ta_ImageProfile")]
public class ta_ImageProfile
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageProfileId { get; set; } = "";

   /// <summary>Unique name in lowercase.</summary>
   public string cImageProfileName { get; set; } = "";

   /// <summary>State, see <see cref="ImageProfileState"/>.</summary>
   public int cImageProfileState { get; set; }

   /// <summary>Optional description.</summary>
   public string? cImageProfileNote { get; set; }

   /// <summary>Whether the profile was first created from a declaration in application code.</summary>
   public bool cImageProfileDeclared { get; set; }

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_ImageProfileVariant</c>: one variant of a profile.</summary>
[Table("ta_ImageProfileVariant")]
public class ta_ImageProfileVariant
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageProfileVariantId { get; set; } = "";

   /// <summary>Key of the related <c>ta_ImageProfile</c> row.</summary>
   public string cImageProfileId { get; set; } = "";

   /// <summary>Variant name, unique per profile.</summary>
   public string cImageProfileVariantName { get; set; } = "";

   /// <summary>Display order.</summary>
   public int cImageProfileVariantOrder { get; set; } = -1;

   /// <summary>Specification as JSON, see <see cref="ImageVariantSpec"/>.</summary>
   public string cImageProfileVariantSpec { get; set; } = "";

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_ImageFolder</c>: a management folder inside one application's collection.</summary>
[Table("ta_ImageFolder")]
public class ta_ImageFolder
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageFolderId { get; set; } = "";

   /// <summary>Application (collection) the folder belongs to.</summary>
   public string cImageFolderOwner { get; set; } = "";

   /// <summary>Key of the parent folder; <c>null</c> directly under the application.</summary>
   public string? cImageFolderParentId { get; set; }

   /// <summary>Name, unique per application and parent.</summary>
   public string cImageFolderName { get; set; } = "";

   /// <summary>Display order.</summary>
   public int cImageFolderOrder { get; set; } = -1;

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_Image</c>: an image with its immutable original.</summary>
[Table("ta_Image")]
public class ta_Image
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageId { get; set; } = "";

   /// <summary>Display name.</summary>
   public string cImageName { get; set; } = "";

   /// <summary>State, see <see cref="ImageState"/>.</summary>
   public int cImageState { get; set; }

   /// <summary>Application (collection) that manages the image; free text.</summary>
   public string cImageOwner { get; set; } = "";

   /// <summary>Key of the management folder; <c>null</c> when unfiled.</summary>
   public string? cImageFolderId { get; set; }

   /// <summary>Key of the profile the image was created with.</summary>
   public string? cImageProfileId { get; set; }

   /// <summary>Alternative text or caption.</summary>
   public string? cImageAlt { get; set; }

   /// <summary>Horizontal focus point, 0 (left) to 1 (right).</summary>
   public double cImageFocusX { get; set; } = 0.5;

   /// <summary>Vertical focus point, 0 (top) to 1 (bottom).</summary>
   public double cImageFocusY { get; set; } = 0.5;

   /// <summary>File name of the uploaded original.</summary>
   public string cImageFileName { get; set; } = "";

   /// <summary>Media type of the original.</summary>
   public string cImageMime { get; set; } = "";

   /// <summary>Format of the original, see <see cref="ImageFormat"/>.</summary>
   public int cImageFormat { get; set; }

   /// <summary>Width of the original in pixels.</summary>
   public int cImageWidth { get; set; }

   /// <summary>Height of the original in pixels.</summary>
   public int cImageHeight { get; set; }

   /// <summary>Size of the original in bytes.</summary>
   public long cImageBytes { get; set; }

   /// <summary>Object version of the stored original.</summary>
   public int cImageVersion { get; set; } = 1;

   /// <summary>Warning found when the original was inspected, for example an SVG with active content.</summary>
   public string? cImageWarning { get; set; }

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_ImageVariant</c>: a derived file of an image.</summary>
[Table("ta_ImageVariant")]
public class ta_ImageVariant
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageVariantId { get; set; } = "";

   /// <summary>Key of the related <c>ta_Image</c> row.</summary>
   public string cImageId { get; set; } = "";

   /// <summary>Variant name, unique per image.</summary>
   public string cImageVariantName { get; set; } = "";

   /// <summary>State, see <see cref="ImageVariantState"/>.</summary>
   public int cImageVariantState { get; set; }

   /// <summary>Source, see <see cref="ImageVariantSource"/>.</summary>
   public int cImageVariantSource { get; set; }

   /// <summary>Specification as JSON, see <see cref="ImageVariantSpec"/>.</summary>
   public string cImageVariantSpec { get; set; } = "";

   /// <summary>Message of the last failed attempt.</summary>
   public string? cImageVariantError { get; set; }

   /// <summary>Attempts made for the current specification.</summary>
   public int cImageVariantAttempts { get; set; }

   /// <summary>Media type of the last result.</summary>
   public string? cImageVariantMime { get; set; }

   /// <summary>Width of the last result in pixels.</summary>
   public int? cImageVariantWidth { get; set; }

   /// <summary>Height of the last result in pixels.</summary>
   public int? cImageVariantHeight { get; set; }

   /// <summary>Size of the last result in bytes.</summary>
   public long? cImageVariantBytes { get; set; }

   /// <summary>Object version of the last result; <c>null</c> until the first run succeeds.</summary>
   public int? cImageVariantVersion { get; set; }

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_ImageTag</c>: a tag name.</summary>
[Table("ta_ImageTag")]
public class ta_ImageTag
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageTagId { get; set; } = "";

   /// <summary>Unique name in lowercase.</summary>
   public string cImageTagName { get; set; } = "";

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>Row of table <c>ta_ImageTagLink</c>: a tag attached to an image.</summary>
[Table("ta_ImageTagLink")]
public class ta_ImageTagLink
{
   /// <summary>Key of the related <c>ta_Image</c> row.</summary>
   public string cImageId { get; set; } = "";

   /// <summary>Key of the related <c>ta_ImageTag</c> row.</summary>
   public string cImageTagId { get; set; } = "";

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }
}

/// <summary>Row of table <c>ta_ImageLink</c>: the public address of the original or of one variant.</summary>
[Table("ta_ImageLink")]
public class ta_ImageLink
{
   /// <summary>Primary key (ULID).</summary>
   [Key] public string cImageLinkId { get; set; } = "";

   /// <summary>Key of the related <c>ta_Image</c> row.</summary>
   public string cImageId { get; set; } = "";

   /// <summary>Key of the related <c>ta_ImageVariant</c> row; <c>null</c> when the link serves the original.</summary>
   public string? cImageVariantId { get; set; }

   /// <summary>State, see <see cref="ImageLinkState"/>.</summary>
   public int cImageLinkState { get; set; }

   /// <summary>Public folder without leading or trailing slash; empty for the root.</summary>
   public string cImageLinkFolder { get; set; } = "";

   /// <summary>Public file name with its extension.</summary>
   public string cImageLinkFileName { get; set; } = "";

   /// <summary>Folder and file name joined with a slash; unique.</summary>
   public string cImageLinkPath { get; set; } = "";

   /// <summary>Last update time.</summary>
   public DateTime ustamp { get; set; }

   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }

   /// <summary>Additional data as JSON.</summary>
   public string? json_object { get; set; }
}

/// <summary>An image with display values and counters.</summary>
[Table("vi_Image")]
public class vi_Image : ta_Image
{
   /// <summary>Name of the management folder.</summary>
   public string? cvImageFolderName { get; set; }

   /// <summary>Name of the profile.</summary>
   public string? cvImageProfileName { get; set; }

   /// <summary>Number of variants.</summary>
   public int ccImageVariantCount { get; set; }

   /// <summary>Number of failed variants.</summary>
   public int ccImageVariantProblemCount { get; set; }

   /// <summary>Number of variants waiting to be generated.</summary>
   public int ccImageVariantWaitingCount { get; set; }

   /// <summary>Number of public links of the image.</summary>
   public int ccImageLinkCount { get; set; }
}

/// <summary>A variant with values of its image and its public link.</summary>
[Table("vi_ImageVariant")]
public class vi_ImageVariant : ta_ImageVariant
{
   /// <summary>Display name of the image.</summary>
   public string cvImageName { get; set; } = "";

   /// <summary>Application of the image.</summary>
   public string cvImageOwner { get; set; } = "";

   /// <summary>State of the image, see <see cref="ImageState"/>.</summary>
   public int cvImageState { get; set; }

   /// <summary>Path of the public link of the variant, when it has one.</summary>
   public string? cvImageLinkPath { get; set; }
}
