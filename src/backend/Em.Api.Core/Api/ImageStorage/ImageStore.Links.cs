using Em.Api.Core.Models;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.ImageStorage;

internal sealed partial class ImageStore
{
   #region Public links
   public async Task<ImageLinkInfo> SaveLinkAsync(ImageLinkSave request, CancellationToken ct = default) {
      ArgumentNullException.ThrowIfNull(request);
      var image = await ActiveImageAsync(request.ImageId, ct);
      ta_ImageVariant? variant = null;
      var variantId = string.IsNullOrWhiteSpace(request.VariantId) ? null : request.VariantId;
      if (variantId is not null) {
         variant = await db.Variants.SingleOrDefaultAsync(x => x.cImageVariantId == variantId && x.cImageId == image.cImageId, ct)
                   ?? throw new ActionException("The variant was not found.", 404);
      }
      var mime = variant is null ? image.cImageMime : ImageNames.MimeOf(ImageVariantSpec.FromJson(variant.cImageVariantSpec).Format);
      var folder = ImageNames.NormalizeFolder(request.Folder);
      var fileName = ImageNames.NormalizeFileName(request.FileName);
      if (ImageNames.ValidateLink(folder, fileName, mime) is { } error) throw new ActionException(error, 400);
      var path = ImageNames.CombinePath(folder, fileName);

      var row = await db.Links.AsTracking().SingleOrDefaultAsync(x => x.cImageId == image.cImageId && x.cImageVariantId == variantId, ct);
      var oldPath = row?.cImageLinkPath;
      if (oldPath == path) return MapLink(row!, image, variant, await BaseUrlAsync(ct));
      await EnsureFreeAsync([path], row is null ? [] : [row.cImageLinkId], ct);
      var now = DateTime.UtcNow;
      if (row is null) {
         row = new ta_ImageLink { cImageLinkId = Ulid.NewUlid().ToString(), cImageId = image.cImageId, cImageVariantId = variantId, datestamp = now };
         db.Links.Add(row);
      }
      row.cImageLinkState = (int)ImageLinkState.Active;
      row.cImageLinkFolder = folder;
      row.cImageLinkFileName = fileName;
      row.cImageLinkPath = path;
      row.ustamp = now;
      try { await db.SaveChangesAsync(ct); }
      catch (Exception ex) when (EmDbErrors.IsUniqueConflict(ex)) {
         throw new ActionException($"The public path '{path}' is already in use.", 409);
      }
      runtime.LinksChanged();
      await AuditAsync(image.cImageId, "image.link.changed",
         oldPath is null ? $"Set public link '{path}' on image '{image.cImageName}'" : $"Changed public link '{oldPath}' to '{path}'",
         new { oldPath, newPath = path, variant = variant?.cImageVariantName ?? ImageNames.Original });
      return MapLink(row, image, variant, await BaseUrlAsync(ct));
   }

   public async Task RemoveLinksAsync(IReadOnlyCollection<string> linkIds, CancellationToken ct = default) {
      var ids = Batch(linkIds);
      var rows = await db.Links.Where(x => ids.Contains(x.cImageLinkId)).ToArrayAsync(ct);
      if (rows.Length == 0) return;
      var found = rows.Select(x => x.cImageLinkId).ToArray();
      await db.Links.Where(x => found.Contains(x.cImageLinkId)).ExecuteDeleteAsync(ct);
      runtime.LinksChanged();
      foreach (var row in rows)
         await AuditAsync(row.cImageId, "image.link.changed", $"Removed public link '{row.cImageLinkPath}'", new { oldPath = row.cImageLinkPath, newPath = (string?)null });
   }

