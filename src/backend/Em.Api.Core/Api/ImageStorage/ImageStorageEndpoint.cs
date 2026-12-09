using System.Globalization;
using System.Security;
using System.Text;
using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Em.Api.Core.ImageStorage;

/// <summary>
/// Public, anonymous access to image files that have a public link: <c>GET</c>/<c>HEAD
/// /image-store/&lt;public folder&gt;/&lt;file name&gt;</c>, explorer pages for <c>/image-store/</c> and every public
/// folder, and <c>/image-store/sitemap.xml</c>. It is not an action and sits outside <c>/api</c>, without the
/// action timeout and rate limit.
/// </summary>
/// <remarks>
/// Answers are made for browsers, CDNs and search engines: files are sent inline with their length, a strong
/// <c>ETag</c>, <c>Last-Modified</c>, byte ranges and <c>Cache-Control: public</c>; nothing depends on identity,
/// cookies or the <c>Host</c> header; the query string is ignored when a file is looked up. Everything that is not
/// served answers a plain 404 with <c>Cache-Control: no-store</c>.
/// </remarks>
public static class ImageStorageEndpoint
{
   /// <summary>URL path prefix of the public image files.</summary>
   public const string PublicRequestPath = "/image-store";

   /// <summary>Files per explorer page.</summary>
   internal const int PageSize = 60;

   /// <summary>Entries per sitemap file.</summary>
   internal const int SitemapSize = 1000;

   private const string ListingCache = "public, max-age=300";
   private static readonly object SitemapLock = new();
   private static (ImageStorageRuntime? Runtime, int Generation, SitemapEntry[] Entries) _sitemap;

   private sealed record SitemapEntry(string Path, DateTime Modified);

   /// <summary>Builds the public address of a link path.</summary>
   /// <param name="baseUrl">Scheme and host (and optional path) without a trailing slash; empty gives a root-relative address.</param>
   /// <param name="path">Public path of the link.</param>
   /// <param name="version">Object version of the file; added as <c>?v=</c> so that caches fetch a regenerated file again.</param>
   public static string PublicUrl(string? baseUrl, string path, int? version) =>
      (baseUrl ?? "").TrimEnd('/') + PublicRequestPath + "/" + path + (version is null ? "" : "?v=" + version.Value.ToString(CultureInfo.InvariantCulture));

