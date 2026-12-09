using Em.Api.Core.Models;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.ImageStorage;

internal sealed partial class ImageStore
{
   #region Variants
   public async Task<ImageVariantInfo> SaveVariantAsync(ImageVariantSave request, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      var name = (request.Name ?? "").Trim();
      if (ImageNames.ValidateVariantName(name) is { } nameError) throw new ActionException(nameError, 400);
      var spec = request.Spec ?? new ImageVariantSpec();
      if (spec.Validate() is { } specError) throw new ActionException(specError, 400);
      var json = spec.ToJson();
      var now = DateTime.UtcNow;
      ta_ImageVariant row;
      if (string.IsNullOrWhiteSpace(request.Id)) {
         await ActiveImageAsync(request.ImageId, ct);
         row = new ta_ImageVariant {
            cImageVariantId = Ulid.NewUlid().ToString(), cImageId = request.ImageId, cImageVariantName = name,
            cImageVariantState = (int)ImageVariantState.Pending, cImageVariantSource = (int)ImageVariantSource.Manual,
            cImageVariantSpec = json, ustamp = now, datestamp = now
         };
         db.Variants.Add(row);
      }
      else {
         row = await db.Variants.AsTracking().SingleOrDefaultAsync(x => x.cImageVariantId == request.Id, ct)
               ?? throw new ActionException("The variant was not found.", 404);
         await ActiveImageAsync(row.cImageId, ct);
         var specChanged = ImageVariantSpec.FromJson(row.cImageVariantSpec).ToJson() != json;
         if (specChanged && ImageVariantSpec.FromJson(row.cImageVariantSpec).Format != spec.Format) {
            if (await db.Links.AnyAsync(x => x.cImageVariantId == row.cImageVariantId, ct))
               throw new ActionException("The variant has a public link whose file name matches the current format. Remove the link before changing the format.", 409);
         }
         row.cImageVariantName = name;
         row.cImageVariantSpec = json;
         // A variant edited by hand no longer follows its profile.
         row.cImageVariantSource = (int)ImageVariantSource.Manual;
         if (specChanged) Queue(row);
         else row.ustamp = now;
      }
      if (await db.Variants.AnyAsync(x => x.cImageId == row.cImageId && x.cImageVariantName == name && x.cImageVariantId != row.cImageVariantId, ct))
         throw new ActionException($"The image already has a variant named '{name}'.", 409);
      try { await db.SaveChangesAsync(ct); }
      catch (Exception ex) when (Em.Api.Shared.EmDbErrors.IsUniqueConflict(ex)) {
         throw new ActionException($"The image already has a variant named '{name}'.", 409);
      }
      runtime.Signal();
      runtime.LinksChanged();
      return await VariantInfoAsync(row.cImageVariantId, ct);
   }

   public async Task<ImageVariantInfo> RegenerateVariantAsync(string variantId, CancellationToken ct = default) {
      var row = await db.Variants.AsTracking().SingleOrDefaultAsync(x => x.cImageVariantId == variantId, ct)
                ?? throw new ActionException("The variant was not found.", 404);
      await ActiveImageAsync(row.cImageId, ct);
      Queue(row);
      await db.SaveChangesAsync(ct);
      runtime.Signal();
      return await VariantInfoAsync(variantId, ct);
   }

   public async Task DeleteVariantAsync(string variantId, CancellationToken ct = default) {
      var row = await db.Variants.SingleOrDefaultAsync(x => x.cImageVariantId == variantId, ct)
                ?? throw new ActionException("The variant was not found.", 404);
      await using (var tx = await db.Database.BeginTransactionAsync(ct)) {
         await db.Links.Where(x => x.cImageVariantId == variantId).ExecuteDeleteAsync(ct);
         await db.Variants.Where(x => x.cImageVariantId == variantId).ExecuteDeleteAsync(ct);
         await tx.CommitAsync(ct);
      }
      await PurgeObjectAsync(VariantKey(row.cImageId, variantId), ct);
      runtime.LinksChanged();
   }

   private async Task<ta_Image> ActiveImageAsync(string imageId, CancellationToken ct) {
      var image = await db.Images.SingleOrDefaultAsync(x => x.cImageId == imageId, ct) ?? throw new ActionException("The image was not found.", 404);
      if (image.cImageState < 0) throw new ActionException("The image is deleted. Restore it before changing it.", 409);
      return image;
   }

