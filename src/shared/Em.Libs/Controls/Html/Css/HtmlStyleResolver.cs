using System.Globalization;
using System.Runtime.CompilerServices;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Css;

/// <summary>Computes styles for the elements of a fragment. The cascade order is the built-in user-agent defaults,
/// then the base CSS of the active theme, then the consumer <c>Css</c>, then inline <c>style</c> attributes; !important
/// declarations win over normal ones, and specificity and source order decide within an origin.</summary>
public sealed class HtmlStyleResolver
{
    /// <summary>The built-in defaults for the HTML subset, following the HTML rendering rules of browsers.</summary>
    public const string UserAgentCss = """
        body { display: block }
        p, div, ul, ol, li, blockquote, h1, h2, h3, h4, h5, h6, hr, table, caption { display: block }
        li { display: list-item }
        table { display: table; border-collapse: separate; border-spacing: 2px }
        thead, tbody, tfoot { display: table-row-group }
        tr { display: table-row }
        td, th { display: table-cell; padding: 1px; vertical-align: middle }
        caption { display: table-caption; text-align: center }
        p { margin-top: 1em; margin-bottom: 1em }
        blockquote { margin: 1em 40px }
        ul, ol { margin-top: 1em; margin-bottom: 1em; padding-left: 40px }
        ul ul, ol ul, ul ol, ol ol { margin-top: 0; margin-bottom: 0 }
        ol { list-style-type: decimal }
        ul ul, ol ul { list-style-type: circle }
        ul ul ul, ul ol ul, ol ul ul, ol ol ul { list-style-type: square }
        h1 { font-size: 2em; font-weight: bold; margin: 0.67em 0 }
        h2 { font-size: 1.5em; font-weight: bold; margin: 0.83em 0 }
        h3 { font-size: 1.17em; font-weight: bold; margin: 1em 0 }
        h4 { font-weight: bold; margin: 1.33em 0 }
        h5 { font-size: 0.83em; font-weight: bold; margin: 1.67em 0 }
        h6 { font-size: 0.67em; font-weight: bold; margin: 2.33em 0 }
        hr { border: 1px inset gray; margin: 0.5em 0 }
        b, strong, th { font-weight: bold }
        th { text-align: center }
        i, em { font-style: italic }
        u { text-decoration: underline }
        s, del { text-decoration: line-through }
        a { text-decoration: underline; color: #0b57d0 }
        sub { vertical-align: sub; font-size: smaller }
        sup { vertical-align: super; font-size: smaller }
        code { font-family: Consolas, "Courier New", monospace }
        img { display: inline-block }
        """;

    private static readonly CssStylesheet UserAgent = CssStylesheet.Parse(UserAgentCss);
    private static readonly HashSet<string> InheritedProperties =
    [
        "font-family", "font-size", "font-weight", "font-style", "color", "text-align", "text-indent", "line-height",
        "white-space", "border-collapse", "border-spacing", "list-style-type", "list-style-position",
    ];

    private readonly CssStylesheet _base;
    private readonly CssStylesheet _css;
    private readonly ConditionalWeakTable<HtmlElement, ComputedStyle> _cache = new();

    /// <summary>Creates a resolver.</summary>
    /// <param name="baseCss">The base CSS of the active theme.</param>
    /// <param name="css">The consumer stylesheet.</param>
    /// <param name="scheme">The colour scheme that selects @media (prefers-color-scheme) rules.</param>
    public HtmlStyleResolver(CssStylesheet? baseCss, CssStylesheet? css, CssColorScheme scheme)
    {
        _base = baseCss ?? CssStylesheet.Empty;
        _css = css ?? CssStylesheet.Empty;
        Scheme = scheme;
    }

    /// <summary>Creates a resolver from CSS text.</summary>
    /// <param name="baseCss">The base CSS text.</param>
    /// <param name="css">The consumer CSS text.</param>
    /// <param name="scheme">The colour scheme.</param>
    public HtmlStyleResolver(string? baseCss, string? css, CssColorScheme scheme)
        : this(CssStylesheet.Parse(baseCss), CssStylesheet.Parse(css), scheme) { }

