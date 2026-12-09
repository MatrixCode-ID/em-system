using Em.Shared;

namespace Em.Api.Core.Models;

/// <summary>
/// Image Storage management for administrators: images with their original and variants, management folders, tags,
/// public links, profiles and settings. Every action requires an administrator; there is no claim.
/// </summary>
/// <remarks>
/// Application modules do not call these actions for their users. They call <c>IImageStore</c> in
/// <c>Em.Api.Core</c> from their own actions after checking their own claims. Files with a public link are also
/// served without identity below <c>/image-store</c>.
/// </remarks>
public interface IImageStorageServices : IServices
{
   /// <summary>
   /// Claim name declared by a server that has Image Storage turned on, written without its module name. Clients
   /// use it to show Image Storage Manager only when the server offers the feature. It grants nothing by itself:
   /// every action of this service requires an administrator.
   /// </summary>
   const string ManagerClaim = "Image Storage Manager Access";

   /// <summary>Counters of the feature and whether its storage is available.</summary>
   Task<ImageStatus> GetMeta_ImageStatus();

   /// <summary>Applications with their management folders and image counts.</summary>
   Task<ImageTree> GetMeta_ImageTree();

   /// <summary>One page of images.</summary>
   /// <param name="owner">Application to list; <c>null</c> lists every application.</param>
   /// <param name="folderId">Management folder to list; <c>null</c> does not filter by folder.</param>
   /// <param name="unfiled">Lists only images without a folder.</param>
   /// <param name="deleted">Lists deleted images instead of active ones.</param>
   /// <param name="search">Text looked for in the name, file name and alternative text.</param>
   /// <param name="tag">Tag the images must carry.</param>
   /// <param name="page">Page number, starting at 1.</param>
   /// <param name="pageSize">Rows per page, 1 to 200.</param>
   Task<ImagePage> GetMeta_Images(string? owner, string? folderId, bool unfiled, bool deleted, string? search, string? tag, int page, int pageSize);

   /// <summary>An image with its tags, variants and public links; 404 when it does not exist.</summary>
   Task<ImageInfo> GetMeta_Image(string imageId);

   /// <summary>
   /// Stores a new image. The format is detected from the content; a file outside the accepted formats answers 415.
   /// Variants of the chosen profile are queued and generated in the background.
   /// </summary>
   Task<ImageInfo> PostGetMeta_ImageUpload(ImageUploadRequest request, Stream content);

   /// <summary>Changes the name, alternative text, focus point, application, folder and tags of an image.</summary>
   Task<ImageInfo> PostGetMeta_ImageSave(ImageSave request);

   /// <summary>Moves images to a management folder of their application, or out of any folder.</summary>
   Task PostMeta_ImagesMove(ImageBatchRequest request);

   /// <summary>Adds and removes tags on several images.</summary>
   Task PostMeta_ImagesTag(ImageBatchRequest request);

   /// <summary>Deletes images: they leave the lists and their public links answer 404 until restored.</summary>
   Task PostMeta_ImagesDelete(ImageBatchRequest request);

   /// <summary>Restores deleted images.</summary>
   Task PostMeta_ImagesRestore(ImageBatchRequest request);

   /// <summary>Permanently deletes images that were deleted before, with their files, variants and public links.</summary>
   Task PostMeta_ImagesPurge(ImageBatchRequest request);

   /// <summary>Creates or renames a management folder, or moves it to another parent of the same application.</summary>
   Task<ImageFolderInfo> PostGetMeta_ImageFolderSave(ImageFolderSave request);

   /// <summary>Deletes a management folder that holds no images and no folders (409 otherwise).</summary>
   Task PostMeta_ImageFolderDelete(string folderId);

   /// <summary>Tags in use, with the number of active images that carry them.</summary>
   Task<ImageTagInfo[]> GetMeta_ImageTags();

