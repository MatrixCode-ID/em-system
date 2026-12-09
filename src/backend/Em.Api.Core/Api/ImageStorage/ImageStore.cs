using Em.Api.Core.Log.Audit;
using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.ImageStorage;

/// <summary>Implementation of <see cref="IImageStore"/> on the Image Storage tables and one managed bucket.</summary>
internal sealed partial class ImageStore(ImageStorageDbContext db, ImageStorageRuntime runtime, IObjectStore? store = null,
   IAuditWriter? audit = null, IHttpContextAccessor? http = null) : IImageStore
{
   internal const int MaxBatch = 500;
   internal const int ThumbnailSide = 256;
   private const int Active = (int)ImageState.Active;
   private const int Deleted = (int)ImageState.Deleted;

   private IObjectStore Store => store ?? throw new ActionException("Object storage is not turned on for this server.", 503);
   private string Bucket => runtime.Bucket;

   internal static string OriginalKey(string imageId) => imageId + "/original";
   internal static string VariantKey(string imageId, string variantId) => imageId + "/v/" + variantId;
   internal static string ThumbnailKey(string imageId) => imageId + "/thumb";

   internal static FileStream TempFile() => new(Path.Combine(Path.GetTempPath(), "em-image-" + Guid.NewGuid().ToString("N") + ".tmp"),
      FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);

   internal static bool HasResult(ta_ImageVariant v) => v.cImageVariantVersion is not null &&
      v.cImageVariantState is (int)ImageVariantState.Ready or (int)ImageVariantState.Outdated or (int)ImageVariantState.Processing;

   #region Status
   public async Task<ImageStatus> StatusAsync(CancellationToken ct = default) {
      var available = false;
      if (store is not null) {
         try { await store.ListAsync(Bucket, null, null, null, 1, ct); available = true; }
         catch (ActionException) { /* the bucket is missing or the service is off */ }
      }
      var images = await db.Images.CountAsync(x => x.cImageState >= 0, ct);
      var deleted = await db.Images.CountAsync(x => x.cImageState < 0, ct);
      var originalBytes = await db.Images.SumAsync(x => (long?)x.cImageBytes, ct) ?? 0;
      var variantBytes = await db.Variants.SumAsync(x => x.cImageVariantBytes, ct) ?? 0;
      var waiting = await db.Variants.CountAsync(x => x.cImageVariantState == (int)ImageVariantState.Pending
                                                      || x.cImageVariantState == (int)ImageVariantState.Processing
                                                      || x.cImageVariantState == (int)ImageVariantState.Outdated, ct);
      var failed = await db.Variants.CountAsync(x => x.cImageVariantState == (int)ImageVariantState.Failed, ct);
      return new ImageStatus(available, Bucket, images, deleted, originalBytes, variantBytes, waiting, failed,
         await db.Links.CountAsync(ct), await db.Profiles.CountAsync(ct));
   }
   #endregion

   #region Images
   public async Task<ImageInfo> CreateAsync(ImageUploadRequest request, Stream content, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      ArgumentNullException.ThrowIfNull(content);
      // Everything that can be refused without the content is checked before the content is read.
      var objects = Store;
      var owner = OwnerOf(request.Owner);
      var fileName = Path.GetFileName((request.FileName ?? "").Replace('\\', '/').Trim());
      if (fileName.Length == 0) fileName = "image";
      if (fileName.Length > 255) fileName = fileName[^255..];
      var name = (request.Name ?? "").Trim();
      if (name.Length == 0) name = Path.GetFileNameWithoutExtension(fileName);
      if (name.Length == 0) name = fileName;
      if (name.Length > 255) throw new ActionException("The image name has at most 255 characters.", 400);
      var alt = AltOf(request.Alt);
      var folderId = await FolderOfAsync(request.FolderId, owner, ct);
      ta_ImageProfile? profile = null;
      ta_ImageProfileVariant[] profileVariants = [];
      if (!string.IsNullOrWhiteSpace(request.Profile)) {
         var profileName = request.Profile.Trim().ToLowerInvariant();
         profile = await db.Profiles.SingleOrDefaultAsync(x => x.cImageProfileName == profileName, ct)
                   ?? throw new ActionException($"The image profile '{profileName}' was not found.", 400);
         if (profile.cImageProfileState < 0) throw new ActionException($"The image profile '{profileName}' is not active.", 400);
         profileVariants = await db.ProfileVariants.Where(x => x.cImageProfileId == profile.cImageProfileId)
            .OrderBy(x => x.cImageProfileVariantOrder).ThenBy(x => x.cImageProfileVariantName).ToArrayAsync(ct);
      }
      var tags = TagsOf(request.Tags);

      await using var temp = TempFile();
      await content.CopyToAsync(temp, ct);
      if (temp.Length == 0) throw new ActionException("The uploaded file is empty.", 400);
      var inspection = ImageInspector.Inspect(temp);

      var id = Ulid.NewUlid().ToString();
      temp.Position = 0;
      var stored = await objects.PutAsync(Bucket, OriginalKey(id), temp, inspection.Mime, null, ct);
      try {
         var now = DateTime.UtcNow;
         db.Images.Add(new ta_Image {
            cImageId = id, cImageName = name, cImageState = Active, cImageOwner = owner, cImageFolderId = folderId,
            cImageProfileId = profile?.cImageProfileId, cImageAlt = alt, cImageFileName = fileName, cImageMime = inspection.Mime,
            cImageFormat = (int)inspection.Format, cImageWidth = inspection.Width, cImageHeight = inspection.Height,
            cImageBytes = stored.Size, cImageVersion = stored.Version, cImageWarning = inspection.Warning, ustamp = now, datestamp = now
         });
         foreach (var variant in profileVariants) {
            db.Variants.Add(new ta_ImageVariant {
               cImageVariantId = Ulid.NewUlid().ToString(), cImageId = id, cImageVariantName = variant.cImageProfileVariantName,
               cImageVariantState = (int)ImageVariantState.Pending, cImageVariantSource = (int)ImageVariantSource.Profile,
               cImageVariantSpec = variant.cImageProfileVariantSpec, ustamp = now, datestamp = now
            });
         }
         await db.SaveChangesAsync(ct);
         if (tags.Length > 0) {
            await SetTagsAsync(id, tags, ct);
            await db.SaveChangesAsync(ct);
         }
      }
      catch {
         await PurgeObjectAsync(OriginalKey(id), CancellationToken.None);
         throw;
      }
      await AuditAsync(id, "image.created", $"Stored image '{name}' for {owner}", new { owner, fileName, inspection.Mime, stored.Size });
      if (profileVariants.Length > 0) runtime.Signal();
      return await GetAsync(id, ct);
   }

   public async Task<ImageInfo?> FindAsync(string imageId, CancellationToken ct = default) {
      var row = await db.ImageViews.SingleOrDefaultAsync(x => x.cImageId == imageId, ct);
      if (row is null) return null;
      var variants = await db.Variants.Where(x => x.cImageId == imageId).OrderBy(x => x.cImageVariantName).ToArrayAsync(ct);
      var links = await db.Links.Where(x => x.cImageId == imageId).ToArrayAsync(ct);
      var tags = await (from link in db.TagLinks
                        join tag in db.Tags on link.cImageTagId equals tag.cImageTagId
                        where link.cImageId == imageId
                        orderby tag.cImageTagName
                        select tag.cImageTagName).ToArrayAsync(ct);
      var baseUrl = links.Length == 0 ? "" : await BaseUrlAsync(ct);
      var variantInfos = variants.Select(v => MapVariant(v, links.FirstOrDefault(l => l.cImageVariantId == v.cImageVariantId) is { } link
         ? MapLink(link, row, v, baseUrl) : null)).ToArray();
      var originalLink = links.FirstOrDefault(l => l.cImageVariantId is null);
      return new ImageInfo(row.cImageId, row.cImageName, (ImageState)row.cImageState, row.cImageOwner, row.cImageFolderId, row.cvImageFolderName,
         row.cImageProfileId, row.cvImageProfileName, row.cImageAlt, row.cImageFocusX, row.cImageFocusY, row.cImageFileName, row.cImageMime,
         (ImageFormat)row.cImageFormat, row.cImageWidth, row.cImageHeight, row.cImageBytes, row.cImageVersion, row.cImageWarning, tags,
         variantInfos, originalLink is null ? null : MapLink(originalLink, row, null, baseUrl), row.datestamp, row.ustamp);
   }

   public async Task<ImageInfo> GetAsync(string imageId, CancellationToken ct = default) =>
      await FindAsync(imageId, ct) ?? throw new ActionException("The image was not found.", 404);

   public async Task<ImagePage> ListAsync(ImageQuery query, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(query);
      var page = Math.Max(1, query.Page);
      var size = Math.Clamp(query.PageSize, 1, 200);
      var rows = query.Deleted ? db.ImageViews.Where(x => x.cImageState < 0) : db.ImageViews.Where(x => x.cImageState >= 0);
      if (!string.IsNullOrWhiteSpace(query.Owner)) {
         var owner = query.Owner.Trim();
         rows = rows.Where(x => x.cImageOwner == owner);
      }
      if (query.Unfiled) rows = rows.Where(x => x.cImageFolderId == null);
      else if (!string.IsNullOrWhiteSpace(query.FolderId)) {
         var folderId = query.FolderId;
         rows = rows.Where(x => x.cImageFolderId == folderId);
      }
      if (!string.IsNullOrWhiteSpace(query.Search)) {
         var text = query.Search.Trim();
         rows = rows.Where(x => x.cImageName.Contains(text) || x.cImageFileName.Contains(text) || (x.cImageAlt != null && x.cImageAlt.Contains(text)));
      }
      if (!string.IsNullOrWhiteSpace(query.Tag)) {
         var tag = ImageNames.NormalizeTag(query.Tag);
         rows = rows.Where(x => db.TagLinks.Any(l => l.cImageId == x.cImageId && db.Tags.Any(t => t.cImageTagId == l.cImageTagId && t.cImageTagName == tag)));
      }
      var total = await rows.CountAsync(ct);
      var items = await rows.OrderByDescending(x => x.datestamp).ThenByDescending(x => x.cImageId).Skip((page - 1) * size).Take(size).ToArrayAsync(ct);
      return new ImagePage(items.Select(MapItem).ToArray(), total, page, size);
   }

   public async Task<ImageTree> TreeAsync(string? owner = null, CancellationToken ct = default) {
      var only = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim();
      var counts = await db.Images.Where(x => x.cImageState >= 0 && (only == null || x.cImageOwner == only))
         .GroupBy(x => new { x.cImageOwner, x.cImageFolderId })
         .Select(g => new { g.Key.cImageOwner, g.Key.cImageFolderId, Count = g.Count() }).ToArrayAsync(ct);
      var folders = await db.Folders.Where(x => only == null || x.cImageFolderOwner == only)
         .OrderBy(x => x.cImageFolderOrder).ThenBy(x => x.cImageFolderName).ToArrayAsync(ct);
      var deleted = await db.Images.CountAsync(x => x.cImageState < 0 && (only == null || x.cImageOwner == only), ct);
      var owners = counts.Select(c => c.cImageOwner).Concat(folders.Select(f => f.cImageFolderOwner))
         .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
      var nodes = owners.Select(o => {
         var own = counts.Where(c => string.Equals(c.cImageOwner, o, StringComparison.OrdinalIgnoreCase)).ToArray();
         var ownFolders = folders.Where(f => string.Equals(f.cImageFolderOwner, o, StringComparison.OrdinalIgnoreCase))
            .Select(f => new ImageFolderInfo(f.cImageFolderId, f.cImageFolderOwner, f.cImageFolderParentId, f.cImageFolderName, f.cImageFolderOrder,
               own.Where(c => c.cImageFolderId == f.cImageFolderId).Sum(c => c.Count))).ToArray();
         return new ImageOwnerNode(o, own.Sum(c => c.Count), own.Where(c => c.cImageFolderId == null).Sum(c => c.Count), ownFolders);
      }).ToArray();
      return new ImageTree(counts.Sum(c => c.Count), deleted, nodes);
   }

   public async Task<ImageTagInfo[]> TagsAsync(string? owner = null, CancellationToken ct = default) {
      var only = string.IsNullOrWhiteSpace(owner) ? null : owner.Trim();
      var rows = await (from link in db.TagLinks
                        join image in db.Images on link.cImageId equals image.cImageId
                        join tag in db.Tags on link.cImageTagId equals tag.cImageTagId
                        where image.cImageState >= 0 && (only == null || image.cImageOwner == only)
                        group link by tag.cImageTagName into g
                        select new { Name = g.Key, Count = g.Count() }).ToArrayAsync(ct);
      return rows.OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => new ImageTagInfo(x.Name, x.Count)).ToArray();
   }

   public async Task<ImageInfo> SaveAsync(ImageSave request, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      var row = await db.Images.AsTracking().SingleOrDefaultAsync(x => x.cImageId == request.Id, ct)
                ?? throw new ActionException("The image was not found.", 404);
      if (row.cImageState < 0) throw new ActionException("The image is deleted. Restore it before changing it.", 409);
      var name = (request.Name ?? "").Trim();
      if (name.Length is 0 or > 255) throw new ActionException("The image name has 1 to 255 characters.", 400);
      var owner = OwnerOf(request.Owner);
      if (!IsUnit(request.FocusX) || !IsUnit(request.FocusY)) throw new ActionException("The focus point must be between 0 and 1.", 400);
      var folderId = await FolderOfAsync(request.FolderId, owner, ct);
      var focusChanged = Math.Abs(row.cImageFocusX - request.FocusX) > 0.00001 || Math.Abs(row.cImageFocusY - request.FocusY) > 0.00001;
      row.cImageName = name;
      row.cImageAlt = AltOf(request.Alt);
      row.cImageOwner = owner;
      row.cImageFolderId = folderId;
      row.cImageFocusX = request.FocusX;
      row.cImageFocusY = request.FocusY;
      row.ustamp = DateTime.UtcNow;
      var queued = false;
      if (focusChanged) {
         // Only variants that cut around the focus point depend on it.
         foreach (var variant in await db.Variants.AsTracking().Where(x => x.cImageId == row.cImageId).ToArrayAsync(ct)) {
            if (ImageVariantSpec.FromJson(variant.cImageVariantSpec).Fit != ImageFit.Cover) continue;
            Queue(variant);
            queued = true;
         }
      }
      if (request.Tags is not null) await SetTagsAsync(row.cImageId, TagsOf(request.Tags), ct);
      await db.SaveChangesAsync(ct);
      if (request.Tags is not null) await RemoveUnusedTagsAsync(ct);
      if (queued) runtime.Signal();
      runtime.LinksChanged();
      return await GetAsync(row.cImageId, ct);
   }

   public async Task MoveAsync(IReadOnlyCollection<string> imageIds, string? folderId, CancellationToken ct = default) {
      var ids = Batch(imageIds);
      if (ids.Length == 0) return;
      if (!string.IsNullOrWhiteSpace(folderId)) {
         var folder = await db.Folders.SingleOrDefaultAsync(x => x.cImageFolderId == folderId, ct)
                      ?? throw new ActionException("The folder was not found.", 404);
         if (await db.Images.AnyAsync(x => ids.Contains(x.cImageId) && x.cImageOwner != folder.cImageFolderOwner, ct))
            throw new ActionException("Images can only be moved to a folder of their own application.", 400);
      }
      else folderId = null;
      var now = DateTime.UtcNow;
      await db.Images.Where(x => ids.Contains(x.cImageId))
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageFolderId, folderId).SetProperty(x => x.ustamp, now), ct);
   }

   public async Task TagAsync(IReadOnlyCollection<string> imageIds, IReadOnlyCollection<string>? add, IReadOnlyCollection<string>? remove,
      CancellationToken ct = default) {
      var ids = Batch(imageIds);
      if (ids.Length == 0) return;
      var existing = await db.Images.Where(x => ids.Contains(x.cImageId)).Select(x => x.cImageId).ToArrayAsync(ct);
      var removeNames = TagsOf(remove);
      if (removeNames.Length > 0) {
         var tagIds = await db.Tags.Where(x => removeNames.Contains(x.cImageTagName)).Select(x => x.cImageTagId).ToArrayAsync(ct);
         if (tagIds.Length > 0) await db.TagLinks.Where(x => existing.Contains(x.cImageId) && tagIds.Contains(x.cImageTagId)).ExecuteDeleteAsync(ct);
      }
      var addNames = TagsOf(add);
      if (addNames.Length > 0) {
         var tagIds = await EnsureTagsAsync(addNames, ct);
         var present = await db.TagLinks.Where(x => existing.Contains(x.cImageId) && tagIds.Contains(x.cImageTagId))
            .Select(x => new { x.cImageId, x.cImageTagId }).ToArrayAsync(ct);
         var now = DateTime.UtcNow;
         foreach (var imageId in existing)
            foreach (var tagId in tagIds)
               if (!present.Any(p => p.cImageId == imageId && p.cImageTagId == tagId))
                  db.TagLinks.Add(new ta_ImageTagLink { cImageId = imageId, cImageTagId = tagId, datestamp = now });
         await db.SaveChangesAsync(ct);
      }
      await RemoveUnusedTagsAsync(ct);
   }

   public async Task DeleteAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default) {
      var ids = Batch(imageIds);
      var rows = await db.Images.Where(x => ids.Contains(x.cImageId) && x.cImageState >= 0).Select(x => new { x.cImageId, x.cImageName }).ToArrayAsync(ct);
      if (rows.Length == 0) return;
      var found = rows.Select(x => x.cImageId).ToArray();
      var now = DateTime.UtcNow;
      await db.Images.Where(x => found.Contains(x.cImageId))
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageState, Deleted).SetProperty(x => x.ustamp, now), ct);
      runtime.LinksChanged();
      foreach (var row in rows) await AuditAsync(row.cImageId, "image.deleted", $"Deleted image '{row.cImageName}'");
   }

   public async Task RestoreAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default) {
      var ids = Batch(imageIds);
      var rows = await db.Images.Where(x => ids.Contains(x.cImageId) && x.cImageState < 0).Select(x => new { x.cImageId, x.cImageName }).ToArrayAsync(ct);
      if (rows.Length == 0) return;
      var found = rows.Select(x => x.cImageId).ToArray();
      var now = DateTime.UtcNow;
      await db.Images.Where(x => found.Contains(x.cImageId))
         .ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageState, Active).SetProperty(x => x.ustamp, now), ct);
      runtime.LinksChanged();
      runtime.Signal();
      foreach (var row in rows) await AuditAsync(row.cImageId, "image.restored", $"Restored image '{row.cImageName}'");
   }

   public async Task PurgeAsync(IReadOnlyCollection<string> imageIds, CancellationToken ct = default) {
      var ids = Batch(imageIds);
      var rows = await db.Images.Where(x => ids.Contains(x.cImageId)).Select(x => new { x.cImageId, x.cImageName, x.cImageState }).ToArrayAsync(ct);
      if (rows.Any(x => x.cImageState >= 0)) throw new ActionException("Only deleted images can be deleted permanently. Delete them first.", 409);
      var objects = Store;
      foreach (var row in rows) {
         var variantIds = await db.Variants.Where(x => x.cImageId == row.cImageId).Select(x => x.cImageVariantId).ToArrayAsync(ct);
         // Records go first: a file without a record is only unused space, a record without its file is a broken image.
         await using (var tx = await db.Database.BeginTransactionAsync(ct)) {
            await db.Links.Where(x => x.cImageId == row.cImageId).ExecuteDeleteAsync(ct);
            await db.TagLinks.Where(x => x.cImageId == row.cImageId).ExecuteDeleteAsync(ct);
            await db.Variants.Where(x => x.cImageId == row.cImageId).ExecuteDeleteAsync(ct);
            await db.Images.Where(x => x.cImageId == row.cImageId).ExecuteDeleteAsync(ct);
            await tx.CommitAsync(ct);
         }
         _ = objects;
         foreach (var variantId in variantIds) await PurgeObjectAsync(VariantKey(row.cImageId, variantId), ct);
         await PurgeObjectAsync(ThumbnailKey(row.cImageId), ct);
         await PurgeObjectAsync(OriginalKey(row.cImageId), ct);
         await AuditAsync(row.cImageId, "image.purged", $"Permanently deleted image '{row.cImageName}'");
      }
      if (rows.Length > 0) {
         await RemoveUnusedTagsAsync(ct);
         runtime.LinksChanged();
      }
   }
   #endregion

   #region Folders
   public async Task<ImageFolderInfo> SaveFolderAsync(ImageFolderSave request, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      var name = (request.Name ?? "").Trim();
      if (name.Length is 0 or > 100) throw new ActionException("The folder name has 1 to 100 characters.", 400);
      var parentId = string.IsNullOrWhiteSpace(request.ParentId) ? null : request.ParentId;
      var now = DateTime.UtcNow;
      ta_ImageFolder row;
      if (string.IsNullOrWhiteSpace(request.Id)) {
         var owner = OwnerOf(request.Owner);
         if (parentId is not null) {
            var parent = await db.Folders.SingleOrDefaultAsync(x => x.cImageFolderId == parentId, ct)
                         ?? throw new ActionException("The parent folder was not found.", 404);
            owner = parent.cImageFolderOwner;
         }
         var order = await db.Folders.Where(x => x.cImageFolderOwner == owner && x.cImageFolderParentId == parentId)
            .Select(x => (int?)x.cImageFolderOrder).MaxAsync(ct) ?? 0;
         row = new ta_ImageFolder {
            cImageFolderId = Ulid.NewUlid().ToString(), cImageFolderOwner = owner, cImageFolderParentId = parentId, cImageFolderName = name,
            cImageFolderOrder = order + 1, ustamp = now, datestamp = now
         };
         db.Folders.Add(row);
      }
      else {
         row = await db.Folders.AsTracking().SingleOrDefaultAsync(x => x.cImageFolderId == request.Id, ct)
               ?? throw new ActionException("The folder was not found.", 404);
         if (parentId is not null) {
            // Walk up from the new parent: reaching the folder itself would make a loop.
            var cursor = parentId;
            for (var depth = 0; cursor is not null; depth++) {
               if (cursor == row.cImageFolderId || depth > 200) throw new ActionException("A folder cannot be moved into itself.", 400);
               var parent = await db.Folders.SingleOrDefaultAsync(x => x.cImageFolderId == cursor, ct)
                            ?? throw new ActionException("The parent folder was not found.", 404);
               if (!string.Equals(parent.cImageFolderOwner, row.cImageFolderOwner, StringComparison.OrdinalIgnoreCase))
                  throw new ActionException("A folder can only be moved inside its own application.", 400);
               cursor = parent.cImageFolderParentId;
            }
         }
         row.cImageFolderParentId = parentId;
         row.cImageFolderName = name;
         row.ustamp = now;
      }
      var siblings = await db.Folders.Where(x => x.cImageFolderOwner == row.cImageFolderOwner && x.cImageFolderParentId == parentId
                                                 && x.cImageFolderId != row.cImageFolderId).Select(x => x.cImageFolderName).ToArrayAsync(ct);
      if (siblings.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
         throw new ActionException($"A folder named '{name}' already exists here.", 409);
      await db.SaveChangesAsync(ct);
      var count = await db.Images.CountAsync(x => x.cImageFolderId == row.cImageFolderId && x.cImageState >= 0, ct);
      return new ImageFolderInfo(row.cImageFolderId, row.cImageFolderOwner, row.cImageFolderParentId, row.cImageFolderName, row.cImageFolderOrder, count);
   }

   public async Task DeleteFolderAsync(string folderId, CancellationToken ct = default) {
      if (!await db.Folders.AnyAsync(x => x.cImageFolderId == folderId, ct)) throw new ActionException("The folder was not found.", 404);
      if (await db.Folders.AnyAsync(x => x.cImageFolderParentId == folderId, ct))
         throw new ActionException("The folder holds other folders. Delete or move them first.", 409);
      if (await db.Images.AnyAsync(x => x.cImageFolderId == folderId && x.cImageState >= 0, ct))
         throw new ActionException("The folder holds images. Move them out first.", 409);
      // Deleted images that were in the folder come back unfiled when restored.
      await db.Images.Where(x => x.cImageFolderId == folderId).ExecuteUpdateAsync(s => s.SetProperty(x => x.cImageFolderId, (string?)null), ct);
      await db.Folders.Where(x => x.cImageFolderId == folderId).ExecuteDeleteAsync(ct);
   }
   #endregion

   #region Helpers
   private static string OwnerOf(string? owner) {
      var text = (owner ?? "").Trim();
      if (text.Length is 0 or > 100) throw new ActionException("The application has 1 to 100 characters.", 400);
      return text;
   }

   private static string? AltOf(string? alt) {
      var text = (alt ?? "").Trim();
      if (text.Length > 500) throw new ActionException("The alternative text has at most 500 characters.", 400);
      return text.Length == 0 ? null : text;
   }

   private static bool IsUnit(double value) => !double.IsNaN(value) && value >= 0 && value <= 1;

   private static string[] Batch(IReadOnlyCollection<string>? ids) {
      var list = (ids ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.Ordinal).ToArray();
      if (list.Length > MaxBatch) throw new ActionException($"At most {MaxBatch} items can be changed at once.", 400);
      return list;
   }

   private static string[] TagsOf(IEnumerable<string>? tags) {
      var list = (tags ?? []).Select(ImageNames.NormalizeTag).Where(x => x.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
      if (list.Any(x => x.Length > 100)) throw new ActionException("A tag has at most 100 characters.", 400);
      if (list.Length > 50) throw new ActionException("An image has at most 50 tags.", 400);
      return list;
   }

   private async Task<string?> FolderOfAsync(string? folderId, string owner, CancellationToken ct) {
      if (string.IsNullOrWhiteSpace(folderId)) return null;
      var folder = await db.Folders.SingleOrDefaultAsync(x => x.cImageFolderId == folderId, ct)
                   ?? throw new ActionException("The folder was not found.", 400);
      if (!string.Equals(folder.cImageFolderOwner, owner, StringComparison.OrdinalIgnoreCase))
         throw new ActionException("The folder belongs to another application.", 400);
      return folder.cImageFolderId;
   }

   private async Task<string[]> EnsureTagsAsync(string[] names, CancellationToken ct) {
      var existing = await db.Tags.Where(x => names.Contains(x.cImageTagName)).ToListAsync(ct);
      var now = DateTime.UtcNow;
      foreach (var name in names) {
         if (existing.Any(x => string.Equals(x.cImageTagName, name, StringComparison.OrdinalIgnoreCase))) continue;
         var tag = new ta_ImageTag { cImageTagId = Ulid.NewUlid().ToString(), cImageTagName = name, ustamp = now, datestamp = now };
         db.Tags.Add(tag);
         existing.Add(tag);
      }
      return existing.Select(x => x.cImageTagId).ToArray();
   }

   /// <summary>Replaces the tags of one image; the caller saves.</summary>
   private async Task SetTagsAsync(string imageId, string[] names, CancellationToken ct) {
      var tagIds = names.Length == 0 ? [] : await EnsureTagsAsync(names, ct);
      var current = await db.TagLinks.AsTracking().Where(x => x.cImageId == imageId).ToArrayAsync(ct);
      foreach (var link in current)
         if (!tagIds.Contains(link.cImageTagId)) db.TagLinks.Remove(link);
      var now = DateTime.UtcNow;
      foreach (var tagId in tagIds)
         if (!current.Any(x => x.cImageTagId == tagId)) db.TagLinks.Add(new ta_ImageTagLink { cImageId = imageId, cImageTagId = tagId, datestamp = now });
   }

   private Task RemoveUnusedTagsAsync(CancellationToken ct) =>
      db.Tags.Where(t => !db.TagLinks.Any(l => l.cImageTagId == t.cImageTagId)).ExecuteDeleteAsync(ct);

   /// <summary>Marks a variant to be generated (again) with a fresh attempt counter.</summary>
   private static void Queue(ta_ImageVariant variant) {
      variant.cImageVariantState = (int)(variant.cImageVariantVersion is null ? ImageVariantState.Pending : ImageVariantState.Outdated);
      variant.cImageVariantAttempts = 0;
      variant.cImageVariantError = null;
      variant.ustamp = DateTime.UtcNow;
   }

   /// <summary>Removes every version of an object; a missing object is not an error.</summary>
   private async Task PurgeObjectAsync(string key, CancellationToken ct) {
      if (store is null) return;
      try {
         foreach (var version in await store.VersionsAsync(Bucket, key, ct))
            await store.PurgeVersionAsync(Bucket, key, version.Version, ct);
      }
      catch (ActionException ex) when (ex.StatusCode == 404) { /* nothing stored under this key */ }
   }

   private async Task<string> BaseUrlAsync(CancellationToken ct) {
      var configured = (await SettingsAsync(ct)).PublicBaseUrl.Trim().TrimEnd('/');
      if (configured.Length > 0) return configured;
      var request = http?.HttpContext?.Request;
      return request is null ? "" : $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/');
   }

   private Task AuditAsync(string key, string kind, string summary, object? detail = null, string targetType = "image") =>
      audit is null
         ? Task.CompletedTask
         : audit.WriteNowAsync(new AuditEntryDraft {
            Group = SystemAuditCatalog.ImageStorage, Key = key, Kind = kind, Summary = summary, TargetType = targetType, Detail = detail
         });

   private static ImageListItem MapItem(vi_Image x) => new(x.cImageId, x.cImageName, x.cImageOwner, x.cImageFolderId, x.cvImageFolderName,
      x.cvImageProfileName, x.cImageAlt, (ImageFormat)x.cImageFormat, x.cImageMime, x.cImageWidth, x.cImageHeight, x.cImageBytes, x.cImageVersion,
      (ImageState)x.cImageState, x.ccImageVariantCount, x.ccImageVariantWaitingCount, x.ccImageVariantProblemCount, x.ccImageLinkCount,
      x.cImageWarning, x.datestamp, x.ustamp);

   private static ImageVariantInfo MapVariant(ta_ImageVariant v, ImageLinkInfo? link) => new(v.cImageVariantId, v.cImageId, v.cImageVariantName,
      (ImageVariantState)v.cImageVariantState, (ImageVariantSource)v.cImageVariantSource, ImageVariantSpec.FromJson(v.cImageVariantSpec),
      v.cImageVariantError, v.cImageVariantAttempts, v.cImageVariantMime, v.cImageVariantWidth, v.cImageVariantHeight, v.cImageVariantBytes,
      v.cImageVariantVersion, link, v.ustamp);

   private static ImageLinkInfo MapLink(ta_ImageLink link, ta_Image image, ta_ImageVariant? variant, string baseUrl) {
      var version = variant is null ? image.cImageVersion : variant.cImageVariantVersion;
      var status = image.cImageState < 0 ? "Image deleted"
         : link.cImageLinkState < 0 ? "Link disabled"
         : variant is null || HasResult(variant) ? ""
         : variant.cImageVariantState == (int)ImageVariantState.Failed ? "Variant failed" : "Variant not ready";
      return new ImageLinkInfo(link.cImageLinkId, link.cImageId, image.cImageName, image.cImageOwner, link.cImageVariantId,
         variant?.cImageVariantName ?? ImageNames.Original, link.cImageLinkFolder, link.cImageLinkFileName, link.cImageLinkPath,
         ImageStorageEndpoint.PublicUrl(baseUrl, link.cImageLinkPath, version),
         variant is null ? image.cImageMime : variant.cImageVariantMime ?? ImageNames.MimeOf(ImageVariantSpec.FromJson(variant.cImageVariantSpec).Format),
         variant is null ? image.cImageWidth : variant.cImageVariantWidth, variant is null ? image.cImageHeight : variant.cImageVariantHeight,
         variant is null ? image.cImageBytes : variant.cImageVariantBytes, status.Length == 0, status, link.datestamp);
   }
   #endregion
}