    /// <summary>Gets the colour scheme.</summary>
    public CssColorScheme Scheme { get; }

    /// <summary>Gets the computed style of an element. Results are cached until <see cref="Invalidate"/>.</summary>
    /// <param name="element">The element; the fragment root is styled as body.</param>
    /// <returns>The computed style.</returns>
    public ComputedStyle Resolve(HtmlElement element)
    {
        if (_cache.TryGetValue(element, out var cached)) return cached;
        var parent = element.Parent is { } p ? Resolve(p) : null;
        var style = Compute(element, parent);
        _cache.AddOrUpdate(element, style);
        return style;
    }

    /// <summary>Clears cached styles, for example after the tree or its attributes change.</summary>
    public void Invalidate() => _cache.Clear();

    /// <summary>Returns the declarations that apply to an element after the cascade, before inheritance, with shorthands
    /// expanded. Used by the CSS inliner.</summary>
    /// <param name="element">The element.</param>
    /// <param name="includeUserAgent">Whether the built-in defaults are included.</param>
    /// <param name="includeBase">Whether the base CSS is included.</param>
    /// <param name="includeInline">Whether the element's own style attribute is included.</param>
    /// <returns>The winning value per property.</returns>
    public Dictionary<string, string> Cascade(HtmlElement element, bool includeUserAgent = true, bool includeBase = true, bool includeInline = true)
    {
        var candidates = new List<(int Weight, CssSpecificity Spec, int Order, string Property, string Value)>();
        void AddSheet(CssStylesheet sheet, int origin)
        {
            foreach (var rule in sheet.Rules)
            {
                if (rule.Scheme is { } sc && sc != Scheme) continue;
                CssSpecificity? best = null;
                foreach (var sel in rule.Selectors)
                    if (sel.Matches(element) && (best is null || sel.Specificity.CompareTo(best.Value) > 0))
                        best = sel.Specificity;
                if (best is null) continue;
                foreach (var d in rule.Declarations)
                    foreach (var (prop, value) in Expand(d.Property, d.Value))
                        candidates.Add((Weight(origin, d.Important), best.Value, rule.Order, prop, value));
            }
        }
        if (includeUserAgent) AddSheet(UserAgent, 0);
        if (includeBase) AddSheet(_base, 1);
        AddSheet(_css, 2);
        if (includeInline)
        {
            int order = 0;
            foreach (var d in CssDeclarations.Parse(element.GetAttribute("style")))
                foreach (var (prop, value) in Expand(d.Property, d.Value))
                    candidates.Add((Weight(3, d.Important), new CssSpecificity(1000, 0, 0), order++, prop, value));
        }
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in candidates.OrderBy(c => c.Weight).ThenBy(c => c.Spec).ThenBy(c => c.Order))
            result[c.Property] = c.Value;
        return result;
    }

    private static int Weight(int origin, bool important) => important ? 10 + origin : origin;

    /// <summary>Expands shorthand properties into longhands.</summary>
    internal static IEnumerable<(string, string)> Expand(string property, string value)
    {
        switch (property)
        {
            case "margin" or "padding":
            {
                var v = Values(value);
                if (v.Length is 0 or > 4) yield break;
                string t = v[0], r = v.Length > 1 ? v[1] : t, b = v.Length > 2 ? v[2] : t, l = v.Length > 3 ? v[3] : r;
                yield return (property + "-top", t);
                yield return (property + "-right", r);
                yield return (property + "-bottom", b);
                yield return (property + "-left", l);
                yield break;
            }
            case "border-width" or "border-style" or "border-color":
            {
                var v = Values(value);
                if (v.Length is 0 or > 4) yield break;
                string kind = property[7..];
                string t = v[0], r = v.Length > 1 ? v[1] : t, b = v.Length > 2 ? v[2] : t, l = v.Length > 3 ? v[3] : r;
                yield return ($"border-top-{kind}", t);
                yield return ($"border-right-{kind}", r);
                yield return ($"border-bottom-{kind}", b);
                yield return ($"border-left-{kind}", l);
                yield break;
            }
            case "border" or "border-top" or "border-right" or "border-bottom" or "border-left":
            {
                var (w, st, co) = SplitBorder(value);
                string[] sides = property == "border" ? ["top", "right", "bottom", "left"] : [property[7..]];
                foreach (var side in sides)
                {
                    yield return ($"border-{side}-width", w ?? "medium");
                    yield return ($"border-{side}-style", st ?? "none");
                    yield return ($"border-{side}-color", co ?? "currentcolor");
                }
                yield break;
            }
            case "list-style":
                foreach (var part in Values(value))
                {
                    var p = part.ToLowerInvariant();
                    if (p is "inside" or "outside") yield return ("list-style-position", p);
                    else if (p != "none" || true) yield return ("list-style-type", p);
                }
                yield break;
            case "text-decoration-line":
                yield return ("text-decoration", value);
                yield break;
            case "page-break-before" or "page-break-after" or "page-break-inside":
                yield return ("break-" + property[11..], value.Trim().ToLowerInvariant() switch { "always" => "page", var x => x });
                yield break;
            case "background":
                foreach (var part in Values(value))
                    if (CssColor.TryParse(part, out _))
                    {
                        yield return ("background-color", part);
                        yield break;
                    }
                yield break;
            default:
                yield return (property, value);
                yield break;
        }
    }

    private static (string? Width, string? Style, string? Color) SplitBorder(string value)
    {
        string? w = null, s = null, c = null;
        foreach (var part in Values(value))
        {
            var p = part.ToLowerInvariant();
            if (p is "none" or "hidden" or "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset") s = p;
            else if (p is "thin" or "medium" or "thick" || char.IsAsciiDigit(p[0]) || p[0] == '.') w = p;
            else c = part;
        }
        return (w, s, c);
    }

    internal static string[] Values(string value) =>
        CssDeclarations.Split(value.Trim(), ' ').Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();

    private ComputedStyle Compute(HtmlElement element, ComputedStyle? parent)
    {
        var declared = Cascade(element);
        // Legacy presentational content that is not an inline style still counts as content colour.
        var s = parent?.CloneForInheritance() ?? new ComputedStyle();
        double parentFont = parent?.FontSize ?? 16;

        string? Get(string name)
        {
            if (!declared.TryGetValue(name, out var v)) return null;
            v = v.Trim();
            if (v.Equals("inherit", StringComparison.OrdinalIgnoreCase)) return null;
            return v;
        }
        bool IsInitial(string name) => declared.TryGetValue(name, out var v) && v.Trim().Equals("initial", StringComparison.OrdinalIgnoreCase);

        // Display (not inherited).
        s.Display = Get("display")?.ToLowerInvariant() switch
        {
            "none" => CssDisplay.None,
            "block" => CssDisplay.Block,
            "inline" => CssDisplay.Inline,
            "inline-block" => CssDisplay.InlineBlock,
            "list-item" => CssDisplay.ListItem,
            "table" or "inline-table" => CssDisplay.Table,
            "table-row-group" or "table-header-group" or "table-footer-group" => CssDisplay.TableRowGroup,
            "table-row" => CssDisplay.TableRow,
            "table-cell" => CssDisplay.TableCell,
            "table-caption" => CssDisplay.TableCaption,
            _ => element.Parent is null ? CssDisplay.Block : CssDisplay.Inline
        };

        // Font size first: em units of other properties refer to it.
        if (Get("font-size") is { } fs)
            s.FontSize = FontSize(fs, parentFont) ?? s.FontSize;
        else if (IsInitial("font-size")) s.FontSize = 16;
        double em = s.FontSize;

        if (Get("font-family") is { } ff)
        {
            var families = CssDeclarations.Split(ff, ',').Select(f => f.Trim().Trim('"', '\'').Trim()).Where(f => f.Length > 0).ToArray();
            if (families.Length > 0) s.FontFamilies = families;
        }
        if (Get("font-weight") is { } fw)
            s.FontWeight = fw.ToLowerInvariant() switch
            {
                "normal" => 400,
                "bold" => 700,
                "bolder" => s.FontWeight < 400 ? 400 : s.FontWeight < 600 ? 700 : 900,
                "lighter" => s.FontWeight > 700 ? 700 : s.FontWeight > 500 ? 400 : 100,
                var x => int.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 1, 1000) : s.FontWeight
            };
        if (Get("font-style") is { } fst) s.Italic = fst.ToLowerInvariant() is "italic" or "oblique";

        if (Get("color") is { } color && !color.Equals("currentcolor", StringComparison.OrdinalIgnoreCase) && CssColor.TryParse(color, out var cc))
        {
            s.Color = cc;
            s.ColorFromContent = element.GetAttribute("style") is { } inline && CssDeclarations.Get(inline, "color") is not null;
        }
        if (Get("background-color") is { } bg && CssColor.TryParse(bg, out var bgc)) s.BackgroundColor = bgc;

        if (Get("text-decoration") is { } td)
        {
            var deco = CssTextDecoration.None;
            foreach (var part in Values(td.ToLowerInvariant()))
                deco |= part switch
                {
                    "underline" => CssTextDecoration.Underline,
                    "line-through" => CssTextDecoration.LineThrough,
                    "overline" => CssTextDecoration.Overline,
                    _ => CssTextDecoration.None
                };
            s.TextDecoration = deco;
        }
        s.EffectiveDecoration = (parent?.EffectiveDecoration ?? CssTextDecoration.None) | s.TextDecoration;

        if (Get("text-align") is { } ta)
            s.TextAlign = ta.ToLowerInvariant() switch
            {
                "right" or "end" => CssTextAlign.Right,
                "center" => CssTextAlign.Center,
                "justify" => CssTextAlign.Justify,
                _ => CssTextAlign.Left
            };
        if (Get("text-indent") is { } ti && CssLength.TryParse(ti, em, out var til)) s.TextIndent = til;

        if (Get("line-height") is { } lh)
        {
            var l = lh.ToLowerInvariant();
            if (l == "normal") { s.LineHeight = null; s.LineHeightFactor = null; }
            else if (double.TryParse(l, NumberStyles.Float, CultureInfo.InvariantCulture, out double factor))
            {
                s.LineHeightFactor = factor;
                s.LineHeight = factor * em;
            }
            else if (CssLength.TryParse(l, em, out var len))
            {
                s.LineHeightFactor = null;
                s.LineHeight = len.Kind == CssLengthKind.Percent ? em * len.Value / 100 : len.Value;
            }
        }
        else if (s.LineHeightFactor is { } inheritedFactor) s.LineHeight = inheritedFactor * em;

        if (Get("vertical-align") is { } va)
            s.VerticalAlign = va.ToLowerInvariant() switch
            {
                "sub" => CssVerticalAlign.Sub,
                "super" => CssVerticalAlign.Super,
                "top" => CssVerticalAlign.Top,
                "middle" => CssVerticalAlign.Middle,
                "bottom" => CssVerticalAlign.Bottom,
                "text-top" => CssVerticalAlign.TextTop,
                "text-bottom" => CssVerticalAlign.TextBottom,
                _ => CssVerticalAlign.Baseline
            };
        if (Get("white-space") is { } ws)
            s.WhiteSpace = ws.ToLowerInvariant() switch
            {
                "pre" => CssWhiteSpace.Pre,
                "nowrap" => CssWhiteSpace.NoWrap,
                "pre-wrap" => CssWhiteSpace.PreWrap,
                "pre-line" => CssWhiteSpace.PreLine,
                _ => CssWhiteSpace.Normal
            };

        CssLength Len(string name, CssLength fallback) =>
            Get(name) is { } v && CssLength.TryParse(v, em, out var len) ? len : fallback;
        s.Margin = new(Len("margin-top", CssLength.Zero), Len("margin-right", CssLength.Zero), Len("margin-bottom", CssLength.Zero), Len("margin-left", CssLength.Zero));
        s.Padding = new(NonNegative(Len("padding-top", CssLength.Zero)), NonNegative(Len("padding-right", CssLength.Zero)),
            NonNegative(Len("padding-bottom", CssLength.Zero)), NonNegative(Len("padding-left", CssLength.Zero)));

        CssBorderSide Side(string side)
        {
            var style = Get($"border-{side}-style")?.ToLowerInvariant() switch
            {
                "solid" => CssBorderStyle.Solid,
                "dashed" => CssBorderStyle.Dashed,
                "dotted" => CssBorderStyle.Dotted,
                "double" => CssBorderStyle.Double,
                "groove" or "ridge" or "inset" or "outset" => CssBorderStyle.Beveled,
                "hidden" => CssBorderStyle.Hidden,
                _ => CssBorderStyle.None
            };
            double width = Get($"border-{side}-width")?.ToLowerInvariant() switch
            {
                null or "medium" => 3,
                "thin" => 1,
                "thick" => 5,
                var w => CssLength.TryParse(w, em, out var bl) && bl.Kind == CssLengthKind.Pixels ? Math.Max(0, bl.Value) : 3
            };
            var colorText = Get($"border-{side}-color");
            var color = colorText is not null && CssColor.TryParse(colorText, out var bc) ? bc : s.Color;
            return new CssBorderSide(width, style, color);
        }
        s.Border = new(Side("top"), Side("right"), Side("bottom"), Side("left"));
        if (Get("border-radius") is { } br && CssLength.TryParse(Values(br).FirstOrDefault() ?? br, em, out var brl))
            s.BorderRadius = brl.Kind == CssLengthKind.Pixels ? brl.Value : 0;

        s.Width = Len("width", CssLength.Auto);
        s.MinWidth = Len("min-width", CssLength.Auto);
        s.MaxWidth = Len("max-width", CssLength.Auto);
        s.Height = Len("height", CssLength.Auto);
        if (element.Name == "img")
        {
            static string Px(string v) => v.Trim().All(c => char.IsAsciiDigit(c) || c == '.') ? v.Trim() + "px" : v;
            if (s.Width.IsAuto && element.GetAttribute("width") is { } wa && CssLength.TryParse(Px(wa), em, out var wl)) s.Width = wl;
            if (s.Height.IsAuto && element.GetAttribute("height") is { } ha && CssLength.TryParse(Px(ha), em, out var hl)) s.Height = hl;
        }

        if (Get("border-collapse") is { } bcol) s.BorderCollapse = bcol.Equals("collapse", StringComparison.OrdinalIgnoreCase);
        if (Get("border-spacing") is { } bsp && CssLength.TryParse(Values(bsp).FirstOrDefault() ?? bsp, em, out var bsl))
            s.BorderSpacing = bsl.Kind == CssLengthKind.Pixels ? bsl.Value : 0;
        s.FixedTableLayout = Get("table-layout")?.Equals("fixed", StringComparison.OrdinalIgnoreCase) == true;

        if (Get("list-style-type") is { } lst) s.ListStyleType = lst.ToLowerInvariant();
        if (Get("list-style-position") is { } lsp) s.ListStyleInside = lsp.Equals("inside", StringComparison.OrdinalIgnoreCase);

        static bool IsBreak(string? v) => v?.ToLowerInvariant() is "page" or "always" or "left" or "right" or "recto" or "verso";
        s.BreakBefore = IsBreak(Get("break-before"));
        s.BreakAfter = IsBreak(Get("break-after"));
        s.AvoidBreakInside = Get("break-inside")?.ToLowerInvariant() is "avoid" or "avoid-page";

        s.Declared = declared;
        return s;
    }

    private static CssLength NonNegative(CssLength l) => l.Value < 0 ? CssLength.Zero : l;

    private static double? FontSize(string value, double parent)
    {
        var v = value.Trim().ToLowerInvariant();
        double? keyword = v switch
        {
            "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24,
            "xx-large" => 32, "xxx-large" => 48, "smaller" => parent / 1.2, "larger" => parent * 1.2, _ => null
        };
        if (keyword is not null) return keyword;
        if (v.EndsWith('%') && double.TryParse(v[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out double p))
            return parent * p / 100;
        return CssLength.TryPixels(v, parent, 16, out double px) && px > 0 ? px : null;
    }

    /// <summary>Gets whether a property is inherited by default.</summary>
    /// <param name="property">The property name.</param>
    /// <returns>True for inherited properties.</returns>
    public static bool IsInherited(string property) => InheritedProperties.Contains(property);
}