   /// <summary>
   /// Creates (<see cref="ImageVariantSave.Id"/> is <c>null</c>) or changes a variant and queues it. Changing a
   /// variant that came from a profile makes it a manual variant.
   /// </summary>
   Task<ImageVariantInfo> PostGetMeta_ImageVariantSave(ImageVariantSave request);

   /// <summary>Queues a variant to be generated again with its current specification.</summary>
   Task<ImageVariantInfo> PostGetMeta_ImageVariantRegenerate(string variantId);

   /// <summary>Deletes a variant with its file and its public link.</summary>
   Task PostMeta_ImageVariantDelete(string variantId);

   /// <summary>Content of the original, or of a variant.</summary>
   /// <param name="imageId">Image.</param>
   /// <param name="variant">Variant name; <c>null</c> or <c>original</c> for the original.</param>
   /// <param name="asPng">Converts the content to PNG, for clients that cannot decode the stored format.</param>
   Task<Stream> GetMeta_ImageDownload(string imageId, string? variant, bool asPng);

   /// <summary>A small PNG preview of the image (at most 256 pixels on its longest side).</summary>
   Task<Stream> GetMeta_ImageThumbnail(string imageId);

   /// <summary>
   /// Sets or changes the public link of the original or of one variant. 400 for a name that breaks the rules,
   /// 409 when the path is taken or collides with a public folder.
   /// </summary>
   Task<ImageLinkInfo> PostGetMeta_ImageLinkSave(ImageLinkSave request);

   /// <summary>Removes public links; the images and variants stay.</summary>
   Task PostMeta_ImageLinksRemove(ImageLinkRemoveRequest request);

   /// <summary>Every public folder, derived from the paths of the links.</summary>
   Task<ImageLinkFolderInfo[]> GetMeta_ImageLinkFolders();

   /// <summary>One page of public links.</summary>
   /// <param name="folder">Public folder to list (empty for the root); ignored when <paramref name="all"/> is set.</param>
   /// <param name="all">Lists the links of every folder.</param>
   /// <param name="search">Text looked for in the path and the image name.</param>
   /// <param name="page">Page number, starting at 1.</param>
   /// <param name="pageSize">Rows per page, 1 to 200.</param>
   Task<ImageLinkPage> GetMeta_ImageLinks(string? folder, bool all, string? search, int page, int pageSize);

   /// <summary>
   /// Renames or moves a public folder by changing the prefix of every link below it in one transaction. 409 when a
   /// resulting path is taken.
   /// </summary>
   /// <returns>Number of links that changed.</returns>
   Task<int> PostGetMeta_ImageLinkFolderMove(ImageLinkFolderMove request);

   /// <summary>Removes every public link in a public folder and below it.</summary>
   /// <returns>Number of links removed.</returns>
   Task<int> PostGetMeta_ImageLinkFolderRemove(string folder);

   /// <summary>Every profile with its variants.</summary>
   Task<ImageProfileInfo[]> GetMeta_ImageProfiles();

   /// <summary>Number of images and variants that would be generated again by saving this profile draft.</summary>
   Task<ImageProfileImpact> PostGetMeta_ImageProfileImpact(ImageProfileSave draft);

   /// <summary>
   /// Creates (<see cref="ImageProfileSave.Id"/> is <c>null</c>) or changes a profile. Variants that came from the
   /// profile follow the change and are generated again in the background.
   /// </summary>
   Task<ImageProfileSaveResult> PostGetMeta_ImageProfileSave(ImageProfileSave request);

   /// <summary>Deletes a profile that no image uses (409 otherwise).</summary>
   Task PostMeta_ImageProfileDelete(string profileId);

   /// <summary>Settings of the feature.</summary>
   Task<ImageSettings> GetMeta_ImageSettings();

   /// <summary>Saves the settings; 409 when <see cref="ImageSettings.Revision"/> is no longer current.</summary>
   Task<ImageSettings> PostGetMeta_ImageSettingsSave(ImageSettings request);
}

