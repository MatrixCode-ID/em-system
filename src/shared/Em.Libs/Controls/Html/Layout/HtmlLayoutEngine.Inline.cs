using System.Collections.Immutable;
using System.Text;
using Em.Documents.Layout;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Layout;

public sealed partial class HtmlLayoutEngine
{
    private sealed partial class Pass
    {
        private enum ItemKind { Text, Atom, Break }

        private sealed class Item
        {
            public ItemKind Kind;
            public HtmlText? Node;
            public HtmlElement? Element;
            public ComputedStyle Style = null!;
            public CssColor Background;
            public string Display = string.Empty;
            public List<int> Source = [];
            public double[] X = [0];
            public ImmutableArray<PositionedGlyph> Glyphs = [];
            public int[] GlyphAt = [0];
            public double Width, Height;
            public byte[]? ImageData;
            public string? Caption;
            public ImmutableArray<PositionedGlyph> CaptionGlyphs = [];
            public double PadLeft;

            public bool Collapsible => Style.WhiteSpace is CssWhiteSpace.Normal or CssWhiteSpace.NoWrap or CssWhiteSpace.PreLine;
            public bool Wraps => Style.WhiteSpace is not (CssWhiteSpace.NoWrap or CssWhiteSpace.Pre);
        }

        private sealed record Seg(Item Item, int Start, int End);

        private sealed class Word
        {
            public readonly List<Seg> Segs = [];
            public double Width;
            public double Trailing;
            public bool Forced;
            public bool Wraps = true;
        }

        private void Collect(IEnumerable<HtmlNode> nodes, CssColor background, List<Item> items)
        {
            foreach (var node in nodes)
            {
                if (node is HtmlText t)
                {
                    if (t.Parent is null) continue;
                    items.Add(new Item { Kind = ItemKind.Text, Node = t, Style = styles.Resolve(t.Parent), Background = background });
                    continue;
                }
                var e = (HtmlElement)node;
                var s = styles.Resolve(e);
                if (s.Display == CssDisplay.None) continue;
                if (e.Name == "br")
                {
                    items.Add(new Item { Kind = ItemKind.Break, Element = e, Style = s, Background = background });
                    continue;
                }
                if (e.Name == "img" || e.IsField)
                {
                    items.Add(new Item { Kind = ItemKind.Atom, Element = e, Style = s, Background = e.IsField ? s.BackgroundColor : background });
                    continue;
                }
                Collect(e.Children, s.BackgroundColor.IsTransparent ? background : s.BackgroundColor, items);
            }
        }

        private void Prepare(List<Item> items, double containerWidth)
        {
            bool prevSpace = true;
            foreach (var item in items)
            {
                switch (item.Kind)
                {
                    case ItemKind.Break:
                        prevSpace = true;
                        break;
                    case ItemKind.Atom:
                        prevSpace = false;
                        SizeAtom(item, containerWidth);
                        break;
                    case ItemKind.Text:
                    {
                        var src = item.Node!.Text;
                        var sb = new StringBuilder(src.Length);
                        var map = item.Source;
                        var ws = item.Style.WhiteSpace;
                        for (int i = 0; i < src.Length; i++)
                        {
                            char c = src[i];
                            if (c == '\r') continue;
                            bool newline = c == '\n';
                            bool space = c is ' ' or '\t' or '\n' or '\f';
                            if (ws is CssWhiteSpace.Pre or CssWhiteSpace.PreWrap)
                            {
                                sb.Append(c == '\t' ? ' ' : c);
                                map.Add(i);
                                prevSpace = space && !newline;
                                continue;
                            }
                            if (ws == CssWhiteSpace.PreLine && newline)
                            {
                                // drop a space just before a kept line break
                                if (sb.Length > 0 && sb[^1] == ' ') { sb.Length--; map.RemoveAt(map.Count - 1); }
                                sb.Append('\n');
                                map.Add(i);
                                prevSpace = true;
                                continue;
                            }
                            if (space)
                            {
                                if (prevSpace) continue;
                                sb.Append(' ');
                                map.Add(i);
                                prevSpace = true;
                                continue;
                            }
                            sb.Append(c);
                            map.Add(i);
                            prevSpace = false;
                        }
                        item.Display = sb.ToString();
                        Measure(item);
                        break;
                    }
                }
            }
        }

