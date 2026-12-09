using Em.Api.Core.Models;
using Em.Shared;

namespace Em.Api.Core.ImageStorage;

/// <summary>
/// Image Storage management actions for administrators. Every action requires an administrator and then hands the
/// work to <see cref="IImageStore"/>, which holds the logic and is also what application modules call.
/// </summary>
[Module(Defaults.AdministrativeToolsModuleName)]
public sealed class ImageStorageServices(IImageStore images) : ServicesBase, IImageStorageServices
{
   private IImageStore Admin {
      get {
         Request.RequireAdmin();
         return images;
      }
   }

   #region Meta's
   /// <inheritdoc />
   [GetAction]
   public Task<ImageStatus> GetMeta_ImageStatus() => Admin.StatusAsync(AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageTree> GetMeta_ImageTree() => Admin.TreeAsync(null, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImagePage> GetMeta_Images(string? owner, string? folderId, bool unfiled, bool deleted, string? search, string? tag, int page, int pageSize) =>
      Admin.ListAsync(new ImageQuery {
         Owner = owner, FolderId = folderId, Unfiled = unfiled, Deleted = deleted, Search = search, Tag = tag, Page = page, PageSize = pageSize
      }, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageInfo> GetMeta_Image(string imageId) => Admin.GetAsync(imageId, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageInfo> PostGetMeta_ImageUpload(ImageUploadRequest request, Stream content) => Admin.CreateAsync(request, content, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageInfo> PostGetMeta_ImageSave(ImageSave request) => Admin.SaveAsync(request, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImagesMove(ImageBatchRequest request) => Admin.MoveAsync(Ids(request), request.FolderId, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImagesTag(ImageBatchRequest request) => Admin.TagAsync(Ids(request), request.AddTags, request.RemoveTags, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImagesDelete(ImageBatchRequest request) => Admin.DeleteAsync(Ids(request), AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImagesRestore(ImageBatchRequest request) => Admin.RestoreAsync(Ids(request), AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImagesPurge(ImageBatchRequest request) => Admin.PurgeAsync(Ids(request), AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageFolderInfo> PostGetMeta_ImageFolderSave(ImageFolderSave request) => Admin.SaveFolderAsync(request, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImageFolderDelete(string folderId) => Admin.DeleteFolderAsync(folderId, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageTagInfo[]> GetMeta_ImageTags() => Admin.TagsAsync(null, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageVariantInfo> PostGetMeta_ImageVariantSave(ImageVariantSave request) => Admin.SaveVariantAsync(request, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageVariantInfo> PostGetMeta_ImageVariantRegenerate(string variantId) => Admin.RegenerateVariantAsync(variantId, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImageVariantDelete(string variantId) => Admin.DeleteVariantAsync(variantId, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public async Task<Stream> GetMeta_ImageDownload(string imageId, string? variant, bool asPng) =>
      (await Admin.OpenAsync(imageId, variant, asPng, AbortToken)).Content;

   /// <inheritdoc />
   [GetAction]
   public async Task<Stream> GetMeta_ImageThumbnail(string imageId) => (await Admin.OpenThumbnailAsync(imageId, AbortToken)).Content;

   /// <inheritdoc />
   [PostAction]
   public Task<ImageLinkInfo> PostGetMeta_ImageLinkSave(ImageLinkSave request) => Admin.SaveLinkAsync(request, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImageLinksRemove(ImageLinkRemoveRequest request) {
      ArgumentNullException.ThrowIfNull(request);
      return Admin.RemoveLinksAsync(request.LinkIds ?? [], AbortToken);
   }

   /// <inheritdoc />
   [GetAction]
   public Task<ImageLinkFolderInfo[]> GetMeta_ImageLinkFolders() => Admin.LinkFoldersAsync(AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageLinkPage> GetMeta_ImageLinks(string? folder, bool all, string? search, int page, int pageSize) =>
      Admin.LinksAsync(folder, all, search, page, pageSize, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<int> PostGetMeta_ImageLinkFolderMove(ImageLinkFolderMove request) {
      ArgumentNullException.ThrowIfNull(request);
      return Admin.MoveLinkFolderAsync(request.From, request.To, AbortToken);
   }

   /// <inheritdoc />
   [PostAction]
   public Task<int> PostGetMeta_ImageLinkFolderRemove(string folder) => Admin.RemoveLinkFolderAsync(folder, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageProfileInfo[]> GetMeta_ImageProfiles() => Admin.ProfilesAsync(AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageProfileImpact> PostGetMeta_ImageProfileImpact(ImageProfileSave draft) => Admin.ProfileImpactAsync(draft, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageProfileSaveResult> PostGetMeta_ImageProfileSave(ImageProfileSave request) => Admin.SaveProfileAsync(request, AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task PostMeta_ImageProfileDelete(string profileId) => Admin.DeleteProfileAsync(profileId, AbortToken);

   /// <inheritdoc />
   [GetAction]
   public Task<ImageSettings> GetMeta_ImageSettings() => Admin.SettingsAsync(AbortToken);

   /// <inheritdoc />
   [PostAction]
   public Task<ImageSettings> PostGetMeta_ImageSettingsSave(ImageSettings request) => Admin.SaveSettingsAsync(request, AbortToken);
   #endregion

   private static string[] Ids(ImageBatchRequest request) {
      ArgumentNullException.ThrowIfNull(request);
      return request.ImageIds ?? [];
   }
}