/// <summary>Counters of Image Storage.</summary>
/// <param name="StorageAvailable">Whether object storage is turned on and the bucket of the feature exists.</param>
/// <param name="Bucket">Name of the bucket that holds the files.</param>
/// <param name="Images">Active images.</param>
/// <param name="DeletedImages">Deleted images waiting for restore or purge.</param>
/// <param name="OriginalBytes">Bytes of every original, deleted images included.</param>
/// <param name="VariantBytes">Bytes of every generated variant.</param>
/// <param name="VariantsWaiting">Variants waiting to be generated.</param>
/// <param name="VariantsFailed">Variants whose generation failed.</param>
/// <param name="Links">Public links.</param>
/// <param name="Profiles">Profiles.</param>
public sealed record ImageStatus(bool StorageAvailable, string Bucket, int Images, int DeletedImages, long OriginalBytes, long VariantBytes,
   int VariantsWaiting, int VariantsFailed, int Links, int Profiles);

/// <summary>Applications and their management folders.</summary>
/// <param name="TotalImages">Active images of every application.</param>
/// <param name="DeletedImages">Deleted images.</param>
/// <param name="Owners">Applications in alphabetical order.</param>
public sealed record ImageTree(int TotalImages, int DeletedImages, ImageOwnerNode[] Owners);

/// <summary>One application (collection) in the tree.</summary>
/// <param name="Owner">Application label.</param>
/// <param name="ImageCount">Active images of the application.</param>
/// <param name="UnfiledCount">Active images of the application without a folder.</param>
/// <param name="Folders">Every folder of the application, flat; the tree follows <see cref="ImageFolderInfo.ParentId"/>.</param>
public sealed record ImageOwnerNode(string Owner, int ImageCount, int UnfiledCount, ImageFolderInfo[] Folders);

/// <summary>A management folder.</summary>
/// <param name="Id">Folder id.</param>
/// <param name="Owner">Application the folder belongs to.</param>
/// <param name="ParentId">Parent folder; <c>null</c> directly under the application.</param>
/// <param name="Name">Folder name.</param>
/// <param name="Order">Display order.</param>
/// <param name="ImageCount">Active images directly in the folder.</param>
public sealed record ImageFolderInfo(string Id, string Owner, string? ParentId, string Name, int Order, int ImageCount);

/// <summary>Request to create or change a management folder.</summary>
public sealed class ImageFolderSave
{
   /// <summary>Folder to change; <c>null</c> creates one.</summary>
   public string? Id { get; set; }

   /// <summary>Application of a new folder (1 to 100 characters). Ignored when changing.</summary>
   public string Owner { get; set; } = "";

   /// <summary>Parent folder of the same application; <c>null</c> directly under the application.</summary>
   public string? ParentId { get; set; }

   /// <summary>Folder name, 1 to 100 characters, unique in its parent.</summary>
   public string Name { get; set; } = "";
}

/// <summary>A tag with its usage.</summary>
/// <param name="Name">Tag name.</param>
/// <param name="ImageCount">Active images that carry the tag.</param>
public sealed record ImageTagInfo(string Name, int ImageCount);

/// <summary>One row of an image list.</summary>
/// <param name="Id">Image id.</param>
/// <param name="Name">Display name.</param>
/// <param name="Owner">Application.</param>
/// <param name="FolderId">Management folder.</param>
/// <param name="FolderName">Name of the management folder.</param>
/// <param name="ProfileName">Name of the profile.</param>
/// <param name="Alt">Alternative text.</param>
/// <param name="Format">Format of the original.</param>
/// <param name="Mime">Media type of the original.</param>
/// <param name="Width">Width of the original in pixels.</param>
/// <param name="Height">Height of the original in pixels.</param>
/// <param name="Bytes">Size of the original in bytes.</param>
/// <param name="Version">Object version of the original; part of cache keys.</param>
/// <param name="State">State of the image.</param>
/// <param name="VariantCount">Number of variants.</param>
/// <param name="VariantWaitingCount">Variants waiting to be generated.</param>
/// <param name="VariantProblemCount">Variants that failed.</param>
/// <param name="LinkCount">Public links of the image.</param>
/// <param name="Warning">Warning found when the original was inspected.</param>
/// <param name="CreatedAt">Upload time (UTC).</param>
/// <param name="ModifiedAt">Last change (UTC).</param>
public sealed record ImageListItem(string Id, string Name, string Owner, string? FolderId, string? FolderName, string? ProfileName, string? Alt,
   ImageFormat Format, string Mime, int Width, int Height, long Bytes, int Version, ImageState State, int VariantCount,
   int VariantWaitingCount, int VariantProblemCount, int LinkCount, string? Warning, DateTime CreatedAt, DateTime ModifiedAt);