   private async Task<ImageVariantInfo> VariantInfoAsync(string variantId, CancellationToken ct) {
      var row = await db.Variants.SingleAsync(x => x.cImageVariantId == variantId, ct);
      var link = await db.Links.SingleOrDefaultAsync(x => x.cImageVariantId == variantId, ct);
      if (link is null) return MapVariant(row, null);
      var image = await db.Images.SingleAsync(x => x.cImageId == row.cImageId, ct);
      return MapVariant(row, MapLink(link, image, row, await BaseUrlAsync(ct)));
   }
   #endregion

   #region Content
   public async Task<ImageContent> OpenAsync(string imageId, string? variant = null, bool asPng = false, CancellationToken ct = default) {
      var objects = Store;
      var image = await db.Images.SingleOrDefaultAsync(x => x.cImageId == imageId, ct) ?? throw new ActionException("The image was not found.", 404);
      var name = (variant ?? "").Trim().ToLowerInvariant();
      if (name.Length == 0 || name == ImageNames.Original) {
         var original = await objects.OpenAsync(Bucket, OriginalKey(imageId), null, ct);
         if (!asPng || image.cImageFormat == (int)ImageFormat.Png)
            return new ImageContent(original.Content, image.cImageMime, image.cImageFileName, original.Info.Size, original.Info.Version, original.Info.ModifiedAt);
         await using (original) {
            return await ConvertAsync(output => ImageProcessor.ToPngAsync(original.Content, (ImageFormat)image.cImageFormat, null, output, ct),
               Path.GetFileNameWithoutExtension(image.cImageFileName) + ".png", original.Info, ct);
         }
      }
      var row = await db.Variants.SingleOrDefaultAsync(x => x.cImageId == imageId && x.cImageVariantName == name, ct)
                ?? throw new ActionException($"The image has no variant named '{name}'.", 404);
      if (!HasResult(row)) {
         throw row.cImageVariantState == (int)ImageVariantState.Failed
            ? new ActionException("The variant could not be generated: " + (row.cImageVariantError ?? "unknown error"), 409)
            : new ActionException("The variant has not been generated yet.", 409);
      }
      var read = await objects.OpenAsync(Bucket, VariantKey(imageId, row.cImageVariantId), null, ct);
      var mime = row.cImageVariantMime ?? read.Info.Mime;
      var fileName = ImageNames.SuggestFileName(image.cImageName, row.cImageVariantName, mime);
      if (!asPng || mime == "image/png") return new ImageContent(read.Content, mime, fileName, read.Info.Size, read.Info.Version, read.Info.ModifiedAt);
      await using (read) {
         return await ConvertAsync(output => ImageProcessor.VariantToPngAsync(read.Content, mime, output, ct),
            Path.GetFileNameWithoutExtension(fileName) + ".png", read.Info, ct);
      }
   }

   public async Task<ImageContent> OpenThumbnailAsync(string imageId, CancellationToken ct = default) {
      var objects = Store;
      var image = await db.Images.SingleOrDefaultAsync(x => x.cImageId == imageId, ct) ?? throw new ActionException("The image was not found.", 404);
      var key = ThumbnailKey(imageId);
      var fileName = ImageNames.Slug(image.cImageName) + "-preview.png";
      if (await objects.GetAsync(Bucket, key, ct) is null) {
         await using var original = await objects.OpenAsync(Bucket, OriginalKey(imageId), null, ct);
         await using var temp = TempFile();
         try {
            ImageProcessor.ApplyLimits(await SettingsAsync(ct));
            await ImageProcessor.ToPngAsync(original.Content, (ImageFormat)image.cImageFormat, ThumbnailSide, temp, ct);
         }
         catch (Exception ex) when (ImageProcessor.IsImageError(ex)) {
            throw new ActionException("A preview could not be made for this image.", 422);
         }
         temp.Position = 0;
         await objects.PutAsync(Bucket, key, temp, "image/png", null, ct);
      }
      var read = await objects.OpenAsync(Bucket, key, null, ct);
      return new ImageContent(read.Content, "image/png", fileName, read.Info.Size, read.Info.Version, read.Info.ModifiedAt);
   }

   private async Task<ImageContent> ConvertAsync(Func<Stream, Task<ImageProcessResult>> convert, string fileName, StoreObjectInfo source, CancellationToken ct) {
      var temp = TempFile();
      try {
         ImageProcessor.ApplyLimits(await SettingsAsync(ct));
         await convert(temp);
         temp.Position = 0;
         return new ImageContent(temp, "image/png", fileName, temp.Length, source.Version, source.ModifiedAt);
      }
      catch (Exception ex) {
         await temp.DisposeAsync();
         if (ImageProcessor.IsImageError(ex)) throw new ActionException("The image could not be converted to PNG.", 422);
         throw;
      }
   }
   #endregion
}