   public async Task<ImageLinkFolderInfo[]> LinkFoldersAsync(CancellationToken ct = default) {
      var groups = await db.Links.GroupBy(x => x.cImageLinkFolder).Select(g => new { Folder = g.Key, Count = g.Count() }).ToArrayAsync(ct);
      var direct = new Dictionary<string, int>(StringComparer.Ordinal);
      var total = new Dictionary<string, int>(StringComparer.Ordinal);
      foreach (var group in groups) {
         if (group.Folder.Length == 0) continue;
         direct[group.Folder] = group.Count;
         foreach (var ancestor in Ancestors(group.Folder)) total[ancestor] = total.GetValueOrDefault(ancestor) + group.Count;
      }
      return total.Keys.OrderBy(x => x, StringComparer.Ordinal).Select(path => {
         var slash = path.LastIndexOf('/');
         return new ImageLinkFolderInfo(path, slash < 0 ? path : path[(slash + 1)..], slash < 0 ? "" : path[..slash], direct.GetValueOrDefault(path), total[path]);
      }).ToArray();
   }

   public async Task<ImageLinkPage> LinksAsync(string? folder, bool all, string? search, int page, int pageSize, CancellationToken ct = default) {
      page = Math.Max(1, page);
      var size = Math.Clamp(pageSize, 1, 200);
      var query = from link in db.Links
                  join image in db.Images on link.cImageId equals image.cImageId
                  join v in db.Variants on link.cImageVariantId equals v.cImageVariantId into variants
                  from variant in variants.DefaultIfEmpty()
                  select new { link, image, variant };
      if (!all) {
         var target = ImageNames.NormalizeFolder(folder);
         query = query.Where(x => x.link.cImageLinkFolder == target);
      }
      if (!string.IsNullOrWhiteSpace(search)) {
         var text = search.Trim();
         query = query.Where(x => x.link.cImageLinkPath.Contains(text) || x.image.cImageName.Contains(text));
      }
      var total = await query.CountAsync(ct);
      var rows = await query.OrderBy(x => x.link.cImageLinkPath).Skip((page - 1) * size).Take(size).ToArrayAsync(ct);
      var baseUrl = rows.Length == 0 ? "" : await BaseUrlAsync(ct);
      return new ImageLinkPage(rows.Select(x => MapLink(x.link, x.image, x.variant, baseUrl)).ToArray(), total, page, size);
   }

   public async Task<int> MoveLinkFolderAsync(string from, string? to, CancellationToken ct = default) {
      var source = ImageNames.NormalizeFolder(from);
      var target = ImageNames.NormalizeFolder(to);
      if (source.Length == 0) throw new ActionException("Choose the public folder to move.", 400);
      if (ImageNames.ValidateFolder(target) is { } error) throw new ActionException(error, 400);
      if (target == source) return 0;
      if (target.StartsWith(source + "/", StringComparison.Ordinal)) throw new ActionException("A public folder cannot be moved into itself.", 400);
      await using var tx = await db.Database.BeginTransactionAsync(ct);
      var prefix = source + "/";
      var rows = await db.Links.AsTracking().Where(x => x.cImageLinkFolder == source || x.cImageLinkFolder.StartsWith(prefix)).ToArrayAsync(ct);
      if (rows.Length == 0) throw new ActionException("The public folder was not found.", 404);
      var changes = new List<(string Image, string Old, string New)>(rows.Length);
      var now = DateTime.UtcNow;
      foreach (var row in rows) {
         var rest = row.cImageLinkFolder.Length == source.Length ? "" : row.cImageLinkFolder[prefix.Length..];
         var folder = target.Length == 0 ? rest : rest.Length == 0 ? target : target + "/" + rest;
         var path = ImageNames.CombinePath(folder, row.cImageLinkFileName);
         if (path.Length > ImageNames.MaxPathLength)
            throw new ActionException($"The path '{path}' would be longer than {ImageNames.MaxPathLength} characters.", 400);
         if (folder.Length == 0 && ImageNames.IsReservedRootName(row.cImageLinkFileName))
            throw new ActionException($"The file name '{row.cImageLinkFileName}' is reserved at the root.", 409);
         changes.Add((row.cImageId, row.cImageLinkPath, path));
         row.cImageLinkFolder = folder;
         row.cImageLinkPath = path;
         row.ustamp = now;
      }
      await EnsureFreeAsync(changes.Select(x => x.New).ToArray(), rows.Select(x => x.cImageLinkId).ToArray(), ct);
      try { await db.SaveChangesAsync(ct); }
      catch (Exception ex) when (EmDbErrors.IsUniqueConflict(ex)) {
         throw new ActionException("A path in the target folder is already in use.", 409);
      }
      await tx.CommitAsync(ct);
      runtime.LinksChanged();
      await AuditAsync(source, "image.link.changed", $"Moved public folder '{source}' to '{(target.Length == 0 ? "/" : target)}' ({rows.Length} links)",
         new { oldPath = source, newPath = target, links = changes.Take(200).Select(x => new { x.Image, x.Old, x.New }).ToArray() }, "folder");
      return rows.Length;
   }