   /// <summary>Handles a request below <see cref="PublicRequestPath"/>.</summary>
   public static async Task HandleAsync(HttpContext ctx) {
      var services = ctx.RequestServices;
      if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)) { NotFound(ctx); return; }
      if (!await services.GetRequiredService<FeatureServiceRegistry>().AllowPublicAsync("ObjectStorage", ctx)) { NotFound(ctx); return; }
      if (!TryParse(ctx, out var root, out var path, out var isFolder)) { NotFound(ctx); return; }

      var runtime = services.GetRequiredService<ImageStorageRuntime>();
      var db = services.GetRequiredService<ImageStorageDbContext>();
      var ct = ctx.RequestAborted;
      var settings = await ImageStore.ReadSettingsAsync(db, runtime, ct);
      ctx.Response.Headers.XContentTypeOptions = "nosniff";
      if (!settings.AllowSearchIndexing) ctx.Response.Headers["X-Robots-Tag"] = "noindex";

      if (path is null) {
         // "/image-store" without the slash: relative links on the page need the slash.
         Redirect(ctx, root + "/");
         return;
      }
      if (isFolder) {
         await FolderAsync(ctx, db, runtime, root, path, ct);
         return;
      }
      if (path.IndexOf('/') < 0 && path.StartsWith("sitemap", StringComparison.Ordinal) && path.EndsWith(".xml", StringComparison.Ordinal)) {
         await SitemapAsync(ctx, db, runtime, settings, root, path, ct);
         return;
      }
      await FileAsync(ctx, db, runtime, settings, root, path, ct);
   }

   private static async Task FileAsync(HttpContext ctx, ImageStorageDbContext db, ImageStorageRuntime runtime, ImageSettings settings, string root,
      string path, CancellationToken ct) {
      var link = await db.Links.SingleOrDefaultAsync(x => x.cImageLinkPath == path, ct);
      if (link is null) {
         // A public folder asked for without its slash.
         var prefix = path + "/";
         if (await db.Links.AnyAsync(x => x.cImageLinkFolder == path || x.cImageLinkFolder.StartsWith(prefix), ct)) Redirect(ctx, root + "/" + path + "/");
         else NotFound(ctx);
         return;
      }
      if (link.cImageLinkState < 0 || link.cImageLinkPath != path) { NotFound(ctx); return; }
      var image = await db.Images.SingleOrDefaultAsync(x => x.cImageId == link.cImageId, ct);
      if (image is null || image.cImageState < 0) { NotFound(ctx); return; }
      string key, mime, tag;
      if (link.cImageVariantId is null) {
         key = ImageStore.OriginalKey(image.cImageId);
         mime = image.cImageMime;
         tag = image.cImageId;
      }
      else {
         var variant = await db.Variants.SingleOrDefaultAsync(x => x.cImageVariantId == link.cImageVariantId, ct);
         if (variant is null || !ImageStore.HasResult(variant)) { NotFound(ctx); return; }
         key = ImageStore.VariantKey(image.cImageId, variant.cImageVariantId);
         mime = variant.cImageVariantMime ?? "application/octet-stream";
         tag = variant.cImageVariantId;
      }
      var store = ctx.RequestServices.GetService<IObjectStore>();
      if (store is null) { NotFound(ctx); return; }
      StoreObjectRead read;
      try { read = await store.OpenAsync(runtime.Bucket, key, null, ct); }
      catch (ActionException) { NotFound(ctx); return; }

      var headers = ctx.Response.Headers;
      // SVG is the reason for the sandbox: opened directly, it must not run script or reach other documents.
      headers.ContentSecurityPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; img-src data:";
      headers.CacheControl = $"public, max-age={settings.MaxAgeSeconds.ToString(CultureInfo.InvariantCulture)}, s-maxage={settings.SharedMaxAgeSeconds.ToString(CultureInfo.InvariantCulture)}";
      headers.ContentDisposition = new ContentDispositionHeaderValue("inline") { FileName = link.cImageLinkFileName }.ToString();
      var etag = new EntityTagHeaderValue($"\"{tag}-{read.Info.Version.ToString(CultureInfo.InvariantCulture)}\"");
      await Results.Stream(read.Content, mime, lastModified: new DateTimeOffset(DateTime.SpecifyKind(read.Info.ModifiedAt, DateTimeKind.Utc)),
         entityTag: etag, enableRangeProcessing: true).ExecuteAsync(ctx);
   }

   private static async Task FolderAsync(HttpContext ctx, ImageStorageDbContext db, ImageStorageRuntime runtime, string root, string folder,
      CancellationToken ct) {
      var accept = ctx.Request.Headers.Accept.ToString();
      if (accept.Length > 0 && !accept.Contains("text/html", StringComparison.OrdinalIgnoreCase) && !accept.Contains("*/*", StringComparison.Ordinal)) {
         NotFound(ctx);
         return;
      }
      var skin = ctx.RequestServices.GetRequiredService<IEmImageStoreSkin>();
      var prefix = folder.Length == 0 ? "" : folder + "/";
      var servable = Servable(db);
      var folders = await (folder.Length == 0 ? servable : servable.Where(x => x.cImageLinkFolder.StartsWith(prefix)))
         .Where(x => x.cImageLinkFolder != folder).GroupBy(x => x.cImageLinkFolder).Select(g => new { Folder = g.Key, Count = g.Count() }).ToArrayAsync(ct);
      var total = await servable.CountAsync(x => x.cImageLinkFolder == folder, ct);
      if (folder.Length > 0 && total == 0 && folders.Length == 0) {
         ctx.Response.StatusCode = StatusCodes.Status404NotFound;
         ctx.Response.Headers.CacheControl = "no-store";
         await skin.RenderNotFoundAsync(new ImageStoreNotFoundPage(root + "/" + prefix, root + "/", runtime.ApplicationName), ctx);
         return;
      }
      var pageCount = Math.Max(1, (total + PageSize - 1) / PageSize);
      var page = int.TryParse(ctx.Request.Query["page"], NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Clamp(asked, 1, pageCount) : 1;
      var links = await servable.Where(x => x.cImageLinkFolder == folder).OrderBy(x => x.cImageLinkFileName)
         .Skip((page - 1) * PageSize).Take(PageSize).ToArrayAsync(ct);

      // Everything the page shows about a file comes from its image and variant; the preview is the smallest public file of the same image.
      var imageIds = links.Select(x => x.cImageId).Distinct().ToArray();
      var images = await db.Images.Where(x => imageIds.Contains(x.cImageId)).ToDictionaryAsync(x => x.cImageId, ct);
      var siblings = await servable.Where(x => imageIds.Contains(x.cImageId)).ToArrayAsync(ct);
      var variantIds = siblings.Where(x => x.cImageVariantId != null).Select(x => x.cImageVariantId!).Distinct().ToArray();
      var variants = await db.Variants.Where(x => variantIds.Contains(x.cImageVariantId)).ToDictionaryAsync(x => x.cImageVariantId, ct);

      long? BytesOf(ta_ImageLink link) => link.cImageVariantId is null ? images[link.cImageId].cImageBytes : variants.GetValueOrDefault(link.cImageVariantId)?.cImageVariantBytes;
      int? VersionOf(ta_ImageLink link) => link.cImageVariantId is null ? images[link.cImageId].cImageVersion : variants.GetValueOrDefault(link.cImageVariantId)?.cImageVariantVersion;
      string Href(ta_ImageLink link) => PublicUrl(root[..^PublicRequestPath.Length], link.cImageLinkPath, VersionOf(link));

      var files = links.Select(link => {
         var image = images[link.cImageId];
         var variant = link.cImageVariantId is null ? null : variants.GetValueOrDefault(link.cImageVariantId);
         var smallest = siblings.Where(x => x.cImageId == link.cImageId).OrderBy(x => BytesOf(x) ?? long.MaxValue).First();
         return new ImageStoreFileEntry(link.cImageLinkFileName, Href(link), Href(smallest), string.IsNullOrWhiteSpace(image.cImageAlt) ? image.cImageName : image.cImageAlt,
            variant is null ? image.cImageMime : variant.cImageVariantMime ?? "", variant is null ? image.cImageWidth : variant.cImageVariantWidth,
            variant is null ? image.cImageHeight : variant.cImageVariantHeight, BytesOf(link), variant?.ustamp ?? image.datestamp);
      }).ToArray();

      var children = folders.GroupBy(x => x.Folder[prefix.Length..].Split('/')[0], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal)
         .Select(g => new ImageStoreFolderEntry(g.Key, root + "/" + prefix + g.Key + "/", g.Sum(x => x.Count))).ToArray();
      var crumbs = new List<ImageStoreCrumb> { new("images", root + "/") };
      var walked = "";
      foreach (var segment in folder.Split('/', StringSplitOptions.RemoveEmptyEntries)) {
         walked += segment + "/";
         crumbs.Add(new ImageStoreCrumb(segment, root + "/" + walked));
      }
      var self = root + "/" + prefix;
      ctx.Response.Headers.CacheControl = ListingCache;
      await skin.RenderFolderAsync(new ImageStoreFolderPage {
         Folder = folder, RequestPath = self, Breadcrumbs = crumbs, ParentHref = folder.Length == 0 ? null : crumbs[^2].Href, Folders = children,
         Files = files, TotalFiles = total, Page = page, PageCount = pageCount,
         PreviousHref = page > 1 ? self + (page == 2 ? "" : "?page=" + (page - 1).ToString(CultureInfo.InvariantCulture)) : null,
         NextHref = page < pageCount ? self + "?page=" + (page + 1).ToString(CultureInfo.InvariantCulture) : null,
         ApplicationName = runtime.ApplicationName
      }, ctx);
   }

   private static async Task SitemapAsync(HttpContext ctx, ImageStorageDbContext db, ImageStorageRuntime runtime, ImageSettings settings, string root,
      string name, CancellationToken ct) {
      if (!settings.AllowSearchIndexing) { NotFound(ctx); return; }
      var entries = await SitemapEntriesAsync(db, runtime, ct);
      var files = Math.Max(1, (entries.Length + SitemapSize - 1) / SitemapSize);
      var configured = settings.PublicBaseUrl.Trim().TrimEnd('/');
      var baseUrl = configured.Length > 0 ? configured : $"{ctx.Request.Scheme}://{ctx.Request.Host}{root[..^PublicRequestPath.Length]}";
      var xml = new StringBuilder(4096);
      xml.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n");
      int part;
      if (name == "sitemap.xml" && files > 1) {
         xml.Append("<sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n");
         for (var index = 1; index <= files; index++)
            xml.Append("<sitemap><loc>").Append(SecurityElement.Escape(baseUrl + PublicRequestPath + "/sitemap-" + index.ToString(CultureInfo.InvariantCulture) + ".xml"))
               .Append("</loc></sitemap>\n");
         xml.Append("</sitemapindex>\n");
      }
      else if (name == "sitemap.xml" || (name.StartsWith("sitemap-", StringComparison.Ordinal)
                                         && int.TryParse(name.AsSpan(8, name.Length - 12), NumberStyles.None, CultureInfo.InvariantCulture, out part)
                                         && part >= 1 && part <= files && files > 1)) {
         part = name == "sitemap.xml" ? 1 : int.Parse(name.AsSpan(8, name.Length - 12), NumberStyles.None, CultureInfo.InvariantCulture);
         xml.Append("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\" xmlns:image=\"http://www.google.com/schemas/sitemap-image/1.1\">\n");
         foreach (var entry in entries.Skip((part - 1) * SitemapSize).Take(SitemapSize)) {
            var loc = SecurityElement.Escape(PublicUrl(baseUrl, entry.Path, null));
            xml.Append("<url><loc>").Append(loc).Append("</loc><lastmod>").Append(entry.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
               .Append("</lastmod><image:image><image:loc>").Append(loc).Append("</image:loc></image:image></url>\n");
         }
         xml.Append("</urlset>\n");
      }
      else { NotFound(ctx); return; }
      var bytes = Encoding.UTF8.GetBytes(xml.ToString());
      ctx.Response.ContentType = "application/xml; charset=utf-8";
      ctx.Response.ContentLength = bytes.Length;
      ctx.Response.Headers.CacheControl = ListingCache;
      if (!HttpMethods.IsHead(ctx.Request.Method)) await ctx.Response.Body.WriteAsync(bytes, ct);
   }

   private static async Task<SitemapEntry[]> SitemapEntriesAsync(ImageStorageDbContext db, ImageStorageRuntime runtime, CancellationToken ct) {
      var generation = runtime.LinkGeneration;
      lock (SitemapLock) {
         if (ReferenceEquals(_sitemap.Runtime, runtime) && _sitemap.Generation == generation) return _sitemap.Entries;
      }
      var rows = await Servable(db).OrderBy(x => x.cImageLinkPath).Select(x => new { x.cImageLinkPath, x.ustamp }).ToArrayAsync(ct);
      var entries = rows.Select(x => new SitemapEntry(x.cImageLinkPath, x.ustamp)).ToArray();
      lock (SitemapLock) { _sitemap = (runtime, generation, entries); }
      return entries;
   }

   /// <summary>Links whose address answers with a file now: the link and its image are active and a variant has a result.</summary>
   private static IQueryable<ta_ImageLink> Servable(ImageStorageDbContext db) => db.Links.Where(l => l.cImageLinkState >= 0
      && db.Images.Any(i => i.cImageId == l.cImageId && i.cImageState >= 0)
      && (l.cImageVariantId == null || db.Variants.Any(v => v.cImageVariantId == l.cImageVariantId && v.cImageVariantVersion != null
         && (v.cImageVariantState == (int)ImageVariantState.Ready || v.cImageVariantState == (int)ImageVariantState.Outdated
             || v.cImageVariantState == (int)ImageVariantState.Processing))));

   /// <summary>
   /// Splits the request into the root address (<c>&lt;path base&gt;/image-store</c>) and the public path below it,
   /// decoded once. <paramref name="path"/> is <c>null</c> for the root without a slash; <paramref name="isFolder"/>
   /// is set when the request ends with a slash. Returns <c>false</c> for a path that can never match a link.
   /// </summary>
   internal static bool TryParse(HttpContext ctx, out string root, out string? path, out bool isFolder) {
      root = PublicRequestPath;
      path = null;
      isFolder = false;
      var raw = ctx.Features.Get<IHttpRequestFeature>()?.RawTarget;
      if (string.IsNullOrEmpty(raw) || raw[0] != '/') raw = (ctx.Request.PathBase + ctx.Request.Path).ToString();
      var query = raw.IndexOf('?');
      if (query >= 0) raw = raw[..query];
      var at = raw.IndexOf(PublicRequestPath, StringComparison.OrdinalIgnoreCase);
      if (at < 0) return false;
      root = raw[..(at + PublicRequestPath.Length)];
      var rest = raw[(at + PublicRequestPath.Length)..];
      if (rest.Length == 0) return true;
      if (rest[0] != '/') return false;
      string decoded;
      try { decoded = Uri.UnescapeDataString(rest[1..]); }
      catch (UriFormatException) { return false; }
      isFolder = decoded.Length == 0 || decoded[^1] == '/';
      decoded = decoded.TrimEnd('/');
      if (decoded.Length > ImageNames.MaxPathLength || decoded.Contains("//", StringComparison.Ordinal)) return false;
      if (decoded.Length > 0)
         foreach (var segment in decoded.Split('/'))
            if (ImageNames.ValidateSegment(segment) is not null) return false;
      path = decoded;
      return true;
   }

   private static void NotFound(HttpContext ctx) {
      ctx.Response.StatusCode = StatusCodes.Status404NotFound;
      ctx.Response.Headers.CacheControl = "no-store";
   }

   private static void Redirect(HttpContext ctx, string location) {
      ctx.Response.StatusCode = StatusCodes.Status301MovedPermanently;
      ctx.Response.Headers.Location = location;
      ctx.Response.Headers.CacheControl = ListingCache;
   }
}
