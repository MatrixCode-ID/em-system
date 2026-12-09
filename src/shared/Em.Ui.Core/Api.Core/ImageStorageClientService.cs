using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;

namespace Em.Ui.Core;

/// <summary>Client proxy of the Image Storage administrator actions, shared by WPF and MAUI.</summary>
/// <param name="app">The application the service belongs to.</param>
/// <param name="activeClient">Returns the API client of the active connection.</param>
[Module(Defaults.AdministrativeToolsModuleName)]
public sealed class ImageStorageClientService(IEmApp app, Func<ApiClient?> activeClient) : ServiceUiBase(app), IImageStorageServices
{
   private void Prepare() => ApiClient = activeClient();

   /// <inheritdoc />
   public Task<ImageStatus> GetMeta_ImageStatus() { Prepare(); return GetAsync<ImageStatus>(nameof(GetMeta_ImageStatus)); }

   /// <inheritdoc />
   public Task<ImageTree> GetMeta_ImageTree() { Prepare(); return GetAsync<ImageTree>(nameof(GetMeta_ImageTree)); }

   /// <inheritdoc />
   public Task<ImagePage> GetMeta_Images(string? owner, string? folderId, bool unfiled, bool deleted, string? search, string? tag, int page, int pageSize) {
      Prepare();
      return GetAsync<ImagePage>(nameof(GetMeta_Images), owner!, folderId!, unfiled, deleted, search!, tag!, page, pageSize);
   }

   /// <inheritdoc />
   public Task<ImageInfo> GetMeta_Image(string imageId) { Prepare(); return GetAsync<ImageInfo>(nameof(GetMeta_Image), imageId); }

   /// <inheritdoc />
   public Task<ImageInfo> PostGetMeta_ImageUpload(ImageUploadRequest request, Stream content) { Prepare(); return PostStreamAsync<ImageInfo>(nameof(PostGetMeta_ImageUpload), content, request); }

   /// <inheritdoc />
   public Task<ImageInfo> PostGetMeta_ImageSave(ImageSave request) { Prepare(); return PostAsync<ImageInfo>(nameof(PostGetMeta_ImageSave), request); }

   /// <inheritdoc />
   public Task PostMeta_ImagesMove(ImageBatchRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImagesMove), request); }

   /// <inheritdoc />
   public Task PostMeta_ImagesTag(ImageBatchRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImagesTag), request); }

   /// <inheritdoc />
   public Task PostMeta_ImagesDelete(ImageBatchRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImagesDelete), request); }

   /// <inheritdoc />
   public Task PostMeta_ImagesRestore(ImageBatchRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImagesRestore), request); }

   /// <inheritdoc />
   public Task PostMeta_ImagesPurge(ImageBatchRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImagesPurge), request); }

   /// <inheritdoc />
   public Task<ImageFolderInfo> PostGetMeta_ImageFolderSave(ImageFolderSave request) { Prepare(); return PostAsync<ImageFolderInfo>(nameof(PostGetMeta_ImageFolderSave), request); }

   /// <inheritdoc />
   public Task PostMeta_ImageFolderDelete(string folderId) { Prepare(); return PostAsync(nameof(PostMeta_ImageFolderDelete), folderId); }

   /// <inheritdoc />
   public Task<ImageTagInfo[]> GetMeta_ImageTags() { Prepare(); return GetAsync<ImageTagInfo[]>(nameof(GetMeta_ImageTags)); }

   /// <inheritdoc />
   public Task<ImageVariantInfo> PostGetMeta_ImageVariantSave(ImageVariantSave request) { Prepare(); return PostAsync<ImageVariantInfo>(nameof(PostGetMeta_ImageVariantSave), request); }

   /// <inheritdoc />
   public Task<ImageVariantInfo> PostGetMeta_ImageVariantRegenerate(string variantId) { Prepare(); return PostAsync<ImageVariantInfo>(nameof(PostGetMeta_ImageVariantRegenerate), variantId); }

   /// <inheritdoc />
   public Task PostMeta_ImageVariantDelete(string variantId) { Prepare(); return PostAsync(nameof(PostMeta_ImageVariantDelete), variantId); }

   /// <inheritdoc />
   public Task<Stream> GetMeta_ImageDownload(string imageId, string? variant, bool asPng) { Prepare(); return GetStreamAsync(nameof(GetMeta_ImageDownload), imageId, variant!, asPng); }

   /// <inheritdoc />
   public Task<Stream> GetMeta_ImageThumbnail(string imageId) { Prepare(); return GetStreamAsync(nameof(GetMeta_ImageThumbnail), imageId); }

   /// <inheritdoc />
   public Task<ImageLinkInfo> PostGetMeta_ImageLinkSave(ImageLinkSave request) { Prepare(); return PostAsync<ImageLinkInfo>(nameof(PostGetMeta_ImageLinkSave), request); }

   /// <inheritdoc />
   public Task PostMeta_ImageLinksRemove(ImageLinkRemoveRequest request) { Prepare(); return PostAsync(nameof(PostMeta_ImageLinksRemove), request); }

   /// <inheritdoc />
   public Task<ImageLinkFolderInfo[]> GetMeta_ImageLinkFolders() { Prepare(); return GetAsync<ImageLinkFolderInfo[]>(nameof(GetMeta_ImageLinkFolders)); }

   /// <inheritdoc />
   public Task<ImageLinkPage> GetMeta_ImageLinks(string? folder, bool all, string? search, int page, int pageSize) {
      Prepare();
      return GetAsync<ImageLinkPage>(nameof(GetMeta_ImageLinks), folder!, all, search!, page, pageSize);
   }

   /// <inheritdoc />
   public Task<int> PostGetMeta_ImageLinkFolderMove(ImageLinkFolderMove request) { Prepare(); return PostAsync<int>(nameof(PostGetMeta_ImageLinkFolderMove), request); }

   /// <inheritdoc />
   public Task<int> PostGetMeta_ImageLinkFolderRemove(string folder) { Prepare(); return PostAsync<int>(nameof(PostGetMeta_ImageLinkFolderRemove), folder); }

   /// <inheritdoc />
   public Task<ImageProfileInfo[]> GetMeta_ImageProfiles() { Prepare(); return GetAsync<ImageProfileInfo[]>(nameof(GetMeta_ImageProfiles)); }

   /// <inheritdoc />
   public Task<ImageProfileImpact> PostGetMeta_ImageProfileImpact(ImageProfileSave draft) { Prepare(); return PostAsync<ImageProfileImpact>(nameof(PostGetMeta_ImageProfileImpact), draft); }

   /// <inheritdoc />
   public Task<ImageProfileSaveResult> PostGetMeta_ImageProfileSave(ImageProfileSave request) { Prepare(); return PostAsync<ImageProfileSaveResult>(nameof(PostGetMeta_ImageProfileSave), request); }

   /// <inheritdoc />
   public Task PostMeta_ImageProfileDelete(string profileId) { Prepare(); return PostAsync(nameof(PostMeta_ImageProfileDelete), profileId); }

   /// <inheritdoc />
   public Task<ImageSettings> GetMeta_ImageSettings() { Prepare(); return GetAsync<ImageSettings>(nameof(GetMeta_ImageSettings)); }

   /// <inheritdoc />
   public Task<ImageSettings> PostGetMeta_ImageSettingsSave(ImageSettings request) { Prepare(); return PostAsync<ImageSettings>(nameof(PostGetMeta_ImageSettingsSave), request); }
}