   public async Task<int> RemoveLinkFolderAsync(string? folder, CancellationToken ct = default) {
      var target = ImageNames.NormalizeFolder(folder);
      var prefix = target + "/";
      var query = target.Length == 0 ? db.Links : db.Links.Where(x => x.cImageLinkFolder == target || x.cImageLinkFolder.StartsWith(prefix));
      var count = await query.ExecuteDeleteAsync(ct);
      if (count > 0) {
         runtime.LinksChanged();
         await AuditAsync(target.Length == 0 ? "/" : target, "image.link.changed",
            $"Removed {count} public links in folder '{(target.Length == 0 ? "/" : target)}'", new { oldPath = target, newPath = (string?)null, count }, "folder");
      }
      return count;
   }

   /// <summary>Every folder path that contains <paramref name="folder"/>, itself included: <c>a/b</c> gives <c>a</c> and <c>a/b</c>.</summary>
   internal static IEnumerable<string> Ancestors(string folder) {
      for (var index = folder.IndexOf('/'); index >= 0; index = folder.IndexOf('/', index + 1)) yield return folder[..index];
      if (folder.Length > 0) yield return folder;
   }

   /// <summary>
   /// Refuses with 409 when a new path is taken, or when a path would be a file and a folder at the same time.
   /// Links listed in <paramref name="ignore"/> are the ones being changed.
   /// </summary>
   private async Task EnsureFreeAsync(string[] paths, string[] ignore, CancellationToken ct) {
      var others = db.Links.Where(x => !ignore.Contains(x.cImageLinkId));
      var folders = paths.Select(p => p.LastIndexOf('/') is var slash and >= 0 ? p[..slash] : "").Where(f => f.Length > 0)
         .SelectMany(Ancestors).Distinct(StringComparer.Ordinal).ToArray();
      foreach (var chunk in paths.Chunk(400)) {
         var taken = await others.Where(x => chunk.Contains(x.cImageLinkPath)).Select(x => x.cImageLinkPath).FirstOrDefaultAsync(ct);
         if (taken is not null) throw new ActionException($"The public path '{taken}' is already in use.", 409);
      }
      foreach (var chunk in folders.Chunk(400)) {
         var file = await others.Where(x => chunk.Contains(x.cImageLinkPath)).Select(x => x.cImageLinkPath).FirstOrDefaultAsync(ct);
         if (file is not null) throw new ActionException($"'{file}' is a public file, so it cannot also be a folder.", 409);
      }
      // The other direction: a new file whose path is already used as a folder by another link.
      var usedFolders = new HashSet<string>(StringComparer.Ordinal);
      foreach (var used in await others.Select(x => x.cImageLinkFolder).Distinct().ToArrayAsync(ct))
         foreach (var ancestor in Ancestors(used)) usedFolders.Add(ancestor);
      var clash = paths.FirstOrDefault(usedFolders.Contains);
      if (clash is not null) throw new ActionException($"'{clash}' is a public folder, so it cannot also be a file.", 409);
      var set = paths.ToHashSet(StringComparer.Ordinal);
      var inner = folders.FirstOrDefault(set.Contains);
      if (inner is not null) throw new ActionException($"'{inner}' would be a public file and a folder at the same time.", 409);
   }
   #endregion
}
