using System.Collections.Immutable;
using System.Text;
using Em.Documents.Layout;
using Em.Editing;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;

namespace Em.Controls.Html.Layout;

/// <summary>Options of a layout pass.</summary>
public sealed record HtmlLayoutOptions
{
    /// <summary>Gets whether explicit text colours with too little contrast are corrected in the view (plan 5.4).</summary>
    public bool ContrastCorrection { get; init; }

    /// <summary>Gets the minimum contrast ratio for the correction.</summary>
    public double MinimumContrast { get; init; } = 4.5;

    /// <summary>Gets the names of the fields the consumer offers; chips with other names are marked invalid. Null marks none.</summary>
    public IReadOnlySet<string>? KnownFields { get; init; }

    /// <summary>Gets the size used for a picture whose size is unknown (not embedded and no width/height).</summary>
    public double PlaceholderImageSize { get; init; } = 24;
}

/// <summary>Lays out an HTML fragment in a pageless column (plan 5.1 Layout): blocks, line breaking with white space
/// processing, alignment and justification, lists, tables, pictures and field chips. Font measurement comes from an
/// <see cref="IFontProvider"/>, so the same layout runs on a server and under any renderer.</summary>
/// <param name="fonts">The font provider.</param>
public sealed partial class HtmlLayoutEngine(IFontProvider fonts)
{
    private readonly Dictionary<string, (byte[]? Data, int W, int H)> _images = new(StringComparer.Ordinal);

    /// <summary>Gets the font provider.</summary>
    public IFontProvider Fonts => fonts;

    /// <summary>Lays out a fragment.</summary>
    /// <param name="document">The fragment.</param>
    /// <param name="styles">The style resolver.</param>
    /// <param name="width">The available width in CSS pixels.</param>
    /// <param name="options">The options, or null for the defaults.</param>
    /// <returns>The layout.</returns>
    public HtmlLayout Layout(HtmlDocument document, HtmlStyleResolver styles, double width, HtmlLayoutOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(styles);
        var pass = new Pass(this, styles, options ?? new HtmlLayoutOptions());
        var rootStyle = styles.Resolve(document.Root);
        var root = pass.BuildBlock(document.Root, rootStyle, HtmlBoxKind.Block, 0, 0, Math.Max(1, width),
            rootStyle.BackgroundColor.IsTransparent ? CssColor.White : rootStyle.BackgroundColor);
        return new HtmlLayout(root, pass.Lines, width);
    }

    /// <summary>Measures the narrowest and widest width a fragment's content can take (min-content and max-content).</summary>
    /// <param name="document">The fragment.</param>
    /// <param name="styles">The style resolver.</param>
    /// <returns>The widths in CSS pixels.</returns>
    public (double Min, double Max) MeasureIntrinsic(HtmlDocument document, HtmlStyleResolver styles)
    {
        var pass = new Pass(this, styles, new HtmlLayoutOptions());
        return pass.Intrinsic(document.Root, styles.Resolve(document.Root));
    }

    internal (byte[]? Data, int W, int H) Image(string? src)
    {
        if (src is null) return (null, 0, 0);
        if (_images.TryGetValue(src, out var hit)) return hit;
        (byte[]?, int, int) result = (null, 0, 0);
        if (HtmlImageFormat.TryDecodeDataUri(src, out var data, out _) && HtmlImageFormat.TryGetSize(data, out int w, out int h))
            result = (data, w, h);
        if (_images.Count > 256) _images.Clear();
        _images[src] = result;
        return result;
    }

    /// <summary>Returns the marker text of a list item.</summary>
    /// <param name="type">The list-style-type.</param>
    /// <param name="number">The one-based item number.</param>
    /// <returns>The marker, or null for none.</returns>
    public static string? MarkerText(string type, int number) => type switch
    {
        "none" => null,
        "circle" => "◦",
        "square" => "▪",
        "decimal" => number.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".",
        "decimal-leading-zero" => number.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ".",
        "lower-alpha" or "lower-latin" => Alpha(number, 'a') + ".",
        "upper-alpha" or "upper-latin" => Alpha(number, 'A') + ".",
        "lower-roman" => Roman(number).ToLowerInvariant() + ".",
        "upper-roman" => Roman(number) + ".",
        _ => "•"
    };