/// <summary>One page of images.</summary>
/// <param name="Items">Rows of the page.</param>
/// <param name="Total">Rows that match the filter.</param>
/// <param name="Page">Page number, starting at 1.</param>
/// <param name="PageSize">Rows per page.</param>
public sealed record ImagePage(ImageListItem[] Items, int Total, int Page, int PageSize);

/// <summary>An image with everything that belongs to it.</summary>
/// <param name="Id">Image id.</param>
/// <param name="Name">Display name.</param>
/// <param name="State">State of the image.</param>
/// <param name="Owner">Application.</param>
/// <param name="FolderId">Management folder.</param>
/// <param name="FolderName">Name of the management folder.</param>
/// <param name="ProfileId">Profile the image was created with.</param>
/// <param name="ProfileName">Name of the profile.</param>
/// <param name="Alt">Alternative text.</param>
/// <param name="FocusX">Horizontal focus point, 0 to 1.</param>
/// <param name="FocusY">Vertical focus point, 0 to 1.</param>
/// <param name="FileName">File name of the uploaded original.</param>
/// <param name="Mime">Media type of the original.</param>
/// <param name="Format">Format of the original.</param>
/// <param name="Width">Width of the original in pixels.</param>
/// <param name="Height">Height of the original in pixels.</param>
/// <param name="Bytes">Size of the original in bytes.</param>
/// <param name="Version">Object version of the original.</param>
/// <param name="Warning">Warning found when the original was inspected.</param>
/// <param name="Tags">Tags in alphabetical order.</param>
/// <param name="Variants">Variants in name order.</param>
/// <param name="OriginalLink">Public link of the original, when it has one.</param>
/// <param name="CreatedAt">Upload time (UTC).</param>
/// <param name="ModifiedAt">Last change (UTC).</param>
public sealed record ImageInfo(string Id, string Name, ImageState State, string Owner, string? FolderId, string? FolderName, string? ProfileId,
   string? ProfileName, string? Alt, double FocusX, double FocusY, string FileName, string Mime, ImageFormat Format, int Width, int Height,
   long Bytes, int Version, string? Warning, string[] Tags, ImageVariantInfo[] Variants, ImageLinkInfo? OriginalLink, DateTime CreatedAt,
   DateTime ModifiedAt);

/// <summary>A variant of an image.</summary>
/// <param name="Id">Variant id.</param>
/// <param name="ImageId">Image id.</param>
/// <param name="Name">Variant name.</param>
/// <param name="State">State of the variant.</param>
/// <param name="Source">Where the specification comes from.</param>
/// <param name="Spec">Specification.</param>
/// <param name="Error">Message of the last failed attempt.</param>
/// <param name="Attempts">Attempts made for the current specification.</param>
/// <param name="Mime">Media type of the last result.</param>
/// <param name="Width">Width of the last result in pixels.</param>
/// <param name="Height">Height of the last result in pixels.</param>
/// <param name="Bytes">Size of the last result in bytes.</param>
/// <param name="Version">Object version of the last result; <c>null</c> until the first run succeeds.</param>
/// <param name="Link">Public link of the variant, when it has one.</param>
/// <param name="ModifiedAt">Last change (UTC).</param>
public sealed record ImageVariantInfo(string Id, string ImageId, string Name, ImageVariantState State, ImageVariantSource Source,
   ImageVariantSpec Spec, string? Error, int Attempts, string? Mime, int? Width, int? Height, long? Bytes, int? Version, ImageLinkInfo? Link,
   DateTime ModifiedAt)
{
   /// <summary>Whether a generated file exists and can be downloaded or served.</summary>
   public bool HasResult => Version is not null && State is ImageVariantState.Ready or ImageVariantState.Outdated or ImageVariantState.Processing;
}