        private void Measure(Item item)
        {
            var text = item.Display;
            var shaped = Measurer(item.Style).Shape(text.Replace('\n', ' '), item.Style.FontSize);
            var x = new double[text.Length + 1];
            var glyphAt = new int[text.Length + 1];
            int g = 0;
            for (int i = 0; i < text.Length; i++)
            {
                glyphAt[i] = g;
                double adv = 0;
                if (char.IsLowSurrogate(text[i]) && i > 0 && char.IsHighSurrogate(text[i - 1]))
                    adv = 0;
                else if (g < shaped.Length)
                {
                    adv = text[i] == '\n' ? 0 : shaped[g].Advance;
                    g++;
                }
                x[i + 1] = x[i] + adv;
            }
            glyphAt[text.Length] = g;
            item.X = x;
            item.GlyphAt = glyphAt;
            item.Glyphs = shaped;
        }

        private void SizeAtom(Item item, double containerWidth)
        {
            var e = item.Element!;
            var s = item.Style;
            if (e.IsField)
            {
                item.Caption = e.TextContent.Trim();
                if (item.Caption.Length == 0) item.Caption = e.GetAttribute("data-field") ?? string.Empty;
                item.CaptionGlyphs = Measurer(s).Shape(item.Caption, s.FontSize);
                item.PadLeft = s.Padding.Left.Resolve(containerWidth);
                item.Width = item.CaptionGlyphs.Sum(g => g.Advance) + item.PadLeft + s.Padding.Right.Resolve(containerWidth);
                item.Height = NormalLineHeight(s);
                return;
            }
            var (data, iw, ih) = engine.Image(e.GetAttribute("src"));
            item.ImageData = data;
            double w = s.Width.IsAuto ? double.NaN : s.Width.Resolve(containerWidth);
            double h = s.Height.IsAuto ? double.NaN : s.Height.Resolve(0);
            if (s.Height.Kind == CssLengthKind.Percent) h = double.NaN;
            double natW = iw > 0 ? iw : options.PlaceholderImageSize, natH = ih > 0 ? ih : options.PlaceholderImageSize;
            if (double.IsNaN(w) && double.IsNaN(h)) { w = natW; h = natH; }
            else if (double.IsNaN(w)) w = h * natW / natH;
            else if (double.IsNaN(h)) h = w * natH / natW;
            if (!s.MaxWidth.IsAuto)
            {
                double max = s.MaxWidth.Resolve(containerWidth);
                if (w > max) { h = h * max / w; w = max; }
            }
            item.Width = Math.Max(1, w);
            item.Height = Math.Max(1, h);
        }

        private static bool BreakAfter(string text, int i, Item item)
        {
            if (!item.Wraps) return false;
            char c = text[i];
            if (c == ' ') return i + 1 >= text.Length || text[i + 1] != ' ';
            if (c == '-' && i > 0 && char.IsLetter(text[i - 1]) && i + 1 < text.Length && char.IsLetter(text[i + 1])) return true;
            if (c >= 0x2E80 && !char.IsSurrogate(c)) return true; // CJK and other wide scripts: break between characters
            if (i + 1 < text.Length && text[i + 1] >= 0x2E80 && !char.IsSurrogate(text[i + 1])) return true;
            return false;
        }

        private List<Word> Words(List<Item> items)
        {
            var words = new List<Word>();
            var current = new Word();
            void Close(bool forced = false)
            {
                if (current.Segs.Count == 0 && !forced) return;
                current.Forced = forced;
                Finish(current);
                words.Add(current);
                current = new Word();
            }
            foreach (var item in items)
            {
                switch (item.Kind)
                {
                    case ItemKind.Break:
                        current.Segs.Add(new Seg(item, 0, 0));
                        Close(true);
                        break;
                    case ItemKind.Atom:
                        Close();
                        current.Segs.Add(new Seg(item, 0, 0));
                        Close();
                        break;
                    default:
                    {
                        var text = item.Display;
                        int start = 0;
                        if (!item.Wraps) current.Wraps = false;
                        for (int i = 0; i < text.Length; i++)
                        {
                            if (text[i] == '\n')
                            {
                                current.Segs.Add(new Seg(item, start, i + 1));
                                start = i + 1;
                                Close(true);
                                continue;
                            }
                            if (BreakAfter(text, i, item))
                            {
                                current.Segs.Add(new Seg(item, start, i + 1));
                                start = i + 1;
                                Close();
                            }
                        }
                        if (start < text.Length) current.Segs.Add(new Seg(item, start, text.Length));
                        break;
                    }
                }
            }
            Close();
            return words;
        }

        private static double SegWidth(Seg s) => s.Item.Kind == ItemKind.Text ? s.Item.X[s.End] - s.Item.X[s.Start] : s.Item.Kind == ItemKind.Atom ? s.Item.Width : 0;

