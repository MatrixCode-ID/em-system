using System.Globalization;
using Em.Controls.Html.Css;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Parsing;

/// <summary>Options of <see cref="HtmlSanitizer"/>.</summary>
public sealed record HtmlSanitizerOptions
{
    /// <summary>Gets the default options: embedded pictures and cid: references are kept, other picture URLs are dropped.</summary>
    public static HtmlSanitizerOptions Default { get; } = new();

    /// <summary>Gets a predicate that allows additional picture URLs (for example a host's own storage). Null allows none.</summary>
    public Func<string, bool>? AllowImageUrl { get; init; }

    /// <summary>Gets whether cid: picture references (e-mail attachments) are kept. The default is true.</summary>
    public bool AllowContentId { get; init; } = true;

    /// <summary>Gets whether embedded pictures are kept. False removes every picture (a hidden Picture tool).</summary>
    public bool AllowImages { get; init; } = true;

    /// <summary>Gets whether tables are kept. False flattens tables into paragraphs (a hidden Table tool).</summary>
    public bool AllowTables { get; init; } = true;

    /// <summary>Gets whether links are kept. False keeps only the link text (a hidden Link tool).</summary>
    public bool AllowLinks { get; init; } = true;

    /// <summary>Gets whether report field chips are kept. False keeps only the caption text (a hidden Field tool).</summary>
    public bool AllowFields { get; init; } = true;

    /// <summary>Gets the largest embedded picture kept, in bytes, or null for no limit.</summary>
    public int? MaxImageBytes { get; init; }
}

/// <summary>Reduces HTML to the editor's subset (plan decision D9): unsupported tags are dropped and their text kept;
/// script, style, event handlers and javascript: URLs are removed; legacy markup is mapped to styles.</summary>
public static class HtmlSanitizer
{
    private static readonly HashSet<string> DropWithContent =
    [
        "script", "style", "head", "title", "meta", "link", "template", "iframe", "object", "embed", "applet", "noscript",
        "svg", "math", "xml", "frame", "frameset", "noframes", "select", "textarea", "button", "input", "base", "canvas",
        "audio", "video", "picture", "source", "track", "map", "area", "col", "colgroup", "param", "dialog",
    ];

    private static readonly HashSet<string> BlockToDiv =
    [
        "section", "article", "header", "footer", "main", "nav", "aside", "address", "figure", "figcaption", "dl", "dt",
        "dd", "form", "fieldset", "details", "summary", "legend", "hgroup", "pre", "listing", "center", "menu", "dir",
    ];

    /// <summary>Sanitizes HTML and returns the canonical fragment.</summary>
    /// <param name="html">The input markup.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The sanitized fragment.</returns>
    public static string Sanitize(string? html, HtmlSanitizerOptions? options = null) =>
        HtmlSerializer.Serialize(HtmlParser.Parse(html, options));

    /// <summary>Sanitizes an element tree in place. The root element itself is kept.</summary>
    /// <param name="root">The root whose content is cleaned.</param>
    /// <param name="options">The options.</param>
    public static void Clean(HtmlElement root, HtmlSanitizerOptions options)
    {
        CleanChildren(root, options);
        RemoveInterElementWhitespace(root);
    }

    private static void CleanChildren(HtmlElement parent, HtmlSanitizerOptions options)
    {
        int i = 0;
        while (i < parent.Children.Count)
        {
            var child = parent.Children[i];
            if (child is HtmlText t)
            {
                if (t.Text.Length == 0) { child.Remove(); continue; }
                if (i > 0 && parent.Children[i - 1] is HtmlText prev)
                {
                    prev.Text += t.Text;
                    child.Remove();
                    continue;
                }
                i++;
                continue;
            }
            var el = (HtmlElement)child;
            var result = CleanElement(el, options);
            if (result == Outcome.Removed) continue; // removed: the same index now holds the next node
            if (result == Outcome.Unwrapped) continue; // children moved into place: clean them in turn
            CleanChildren(el, options);
            if (el.Name == "span" && el.Attributes.Count == 0)
            {
                el.Unwrap();
                continue;
            }
            if (el.Name is "a" && el.Attributes.Count == 0)
            {
                el.Unwrap();
                continue;
            }
            i++;
        }
    }

    private enum Outcome { Kept, Removed, Unwrapped }

