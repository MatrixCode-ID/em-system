using Em.Api.Core.Models;

namespace Em.Api.Core.ImageStorage;

/// <summary>Filter and page of an image list.</summary>
public sealed class ImageQuery
{
   /// <summary>Application to list; <c>null</c> lists every application.</summary>
   public string? Owner { get; set; }

   /// <summary>Management folder to list; <c>null</c> does not filter by folder.</summary>
   public string? FolderId { get; set; }

   /// <summary>Lists only images without a folder.</summary>
   public bool Unfiled { get; set; }

   /// <summary>Lists deleted images instead of active ones.</summary>
   public bool Deleted { get; set; }

   /// <summary>Text looked for in the name, file name and alternative text.</summary>
   public string? Search { get; set; }

   /// <summary>Tag the images must carry.</summary>
   public string? Tag { get; set; }

   /// <summary>Page number, starting at 1.</summary>
   public int Page { get; set; } = 1;

   /// <summary>Rows per page, 1 to 200.</summary>
   public int PageSize { get; set; } = 50;
}

/// <summary>An opened image file. Dispose it to close the content.</summary>
/// <param name="Content">Seekable content.</param>
/// <param name="Mime">Media type.</param>
/// <param name="FileName">Suggested file name for a download.</param>
/// <param name="Length">Size in bytes.</param>
/// <param name="Version">Object version of the file; changes whenever the file is written again.</param>
/// <param name="ModifiedAt">Time the file was written (UTC).</param>
public sealed record ImageContent(Stream Content, string Mime, string FileName, long Length, int Version, DateTime ModifiedAt) : IAsyncDisposable
{
   /// <inheritdoc />
   public ValueTask DisposeAsync() => Content.DisposeAsync();
}

/// <summary>
/// Image Storage for server code and application modules: stores images, generates their variants in the
/// background and manages their attributes, folders, tags, public links and profiles.
/// </summary>
/// <remarks>
/// <para>
/// The service does <b>not</b> check rights. A module calls it from its own actions after checking its own claims,
/// and decides which images its users may touch, normally by storing its images under one application label
/// (<see cref="ImageUploadRequest.Owner"/>) and comparing <see cref="ImageInfo.Owner"/> before changing an image.
/// </para>
/// <para>
/// Errors are reported as <c>ActionException</c> with an HTTP status: 400 for invalid input, 404 for something
/// that does not exist, 409 for a conflict, 415 for a file that is not an accepted image, and 503 when object
/// storage is not turned on.
/// </para>
/// </remarks>
public interface IImageStore
{
   /// <summary>Counters of the feature.</summary>
   Task<ImageStatus> StatusAsync(CancellationToken ct = default);

   /// <summary>Stores a new image and queues the variants of its profile.</summary>
   Task<ImageInfo> CreateAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default);

   /// <summary>An image with its tags, variants and links, or <c>null</c> when it does not exist.</summary>
   Task<ImageInfo?> FindAsync(string imageId, CancellationToken ct = default);

   /// <summary>An image with its tags, variants and links; 404 when it does not exist.</summary>
   Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default);

   /// <summary>One page of images.</summary>
   Task<ImagePage> ListAsync(ImageQuery query, CancellationToken ct = default);

   /// <summary>Applications with their folders and counts; limited to one application when <paramref name="owner"/> is given.</summary>
   Task<ImageTree> TreeAsync(string? owner = null, CancellationToken ct = default);

   /// <summary>Tags in use; limited to one application when <paramref name="owner"/> is given.</summary>
   Task<ImageTagInfo[]> TagsAsync(string? owner = null, CancellationToken ct = default);

   /// <summary>Opens the original (<paramref name="variant"/> is <c>null</c> or <c>original</c>) or a variant, optionally converted to PNG.</summary>
   Task<ImageContent> OpenAsync(string imageId, string? variant = null, bool asPng = false, CancellationToken ct = default);

   /// <summary>Opens a small PNG preview of the image, made on first use.</summary>
   Task<ImageContent> OpenThumbnailAsync(string imageId, CancellationToken ct = default);

   /// <summary>Changes the attributes of an image.</summary>
   Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default);

   /// <summary>Moves images to a folder of their application, or out of any folder.</summary>
   Task MoveAsync(IReadOnlyCollection<string> imageIds, string? folderId, CancellationToken ct = default);

   /// <summary>Adds and removes tags on images.</summary>
   Task TagAsync(IReadOnlyCollection<string> imageIds, IReadOnlyCollection<string>? add, IReadOnlyCollection<string>? remove, CancellationToken ct = default);

   /// <summary>Deletes images; they can be restored until they are purged.</summary>
   Task DeleteAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default);

   /// <summary>Restores deleted images.</summary>
   Task RestoreAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default);

   /// <summary>Permanently deletes images that were deleted before, with their files.</summary>
   Task PurgeAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default);

   /// <summary>Creates or changes a management folder.</summary>
   Task<ImageFolderInfo> SaveFolderAsync(ImageFolderSave request, CancellationToken ct = default);

   /// <summary>Deletes an empty management folder.</summary>
   Task DeleteFolderAsync(string folderId, CancellationToken ct = default);

   /// <summary>Creates or changes a variant and queues it.</summary>
   Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default);

   /// <summary>Queues a variant to be generated again.</summary>
   Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default);

   /// <summary>Deletes a variant with its file and public link.</summary>
   Task DeleteVariantAsync(string variantId, CancellationToken ct = default);

   /// <summary>Sets or changes the public link of the original or of one variant.</summary>
   Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default);

   /// <summary>Removes public links.</summary>
   Task RemoveLinksAsync(IReadOnlyCollection<string> linkIds, CancellationToken ct = default);

   /// <summary>Every public folder.</summary>
   Task<ImageLinkFolderInfo[]> LinkFoldersAsync(CancellationToken ct = default);

   /// <summary>One page of public links, of one public folder or of all.</summary>
   Task<ImageLinkPage> LinksAsync(string? folder, bool all, string? search, int page, int pageSize, CancellationToken ct = default);

   /// <summary>Renames or moves a public folder; returns the number of links that changed.</summary>
   Task<int> MoveLinkFolderAsync(string from, string? to, CancellationToken ct = default);

   /// <summary>Removes every link in a public folder and below it; returns the number removed.</summary>
   Task<int> RemoveLinkFolderAsync(string? folder, CancellationToken ct = default);

   /// <summary>Every profile.</summary>
   Task<ImageProfileInfo[]> ProfilesAsync(CancellationToken ct = default);

   /// <summary>What saving a profile draft would do to existing variants.</summary>
   Task<ImageProfileImpact> ProfileImpactAsync(ImageProfileSave draft, CancellationToken ct = default);

   /// <summary>Creates or changes a profile; variants that came from it follow.</summary>
   Task<ImageProfileSaveResult> SaveProfileAsync(ImageProfileSave request, CancellationToken ct = default);

   /// <summary>Deletes a profile that no image uses.</summary>
   Task DeleteProfileAsync(string profileId, CancellationToken ct = default);

   /// <summary>Settings of the feature.</summary>
   Task<ImageSettings> SettingsAsync(CancellationToken ct = default);

   /// <summary>Saves the settings.</summary>
   Task<ImageSettings> SaveSettingsAsync(ImageSettings settings, CancellationToken ct = default);
}