/// <summary>A public link.</summary>
/// <param name="Id">Link id.</param>
/// <param name="ImageId">Image id.</param>
/// <param name="ImageName">Display name of the image.</param>
/// <param name="Owner">Application of the image.</param>
/// <param name="VariantId">Variant the link serves; <c>null</c> for the original.</param>
/// <param name="VariantName">Variant name, or <c>original</c>.</param>
/// <param name="Folder">Public folder; empty for the root.</param>
/// <param name="FileName">Public file name.</param>
/// <param name="Path">Folder and file name.</param>
/// <param name="Url">Full public address, with the version query that refreshes caches.</param>
/// <param name="Mime">Media type of the file.</param>
/// <param name="Width">Width of the file in pixels.</param>
/// <param name="Height">Height of the file in pixels.</param>
/// <param name="Bytes">Size of the file in bytes.</param>
/// <param name="IsServed">Whether the address answers with the file now (the image is active and the file exists).</param>
/// <param name="Status">Short text that says why the file is not served; empty when it is.</param>
/// <param name="CreatedAt">Time the link was created (UTC).</param>
public sealed record ImageLinkInfo(string Id, string ImageId, string ImageName, string Owner, string? VariantId, string VariantName, string Folder,
   string FileName, string Path, string Url, string? Mime, int? Width, int? Height, long? Bytes, bool IsServed, string Status, DateTime CreatedAt);

/// <summary>One page of public links.</summary>
/// <param name="Items">Rows of the page.</param>
/// <param name="Total">Rows that match the filter.</param>
/// <param name="Page">Page number, starting at 1.</param>
/// <param name="PageSize">Rows per page.</param>
public sealed record ImageLinkPage(ImageLinkInfo[] Items, int Total, int Page, int PageSize);

/// <summary>A public folder derived from link paths.</summary>
/// <param name="Path">Folder path without leading or trailing slash.</param>
/// <param name="Name">Last segment of the path.</param>
/// <param name="Parent">Parent folder; empty for a folder at the root.</param>
/// <param name="Links">Links directly in the folder.</param>
/// <param name="TotalLinks">Links in the folder and below it.</param>
public sealed record ImageLinkFolderInfo(string Path, string Name, string Parent, int Links, int TotalLinks);

/// <summary>Attributes of an upload.</summary>
public sealed class ImageUploadRequest
{
   /// <summary>File name of the original.</summary>
   public string FileName { get; set; } = "";

   /// <summary>Display name; empty uses the file name without its extension.</summary>
   public string? Name { get; set; }

   /// <summary>Application (collection) that manages the image, 1 to 100 characters.</summary>
   public string Owner { get; set; } = "";

   /// <summary>Management folder of that application.</summary>
   public string? FolderId { get; set; }

   /// <summary>Name of the profile whose variants are created.</summary>
   public string? Profile { get; set; }

   /// <summary>Alternative text.</summary>
   public string? Alt { get; set; }

   /// <summary>Tags to attach.</summary>
   public string[]? Tags { get; set; }
}

/// <summary>Changed attributes of an image.</summary>
public sealed class ImageSave
{
   /// <summary>Image to change.</summary>
   public string Id { get; set; } = "";

   /// <summary>Display name, 1 to 255 characters.</summary>
   public string Name { get; set; } = "";

   /// <summary>Alternative text, at most 500 characters.</summary>
   public string? Alt { get; set; }