    private static string Alpha(int n, char a)
    {
        if (n <= 0) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)(a + n % 26));
            n /= 26;
        }
        return sb.ToString();
    }

    private static string Roman(int n)
    {
        if (n is <= 0 or >= 4000) return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
        (int V, string S)[] map = [(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")];
        var sb = new StringBuilder();
        foreach (var (v, s) in map)
            while (n >= v) { sb.Append(s); n -= v; }
        return sb.ToString();
    }

    private sealed partial class Pass(HtmlLayoutEngine engine, HtmlStyleResolver styles, HtmlLayoutOptions options)
    {
        public readonly List<HtmlLine> Lines = [];

        private ITextMeasurer Measurer(ComputedStyle s) => engine.Fonts.Resolve(s.FontFamilies.Count > 0 ? s.FontFamilies[0] : null, s.Bold, s.Italic);

        private double NormalLineHeight(ComputedStyle s) => Measurer(s).LineHeight(s.FontSize);

        private static double Ascent(double normal) => normal * 0.79;

        // ---------------------------------------------------------------------------------------------------- blocks

        /// <summary>Builds a block box whose border box starts at (x, y) with the given border-box width.</summary>
        public HtmlBlockBox BuildBlock(HtmlElement? element, ComputedStyle style, HtmlBoxKind kind, double x, double y, double width, CssColor background)
        {
            if (element is not null && kind != HtmlBoxKind.TableCell && style.Display == CssDisplay.Table)
                return BuildTable(element, style, x, y, width, background);
            var box = new HtmlBlockBox(element, style, kind)
            {
                Border = style.Border,
                PageBreakBefore = style.BreakBefore,
                PageBreakAfter = style.BreakAfter,
            };
            var bg = style.BackgroundColor.IsTransparent ? background : style.BackgroundColor.Over(background);
            double bl = style.Border.Left.UsedWidth, br = style.Border.Right.UsedWidth, bt = style.Border.Top.UsedWidth, bb = style.Border.Bottom.UsedWidth;
            double pl = style.Padding.Left.Resolve(width), pr = style.Padding.Right.Resolve(width);
            double pt = style.Padding.Top.Resolve(width), pb = style.Padding.Bottom.Resolve(width);
            double cx = x + bl + pl, cy = y + bt + pt, cw = Math.Max(0, width - bl - br - pl - pr);
            double contentHeight;
            if (element is not null && element.Name == "hr")
                contentHeight = 0;
            else if (element is null)
                contentHeight = 0;
            else
                contentHeight = Flow(box, element.Children, cx, cy, cw, bg);
            double ownHeight = style.Height.Kind == CssLengthKind.Pixels ? style.Height.Value : 0;
            contentHeight = Math.Max(contentHeight, ownHeight);
            box.Content = new HtmlRect(cx, cy, cw, contentHeight);
            box.Bounds = new HtmlRect(x, y, width, bt + pt + contentHeight + pb + bb);
            if (kind == HtmlBoxKind.ListItem) PlaceMarker(box, element!, style);
            return box;
        }

        private bool IsBlockLevel(HtmlNode node, out ComputedStyle? style)
        {
            style = null;
            if (node is not HtmlElement e) return false;
            style = styles.Resolve(e);
            if (style.Display == CssDisplay.None) return false;
            if (style.IsBlockLevel) return true;
            return e.Name is not "img" and not "br" && !e.IsField && e.Children.Any(c => IsBlockLevel(c, out _));
        }

        /// <summary>Lays out children in normal flow and returns the content height.</summary>
        private double Flow(HtmlBlockBox box, IReadOnlyList<HtmlNode> children, double x, double y, double width, CssColor background)
        {
            double cursor = y;
            double previousMargin = 0;
            bool first = true;
            var inline = new List<HtmlNode>();

            void FlushInline()
            {
                if (inline.Count == 0) return;
                bool meaningful = inline.Any(n => n is HtmlElement || n is HtmlText t && t.Text.Any(c => !HtmlSanitizer.IsHtmlSpace(c)));
                if (meaningful || box.Children.Count == 0 && children.All(c => !IsBlockLevel(c, out _)))
                {
                    cursor += first ? 0 : previousMargin;
                    double h = InlineFormat(box, box.Style, inline, x, cursor, width, background);
                    cursor += h;
                    previousMargin = 0;
                    first = false;
                }
                inline.Clear();
            }

            foreach (var child in children)
            {
                if (child is HtmlElement ce && styles.Resolve(ce).Display == CssDisplay.None) continue;
                if (!IsBlockLevel(child, out var cs))
                {
                    inline.Add(child);
                    continue;
                }
                FlushInline();
                var e = (HtmlElement)child;
                var s = cs!;
                double ml = s.Margin.Left.Resolve(width), mr = s.Margin.Right.Resolve(width);
                double mt = s.Margin.Top.Resolve(width), mb = s.Margin.Bottom.Resolve(width);
                double borderBoxWidth = BorderBoxWidth(s, width - ml - mr, width);
                if (s.Display == CssDisplay.Table)
                    borderBoxWidth = -1; // tables size themselves
                double gap = first ? mt : CollapseMargins(previousMargin, mt);
                cursor += gap;
                var kind = e.Name == "hr" ? HtmlBoxKind.Rule : s.Display == CssDisplay.ListItem ? HtmlBoxKind.ListItem : HtmlBoxKind.Block;
                HtmlBlockBox childBox;
                if (s.Display == CssDisplay.Table)
                {
                    childBox = BuildTable(e, s, x + ml, cursor, Math.Max(1, width - ml - mr), background);
                    double extra = width - ml - mr - childBox.Bounds.Width;
                    if (extra > 0 && s.Margin.Left.IsAuto)
                        childBox.Offset(s.Margin.Right.IsAuto ? extra / 2 : extra, 0);
                }
                else
                {
                    double extra = width - ml - mr - borderBoxWidth;
                    double left = x + ml;
                    if (extra > 0 && s.Margin.Left.IsAuto) left += s.Margin.Right.IsAuto ? extra / 2 : extra;
                    childBox = BuildBlock(e, s, kind, left, cursor, borderBoxWidth, background);
                }
                box.Children.Add(childBox);
                cursor = childBox.Bounds.Bottom;
                previousMargin = mb;
                first = false;
            }
            FlushInline();
            cursor += first ? 0 : Math.Max(0, previousMargin);
            if (box.Lines.Count == 0 && box.Children.Count == 0 && box.Element is { } el && el.Name != "hr" && box.Kind != HtmlBoxKind.Rule)
            {
                // An empty block still holds a caret line.
                double h = EmptyLine(box, box.Style, new HtmlPosition(el, 0), x, cursor, width);
                cursor += h;
            }
            return cursor - y;
        }

        // Adjacent vertical margins collapse: the larger positive margin plus the most negative one.
        private static double CollapseMargins(double a, double b) => Math.Max(0, Math.Max(a, b)) + Math.Min(0, Math.Min(a, b));

        private static double BorderBoxWidth(ComputedStyle s, double available, double containing)
        {
            double horizontal = s.Padding.Left.Resolve(containing) + s.Padding.Right.Resolve(containing) +
                                s.Border.Left.UsedWidth + s.Border.Right.UsedWidth;
            double w = s.Width.IsAuto ? available : s.Width.Resolve(containing) + horizontal;
            if (!s.MaxWidth.IsAuto) w = Math.Min(w, s.MaxWidth.Resolve(containing) + horizontal);
            if (!s.MinWidth.IsAuto) w = Math.Max(w, s.MinWidth.Resolve(containing) + horizontal);
            return Math.Max(horizontal, w);
        }

        private void PlaceMarker(HtmlBlockBox box, HtmlElement li, ComputedStyle style)
        {
            int number = 1;
            if (li.Parent is { } list)
            {
                int start = list.Name == "ol" && int.TryParse(list.GetAttribute("start"), out int st) ? st : 1;
                number = start + list.Children.OfType<HtmlElement>().TakeWhile(c => c != li).Count(c => styles.Resolve(c).Display == CssDisplay.ListItem);
            }
            var text = MarkerText(style.ListStyleType, number);
            if (text is null) return;
            var m = Measurer(style);
            var glyphs = m.Shape(text, style.FontSize);
            double w = glyphs.Sum(g => g.Advance);
            var firstLine = box.Descendants().SelectMany(b => b.Lines).FirstOrDefault();
            double baseline = firstLine?.Baseline ?? box.Content.Y + Ascent(NormalLineHeight(style));
            box.Marker = text;
            box.MarkerGlyphs = glyphs;
            box.MarkerBaseline = baseline;
            box.MarkerX = style.ListStyleInside ? box.Content.X : box.Content.X - w - Math.Max(6, style.FontSize * 0.5);
        }

        // ----------------------------------------------------------------------------------------- intrinsic sizes

        public (double Min, double Max) Intrinsic(HtmlElement element, ComputedStyle style)
        {
            if (style.Display == CssDisplay.Table) return TableIntrinsic(element, style);
            double horizontal = style.Padding.Left.Resolve(0) + style.Padding.Right.Resolve(0) + style.Border.Left.UsedWidth + style.Border.Right.UsedWidth;
            double min = 0, max = 0;
            var inline = new List<HtmlNode>();
            void Flush()
            {
                if (inline.Count == 0) return;
                var (mi, ma) = InlineIntrinsic(style, inline);
                min = Math.Max(min, mi);
                max = Math.Max(max, ma);
                inline.Clear();
            }
            foreach (var c in element.Children)
            {
                if (c is HtmlElement ce && styles.Resolve(ce).Display == CssDisplay.None) continue;
                if (!IsBlockLevel(c, out var cs)) { inline.Add(c); continue; }
                Flush();
                var e = (HtmlElement)c;
                var (cmin, cmax) = Intrinsic(e, cs!);
                double margins = cs!.Margin.Left.Resolve(0) + cs.Margin.Right.Resolve(0);
                if (cs.Width.Kind == CssLengthKind.Pixels)
                {
                    double fixedW = cs.Width.Value + cs.Padding.Left.Resolve(0) + cs.Padding.Right.Resolve(0) + cs.Border.Left.UsedWidth + cs.Border.Right.UsedWidth;
                    cmin = Math.Max(cmin, fixedW);
                    cmax = Math.Max(cmin, fixedW);
                }
                min = Math.Max(min, cmin + margins);
                max = Math.Max(max, cmax + margins);
            }
            Flush();
            return (min + horizontal, max + horizontal);
        }
    }
}
