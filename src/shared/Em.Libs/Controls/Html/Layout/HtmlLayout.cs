using System.Collections.Immutable;
using Em.Documents.Layout;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Layout;

/// <summary>A rectangle in layout coordinates (CSS pixels, origin at the top-left of the content).</summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct HtmlRect(double X, double Y, double Width, double Height)
{
    /// <summary>Gets the right edge.</summary>
    public double Right => X + Width;
    /// <summary>Gets the bottom edge.</summary>
    public double Bottom => Y + Height;
    /// <summary>Checks whether a point is inside the rectangle.</summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    /// <returns>True when inside.</returns>
    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;
    internal HtmlRect Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);
}

/// <summary>The kind of a laid-out block box.</summary>
public enum HtmlBoxKind
{
    /// <summary>A block (paragraph, div, heading, list, quote, body or an anonymous block).</summary>
    Block,
    /// <summary>A list item.</summary>
    ListItem,
    /// <summary>A table: its children are the caption and the cells.</summary>
    Table,
    /// <summary>A table cell.</summary>
    TableCell,
    /// <summary>A horizontal rule.</summary>
    Rule,
}

/// <summary>A laid-out block box: its border box, decorations, line boxes and child boxes.</summary>
public sealed class HtmlBlockBox
{
    internal HtmlBlockBox(HtmlElement? element, ComputedStyle style, HtmlBoxKind kind)
    {
        Element = element;
        Style = style;
        Kind = kind;
    }

    /// <summary>Gets the element, or null for an anonymous block around inline content.</summary>
    public HtmlElement? Element { get; }
    /// <summary>Gets the computed style.</summary>
    public ComputedStyle Style { get; }
    /// <summary>Gets the kind of box.</summary>
    public HtmlBoxKind Kind { get; }
    /// <summary>Gets the border box.</summary>
    public HtmlRect Bounds { get; internal set; }
    /// <summary>Gets the content box.</summary>
    public HtmlRect Content { get; internal set; }
    /// <summary>Gets the borders as drawn (collapsed table borders are already resolved).</summary>
    public CssSides<CssBorderSide> Border { get; internal set; }
    /// <summary>Gets the line boxes of inline content, in order.</summary>
    public List<HtmlLine> Lines { get; } = [];
    /// <summary>Gets the child block boxes, in order.</summary>
    public List<HtmlBlockBox> Children { get; } = [];
    /// <summary>Gets the list marker text of a list item, or null.</summary>
    public string? Marker { get; internal set; }
    /// <summary>Gets the left edge of an outside list marker.</summary>
    public double MarkerX { get; internal set; }
    /// <summary>Gets the baseline of the list marker.</summary>
    public double MarkerBaseline { get; internal set; }
    /// <summary>Gets the measured marker glyphs.</summary>
    public ImmutableArray<PositionedGlyph> MarkerGlyphs { get; internal set; } = [];
    /// <summary>Gets whether the content asks for a page break before this box (shown as a dashed marker).</summary>
    public bool PageBreakBefore { get; internal set; }
    /// <summary>Gets whether the content asks for a page break after this box.</summary>
    public bool PageBreakAfter { get; internal set; }

    internal void Offset(double dx, double dy)
    {
        Bounds = Bounds.Offset(dx, dy);
        Content = Content.Offset(dx, dy);
        MarkerX += dx;
        MarkerBaseline += dy;
        foreach (var l in Lines) l.Offset(dx, dy);
        foreach (var c in Children) c.Offset(dx, dy);
    }

    /// <summary>Enumerates this box and its descendants in document order.</summary>
    /// <returns>The boxes.</returns>
    public IEnumerable<HtmlBlockBox> Descendants()
    {
        yield return this;
        foreach (var c in Children)
            foreach (var d in c.Descendants())
                yield return d;
    }
}

/// <summary>A line box: a row of inline runs sharing one baseline.</summary>
public sealed class HtmlLine
{
    /// <summary>Gets the line box rectangle (full width of its block's content box).</summary>
    public HtmlRect Bounds { get; internal set; }
    /// <summary>Gets the baseline y.</summary>
    public double Baseline { get; internal set; }
    /// <summary>Gets the runs from left to right.</summary>
    public List<HtmlRun> Runs { get; } = [];
    /// <summary>Gets the block box the line belongs to.</summary>
    public HtmlBlockBox Block { get; internal set; } = null!;
    /// <summary>Gets the caret position of an empty line, used when it has no runs.</summary>
    public HtmlPosition? EmptyPosition { get; internal set; }