    private static Outcome CleanElement(HtmlElement el, HtmlSanitizerOptions options)
    {
        string name = el.Name;
        if (DropWithContent.Contains(name))
        {
            el.Remove();
            return Outcome.Removed;
        }
        if (name.Contains(':'))
        {
            el.Unwrap();
            return Outcome.Unwrapped;
        }

        // Legacy and near-synonym mapping.
        switch (name)
        {
            case "font":
                MapFont(el);
                break;
            case "center":
                el.Rename("div");
                el.SetAttribute("style", CssDeclarations.Set(el.GetAttribute("style"), "text-align", "center"));
                break;
            case "pre" or "listing" or "xmp":
                el.Rename("div");
                el.SetAttribute("style", CssDeclarations.Set(el.GetAttribute("style"), "white-space", "pre"));
                break;
            case "strike":
                el.Rename("s");
                break;
            case "ins":
                el.Rename("u");
                break;
            case "tt" or "kbd" or "samp" or "var":
                el.Rename("code");
                break;
            case "big" or "small":
                el.SetAttribute("style", CssDeclarations.Set(el.GetAttribute("style"), "font-size", name == "big" ? "larger" : "smaller"));
                el.Rename("span");
                break;
            case "mark":
                el.SetAttribute("style", CssDeclarations.Set(el.GetAttribute("style"), "background-color", "yellow"));
                el.Rename("span");
                break;
        }
        if (BlockToDiv.Contains(el.Name))
            el.Rename("div");

        if (!HtmlTags.IsSupported(el.Name))
        {
            el.Unwrap();
            return Outcome.Unwrapped;
        }

        if (!options.AllowTables && el.Name is "table" or "thead" or "tbody" or "tfoot" or "tr" or "td" or "th" or "caption")
        {
            if (el.Name is "td" or "th" or "caption")
            {
                el.Rename("p");
                el.SetAttribute("colspan", null);
                el.SetAttribute("rowspan", null);
            }
            else
            {
                el.Unwrap();
                return Outcome.Unwrapped;
            }
        }
        if (!options.AllowLinks && el.Name == "a")
        {
            el.Unwrap();
            return Outcome.Unwrapped;
        }

        CleanAttributes(el, options);

        if (el.Name == "img" && el.GetAttribute("src") is null)
        {
            el.Remove();
            return Outcome.Removed;
        }
        if (el.Name == "span" && el.GetAttribute("data-field") is not null && !options.AllowFields)
        {
            el.SetAttribute("data-field", null);
            if (el.Attributes.Count == 0)
            {
                el.Unwrap();
                return Outcome.Unwrapped;
            }
        }
        return Outcome.Kept;
    }

    private static void MapFont(HtmlElement el)
    {
        string? style = el.GetAttribute("style");
        if (el.GetAttribute("face") is { Length: > 0 } face)
            style = CssDeclarations.Set(style, "font-family", face);
        if (el.GetAttribute("size") is { Length: > 0 } size)
        {
            string? px = FontSizeToCss(size);
            if (px is not null) style = CssDeclarations.Set(style, "font-size", px);
        }
        if (el.GetAttribute("color") is { Length: > 0 } color)
            style = CssDeclarations.Set(style, "color", color);
        foreach (var a in new[] { "face", "size", "color" }) el.SetAttribute(a, null);
        el.SetAttribute("style", style);
        el.Rename("span");
    }

