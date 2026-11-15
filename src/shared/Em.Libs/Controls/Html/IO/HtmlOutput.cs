using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;

namespace Em.Controls.Html.IO;

/// <summary>Converts between HTML fragments and plain text (named HtmlPlainText instead of the plan's HtmlText, which
/// is the text node type of the model).</summary>
public static class HtmlPlainText
{
    /// <summary>Extracts readable plain text: blocks and line breaks become line feeds, list items get bullets or numbers,
    /// table cells are separated by tabs, pictures show their alternative text and fields their caption.</summary>
    /// <param name="html">The fragment.</param>
    /// <returns>The text.</returns>
    public static string ToPlainText(string? html)
    {
        var doc = HtmlParser.Parse(html);
        var sb = new StringBuilder();
        Write(doc.Root, sb);
        var lines = sb.ToString().Replace("\r", string.Empty).Split('\n').Select(l => l.TrimEnd());
        return Regex.Replace(string.Join("\n", lines), "\n{3,}", "\n\n").Trim('\n');
    }

    private static void Write(HtmlElement element, StringBuilder sb)
    {
        int number = element.Name == "ol" && int.TryParse(element.GetAttribute("start"), out int s) ? s : 1;
        foreach (var node in element.Children)
        {
            if (node is HtmlText t)
            {
                bool pre = element.Ancestors().Prepend(element).Any(a => CssDeclarations.Get(a.GetAttribute("style"), "white-space")?.StartsWith("pre", StringComparison.Ordinal) == true);
                var text = pre ? t.Text : Regex.Replace(t.Text, "[ \t\r\n\f]+", " ");
                if (!pre && (sb.Length == 0 || sb[^1] is '\n' or ' ' or '\t')) text = text.TrimStart(' ');
                sb.Append(text.Replace(' ', ' '));
                continue;
            }
            var e = (HtmlElement)node;
            if (CssDeclarations.Get(e.GetAttribute("style"), "display")?.Trim() == "none") continue;
            switch (e.Name)
            {
                case "br": sb.Append('\n'); continue;
                case "img":
                    if (e.GetAttribute("alt") is { Length: > 0 } alt) sb.Append('[').Append(alt).Append(']');
                    continue;
                case "hr": NewLine(sb); sb.Append("----\n"); continue;
                case "td" or "th":
                    Write(e, sb);
                    if (e.NextSibling is not null) sb.Append('\t');
                    continue;
                case "li":
                    NewLine(sb);
                    int depth = e.Ancestors().Count(a => a.Name is "ul" or "ol") - 1;
                    sb.Append(new string(' ', Math.Max(0, depth) * 2));
                    sb.Append(element.Name == "ol" ? number++.ToString(CultureInfo.InvariantCulture) + ". " : "• ");
                    Write(e, sb);
                    NewLine(sb);
                    continue;
            }
            if (e.IsField)
            {
                sb.Append(e.TextContent);
                continue;
            }
            bool block = HtmlTags.IsBlock(e.Name);
            if (block) NewLine(sb);
            Write(e, sb);
            if (block) NewLine(sb);
            if (e.Name is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "table" or "blockquote" ||
                e.Name is "ul" or "ol" && !e.Ancestors().Any(a => a.Name == "li"))
                sb.Append('\n');
        }
    }

    private static void NewLine(StringBuilder sb)
    {
        if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
    }

    /// <summary>Builds an HTML fragment from plain text: blank lines separate paragraphs, single line feeds become line
    /// breaks, and the text is encoded. Used to load old plain-text values.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The fragment.</returns>
    public static string FromPlainText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        var sb = new StringBuilder();
        foreach (var para in Regex.Split(normalized, "\n[ \t]*\n"))
        {
            if (para.Length == 0) continue;
            sb.Append("<p>");
            var lines = para.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) sb.Append("<br>");
                var line = lines[i];
                // Keep runs of spaces visible without changing single spaces.
                var encoded = HtmlSerializer.Encode(line).Replace("&quot;", "\"");
                encoded = Regex.Replace(encoded, "  +", m => " " + string.Concat(Enumerable.Repeat("&nbsp;", m.Length - 1)));
                sb.Append(encoded);
            }
            sb.Append("</p>");
        }
        return sb.ToString();
    }
}