    internal void Offset(double dx, double dy)
    {
        Bounds = Bounds.Offset(dx, dy);
        Baseline += dy;
        foreach (var r in Runs)
        {
            r.X += dx;
            r.Baseline += dy;
            r.Top += dy;
        }
    }
}

/// <summary>An inline run: text, a picture, a field chip, a line break or an inline marker.</summary>
public abstract class HtmlRun
{
    /// <summary>Gets the left edge.</summary>
    public double X { get; internal set; }
    /// <summary>Gets the width.</summary>
    public double Width { get; internal set; }
    /// <summary>Gets the baseline the run is drawn on (sub and superscript are already shifted).</summary>
    public double Baseline { get; internal set; }
    /// <summary>Gets the top of the run's box.</summary>
    public double Top { get; internal set; }
    /// <summary>Gets the height of the run's box.</summary>
    public double Height { get; internal set; }
    /// <summary>Gets the computed style of the element the run belongs to.</summary>
    public ComputedStyle Style { get; internal set; } = null!;
    /// <summary>Gets the background of the run: its own or an inline ancestor's, transparent when none.</summary>
    public CssColor Background { get; internal set; } = CssColor.Transparent;
    /// <summary>Gets the run's rectangle.</summary>
    public HtmlRect Bounds => new(X, Top, Width, Height);
    internal abstract HtmlPosition Start { get; }
    internal abstract HtmlPosition End { get; }
}

/// <summary>A run of text in one font.</summary>
public sealed class HtmlTextRun : HtmlRun
{
    internal HtmlTextRun(HtmlText node, string text, int[] offsets, ImmutableArray<PositionedGlyph> glyphs, double[] caretX)
    {
        Node = node;
        Text = text;
        SourceOffsets = offsets;
        Glyphs = glyphs;
        CaretOffsets = caretX;
    }

    /// <summary>Gets the source text node.</summary>
    public HtmlText Node { get; }
    /// <summary>Gets the displayed text (after white space processing; spaces may be stretched by justification).</summary>
    public string Text { get; }
    /// <summary>Gets, for each displayed character and the end, the offset into the source text.</summary>
    public IReadOnlyList<int> SourceOffsets { get; }
    /// <summary>Gets the shaped glyphs.</summary>
    public ImmutableArray<PositionedGlyph> Glyphs { get; internal set; }
    /// <summary>Gets, for each displayed character and the end, the x offset from the run start.</summary>
    public IReadOnlyList<double> CaretOffsets { get; internal set; }
    /// <summary>Gets the extra width added to each space by justification.</summary>
    public double SpaceStretch { get; internal set; }
    /// <summary>Gets the font size in pixels.</summary>
    public double FontSize => Style.FontSize;
    /// <summary>Gets the text colour after the view's contrast correction.</summary>
    public CssColor Color { get; internal set; }

    internal override HtmlPosition Start => new(Node, SourceOffsets[0]);
    internal override HtmlPosition End => new(Node, SourceOffsets[^1]);
}

/// <summary>An atomic run: a picture, a field chip or a line break.</summary>
public sealed class HtmlAtomRun : HtmlRun
{
    internal HtmlAtomRun(HtmlElement element) => Element = element;

    /// <summary>Gets the element: img, br or a field span.</summary>
    public HtmlElement Element { get; }
    /// <summary>Gets the field caption text of a field chip, or null.</summary>
    public string? Caption { get; internal set; }
    /// <summary>Gets the shaped caption glyphs of a field chip.</summary>
    public ImmutableArray<PositionedGlyph> CaptionGlyphs { get; internal set; } = [];
    /// <summary>Gets the left padding inside a field chip.</summary>
    public double PaddingLeft { get; internal set; }
    /// <summary>Gets the chip text colour.</summary>
    public CssColor Color { get; internal set; }
    /// <summary>Gets whether a field chip names a field missing from the consumer's field list.</summary>
    public bool IsInvalidField { get; internal set; }
    /// <summary>Gets the decoded picture bytes for an embedded picture, or null.</summary>
    public byte[]? ImageData { get; internal set; }

