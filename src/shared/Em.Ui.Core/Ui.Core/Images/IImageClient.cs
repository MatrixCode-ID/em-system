using Em.Api.Core.Models;

namespace Em.Ui.Core.Images;

/// <summary>Filter of an image list asked through <see cref="IImageClient"/>.</summary>
public sealed class ImageListQuery
{
   /// <summary>Application whose images are listed; <c>null</c> lists every application the client can see.</summary>
   public string? Owner { get; set; }

   /// <summary>Management folder; <c>null</c> does not filter by folder.</summary>
   public string? FolderId { get; set; }

   /// <summary>Only images that are not in a folder.</summary>
   public bool Unfiled { get; set; }

   /// <summary>Lists deleted images instead of active ones.</summary>
   public bool Deleted { get; set; }

   /// <summary>Text looked for in the image name.</summary>
   public string? Search { get; set; }

   /// <summary>Tag the images must carry.</summary>
   public string? Tag { get; set; }

   /// <summary>Page number, starting at 1.</summary>
   public int Page { get; set; } = 1;

   /// <summary>Images per page.</summary>
   public int PageSize { get; set; } = 50;
}

/// <summary>
/// What the image picker, the image view and the image editor need from a server. The engine provides
/// <see cref="AdminImageClient"/> for administrators. A module that lets its own users work with images writes its
/// own implementation on top of its own actions, which check the module's claim on the server and then call the
/// engine's image store. Operations an implementation does not offer are reported through the <c>Can...</c>
/// properties, and the UI hides their actions.
/// </summary>
public interface IImageClient
{
   /// <summary>Application the client is limited to; <c>null</c> when it sees every application.</summary>
   string? Owner { get; }

   /// <summary>Whether new images can be stored.</summary>
   bool CanUpload { get; }

   /// <summary>Whether name, alternative text, folder, tags and focus point can be changed.</summary>
   bool CanEdit { get; }

   /// <summary>Whether variants can be added, changed, regenerated and deleted.</summary>
   bool CanEditVariants { get; }

   /// <summary>Whether public links can be set and removed.</summary>
   bool CanEditLinks { get; }

   /// <summary>Whether images can be deleted.</summary>
   bool CanDelete { get; }

   /// <summary>Applications with their folders and image counts.</summary>
   Task<ImageTree> TreeAsync(CancellationToken ct = default);

   /// <summary>One page of images.</summary>
   Task<ImagePage> ListAsync(ImageListQuery query, CancellationToken ct = default);

   /// <summary>One image with its variants and public links.</summary>
   Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default);

   /// <summary>Tags in use.</summary>
   Task<ImageTagInfo[]> TagsAsync(CancellationToken ct = default);

   /// <summary>Names of the active profiles an upload can choose from.</summary>
   Task<string[]> ProfileNamesAsync(CancellationToken ct = default);

   /// <summary>Public folders that already hold a link, for the folder choice of the link dialog.</summary>
   Task<string[]> LinkFoldersAsync(CancellationToken ct = default);

   /// <summary>Opens the original (<paramref name="variant"/> empty) or a variant. The caller disposes the stream.</summary>
   /// <param name="imageId">Image id.</param>
   /// <param name="variant">Variant name, or <c>null</c> for the original.</param>
   /// <param name="asPng">Asks the server to convert the file to PNG, for formats the client cannot decode.</param>
   /// <param name="ct">Cancellation.</param>
   Task<Stream> DownloadAsync(string imageId, string? variant, bool asPng, CancellationToken ct = default);

   /// <summary>Opens a small PNG preview of the original. The caller disposes the stream.</summary>
   Task<Stream> ThumbnailAsync(string imageId, CancellationToken ct = default);

   /// <summary>Stores a new image.</summary>
   Task<ImageInfo> UploadAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default);

   /// <summary>Changes the attributes of an image.</summary>
   Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default);

   /// <summary>Deletes images; they can be restored by an administrator.</summary>
   Task DeleteAsync(string[] imageIds, CancellationToken ct = default);

   /// <summary>Adds or changes a variant.</summary>
   Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default);

   /// <summary>Queues a variant to be generated again.</summary>
   Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default);

   /// <summary>Deletes a variant and its public link.</summary>
   Task DeleteVariantAsync(string variantId, CancellationToken ct = default);

   /// <summary>Sets or changes the public link of the original or of a variant.</summary>
   Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default);

   /// <summary>Removes a public link.</summary>
   Task RemoveLinkAsync(string linkId, CancellationToken ct = default);
}

