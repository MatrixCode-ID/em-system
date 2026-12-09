using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Http;

namespace Em.Api.Core.ImageStorage;

/// <summary>A link on an Image Storage explorer page.</summary>
/// <param name="Label">Text of the link.</param>
/// <param name="Href">Address, starting with a slash.</param>
public sealed record ImageStoreCrumb(string Label, string Href);

/// <summary>A public folder shown on an explorer page.</summary>
/// <param name="Name">Folder name.</param>
/// <param name="Href">Address of the folder page.</param>
/// <param name="FileCount">Public files in the folder and below it.</param>
public sealed record ImageStoreFolderEntry(string Name, string Href, int FileCount);

/// <summary>A public file shown on an explorer page.</summary>
/// <param name="Name">Public file name.</param>
/// <param name="Href">Address of the file.</param>
/// <param name="ThumbnailHref">Address of the smallest public file of the same image, used as the preview.</param>
/// <param name="Alt">Alternative text of the image, or its display name.</param>
/// <param name="Mime">Media type.</param>
/// <param name="Width">Width in pixels, when known.</param>
/// <param name="Height">Height in pixels, when known.</param>
/// <param name="Bytes">Size in bytes, when known.</param>
/// <param name="Modified">Time the file was last written (UTC).</param>
public sealed record ImageStoreFileEntry(string Name, string Href, string ThumbnailHref, string Alt, string Mime, int? Width, int? Height,
   long? Bytes, DateTime Modified);

/// <summary>What an explorer page of the public image folders shows.</summary>
public sealed record ImageStoreFolderPage
{
   /// <summary>Public folder of the page without slashes at either end; empty for the root.</summary>
   public required string Folder { get; init; }

   /// <summary>Path of the page as requested, for example <c>/image-store/paintings/</c>.</summary>
   public required string RequestPath { get; init; }

   /// <summary>Links from the root to this folder.</summary>
   public required IReadOnlyList<ImageStoreCrumb> Breadcrumbs { get; init; }

   /// <summary>Address of the parent folder; <c>null</c> at the root.</summary>
   public string? ParentHref { get; init; }

   /// <summary>Folders directly below this one.</summary>
   public required IReadOnlyList<ImageStoreFolderEntry> Folders { get; init; }

   /// <summary>Files of this page.</summary>
   public required IReadOnlyList<ImageStoreFileEntry> Files { get; init; }

   /// <summary>Files directly in the folder, on all pages.</summary>
   public int TotalFiles { get; init; }

   /// <summary>Page number, starting at 1.</summary>
   public int Page { get; init; } = 1;

   /// <summary>Number of pages.</summary>
   public int PageCount { get; init; } = 1;

   /// <summary>Address of the previous page, when there is one.</summary>
   public string? PreviousHref { get; init; }

   /// <summary>Address of the next page, when there is one.</summary>
   public string? NextHref { get; init; }

   /// <summary>Host application name.</summary>
   public required string ApplicationName { get; init; }
}

/// <summary>What the "not found" page of the public image folders shows.</summary>
/// <param name="RequestPath">Path that was requested.</param>
/// <param name="RootHref">Address of the root explorer page.</param>
/// <param name="ApplicationName">Host application name.</param>
public sealed record ImageStoreNotFoundPage(string RequestPath, string RootHref, string ApplicationName);

/// <summary>
/// Renders the explorer pages below <c>/image-store</c>. A host replaces the built-in look with
/// <c>builder.UseImageStoreSkin&lt;T&gt;()</c>. The engine sets the status code and the cache and robots headers;
/// the skin writes the body. Pages must use plain links and images so that crawlers can follow them.
/// </summary>
public interface IEmImageStoreSkin
{
   /// <summary>Writes the page of a public folder.</summary>
   Task RenderFolderAsync(ImageStoreFolderPage page, HttpContext context);

   /// <summary>Writes the page for a folder that does not exist. Not used for files, which answer a plain 404.</summary>
   Task RenderNotFoundAsync(ImageStoreNotFoundPage page, HttpContext context);
}

/// <summary>Built-in explorer pages: self-contained HTML with inline CSS, light and dark, no scripts.</summary>
internal sealed class DefaultImageStoreSkin : IEmImageStoreSkin
{
   private static readonly HtmlEncoder Html = HtmlEncoder.Default;

   private const string Css =
      ":root{color-scheme:light dark;--fg:#1c1b1f;--muted:#5f6368;--bg:#fafafa;--card:#fff;--line:#dadce0;--link:#0b57d0}" +
      "@media(prefers-color-scheme:dark){:root{--fg:#e6e1e5;--muted:#a8adb4;--bg:#141218;--card:#1d1b20;--line:#3c4043;--link:#a8c7fa}}" +
      "*{box-sizing:border-box}body{margin:0;font:15px/1.5 system-ui,-apple-system,'Segoe UI',Roboto,sans-serif;color:var(--fg);background:var(--bg)}" +
      "main{max-width:1200px;margin:0 auto;padding:24px 20px 48px}a{color:var(--link);text-decoration:none}a:hover{text-decoration:underline}" +
      "nav{font-size:14px;color:var(--muted);margin-bottom:8px;word-break:break-all}h1{font-size:22px;font-weight:600;margin:0 0 20px;word-break:break-all}" +
      "h2{font-size:13px;font-weight:600;letter-spacing:.06em;text-transform:uppercase;color:var(--muted);margin:24px 0 10px}" +
      "ul{list-style:none;margin:0;padding:0;display:grid;gap:12px}.folders{grid-template-columns:repeat(auto-fill,minmax(220px,1fr))}" +
      ".files{grid-template-columns:repeat(auto-fill,minmax(200px,1fr))}" +
      "li{background:var(--card);border:1px solid var(--line);border-radius:12px;overflow:hidden}.folders a{display:block;padding:12px 14px;font-weight:500}" +
      ".folders span{display:block;font-size:12px;color:var(--muted);font-weight:400}" +
      ".thumb{display:flex;align-items:center;justify-content:center;height:160px;background:rgba(127,127,127,.12)}" +
      ".thumb img{max-width:100%;max-height:160px;object-fit:contain;display:block}.meta{padding:10px 12px}" +
      ".meta a{display:block;font-weight:500;word-break:break-all}.meta span{display:block;font-size:12px;color:var(--muted)}" +
      ".pager{display:flex;gap:16px;align-items:center;margin-top:24px;font-size:14px;color:var(--muted)}.empty{color:var(--muted)}";