/// <summary>Converts report field chips (<c>span[data-field]</c>) for a renderer.</summary>
public static class HtmlFieldTokens
{
    /// <summary>Replaces every field chip with a token in the renderer's syntax, for example "[Name]" for XtraReport.</summary>
    /// <param name="html">The fragment.</param>
    /// <param name="token">Maps a field name to its token text; the text is HTML-encoded.</param>
    /// <returns>The fragment with tokens.</returns>
    public static string Convert(string? html, Func<string, string> token)
    {
        ArgumentNullException.ThrowIfNull(token);
        return Replace(html, name => token(name));
    }

    /// <summary>Replaces every field chip with its value, HTML-encoded. A null value keeps the chip's caption.</summary>
    /// <param name="html">The fragment.</param>
    /// <param name="value">Maps a field name to its value, or null.</param>
    /// <returns>The resolved fragment.</returns>
    public static string Resolve(string? html, Func<string, string?> value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Replace(html, value);
    }

    /// <summary>Lists the field names used in a fragment, in order of first use.</summary>
    /// <param name="html">The fragment.</param>
    /// <returns>The names.</returns>
    public static IReadOnlyList<string> Names(string? html) =>
        HtmlParser.Parse(html).Root.Elements().Where(e => e.IsField).Select(e => e.GetAttribute("data-field")!).Distinct().ToList();

    private static string Replace(string? html, Func<string, string?> map)
    {
        var doc = HtmlParser.Parse(html);
        foreach (var field in doc.Root.Elements().Where(e => e.IsField).ToList())
        {
            var text = map(field.GetAttribute("data-field")!) ?? field.TextContent;
            var parent = field.Parent!;
            parent.Insert(field.Index, new HtmlText(text));
            field.Remove();
        }
        var root = doc.Root;
        Parsing.HtmlSanitizer.Clean(root, HtmlSanitizerOptions.Default with { AllowImageUrl = _ => true });
        return HtmlSerializer.Serialize(doc);
    }
}

/// <summary>A picture taken out of a fragment for an e-mail attachment.</summary>
/// <param name="ContentId">The content id referenced as cid: in the fragment.</param>
/// <param name="MimeType">The MIME type.</param>
/// <param name="Data">The picture bytes.</param>
public sealed record HtmlEmbeddedImage(string ContentId, string MimeType, byte[] Data);

/// <summary>Moves embedded pictures out of a fragment for e-mail sending.</summary>
public static class HtmlImages
{
    /// <summary>Replaces each embedded data-URI picture with a cid: reference and returns the pictures as parts.
    /// Identical pictures share one part.</summary>
    /// <param name="html">The fragment.</param>
    /// <param name="domain">The domain part of generated content ids.</param>
    /// <returns>The fragment with cid: references and the parts.</returns>
    public static (string Html, IReadOnlyList<HtmlEmbeddedImage> Parts) ExtractEmbedded(string? html, string domain = "html.local")
    {
        var doc = HtmlParser.Parse(html);
        var parts = new List<HtmlEmbeddedImage>();
        var byUri = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var img in doc.Root.Elements().Where(e => e.Name == "img"))
        {
            var src = img.GetAttribute("src");
            if (!HtmlImageFormat.TryDecodeDataUri(src, out var data, out var kind)) continue;
            if (!byUri.TryGetValue(src!, out var cid))
            {
                cid = $"image{parts.Count + 1}@{domain}";
                byUri[src!] = cid;
                parts.Add(new HtmlEmbeddedImage(cid, HtmlImageFormat.MimeType(kind)!, data));
            }
            img.SetAttribute("src", "cid:" + cid);
        }
        return (HtmlSerializer.Serialize(doc), parts);
    }
}

