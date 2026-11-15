using Em.Controls.Html.Css;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Editing;

/// <summary>Tree surgery used by the editing session: boundaries, splits, leaves and clean-up.</summary>
internal static class HtmlTree
{
    /// <summary>The name of temporary marker elements; clean-up never removes them.</summary>
    public const string MarkName = "mg-mark";

    public static bool IsAtom(HtmlNode n) => n is HtmlElement e && (e.Name is "img" or "br" or "hr" || e.IsField);

    public static bool IsTextBlock(HtmlElement e) => HtmlTags.IsTextBlock(e.Name) || e.Name == "body";

    public static bool IsStructural(HtmlElement e) => e.Name is "table" or "thead" or "tbody" or "tfoot" or "tr" or "ul" or "ol" or "body";

    /// <summary>Gets the nearest text block (paragraph-like element) containing a node, or the root.</summary>
    public static HtmlElement Block(HtmlNode node)
    {
        var e = node as HtmlElement ?? node.Parent!;
        for (var p = e; p is not null; p = p.Parent)
            if (IsTextBlock(p)) return p;
        return e;
    }

    public static HtmlElement Root(HtmlNode node)
    {
        var n = node as HtmlElement ?? node.Parent!;
        while (n.Parent is not null) n = n.Parent;
        return n;
    }

    public static HtmlElement? Ancestor(HtmlNode node, Func<HtmlElement, bool> match)
    {
        for (var p = node as HtmlElement ?? node.Parent; p is not null; p = p.Parent)
            if (match(p)) return p;
        return null;
    }

    /// <summary>Moves a position out of atoms (a field's caption text is not editable).</summary>
    public static HtmlPosition Normalize(HtmlPosition p)
    {
        for (var a = p.Node is HtmlElement pe ? pe : p.Node.Parent; a is not null; a = a.Parent)
            if (a.IsField && a.Parent is not null)
                return HtmlPosition.After(a);
        if (p.Node is HtmlText t) return new HtmlPosition(t, Math.Clamp(p.Offset, 0, t.Text.Length));
        var el = (HtmlElement)p.Node;
        return new HtmlPosition(el, Math.Clamp(p.Offset, 0, el.Children.Count));
    }

    /// <summary>Converts a position to a boundary between children: splits a text node when needed.</summary>
    public static (HtmlElement Parent, int Index) Boundary(HtmlPosition p)
    {
        p = Normalize(p);
        if (p.Node is HtmlElement e) return (e, p.Offset);
        var t = (HtmlText)p.Node;
        var parent = t.Parent!;
        int index = t.Index;
        if (p.Offset == 0) return (parent, index);
        if (p.Offset >= t.Text.Length) return (parent, index + 1);
        var right = new HtmlText(t.Text[p.Offset..]);
        t.Text = t.Text[..p.Offset];
        parent.Insert(index + 1, right);
        return (parent, index + 1);
    }

    /// <summary>Splits elements from a boundary up to (excluding) an ancestor, returning the boundary inside it.</summary>
    public static int SplitUpTo((HtmlElement Parent, int Index) boundary, HtmlElement ancestor)
    {
        var (parent, index) = boundary;
        while (parent != ancestor)
        {
            var grand = parent.Parent ?? throw new InvalidOperationException("The boundary is not inside the ancestor.");
            int at = parent.Index;
            if (index == 0)
            {
                index = at;
            }
            else if (index >= parent.Children.Count)
            {
                index = at + 1;
            }
            else
            {
                var right = parent.CloneShallow(false);
                // An id must stay unique: the copy loses it.
                right.RemoveAttribute("id");
                foreach (var c in parent.Children.Skip(index).ToArray())
                    right.Append(c);
                grand.Insert(at + 1, right);
                index = at + 1;
            }
            parent = grand;
        }
        return index;
    }

    /// <summary>Returns the leaves (text nodes and atoms) between two boundaries in document order, splitting text at
    /// the edges. Field captions are not leaves: the field element is.</summary>
    public static List<HtmlNode> Leaves(HtmlPosition start, HtmlPosition end)
    {
        if (HtmlPosition.Compare(start, end) > 0) (start, end) = (end, start);
        // Split the end first so the start boundary stays valid.
        var eb = Boundary(end);
        var endMark = new HtmlText(string.Empty);
        eb.Parent.Insert(eb.Index, endMark);
        var sb = Boundary(start);
        var startMark = new HtmlText(string.Empty);
        sb.Parent.Insert(sb.Index, startMark);
        var result = new List<HtmlNode>();
        bool inside = false;
        foreach (var n in DocumentOrder(Root(startMark)))
        {
            if (n == startMark) { inside = true; continue; }
            if (n == endMark) break;
            if (!inside) continue;
            if (n is HtmlText t && t.Text.Length > 0 && !InsideField(t)) result.Add(t);
            else if (n is HtmlElement e && IsAtom(e) && !InsideField(e.Parent)) result.Add(e);
        }
        startMark.Remove();
        endMark.Remove();
        return result;
    }