   public Task RenderFolderAsync(ImageStoreFolderPage page, HttpContext context) {
      var title = page.Folder.Length == 0 ? "Images" : page.Folder;
      var html = new StringBuilder(4096);
      html.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">")
         .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">")
         .Append("<title>").Append(Html.Encode(title + " - " + page.ApplicationName)).Append("</title>")
         .Append("<style>").Append(Css).Append("</style></head><body><main><nav aria-label=\"Breadcrumb\">");
      for (var index = 0; index < page.Breadcrumbs.Count; index++) {
         if (index > 0) html.Append(" / ");
         html.Append("<a href=\"").Append(Html.Encode(page.Breadcrumbs[index].Href)).Append("\">").Append(Html.Encode(page.Breadcrumbs[index].Label)).Append("</a>");
      }
      html.Append("</nav><h1>").Append(Html.Encode(title)).Append("</h1>");

      if (page.Folders.Count > 0) {
         html.Append("<h2>Folders</h2><ul class=\"folders\">");
         foreach (var folder in page.Folders) {
            html.Append("<li><a href=\"").Append(Html.Encode(folder.Href)).Append("\">").Append(Html.Encode(folder.Name))
               .Append("<span>").Append(folder.FileCount.ToString("N0", CultureInfo.InvariantCulture)).Append(folder.FileCount == 1 ? " image" : " images")
               .Append("</span></a></li>");
         }
         html.Append("</ul>");
      }

      if (page.Files.Count > 0) {
         html.Append("<h2>Images</h2><ul class=\"files\">");
         foreach (var file in page.Files) {
            html.Append("<li><a class=\"thumb\" href=\"").Append(Html.Encode(file.Href)).Append("\"><img loading=\"lazy\" src=\"")
               .Append(Html.Encode(file.ThumbnailHref)).Append("\" alt=\"").Append(Html.Encode(file.Alt)).Append("\"></a><div class=\"meta\"><a href=\"")
               .Append(Html.Encode(file.Href)).Append("\">").Append(Html.Encode(file.Name)).Append("</a><span>");
            if (file.Width is { } w && file.Height is { } h) html.Append(w).Append(" × ").Append(h).Append(" px · ");
            if (file.Bytes is { } bytes) html.Append(Html.Encode(Size(bytes))).Append(" · ");
            html.Append(file.Modified.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append("</span></div></li>");
         }
         html.Append("</ul>");
      }

      if (page.Folders.Count == 0 && page.Files.Count == 0) html.Append("<p class=\"empty\">There are no public images here yet.</p>");

      if (page.PageCount > 1) {
         html.Append("<div class=\"pager\">");
         if (page.PreviousHref is not null) html.Append("<a rel=\"prev\" href=\"").Append(Html.Encode(page.PreviousHref)).Append("\">Previous</a>");
         html.Append("<span>Page ").Append(page.Page).Append(" of ").Append(page.PageCount).Append("</span>");
         if (page.NextHref is not null) html.Append("<a rel=\"next\" href=\"").Append(Html.Encode(page.NextHref)).Append("\">Next</a>");
         html.Append("</div>");
      }
      html.Append("</main></body></html>");
      return WriteAsync(context, html.ToString());
   }

   public Task RenderNotFoundAsync(ImageStoreNotFoundPage page, HttpContext context) {
      var html = new StringBuilder(1024);
      html.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">")
         .Append("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\"><meta name=\"robots\" content=\"noindex\">")
         .Append("<title>Not found - ").Append(Html.Encode(page.ApplicationName)).Append("</title><style>").Append(Css).Append("</style></head><body><main>")
         .Append("<h1>Not found</h1><p class=\"empty\">There is no public image folder at ").Append(Html.Encode(page.RequestPath))
         .Append(".</p><p><a href=\"").Append(Html.Encode(page.RootHref)).Append("\">Browse all public images</a></p></main></body></html>");
      return WriteAsync(context, html.ToString());
   }

   private static Task WriteAsync(HttpContext context, string html) {
      var bytes = Encoding.UTF8.GetBytes(html);
      context.Response.ContentType = "text/html; charset=utf-8";
      context.Response.ContentLength = bytes.Length;
      return HttpMethods.IsHead(context.Request.Method) ? Task.CompletedTask : context.Response.Body.WriteAsync(bytes, 0, bytes.Length, context.RequestAborted);
   }

   private static string Size(long bytes) => bytes switch {
      < 1024 => bytes.ToString(CultureInfo.InvariantCulture) + " B",
      < 1024 * 1024 => (bytes / 1024d).ToString("0.#", CultureInfo.InvariantCulture) + " KB",
      < 1024L * 1024 * 1024 => (bytes / 1048576d).ToString("0.#", CultureInfo.InvariantCulture) + " MB",
      _ => (bytes / 1073741824d).ToString("0.##", CultureInfo.InvariantCulture) + " GB"
   };
}