/// <summary>Output profiles of <see cref="HtmlCssInliner"/>.</summary>
public enum HtmlInlineProfile
{
    /// <summary>Styles inlined into style attributes; classes kept.</summary>
    Standard,
    /// <summary>For report engines that ignore style sheets and classes (DevExpress XtraReport, Crystal Reports): inline
    /// styles plus font elements and align attributes; classes removed.</summary>
    Report,
    /// <summary>For e-mail clients: inline styles plus width, bgcolor, border, cellpadding and align attributes on tables,
    /// cells and pictures; classes removed.</summary>
    Email,
}

/// <summary>Writes the consumer stylesheet into style attributes, for renderers that ignore style sheets (plan 5.7).
/// The base CSS of the editor is not included unless it is passed.</summary>
public static class HtmlCssInliner
{
    /// <summary>Inlines a stylesheet into a fragment.</summary>
    /// <param name="html">The fragment.</param>
    /// <param name="css">The consumer stylesheet.</param>
    /// <param name="profile">The output profile.</param>
    /// <param name="baseCss">An optional base stylesheet applied before <paramref name="css"/>.</param>
    /// <param name="scheme">The colour scheme for @media rules.</param>
    /// <returns>The fragment with inline styles.</returns>
    public static string Inline(string? html, string? css, HtmlInlineProfile profile = HtmlInlineProfile.Standard,
        string? baseCss = null, CssColorScheme scheme = CssColorScheme.Light)
    {
        var doc = HtmlParser.Parse(html, HtmlSanitizerOptions.Default with { AllowImageUrl = _ => true });
        var resolver = new HtmlStyleResolver(baseCss, css, scheme);
        var computed = new List<(HtmlElement Element, Dictionary<string, string> Declarations)>();
        foreach (var e in doc.Root.Elements())
            computed.Add((e, resolver.Cascade(e, includeUserAgent: false, includeBase: baseCss is not null, includeInline: true)));
        foreach (var (e, declared) in computed)
        {
            var supported = declared.Where(d => CssProperties.IsSupported(d.Key) && CssProperties.IsSafeValue(d.Value))
                .Select(d => new CssDeclaration(d.Key, d.Value)).ToList();
            e.SetAttribute("style", supported.Count == 0 ? null : CssDeclarations.Write(Compact(supported)));
            if (profile != HtmlInlineProfile.Standard) e.SetAttribute("class", null);
        }
        // Rules that target body apply to the whole fragment: keep them on a wrapper.
        var rootDeclarations = resolver.Cascade(doc.Root, includeUserAgent: false, includeBase: baseCss is not null, includeInline: false)
            .Where(d => CssProperties.IsSupported(d.Key) && CssProperties.IsSafeValue(d.Value) && d.Key is not "margin-top" and not "margin-right" and not "margin-bottom" and not "margin-left")
            .Select(d => new CssDeclaration(d.Key, d.Value)).ToList();
        if (profile == HtmlInlineProfile.Report) ApplyReport(doc.Root);
        if (profile == HtmlInlineProfile.Email) ApplyEmail(doc.Root);
        var body = HtmlSerializer.Serialize(doc);
        if (rootDeclarations.Count == 0 || body.Length == 0) return body;
        var wrapper = new HtmlElement("div");
        wrapper.SetAttribute("style", CssDeclarations.Write(Compact(rootDeclarations)));
        foreach (var c in doc.Root.Children.ToArray()) wrapper.Append(c);
        if (profile == HtmlInlineProfile.Report) WrapFont(wrapper);
        return HtmlSerializer.Serialize(wrapper);
    }