    private static bool InsideField(HtmlNode? n)
    {
        for (var p = n as HtmlElement ?? n?.Parent; p is not null; p = p.Parent)
            if (p.IsField) return true;
        return false;
    }

    /// <summary>Climbs from each leaf to the highest inline ancestor whose leaves are all selected, so a wrapper covers
    /// whole formatted runs (for example <c>&lt;i&gt;a&lt;b&gt;b&lt;/b&gt;&lt;/i&gt;</c> instead of two italic runs).</summary>
    public static List<HtmlNode> WrapTargets(List<HtmlNode> leaves)
    {
        var set = new HashSet<HtmlNode>(leaves);
        var result = new List<HtmlNode>();
        foreach (var leaf in leaves)
        {
            HtmlNode node = leaf;
            while (node.Parent is { } p && !HtmlTags.IsBlock(p.Name) && p.Name != "body" && !p.IsField &&
                   p.Descendants().Where(d => d is HtmlText { Text.Length: > 0 } || d is HtmlElement de && IsAtom(de)).All(set.Contains))
                node = p;
            if (!result.Contains(node) && !result.Any(r => r is HtmlElement re && node.Ancestors().Contains(re))) result.Add(node);
        }
        return result;
    }

    public static IEnumerable<HtmlNode> DocumentOrder(HtmlElement root) => root.Descendants();

    /// <summary>Deletes everything between two positions. Blocks on both sides are merged when <paramref name="merge"/>
    /// is set and neither side is a table cell. Returns the caret position after the deletion.</summary>
    public static HtmlPosition DeleteRange(HtmlPosition start, HtmlPosition end, bool merge = true)
    {
        if (HtmlPosition.Compare(start, end) > 0) (start, end) = (end, start);
        start = Normalize(start);
        end = Normalize(end);
        if (start.Node is HtmlText st && st == end.Node)
        {
            st.Text = st.Text[..start.Offset] + st.Text[end.Offset..];
            return start;
        }
        var root = Root(start.Node);
        var endB = Boundary(end);
        var endMark = new HtmlText(string.Empty);
        endB.Parent.Insert(endB.Index, endMark);
        var startB = Boundary(start);
        var startMark = new HtmlText(string.Empty);
        startB.Parent.Insert(startB.Index, startMark);

        var startBlock = Block(startMark);
        var endBlock = Block(endMark);
        var startCell = Ancestor(startMark, e => e.Name is "td" or "th");
        var endCell = Ancestor(endMark, e => e.Name is "td" or "th");

        // Collect nodes strictly between the marks that are not ancestors of either mark.
        var startAnc = new HashSet<HtmlNode>(startMark.Ancestors());
        var endAnc = new HashSet<HtmlNode>(endMark.Ancestors());
        bool inside = false;
        var remove = new List<HtmlNode>();
        foreach (var n in root.Descendants())
        {
            if (n == startMark) { inside = true; continue; }
            if (n == endMark) break;
            if (!inside) continue;
            if (startAnc.Contains(n) || endAnc.Contains(n)) continue;
            if (remove.Any(r => r is HtmlElement re && n.Ancestors().Contains(re))) continue;
            // Never remove table structure partially selected: keep cells, clear their content.
            if (n is HtmlElement { Name: "td" or "th" or "tr" or "tbody" or "thead" or "tfoot" } && startCell != endCell)
            {
                continue;
            }
            remove.Add(n);
        }
        foreach (var n in remove)
        {
            if (n is HtmlElement { Name: "table" } && (startCell is not null && startCell.Ancestors().Contains(n) || endCell is not null && endCell.Ancestors().Contains(n)))
                continue;
            n.Remove();
        }

        if (merge && startBlock != endBlock && startCell == endCell && startBlock.Name != "body" && endBlock.Name != "body" &&
            startBlock.Parent is not null && endBlock.Parent is not null && !endBlock.Ancestors().Contains(startBlock) && !startBlock.Ancestors().Contains(endBlock))
        {
            // Move what follows the end mark into the start block, after the start mark.
            int at = startMark.Index + 1;
            var tail = TailFrom(endMark, endBlock);
            var into = startMark.Parent!;
            foreach (var n in tail) into.Insert(at++, n);
            RemoveEmptyAncestors(endBlock);
        }
        var caretParent = startMark.Parent!;
        int caretIndex = startMark.Index;
        startMark.Remove();
        endMark.Remove();
        CleanEmptyInline(caretParent);
        caretIndex = Math.Min(caretIndex, caretParent.Children.Count);
        return Snap(new HtmlPosition(caretParent, caretIndex));
    }