        private static void Finish(Word w)
        {
            w.Width = w.Segs.Sum(SegWidth);
            w.Trailing = 0;
            if (w.Segs.Count > 0 && w.Segs[^1] is { Item.Kind: ItemKind.Text } last)
            {
                var t = last.Item.Display;
                int end = last.End;
                while (end > last.Start && (t[end - 1] == ' ' && last.Item.Collapsible || t[end - 1] == '\n')) end--;
                w.Trailing = last.Item.X[last.End] - last.Item.X[end];
            }
        }

        public (double Min, double Max) InlineIntrinsic(ComputedStyle blockStyle, IReadOnlyList<HtmlNode> nodes)
        {
            var items = new List<Item>();
            Collect(nodes, CssColor.Transparent, items);
            Prepare(items, 0);
            var words = Words(items);
            double min = 0, max = 0, line = 0;
            foreach (var w in words)
            {
                min = Math.Max(min, w.Width - w.Trailing);
                line += w.Width;
                if (w.Forced)
                {
                    max = Math.Max(max, line - w.Trailing);
                    line = 0;
                }
            }
            max = Math.Max(max, line - (words.Count > 0 ? words[^1].Trailing : 0));
            double indent = Math.Max(0, blockStyle.TextIndent.Resolve(0));
            return (min + indent, max + indent);
        }

        /// <summary>Lays out inline content into line boxes appended to the block; returns the height used.</summary>
        private double InlineFormat(HtmlBlockBox box, ComputedStyle blockStyle, List<HtmlNode> nodes, double x, double y, double width, CssColor blockBackground)
        {
            var items = new List<Item>();
            Collect(nodes, CssColor.Transparent, items);
            Prepare(items, width);
            var words = Words(items);
            if (words.Count == 0 || words.All(w => w.Segs.All(s => s.Item.Kind == ItemKind.Text && s.Start == s.End || s.Item.Kind == ItemKind.Text && s.Item.Display.Length == 0)))
            {
                if (box.Lines.Count > 0 || box.Children.Count > 0) return 0;
                var firstText = nodes.SelectMany(n => n is HtmlText t ? (IEnumerable<HtmlText>)new[] { t } : n is HtmlElement e ? e.Descendants().OfType<HtmlText>() : Enumerable.Empty<HtmlText>()).FirstOrDefault();
                var pos = firstText is not null ? new HtmlPosition(firstText, 0) : box.Element is { } el ? new HtmlPosition(el, 0) : (HtmlPosition?)null;
                return pos is null ? 0 : EmptyLine(box, blockStyle, pos.Value, x, y, width);
            }

            double indent = blockStyle.TextIndent.Resolve(width);
            double markerIndent = 0;
            if (box.Kind == HtmlBoxKind.ListItem && blockStyle.ListStyleInside && box.Lines.Count == 0 && box.Children.Count == 0 &&
                MarkerText(blockStyle.ListStyleType, 1) is { } mt)
                markerIndent = Measurer(blockStyle).Shape(mt + " ", blockStyle.FontSize).Sum(g => g.Advance);

            var lines = new List<(List<Seg> Segs, bool Forced, double Trailing)>();
            var segs = new List<Seg>();
            double lineWidth = 0, lastTrailing = 0;
            bool firstLine = true;
            double Avail() => width - (firstLine ? indent + markerIndent : 0);
            void Emit(bool forced)
            {
                lines.Add((segs, forced, lastTrailing));
                segs = [];
                lineWidth = 0;
                lastTrailing = 0;
                firstLine = false;
            }
            foreach (var w in words)
            {
                double trimmed = w.Width - w.Trailing;
                if (segs.Count > 0 && w.Wraps && lineWidth + trimmed > Avail() + 0.01)
                    Emit(false);
                if (segs.Count == 0 && trimmed > Avail() + 0.01 && w.Wraps && w.Segs.Any(s => s.Item.Kind == ItemKind.Text && s.End - s.Start > 1))
                {
                    // Emergency break: split the word by characters.
                    foreach (var seg in w.Segs)
                    {
                        if (seg.Item.Kind != ItemKind.Text)
                        {
                            if (segs.Count > 0 && lineWidth + SegWidth(seg) > Avail() + 0.01) Emit(false);
                            segs.Add(seg);
                            lineWidth += SegWidth(seg);
                            continue;
                        }
                        int start = seg.Start;
                        for (int i = seg.Start; i < seg.End; i++)
                        {
                            double charW = seg.Item.X[i + 1] - seg.Item.X[i];
                            if (lineWidth + charW > Avail() + 0.01 && (segs.Count > 0 || i > start))
                            {
                                if (i > start) segs.Add(seg with { Start = start, End = i });
                                Emit(false);
                                start = i;
                            }
                            lineWidth += charW;
                        }
                        if (start < seg.End) segs.Add(seg with { Start = start });
                    }
                    lastTrailing = w.Trailing;
                    if (w.Forced) Emit(true);
                    continue;
                }
                segs.AddRange(w.Segs);
                lineWidth += w.Width;
                lastTrailing = w.Trailing;
                if (w.Forced) Emit(true);
            }
            if (segs.Count > 0 || lines.Count == 0) Emit(false);

            double cursor = y;
            for (int li = 0; li < lines.Count; li++)
            {
                var (lineSegs, forced, trailing) = lines[li];
                bool isFirst = li == 0, isLast = li == lines.Count - 1;
                double lineLeft = x + (isFirst ? indent + markerIndent : 0);
                double avail = width - (isFirst ? indent + markerIndent : 0);
                cursor += BuildLine(box, blockStyle, lineSegs, lineLeft, avail, x, width, cursor, trailing,
                    justify: blockStyle.TextAlign == CssTextAlign.Justify && !isLast && !forced, blockBackground);
            }
            // A trailing line break opens an empty line that holds the caret after it.
            if (words[^1].Forced && words[^1].Segs.LastOrDefault() is { Item.Kind: ItemKind.Break } brSeg && brSeg.Item.Element!.Parent is not null)
                cursor += EmptyLine(box, blockStyle, HtmlPosition.After(brSeg.Item.Element), x, cursor, width);
            return cursor - y;
        }