    // Collapse the four expanded sides back into the shorthand when they are equal.
    private static List<CssDeclaration> Compact(List<CssDeclaration> list)
    {
        var map = list.ToDictionary(d => d.Property, d => d.Value);
        var order = list.Select(d => d.Property).ToList();
        void Collapse(string shorthand, string[] parts)
        {
            if (!parts.All(map.ContainsKey)) return;
            var values = parts.Select(p => map[p]).Distinct().ToList();
            if (values.Count != 1) return;
            int at = order.IndexOf(parts[0]);
            foreach (var p in parts) { map.Remove(p); order.Remove(p); }
            map[shorthand] = values[0];
            order.Insert(Math.Min(at, order.Count), shorthand);
        }
        Collapse("margin", ["margin-top", "margin-right", "margin-bottom", "margin-left"]);
        Collapse("padding", ["padding-top", "padding-right", "padding-bottom", "padding-left"]);
        foreach (var kind in new[] { "width", "style", "color" })
            Collapse("border-" + kind, [$"border-top-{kind}", $"border-right-{kind}", $"border-bottom-{kind}", $"border-left-{kind}"]);
        if (map.TryGetValue("border-width", out var bw) && map.TryGetValue("border-style", out var bs) && map.TryGetValue("border-color", out var bc))
        {
            int at = order.IndexOf("border-width");
            foreach (var p in new[] { "border-width", "border-style", "border-color" }) { map.Remove(p); order.Remove(p); }
            map["border"] = $"{bw} {bs} {bc}";
            order.Insert(Math.Min(Math.Max(0, at), order.Count), "border");
        }
        return order.Select(p => new CssDeclaration(p, map[p])).ToList();
    }