    internal override HtmlPosition Start => HtmlPosition.Before(Element);
    internal override HtmlPosition End => Element.Name == "br" ? HtmlPosition.Before(Element) : HtmlPosition.After(Element);
}

/// <summary>The result of laying out a fragment.</summary>
public sealed class HtmlLayout
{
    internal HtmlLayout(HtmlBlockBox root, List<HtmlLine> lines, double width)
    {
        Root = root;
        Lines = lines;
        Width = width;
    }

    /// <summary>Gets the root box (the body).</summary>
    public HtmlBlockBox Root { get; }
    /// <summary>Gets every line in document order.</summary>
    public IReadOnlyList<HtmlLine> Lines { get; }
    /// <summary>Gets the width the fragment was laid out in.</summary>
    public double Width { get; }
    /// <summary>Gets the total height.</summary>
    public double Height => Root.Bounds.Bottom;
    /// <summary>Gets the widest extent of the content (wide tables and pictures can exceed <see cref="Width"/>).</summary>
    public double ExtentWidth => Math.Max(Width, Root.Descendants().Select(b => b.Bounds.Right).DefaultIfEmpty(0).Max());

    /// <summary>Finds the caret position nearest to a point.</summary>
    /// <param name="x">The x coordinate.</param>
    /// <param name="y">The y coordinate.</param>
    /// <returns>The position, or null for an empty layout.</returns>
    public HtmlPosition? HitTest(double x, double y)
    {
        HtmlLine? best = null;
        double bestScore = double.MaxValue;
        foreach (var line in Lines)
        {
            var b = line.Bounds;
            double dy = y < b.Y ? b.Y - y : y >= b.Bottom ? y - b.Bottom + 0.01 : 0;
            double dx = x < b.X ? b.X - x : x > b.Right ? x - b.Right : 0;
            double score = dy * 10000 + dx;
            if (score < bestScore)
            {
                bestScore = score;
                best = line;
            }
        }
        return best is null ? null : HitLine(best, x);
    }

    private static HtmlPosition? HitLine(HtmlLine line, double x)
    {
        if (line.Runs.Count == 0) return line.EmptyPosition;
        HtmlRun? run = null;
        foreach (var r in line.Runs)
        {
            if (x < r.X + r.Width || r == line.Runs[^1])
            {
                run = r;
                break;
            }
        }
        run ??= line.Runs[^1];
        if (x < run.X) return run.Start;
        switch (run)
        {
            case HtmlTextRun t:
            {
                double rel = x - t.X;
                int best = 0;
                double bestD = double.MaxValue;
                for (int i = 0; i < t.CaretOffsets.Count; i++)
                {
                    double d = Math.Abs(t.CaretOffsets[i] - rel);
                    if (d < bestD) { bestD = d; best = i; }
                }
                return new HtmlPosition(t.Node, t.SourceOffsets[best]);
            }
            case HtmlAtomRun a:
                if (a.Element.Name == "br") return a.Start;
                return x < a.X + a.Width / 2 ? a.Start : a.End;
        }
        return null;
    }

    /// <summary>Returns the caret rectangle for a position, or null when the position is not visible.</summary>
    /// <param name="position">The position.</param>
    /// <returns>A zero-width rectangle at the caret.</returns>
    public HtmlRect? CaretRect(HtmlPosition position)
    {
        HtmlRect? fallback = null;
        foreach (var line in Lines)
        {
            if (line.Runs.Count == 0)
            {
                if (line.EmptyPosition is { } ep && ep.Node == position.Node && (ep.Offset == position.Offset || position.Node is HtmlElement { Children.Count: 0 }))
                    return new HtmlRect(line.Bounds.X + (line.Runs.Count == 0 ? AlignOffset(line) : 0), line.Bounds.Y, 0, line.Bounds.Height);
                continue;
            }
            foreach (var run in line.Runs)
            {
                if (run is HtmlTextRun t && t.Node == position.Node)
                {
                    int first = t.SourceOffsets[0], last = t.SourceOffsets[^1];
                    if (position.Offset < first || position.Offset > last) continue;
                    int idx = 0;
                    for (int i = 0; i < t.SourceOffsets.Count; i++)
                        if (t.SourceOffsets[i] <= position.Offset) idx = i;
                    var rect = new HtmlRect(t.X + t.CaretOffsets[idx], line.Bounds.Y, 0, line.Bounds.Height);
                    // Prefer the start of the next line over the end of this one only when this is the run's end at a soft wrap.
                    if (position.Offset == last && run == line.Runs[^1] && fallback is null)
                    {
                        fallback = rect;
                        continue;
                    }
                    return rect;
                }
                if (run is HtmlAtomRun a && position.Node == a.Element.Parent)
                {
                    int index = a.Element.Index;
                    if (position.Offset == index) return new HtmlRect(a.X, line.Bounds.Y, 0, line.Bounds.Height);
                    if (position.Offset == index + 1 && a.Element.Name != "br") return new HtmlRect(a.X + a.Width, line.Bounds.Y, 0, line.Bounds.Height);
                }
            }
        }
        return fallback;
    }