   /// <summary>Application, 1 to 100 characters. Changing it takes the image out of its folder.</summary>
   public string Owner { get; set; } = "";

   /// <summary>Management folder of that application; <c>null</c> when unfiled.</summary>
   public string? FolderId { get; set; }

   /// <summary>Horizontal focus point, 0 to 1. Changing the focus point generates Cover variants again.</summary>
   public double FocusX { get; set; } = 0.5;

   /// <summary>Vertical focus point, 0 to 1.</summary>
   public double FocusY { get; set; } = 0.5;

   /// <summary>Complete list of tags; <c>null</c> keeps the current tags.</summary>
   public string[]? Tags { get; set; }
}

/// <summary>Request that applies to several images.</summary>
public sealed class ImageBatchRequest
{
   /// <summary>Images, at most 500.</summary>
   public string[] ImageIds { get; set; } = [];

   /// <summary>Target management folder for a move; <c>null</c> takes the images out of their folder.</summary>
   public string? FolderId { get; set; }

   /// <summary>Tags to add.</summary>
   public string[]? AddTags { get; set; }

   /// <summary>Tags to remove.</summary>
   public string[]? RemoveTags { get; set; }
}

/// <summary>Request to create or change a variant.</summary>
public sealed class ImageVariantSave
{
   /// <summary>Variant to change; <c>null</c> creates one.</summary>
   public string? Id { get; set; }

   /// <summary>Image of a new variant.</summary>
   public string ImageId { get; set; } = "";

   /// <summary>Variant name, unique per image; see <see cref="ImageNames.ValidateVariantName"/>.</summary>
   public string Name { get; set; } = "";

   /// <summary>Specification.</summary>
   public ImageVariantSpec Spec { get; set; } = new();
}

/// <summary>Request to set or change a public link.</summary>
public sealed class ImageLinkSave
{
   /// <summary>Image.</summary>
   public string ImageId { get; set; } = "";

   /// <summary>Variant the link serves; <c>null</c> for the original.</summary>
   public string? VariantId { get; set; }

   /// <summary>Public folder; empty for the root.</summary>
   public string? Folder { get; set; }

   /// <summary>Public file name with an extension that matches the file format.</summary>
   public string FileName { get; set; } = "";
}

/// <summary>Request to remove public links.</summary>
public sealed class ImageLinkRemoveRequest
{
   /// <summary>Links to remove, at most 500.</summary>
   public string[] LinkIds { get; set; } = [];
}

/// <summary>Request to rename or move a public folder.</summary>
public sealed class ImageLinkFolderMove
{
   /// <summary>Current folder path.</summary>
   public string From { get; set; } = "";

   /// <summary>New folder path; empty moves the links to the root.</summary>
   public string? To { get; set; }
}

/// <summary>A profile with its variants.</summary>
/// <param name="Id">Profile id.</param>
/// <param name="Name">Unique name.</param>
/// <param name="Note">Description.</param>
/// <param name="IsActive">Whether the profile can be chosen for new images.</param>
/// <param name="IsDeclared">Whether the profile was first created from application code.</param>
/// <param name="ImageCount">Images created with the profile.</param>
/// <param name="Variants">Variants in display order.</param>
/// <param name="ModifiedAt">Last change (UTC).</param>
public sealed record ImageProfileInfo(string Id, string Name, string? Note, bool IsActive, bool IsDeclared, int ImageCount,
   ImageProfileVariantInfo[] Variants, DateTime ModifiedAt);

/// <summary>One variant of a profile.</summary>
/// <param name="Name">Variant name.</param>
/// <param name="Spec">Specification.</param>
public sealed record ImageProfileVariantInfo(string Name, ImageVariantSpec Spec);

/// <summary>Request to create or change a profile.</summary>
public sealed class ImageProfileSave
{
   /// <summary>Profile to change; <c>null</c> creates one.</summary>
   public string? Id { get; set; }