    private static void ApplyReport(HtmlElement root)
    {
        foreach (var e in root.Elements().ToList())
        {
            var style = e.GetAttribute("style");
            if (CssDeclarations.Get(style, "text-align") is { } align && e.Name is "p" or "div" or "td" or "th" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                e.SetAttribute("align", align.ToLowerInvariant());
            WrapFont(e);
        }
    }

    private static void WrapFont(HtmlElement e)
    {
        if (e.IsVoid) return;
        var style = e.GetAttribute("style");
        var face = CssDeclarations.Get(style, "font-family");
        var color = CssDeclarations.Get(style, "color");
        var size = CssDeclarations.Get(style, "font-size");
        if (face is null && color is null && size is null) return;
        var font = new HtmlElement("font");
        if (face is not null) font.SetAttribute("face", face.Replace("\"", string.Empty).Replace("'", string.Empty));
        if (color is not null && CssColor.TryParse(color, out var c)) font.SetAttribute("color", c.ToHex());
        if (size is not null && CssLength.TryParse(size, 16, out var len) && len.Kind == CssLengthKind.Pixels)
            font.SetAttribute("size", LegacySize(len.Value).ToString(CultureInfo.InvariantCulture));
        if (font.Attributes.Count == 0 || e.Children.Count == 0) return;
        foreach (var ch in e.Children.ToArray()) font.Append(ch);
        e.Append(font);
    }

    /// <summary>Maps a pixel size to the legacy font size 1 to 7.</summary>
    /// <param name="px">The size in CSS pixels.</param>
    /// <returns>The legacy size.</returns>
    public static int LegacySize(double px) => px switch
    {
        < 11.5 => 1,
        < 14.5 => 2,
        < 17 => 3,
        < 21 => 4,
        < 28 => 5,
        < 40 => 6,
        _ => 7
    };

    private static void ApplyEmail(HtmlElement root)
    {
        foreach (var e in root.Elements().ToList())
        {
            var style = e.GetAttribute("style");
            switch (e.Name)
            {
                case "table":
                {
                    if (CssDeclarations.Get(style, "width") is { } w) e.SetAttribute("width", HtmlLength(w));
                    if (CssDeclarations.Get(style, "background-color") is { } bg && CssColor.TryParse(bg, out var bgc)) e.SetAttribute("bgcolor", bgc.ToHex());
                    var cells = e.Elements().Where(c => c.Name is "td" or "th").ToList();
                    bool bordered = HasBorder(style) || cells.Any(c => HasBorder(c.GetAttribute("style")));
                    e.SetAttribute("border", bordered ? "1" : "0");
                    var pad = cells.Select(c => CssDeclarations.Get(c.GetAttribute("style"), "padding") ?? CssDeclarations.Get(c.GetAttribute("style"), "padding-left")).FirstOrDefault(p => p is not null);
                    e.SetAttribute("cellpadding", pad is not null && CssLength.TryParse(HtmlStyleResolver.Values(pad)[0], 16, out var pl) && pl.Kind == CssLengthKind.Pixels
                        ? ((int)Math.Round(pl.Value)).ToString(CultureInfo.InvariantCulture) : "0");
                    var collapse = CssDeclarations.Get(style, "border-collapse");
                    var spacing = CssDeclarations.Get(style, "border-spacing");
                    e.SetAttribute("cellspacing", collapse == "collapse" ? "0" : spacing is not null && CssLength.TryParse(spacing, 16, out var sp) ? ((int)sp.Value).ToString(CultureInfo.InvariantCulture) : "2");
                    break;
                }
                case "td" or "th" or "tr":
                {
                    if (CssDeclarations.Get(style, "width") is { } w && e.Name != "tr") e.SetAttribute("width", HtmlLength(w));
                    if (CssDeclarations.Get(style, "background-color") is { } bg && CssColor.TryParse(bg, out var bgc)) e.SetAttribute("bgcolor", bgc.ToHex());
                    if (CssDeclarations.Get(style, "text-align") is { } a) e.SetAttribute("align", a.ToLowerInvariant());
                    if (CssDeclarations.Get(style, "vertical-align") is { } v && v is "top" or "middle" or "bottom") e.SetAttribute("valign", v);
                    break;
                }
                case "img":
                {
                    if (CssDeclarations.Get(style, "width") is { } w && e.GetAttribute("width") is null) e.SetAttribute("width", HtmlLength(w));
                    if (CssDeclarations.Get(style, "height") is { } h && e.GetAttribute("height") is null) e.SetAttribute("height", HtmlLength(h));
                    e.SetAttribute("border", "0");
                    break;
                }
            }
        }
    }

    private static bool HasBorder(string? style) =>
        CssDeclarations.Parse(style).Any(d => d.Property.StartsWith("border", StringComparison.Ordinal) && d.Property.EndsWith("style", StringComparison.Ordinal) && d.Value is not "none" and not "hidden"
                                              || d.Property == "border" && !d.Value.Contains("none", StringComparison.Ordinal));

    private static string HtmlLength(string css)
    {
        var v = css.Trim();
        if (v.EndsWith('%')) return v;
        return CssLength.TryParse(v, 16, out var l) && l.Kind == CssLengthKind.Pixels ? ((int)Math.Round(l.Value)).ToString(CultureInfo.InvariantCulture) : v;
    }
}

/// <summary>Cleans HTML from the clipboard (Word, browsers) before it is sanitized into the subset: the CF_HTML header and
/// fragment markers, Word list paragraphs and conditional blocks, and style sheets inlined into style attributes so their
/// supported properties survive.</summary>
public static class HtmlPasteCleaner
{
    private static readonly Regex StyleBlock = new("<style[^>]*>(.*?)</style>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
    private static readonly Regex WordListMarker = new(@"<!\[if !supportLists\]>(.*?)<!\[endif\]>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    /// <summary>Cleans clipboard HTML.</summary>
    /// <param name="html">The clipboard text: a CF_HTML block, a document or a fragment.</param>
    /// <param name="options">The sanitizer options that follow the visible tools.</param>
    /// <returns>A fragment ready for <see cref="HtmlParser.Parse"/>.</returns>
    public static string Clean(string? html, HtmlSanitizerOptions? options = null)
    {
        if (string.IsNullOrEmpty(html)) return string.Empty;
        html = FromClipboardFormat(html);
        int start = html.IndexOf("<!--StartFragment-->", StringComparison.OrdinalIgnoreCase);
        int end = html.IndexOf("<!--EndFragment-->", StringComparison.OrdinalIgnoreCase);
        string css = string.Join("\n", StyleBlock.Matches(html).Select(m => m.Groups[1].Value));
        if (start >= 0 && end > start) html = html[(start + 20)..end];

        // Word lists: paragraphs with a hidden marker become list items.
        html = WordListMarker.Replace(html, m =>
        {
            var marker = Regex.Replace(m.Groups[1].Value, "<[^>]+>", string.Empty).Replace("&nbsp;", string.Empty).Trim();
            bool ordered = marker.Length > 0 && (char.IsDigit(marker[0]) || (marker.Length <= 4 && marker.TrimEnd('.', ')').All(char.IsLetter)));
            return ordered ? "<span data-mg-list=\"ol\"></span>" : "<span data-mg-list=\"ul\"></span>";
        });
        var doc = HtmlParser.ParseUnsafe(html);
        ConvertWordLists(doc.Root);
        if (css.Length > 0)
        {
            var resolver = new HtmlStyleResolver((string?)null, css, CssColorScheme.Light);
            foreach (var e in doc.Root.Elements().ToList())
            {
                var declared = resolver.Cascade(e, includeUserAgent: false, includeBase: false, includeInline: true);
                var kept = declared.Where(d => CssProperties.IsSupported(d.Key) && CssProperties.IsSafeValue(d.Value))
                    .Select(d => new CssDeclaration(d.Key, d.Value)).ToList();
                e.SetAttribute("style", kept.Count == 0 ? null : CssDeclarations.Write(kept));
                // Classes of a foreign document mean nothing to this editor's stylesheet.
                e.SetAttribute("class", null);
            }
        }
        // Word puts zero margins on every paragraph; they are dropped so pasted text follows the editor's CSS.
        foreach (var e in doc.Root.Elements())
            foreach (var side in new[] { "margin", "margin-top", "margin-bottom", "margin-left", "margin-right" })
                if (CssDeclarations.Get(e.GetAttribute("style"), side) is { } m && m.Replace("cm", "").Replace("in", "").Replace("pt", "").Replace("px", "").Trim().Split(' ').All(x => x is "0" or "0.0" or "0.0001"))
                    HtmlTree_SetStyle(e, side, null);
        return HtmlSerializer.Serialize(doc);
    }

    private static void HtmlTree_SetStyle(HtmlElement e, string property, string? value) =>
        e.SetAttribute("style", CssDeclarations.Set(e.GetAttribute("style"), property, value));

    /// <summary>Extracts the HTML part of a Windows CF_HTML clipboard block ("Version:0.9 StartHTML:…").</summary>
    /// <param name="text">The clipboard text.</param>
    /// <returns>The HTML part, or the input when it has no CF_HTML header.</returns>
    public static string FromClipboardFormat(string text)
    {
        if (!text.StartsWith("Version:", StringComparison.Ordinal)) return text;
        var m = Regex.Match(text, @"StartHTML:(-?\d+)");
        int lt = text.IndexOf('<');
        if (lt < 0) return string.Empty;
        // Offsets are UTF-8 byte offsets; the first '<' is a robust start for the HTML part.
        int startHtml = m.Success && int.TryParse(m.Groups[1].Value, out int s) && s >= 0 ? s : -1;
        if (startHtml >= 0)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            if (startHtml < bytes.Length) return Encoding.UTF8.GetString(bytes, startHtml, bytes.Length - startHtml);
        }
        return text[lt..];
    }

    private static void ConvertWordLists(HtmlElement root)
    {
        foreach (var parent in root.Elements().Append(root).ToList())
        {
            HtmlElement? list = null;
            foreach (var child in parent.Children.ToArray())
            {
                if (child is HtmlText t && string.IsNullOrWhiteSpace(t.Text) && list is not null) { t.Remove(); continue; }
                if (child is HtmlElement para && para.Name is "p" && MarkerKind(para) is { } kind)
                {
                    if (list is null || list.Name != kind)
                    {
                        list = new HtmlElement(kind);
                        parent.Insert(para.Index, list);
                    }
                    para.Rename("li");
                    para.SetAttribute("class", null);
                    list.Append(para);
                }
                else list = null;
            }
        }
    }

    private static string? MarkerKind(HtmlElement p)
    {
        var marker = p.Descendants().OfType<HtmlElement>().FirstOrDefault(e => e.GetAttribute("data-mg-list") is not null);
        if (marker is null) return null;
        var kind = marker.GetAttribute("data-mg-list");
        marker.Remove();
        return kind;
    }
}