        private double EmptyLine(HtmlBlockBox box, ComputedStyle style, HtmlPosition position, double x, double y, double width)
        {
            double normal = NormalLineHeight(style);
            double height = style.LineHeight ?? normal;
            var line = new HtmlLine
            {
                Block = box,
                Bounds = new HtmlRect(x, y, width, height),
                Baseline = y + (height - normal) / 2 + Ascent(normal),
                EmptyPosition = position,
            };
            box.Lines.Add(line);
            Lines.Add(line);
            return height;
        }

        private (double Above, double Below, double Shift, double Ascent, double Normal) TextMetrics(ComputedStyle s, bool useLineHeight = true)
        {
            double normal = NormalLineHeight(s);
            double l = useLineHeight ? s.LineHeight ?? normal : normal;
            double asc = Ascent(normal);
            double half = (l - normal) / 2;
            double shift = s.VerticalAlign switch
            {
                CssVerticalAlign.Super => s.FontSize * 0.45,
                CssVerticalAlign.Sub => -s.FontSize * 0.25,
                _ => 0
            };
            return (asc + half + shift, normal - asc + half - shift, shift, asc, normal);
        }

        private double BuildLine(HtmlBlockBox box, ComputedStyle blockStyle, List<Seg> segs, double left, double avail,
            double lineX, double lineWidth, double top, double trailing, bool justify, CssColor blockBackground)
        {
            // Merge adjacent segments of the same text item.
            var merged = new List<Seg>();
            foreach (var s in segs)
            {
                if (merged.Count > 0 && merged[^1].Item == s.Item && merged[^1].End == s.Start && s.Item.Kind == ItemKind.Text)
                    merged[^1] = merged[^1] with { End = s.End };
                else if (!(s.Item.Kind == ItemKind.Text && s.Start == s.End))
                    merged.Add(s);
            }

            var strut = TextMetrics(blockStyle);
            double above = strut.Above, below = strut.Below;
            double contentWidth = merged.Sum(SegWidth) - trailing;
            foreach (var s in merged)
            {
                var it = s.Item;
                if (it.Kind == ItemKind.Atom && it.Element!.Name == "img")
                {
                    if (it.Style.VerticalAlign == CssVerticalAlign.Middle)
                    {
                        double mid = strut.Normal * 0.25;
                        above = Math.Max(above, it.Height / 2 + mid);
                        below = Math.Max(below, it.Height / 2 - mid);
                    }
                    else above = Math.Max(above, it.Height);
                    continue;
                }
                var m = TextMetrics(it.Style, it.Kind != ItemKind.Atom);
                above = Math.Max(above, m.Above);
                below = Math.Max(below, m.Below);
            }
            double height = above + below;
            double baseline = top + above;

            // Justification: stretch the spaces inside the line, not the trailing ones.
            int spaces = 0;
            if (justify)
            {
                for (int k = 0; k < merged.Count; k++)
                {
                    var s = merged[k];
                    if (s.Item.Kind != ItemKind.Text) continue;
                    int end = s.End;
                    if (k == merged.Count - 1)
                        while (end > s.Start && s.Item.Display[end - 1] == ' ') end--;
                    for (int i = s.Start; i < end; i++)
                        if (s.Item.Display[i] == ' ') spaces++;
                }
            }
            double stretch = justify && spaces > 0 ? Math.Max(0, (avail - contentWidth) / spaces) : 0;
            double align = blockStyle.TextAlign switch
            {
                CssTextAlign.Center => Math.Max(0, (avail - contentWidth) / 2),
                CssTextAlign.Right => Math.Max(0, avail - contentWidth),
                _ => 0
            };

            var line = new HtmlLine { Block = box, Bounds = new HtmlRect(lineX, top, lineWidth, height), Baseline = baseline };
            double cx = left + align;
            for (int k = 0; k < merged.Count; k++)
            {
                var s = merged[k];
                var it = s.Item;
                HtmlRun run;
                if (it.Kind == ItemKind.Text)
                {
                    int count = s.End - s.Start;
                    var src = new int[count + 1];
                    var caret = new double[count + 1];
                    double extra = 0;
                    int lastSpaceLimit = s.End;
                    if (k == merged.Count - 1)
                        while (lastSpaceLimit > s.Start && it.Display[lastSpaceLimit - 1] == ' ') lastSpaceLimit--;
                    for (int i = 0; i <= count; i++)
                    {
                        int di = s.Start + i;
                        src[i] = di < it.Display.Length ? it.Source[di] : it.Node!.Text.Length;
                        if (i == count && s.End == it.Display.Length) src[i] = it.Node!.Text.Length;
                        caret[i] = it.X[di] - it.X[s.Start] + extra;
                        if (i < count && it.Display[di] == ' ' && di < lastSpaceLimit) extra += stretch;
                    }
                    // A run ending before collapsed white space must end at the next displayed character's source offset.
                    if (s.End < it.Display.Length) src[count] = it.Source[s.End];
                    var glyphs = it.Glyphs.IsDefaultOrEmpty ? [] : it.Glyphs[it.GlyphAt[s.Start]..it.GlyphAt[s.End]];
                    var m = TextMetrics(it.Style);
                    var tr = new HtmlTextRun(it.Node!, it.Display[s.Start..s.End], src, glyphs, caret)
                    {
                        SpaceStretch = stretch,
                        Style = it.Style,
                        Background = it.Background,
                        Width = caret[count],
                        Baseline = baseline - m.Shift,
                        Top = baseline - m.Shift - m.Ascent,
                        Height = m.Normal,
                    };
                    var bg = it.Background.IsTransparent ? blockBackground : it.Background.Over(blockBackground);
                    tr.Color = options.ContrastCorrection && it.Style.ColorFromContent
                        ? CssColor.EnsureContrast(it.Style.Color, bg, options.MinimumContrast)
                        : it.Style.Color;
                    run = tr;
                }
                else
                {
                    var a = new HtmlAtomRun(it.Element!) { Style = it.Style, Background = it.Background, Width = it.Width };
                    if (it.Element!.Name == "img")
                    {
                        a.ImageData = it.ImageData;
                        a.Height = it.Height;
                        double imgBottom = it.Style.VerticalAlign == CssVerticalAlign.Middle ? baseline - strut.Normal * 0.25 + it.Height / 2 : baseline;
                        a.Top = imgBottom - it.Height;
                        a.Baseline = imgBottom;
                    }
                    else
                    {
                        var m = TextMetrics(it.Style, false);
                        a.Baseline = baseline - m.Shift;
                        a.Top = a.Baseline - m.Ascent;
                        a.Height = m.Normal;
                        a.Width = it.Kind == ItemKind.Break ? 0 : it.Width;
                        if (it.Element.IsField)
                        {
                            a.Caption = it.Caption;
                            a.CaptionGlyphs = it.CaptionGlyphs;
                            a.PaddingLeft = it.PadLeft;
                            a.Color = it.Style.Color;
                            a.IsInvalidField = options.KnownFields is { } known && !known.Contains(it.Element.GetAttribute("data-field") ?? string.Empty);
                        }
                    }
                    run = a;
                }
                run.X = cx;
                cx += run.Width;
                line.Runs.Add(run);
            }
            box.Lines.Add(line);
            Lines.Add(line);
            return height;
        }
    }
}