   /// <summary>Unique name; see <see cref="ImageNames.ValidateProfileName"/>. The name of an existing profile cannot change.</summary>
   public string Name { get; set; } = "";

   /// <summary>Description, at most 500 characters.</summary>
   public string? Note { get; set; }

   /// <summary>Whether the profile can be chosen for new images.</summary>
   public bool IsActive { get; set; } = true;

   /// <summary>Complete list of variants in display order.</summary>
   public ImageProfileVariantInfo[] Variants { get; set; } = [];
}

/// <summary>What saving a profile draft would do.</summary>
/// <param name="Images">Images created with the profile.</param>
/// <param name="VariantsToGenerate">Variants that would be generated (new or changed).</param>
/// <param name="VariantsToDelete">Variants that would be deleted because the profile no longer has them.</param>
public sealed record ImageProfileImpact(int Images, int VariantsToGenerate, int VariantsToDelete);

/// <summary>Result of saving a profile.</summary>
/// <param name="Profile">The saved profile.</param>
/// <param name="Impact">What the save did to existing variants.</param>
public sealed record ImageProfileSaveResult(ImageProfileInfo Profile, ImageProfileImpact Impact);

/// <summary>Settings of Image Storage. Every value has a default, so nothing needs to be stored before first use.</summary>
public sealed class ImageSettings
{
   /// <summary>Revision of the stored settings; sent back unchanged when saving.</summary>
   public long Revision { get; set; }

   /// <summary>Memory the image library may use while generating a variant, in MB (64 to 65536).</summary>
   public int MemoryLimitMb { get; set; } = 1024;

   /// <summary>Largest image, in megapixels, that is held in memory; larger images are processed on disk (1 to 100000).</summary>
   public int AreaLimitMegapixels { get; set; } = 256;

   /// <summary>Temporary disk space the image library may use while generating a variant, in MB (64 to 1048576).</summary>
   public int DiskLimitMb { get; set; } = 8192;

   /// <summary>Attempts before a variant is marked as failed (1 to 10).</summary>
   public int MaxAttempts { get; set; } = 3;

   /// <summary>Seconds a browser may keep a public file (0 to 31536000).</summary>
   public int MaxAgeSeconds { get; set; } = 3600;

   /// <summary>Seconds a CDN or shared cache may keep a public file (0 to 31536000).</summary>
   public int SharedMaxAgeSeconds { get; set; } = 86400;

   /// <summary>
   /// Address used in public URLs, for example the address of a CDN that uses this server as its origin; empty uses
   /// the address of this server.
   /// </summary>
   public string PublicBaseUrl { get; set; } = "";

   /// <summary>Whether search engines may index the public files; when off, answers carry <c>X-Robots-Tag: noindex</c> and the sitemap answers 404.</summary>
   public bool AllowSearchIndexing { get; set; } = true;

   /// <summary>Checks the values.</summary>
   /// <returns><c>null</c> when valid, otherwise a message.</returns>
   public string? Validate()
   {
      if (MemoryLimitMb is < 64 or > 65536) return "The memory limit must be between 64 and 65536 MB.";
      if (AreaLimitMegapixels is < 1 or > 100000) return "The area limit must be between 1 and 100000 megapixels.";
      if (DiskLimitMb is < 64 or > 1048576) return "The disk limit must be between 64 and 1048576 MB.";
      if (MaxAttempts is < 1 or > 10) return "The number of attempts must be between 1 and 10.";
      if (MaxAgeSeconds is < 0 or > 31536000) return "The browser cache time must be between 0 and 31536000 seconds.";
      if (SharedMaxAgeSeconds is < 0 or > 31536000) return "The CDN cache time must be between 0 and 31536000 seconds.";
      var url = (PublicBaseUrl ?? "").Trim();
      if (url.Length > 0)
      {
         if (url.Length > 300 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
             || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment))
            return "The public base URL must be an http or https address without query or fragment.";
      }
      return null;
   }
}