    private static double AlignOffset(HtmlLine line) => line.Block.Style.TextAlign switch
    {
        CssTextAlign.Center => line.Bounds.Width / 2,
        CssTextAlign.Right => line.Bounds.Width,
        _ => 0
    };

    /// <summary>Returns rectangles that cover the content between two positions, one per line piece.</summary>
    /// <param name="start">The start position.</param>
    /// <param name="end">The end position.</param>
    /// <returns>The rectangles, in document order.</returns>
    public IReadOnlyList<HtmlRect> SelectionRects(HtmlPosition start, HtmlPosition end)
    {
        if (HtmlPosition.Compare(start, end) > 0) (start, end) = (end, start);
        var rects = new List<HtmlRect>();
        foreach (var line in Lines)
        {
            double left = double.MaxValue, right = double.MinValue;
            foreach (var run in line.Runs)
            {
                if (run is HtmlTextRun t)
                {
                    for (int i = 0; i + 1 < t.SourceOffsets.Count; i++)
                    {
                        var a = new HtmlPosition(t.Node, t.SourceOffsets[i]);
                        if (HtmlPosition.Compare(a, start) >= 0 && HtmlPosition.Compare(new HtmlPosition(t.Node, t.SourceOffsets[i + 1]), end) <= 0)
                        {
                            left = Math.Min(left, t.X + t.CaretOffsets[i]);
                            right = Math.Max(right, t.X + t.CaretOffsets[i + 1]);
                        }
                    }
                }
                else if (run is HtmlAtomRun at && at.Element.Name != "br" &&
                         HtmlPosition.Compare(at.Start, start) >= 0 && HtmlPosition.Compare(at.End, end) <= 0)
                {
                    left = Math.Min(left, at.X);
                    right = Math.Max(right, at.X + at.Width);
                }
            }
            if (right > left)
                rects.Add(new HtmlRect(left, line.Bounds.Y, right - left, line.Bounds.Height));
        }
        return rects;
    }

    /// <summary>Finds the atomic run of an element (a picture or field chip).</summary>
    /// <param name="element">The element.</param>
    /// <returns>The run, or null when it is not laid out.</returns>
    public HtmlAtomRun? FindAtom(HtmlElement element) =>
        Lines.SelectMany(l => l.Runs).OfType<HtmlAtomRun>().FirstOrDefault(r => r.Element == element);

    /// <summary>Finds the box of an element.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The box, or null.</returns>
    public HtmlBlockBox? FindBox(HtmlElement element) => Root.Descendants().FirstOrDefault(b => b.Element == element);

    /// <summary>Gets the line that holds a caret position.</summary>
    /// <param name="position">The position.</param>
    /// <returns>The line index, or -1.</returns>
    public int LineOf(HtmlPosition position)
    {
        var rect = CaretRect(position);
        if (rect is null) return -1;
        for (int i = 0; i < Lines.Count; i++)
            if (Lines[i].Bounds.Y <= rect.Value.Y + 0.01 && Lines[i].Bounds.Bottom >= rect.Value.Bottom - 0.01 &&
                rect.Value.X >= Lines[i].Bounds.X - 0.01 && rect.Value.X <= Lines[i].Bounds.Right + 0.01)
                return i;
        return -1;
    }
}