/// <summary>
/// The <see cref="IImageClient"/> of administrators: calls <see cref="IImageStorageServices"/>, sees every
/// application and offers every operation. It is the client used when a control or a payload names none.
/// </summary>
/// <param name="service">Returns the administrator service; it may return <c>null</c> while the application is starting.</param>
public sealed class AdminImageClient(Func<IImageStorageServices?> service) : IImageClient
{
   /// <summary>
   /// Client used by image controls that have no client of their own. Set by the application at startup;
   /// <c>null</c> before that and in designers.
   /// </summary>
   public static IImageClient? Default { get; set; }

   private IImageStorageServices Service => service() ?? throw new InvalidOperationException("Image Storage is not available in this application.");

   /// <inheritdoc />
   public string? Owner => null;

   /// <inheritdoc />
   public bool CanUpload => true;

   /// <inheritdoc />
   public bool CanEdit => true;

   /// <inheritdoc />
   public bool CanEditVariants => true;

   /// <inheritdoc />
   public bool CanEditLinks => true;

   /// <inheritdoc />
   public bool CanDelete => true;

   /// <inheritdoc />
   public Task<ImageTree> TreeAsync(CancellationToken ct = default) => Service.GetMeta_ImageTree();

   /// <inheritdoc />
   public Task<ImagePage> ListAsync(ImageListQuery query, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(query);
      return Service.GetMeta_Images(query.Owner, query.FolderId, query.Unfiled, query.Deleted, query.Search, query.Tag, query.Page, query.PageSize);
   }

   /// <inheritdoc />
   public Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default) => Service.GetMeta_Image(imageId);

   /// <inheritdoc />
   public Task<ImageTagInfo[]> TagsAsync(CancellationToken ct = default) => Service.GetMeta_ImageTags();

   /// <inheritdoc />
   public async Task<string[]> ProfileNamesAsync(CancellationToken ct = default) =>
      [.. (await Service.GetMeta_ImageProfiles()).Where(x => x.IsActive).Select(x => x.Name)];

   /// <inheritdoc />
   public async Task<string[]> LinkFoldersAsync(CancellationToken ct = default) =>
      [.. (await Service.GetMeta_ImageLinkFolders()).Select(x => x.Path).Where(x => x.Length > 0)];

   /// <inheritdoc />
   public Task<Stream> DownloadAsync(string imageId, string? variant, bool asPng, CancellationToken ct = default) =>
      Service.GetMeta_ImageDownload(imageId, variant, asPng);

   /// <inheritdoc />
   public Task<Stream> ThumbnailAsync(string imageId, CancellationToken ct = default) => Service.GetMeta_ImageThumbnail(imageId);

   /// <inheritdoc />
   public Task<ImageInfo> UploadAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default) =>
      Service.PostGetMeta_ImageUpload(request, content);

   /// <inheritdoc />
   public Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default) => Service.PostGetMeta_ImageSave(request);

   /// <inheritdoc />
   public Task DeleteAsync(string[] imageIds, CancellationToken ct = default) => Service.PostMeta_ImagesDelete(new ImageBatchRequest { ImageIds = imageIds });

   /// <inheritdoc />
   public Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default) => Service.PostGetMeta_ImageVariantSave(request);

   /// <inheritdoc />
   public Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default) => Service.PostGetMeta_ImageVariantRegenerate(variantId);

   /// <inheritdoc />
   public Task DeleteVariantAsync(string variantId, CancellationToken ct = default) => Service.PostMeta_ImageVariantDelete(variantId);

   /// <inheritdoc />
   public Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default) => Service.PostGetMeta_ImageLinkSave(request);

   /// <inheritdoc />
   public Task RemoveLinkAsync(string linkId, CancellationToken ct = default) =>
      Service.PostMeta_ImageLinksRemove(new ImageLinkRemoveRequest { LinkIds = [linkId] });
}
