using Em.Api.Core.ImageStorage;
using Em.Api.Core.Models;
using Em.Api.Shared;
using Em.Shared;
using Em.Test.Models;

namespace Em.Test.Api
{
   // Image sample: the module reaches Image Storage in process through IImageStore and decides itself who may do
   // what. Every action is gated by the module's own claim and only touches images of the module's application.
   public partial class TestServices
   {
      private IImageStore Images => GetService<IImageStore>()
         ?? throw new ActionException("Image Storage is not turned on in this application.", 404);

      private async Task<ImageInfo> OwnImageAsync(string imageId) {
         var image = await Images.FindAsync(imageId, AbortToken);
         // An image of another application answers like a missing one, so ids cannot be probed.
         return image is { Owner: ITestServices.ImageOwner } ? image : throw new ActionException("The image was not found.", 404);
      }

      [GetAction(claim: ITestServices.ImagesClaim)]
      public Task<ImageTree> GetMeta_TestImageTree() => Images.TreeAsync(ITestServices.ImageOwner, AbortToken);

      [GetAction(claim: ITestServices.ImagesClaim)]
      public Task<ImagePage> GetMeta_TestImages(string? folderId, bool unfiled, string? search, string? tag, int page, int pageSize) =>
         Images.ListAsync(new ImageQuery {
            Owner = ITestServices.ImageOwner, FolderId = folderId, Unfiled = unfiled, Search = search, Tag = tag, Page = page, PageSize = pageSize
         }, AbortToken);

      [GetAction(claim: ITestServices.ImagesClaim)]
      public Task<ImageInfo> GetMeta_TestImage(string imageId) => OwnImageAsync(imageId);

      [GetAction(claim: ITestServices.ImagesClaim)]
      public Task<ImageTagInfo[]> GetMeta_TestImageTags() => Images.TagsAsync(ITestServices.ImageOwner, AbortToken);

      [GetAction(claim: ITestServices.ImagesClaim)]
      public async Task<Stream> GetMeta_TestImageDownload(string imageId, string? variant, bool asPng) {
         await OwnImageAsync(imageId);
         return (await Images.OpenAsync(imageId, variant, asPng, AbortToken)).Content;
      }

      [GetAction(claim: ITestServices.ImagesClaim)]
      public async Task<Stream> GetMeta_TestImageThumbnail(string imageId) {
         await OwnImageAsync(imageId);
         return (await Images.OpenThumbnailAsync(imageId, AbortToken)).Content;
      }

      [PostAction(claim: ITestServices.ImagesClaim)]
      public Task<ImageInfo> PostGetMeta_TestImageUpload(ImageUploadRequest request, Stream content) {
         // The caller chooses name, folder and tags; application and profile are the module's.
         request.Owner = ITestServices.ImageOwner;
         request.Profile = ITestServices.ArtworkProfile;
         return Images.CreateAsync(request, content, AbortToken);
      }

      [PostAction(claim: ITestServices.ImagesClaim)]
      public async Task PostMeta_TestImageDelete(string imageId) {
         await OwnImageAsync(imageId);
         await Images.DeleteAsync([imageId], AbortToken);
      }
   }
}
