namespace Em.Controls.Html.Model;

/// <summary>A caret position in the element tree: a character offset inside a text node, or a child index inside an
/// element (the position before that child).</summary>
/// <param name="Node">The text node or element.</param>
/// <param name="Offset">The character offset for a text node, or the child index for an element.</param>
public readonly record struct HtmlPosition(HtmlNode Node, int Offset) : IComparable<HtmlPosition>
{
    /// <summary>Creates the position before a node.</summary>
    /// <param name="node">The node; it must have a parent.</param>
    /// <returns>The position.</returns>
    public static HtmlPosition Before(HtmlNode node) => new(node.Parent ?? throw new InvalidOperationException("The node has no parent."), node.Index);

    /// <summary>Creates the position after a node.</summary>
    /// <param name="node">The node; it must have a parent.</param>
    /// <returns>The position.</returns>
    public static HtmlPosition After(HtmlNode node) => new(node.Parent ?? throw new InvalidOperationException("The node has no parent."), node.Index + 1);

    /// <summary>Gets whether the node is still attached to the given root.</summary>
    /// <param name="root">The fragment root.</param>
    /// <returns>True when the position is inside the root and its offset is in range.</returns>
    public bool IsValidIn(HtmlElement root)
    {
        if (Node != root && !Node.Ancestors().Contains(root)) return false;
        return Node switch
        {
            HtmlText t => Offset >= 0 && Offset <= t.Text.Length,
            HtmlElement e => Offset >= 0 && Offset <= e.Children.Count,
            _ => false
        };
    }

    /// <summary>Compares two positions in document order.</summary>
    /// <param name="other">The other position.</param>
    /// <returns>Negative when this position comes first, zero when equal, positive otherwise.</returns>
    public int CompareTo(HtmlPosition other) => Compare(this, other);

    /// <summary>Compares two positions of the same tree in document order.</summary>
    /// <param name="a">The first position.</param>
    /// <param name="b">The second position.</param>
    /// <returns>Negative when a comes first, zero when equal, positive otherwise.</returns>
    public static int Compare(HtmlPosition a, HtmlPosition b)
    {
        if (a.Node == b.Node) return a.Offset.CompareTo(b.Offset);
        var pa = Path(a);
        var pb = Path(b);
        int n = Math.Min(pa.Count, pb.Count);
        for (int i = 0; i < n; i++)
        {
            int c = pa[i].CompareTo(pb[i]);
            if (c != 0) return c;
        }
        return pa.Count.CompareTo(pb.Count) switch
        {
            // One path is a prefix of the other. A position at an element offset k sorts against a deeper position
            // inside child k: the deeper one comes after (it is inside that child).
            < 0 => -1,
            > 0 => 1,
            _ => 0
        };
    }

    // The path of a position: the child indices from the root, then the offset scaled so positions inside a child sort
    // between "before the child" and "after the child".
    private static List<double> Path(HtmlPosition p)
    {
        var list = new List<double>();
        var node = p.Node;
        if (node is HtmlText)
        {
            list.Add(p.Offset);
        }
        else
        {
            list.Add(p.Offset - 0.5);
        }
        for (var n = node; n.Parent is not null; n = n.Parent)
            list.Add(n.Index);
        list.Reverse();
        // For an element position, the last entry is offset - 0.5 so that "before child k" (k - 0.5) sorts before
        // any position inside child k (k, ...).
        return list;
    }
}