    /// <summary>Maps a legacy font size attribute (1 to 7, or relative +n / -n) to a CSS size.</summary>
    internal static string? FontSizeToCss(string size)
    {
        size = size.Trim();
        int n;
        if (size.StartsWith('+') || size.StartsWith('-'))
        {
            if (!int.TryParse(size, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int delta)) return null;
            n = 3 + delta;
        }
        else if (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out n)) return null;
        return Math.Clamp(n, 1, 7) switch
        {
            1 => "x-small", 2 => "small", 3 => "medium", 4 => "large", 5 => "x-large", 6 => "xx-large", _ => "xxx-large"
        };
    }

    private static void CleanAttributes(HtmlElement el, HtmlSanitizerOptions options)
    {
        string name = el.Name;
        string? style = el.GetAttribute("style");
        var attributes = el.Attributes.ToList();
        var keep = new List<HtmlAttribute>();
        foreach (var a in attributes)
        {
            string v = a.Value;
            switch (a.Name)
            {
                case "class":
                    var classes = v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                        .Where(c => !c.StartsWith("Mso", StringComparison.Ordinal)).ToArray();
                    if (classes.Length > 0) keep.Add(new("class", string.Join(' ', classes)));
                    break;
                case "id":
                    if (v.Trim().Length > 0) keep.Add(new("id", v.Trim()));
                    break;
                case "style":
                    break; // handled below
                case "href" when name == "a":
                    if (SafeHref(v) is { } href) keep.Add(new("href", href));
                    break;
                case "target" when name == "a":
                    if (v.Trim().ToLowerInvariant() is "_blank" or "_self" or "_parent" or "_top")
                        keep.Add(new("target", v.Trim().ToLowerInvariant()));
                    break;
                case "src" when name == "img":
                    if (SafeImageSource(v, options) is { } src) keep.Add(new("src", src));
                    break;
                case "alt" when name == "img":
                    keep.Add(a);
                    break;
                case "width" or "height" when name == "img":
                    if (ParsePixels(v) is { } px) keep.Add(new(a.Name, px.ToString(CultureInfo.InvariantCulture)));
                    break;
                case "width" or "height" when name is "table" or "td" or "th" or "tr":
                    if (LengthAttribute(v) is { } len) style = CssDeclarations.Set(style, a.Name, len);
                    break;
                case "colspan" or "rowspan" when name is "td" or "th":
                    if (int.TryParse(v.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int span) && span > 1)
                        keep.Add(new(a.Name, Math.Min(span, 1000).ToString(CultureInfo.InvariantCulture)));
                    break;
                case "data-field" when name == "span":
                    if (v.Trim().Length > 0) keep.Add(new("data-field", v.Trim()));
                    break;
                case "align":
                    style = MapAlign(name, v, style);
                    break;
                case "valign" when name is "td" or "th" or "tr" or "tbody" or "thead" or "tfoot":
                    if (v.Trim().ToLowerInvariant() is var va && va is "top" or "middle" or "bottom" or "baseline")
                        style = CssDeclarations.Set(style, "vertical-align", va);
                    break;
                case "bgcolor":
                    if (v.Trim().Length > 0) style = CssDeclarations.Set(style, "background-color", v.Trim());
                    break;
                case "border" when name == "table":
                    if (ParsePixels(v) is { } bw && bw > 0)
                        style = CssDeclarations.Set(style, "border", bw + "px solid");
                    break;
                case "cellspacing" when name == "table":
                    if (ParsePixels(v) is { } cs) style = CssDeclarations.Set(style, "border-spacing", cs + "px");
                    break;
                case "cellpadding" when name == "table":
                    if (ParsePixels(v) is { } cp) el.SetAttribute("data-mg-cellpadding", cp.ToString(CultureInfo.InvariantCulture));
                    break;
                case "type" when name is "ol" or "ul":
                    if (ListType(v) is { } lt) style = CssDeclarations.Set(style, "list-style-type", lt);
                    break;
                case "start" when name == "ol":
                    if (int.TryParse(v.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int start))
                        keep.Add(new("start", start.ToString(CultureInfo.InvariantCulture)));
                    break;
            }
        }

        // Inline style: supported properties with safe values only.
        var declarations = CssDeclarations.Parse(style)
            .Where(d => CssProperties.IsSupported(d.Property) && CssProperties.IsSafeValue(d.Value))
            .GroupBy(d => d.Property).Select(g => g.Last()).ToList();
        // Keep source order of first appearance.
        string? cleaned = declarations.Count == 0 ? null : CssDeclarations.Write(declarations);

        int? cellPadding = el.GetAttribute("data-mg-cellpadding") is { } padText ? int.Parse(padText, CultureInfo.InvariantCulture) : null;
        foreach (var a in attributes) el.RemoveAttribute(a.Name);
        el.RemoveAttribute("data-mg-cellpadding");
        foreach (var a in keep) el.SetAttribute(a.Name, a.Value);
        if (cleaned is not null) el.SetAttribute("style", cleaned);

        if (cellPadding is { } pad && name == "table")
            foreach (var cell in el.Elements().Where(c => c.Name is "td" or "th"))
                if (CssDeclarations.Get(cell.GetAttribute("style"), "padding") is null)
                    cell.SetAttribute("style", CssDeclarations.Set(cell.GetAttribute("style"), "padding", pad + "px"));
    }

    private static string? MapAlign(string name, string value, string? style)
    {
        string v = value.Trim().ToLowerInvariant();
        if (name is "table")
        {
            return v switch
            {
                "center" => CssDeclarations.Set(CssDeclarations.Set(style, "margin-left", "auto"), "margin-right", "auto"),
                "right" => CssDeclarations.Set(CssDeclarations.Set(style, "margin-left", "auto"), "margin-right", "0"),
                _ => style
            };
        }
        if (name == "img")
            return v is "top" or "middle" or "bottom" ? CssDeclarations.Set(style, "vertical-align", v == "middle" ? "middle" : v) : style;
        if (v is "left" or "right" or "center" or "justify")
            return CssDeclarations.Set(style, "text-align", v);
        return style;
    }

    private static string? ListType(string type) => type.Trim() switch
    {
        "1" => "decimal",
        "a" => "lower-alpha",
        "A" => "upper-alpha",
        "i" => "lower-roman",
        "I" => "upper-roman",
        var t when t.Equals("disc", StringComparison.OrdinalIgnoreCase) => "disc",
        var t when t.Equals("circle", StringComparison.OrdinalIgnoreCase) => "circle",
        var t when t.Equals("square", StringComparison.OrdinalIgnoreCase) => "square",
        _ => null
    };

    private static int? ParsePixels(string v)
    {
        v = v.Trim();
        if (v.EndsWith("px", StringComparison.OrdinalIgnoreCase)) v = v[..^2];
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= 0 && d < 100000
            ? (int)Math.Round(d) : null;
    }

    private static string? LengthAttribute(string v)
    {
        v = v.Trim();
        if (v.EndsWith('%') && double.TryParse(v[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double p) && p > 0)
            return p.ToString(CultureInfo.InvariantCulture) + "%";
        return ParsePixels(v) is { } px and > 0 ? px + "px" : null;
    }

    /// <summary>Returns a link target when it is http, https, mailto or a fragment reference, otherwise null.</summary>
    /// <param name="href">The href value.</param>
    /// <returns>The trimmed href, or null when it is not allowed.</returns>
    public static string? SafeHref(string? href)
    {
        if (href is null) return null;
        string v = new(href.Where(c => !char.IsControl(c)).ToArray());
        v = v.Trim();
        if (v.Length == 0) return null;
        if (v.StartsWith('#')) return v;
        string lower = v.Replace(" ", string.Empty).ToLowerInvariant();
        return lower.StartsWith("http://", StringComparison.Ordinal) || lower.StartsWith("https://", StringComparison.Ordinal) ||
               lower.StartsWith("mailto:", StringComparison.Ordinal)
            ? v : null;
    }

    private static string? SafeImageSource(string src, HtmlSanitizerOptions options)
    {
        if (!options.AllowImages) return null;
        string v = src.Trim();
        if (v.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            if (!HtmlImageFormat.TryDecodeDataUri(v, out var data, out var kind)) return null;
            if (options.MaxImageBytes is { } max && data.Length > max) return null;
            return "data:" + HtmlImageFormat.MimeType(kind) + ";base64," + Convert.ToBase64String(data);
        }
        if (v.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
            return options.AllowContentId && v.Length > 4 ? v : null;
        return options.AllowImageUrl is { } allow && SafeHref(v) is not null && allow(v) ? v : null;
    }

    private static void RemoveInterElementWhitespace(HtmlElement parent)
    {
        bool structural = parent.Name is "table" or "thead" or "tbody" or "tfoot" or "tr" or "ul" or "ol";
        for (int i = parent.Children.Count - 1; i >= 0; i--)
        {
            var c = parent.Children[i];
            if (c is HtmlElement e)
            {
                RemoveInterElementWhitespace(e);
                continue;
            }
            var t = (HtmlText)c;
            if (t.Text.Any(ch => !IsHtmlSpace(ch))) continue;
            bool prevBlock = IsBlockOrEdge(c.PreviousSibling);
            bool nextBlock = IsBlockOrEdge(c.NextSibling);
            bool blockContext = parent.Name is "body" or "div" or "blockquote" or "li" or "td" or "th" or "caption";
            if (structural || (blockContext && prevBlock && nextBlock && (c.PreviousSibling is not null || c.NextSibling is not null || parent.Name == "body")))
                t.Remove();
        }
    }

    private static bool IsBlockOrEdge(HtmlNode? node) => node is null || node is HtmlElement e && HtmlTags.IsBlock(e.Name) && e.Name != "br";

    internal static bool IsHtmlSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\f';
}