    /// <summary>Takes the nodes after a mark up to the end of its block, flattening the inline path.</summary>
    private static List<HtmlNode> TailFrom(HtmlNode mark, HtmlElement block)
    {
        var result = new List<HtmlNode>();
        int idx = SplitUpTo((mark.Parent!, mark.Index + 1), block);
        foreach (var c in block.Children.Skip(idx).ToArray())
        {
            c.Remove();
            result.Add(c);
        }
        return result;
    }

    public static void RemoveEmptyAncestors(HtmlElement element)
    {
        var e = element;
        while (e.Parent is not null && e.Name != "body" && !e.Descendants().Any(n => n is HtmlText t && t.Text.Length > 0 || n is HtmlElement x && IsAtom(x) || n is HtmlElement { Name: "td" or "th" }))
        {
            var p = e.Parent;
            e.Remove();
            if (p.Name is "body" or "td" or "th" or "li" or "blockquote") break;
            e = p;
        }
    }

    /// <summary>Removes empty inline formatting elements and merges adjacent text nodes under an element.</summary>
    public static void CleanEmptyInline(HtmlElement element)
    {
        foreach (var e in element.Elements().Reverse().ToList())
        {
            if (e.Parent is null) continue;
            if (!HtmlTags.IsBlock(e.Name) && !IsAtom(e) && e.Name != MarkName && e.Children.Count == 0)
                e.Remove();
        }
        MergeText(element);
    }

    public static void MergeText(HtmlElement element)
    {
        for (int i = element.Children.Count - 1; i > 0; i--)
        {
            if (element.Children[i] is HtmlText b && element.Children[i - 1] is HtmlText a)
            {
                a.Text += b.Text;
                b.Remove();
            }
        }
        foreach (var c in element.Children.OfType<HtmlElement>().ToList()) MergeText(c);
    }

    /// <summary>Moves an element position next to a text node into that text node.</summary>
    public static HtmlPosition Snap(HtmlPosition p)
    {
        p = Normalize(p);
        if (p.Node is not HtmlElement e) return p;
        if (p.Offset > 0 && e.Children[p.Offset - 1] is HtmlText before) return new HtmlPosition(before, before.Text.Length);
        if (p.Offset < e.Children.Count && e.Children[p.Offset] is HtmlText after) return new HtmlPosition(after, 0);
        return p;
    }

    /// <summary>Merges adjacent sibling elements with the same name and attributes (for example two bold runs).</summary>
    public static void MergeSiblings(HtmlElement parent)
    {
        for (int i = parent.Children.Count - 1; i > 0; i--)
        {
            if (parent.Children[i] is HtmlElement b && parent.Children[i - 1] is HtmlElement a && Mergeable(a, b))
            {
                foreach (var c in b.Children.ToArray()) a.Append(c);
                b.Remove();
            }
        }
        foreach (var c in parent.Children.OfType<HtmlElement>().ToList()) MergeSiblings(c);
        MergeText(parent);
    }

    private static bool Mergeable(HtmlElement a, HtmlElement b) =>
        a.Name == b.Name && !HtmlTags.IsBlock(a.Name) && !IsAtom(a) && a.Name != MarkName &&
        a.Attributes.Count == b.Attributes.Count && a.Attributes.All(x => b.GetAttribute(x.Name) == x.Value);

    /// <summary>Isolates a leaf inside an inline ancestor: the ancestor is split so a copy wraps only the leaf.</summary>
    public static HtmlElement Isolate(HtmlNode leaf, HtmlElement ancestor)
    {
        var grand = ancestor.Parent!;
        // split after the leaf, then before it
        int after = SplitUpTo((leaf.Parent!, leaf.Index + 1), grand);
        int before = SplitUpTo((leaf.Parent!, leaf.Index), grand);
        _ = after;
        // The element now at 'before' in grand is the copy of ancestor containing exactly the leaf's path.
        return (HtmlElement)grand.Children[before];
    }

    /// <summary>Path of a position for undo snapshots: child indices from the root, then the offset.</summary>
    public static int[] PathOf(HtmlPosition p)
    {
        var list = new List<int> { p.Offset };
        for (var n = p.Node; n.Parent is not null; n = n.Parent) list.Add(n.Index);
        list.Reverse();
        return [.. list];
    }

    public static HtmlPosition FromPath(HtmlElement root, int[] path)
    {
        HtmlNode node = root;
        for (int i = 0; i < path.Length - 1; i++)
        {
            if (node is not HtmlElement e || path[i] < 0 || path[i] >= e.Children.Count)
                return new HtmlPosition(root, root.Children.Count);
            node = e.Children[path[i]];
        }
        return Normalize(new HtmlPosition(node, path[^1]));
    }

    public static bool HasStyle(HtmlElement e, string property) => CssDeclarations.Get(e.GetAttribute("style"), property) is not null;

    public static void SetStyle(HtmlElement e, string property, string? value) => e.SetAttribute("style", CssDeclarations.Set(e.GetAttribute("style"), property, value));
}
