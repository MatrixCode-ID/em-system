using System.Text;

namespace Em.Controls.Html.Model;

/// <summary>A node of the HTML element tree edited by the HTML editor: an element or a run of text.</summary>
public abstract class HtmlNode
{
    /// <summary>Gets the element that contains this node, or null for a detached node or the fragment root.</summary>
    public HtmlElement? Parent { get; internal set; }

    /// <summary>Gets the position of this node among its parent's children, or -1 when it has no parent.</summary>
    public int Index => Parent is null ? -1 : Parent.IndexOfChild(this);

    /// <summary>Gets the next sibling, or null when this is the last child.</summary>
    public HtmlNode? NextSibling
    {
        get
        {
            if (Parent is null) return null;
            int i = Index + 1;
            return i < Parent.Children.Count ? Parent.Children[i] : null;
        }
    }

    /// <summary>Gets the previous sibling, or null when this is the first child.</summary>
    public HtmlNode? PreviousSibling
    {
        get
        {
            if (Parent is null) return null;
            int i = Index - 1;
            return i >= 0 ? Parent.Children[i] : null;
        }
    }

    /// <summary>Creates a deep copy of the node that has no parent.</summary>
    /// <returns>The copy.</returns>
    public abstract HtmlNode Clone();

    /// <summary>Removes the node from its parent. Does nothing for a detached node.</summary>
    public void Remove() => Parent?.RemoveChild(this);

    /// <summary>Enumerates the ancestors of the node, nearest first.</summary>
    /// <returns>The ancestors.</returns>
    public IEnumerable<HtmlElement> Ancestors()
    {
        for (var p = Parent; p is not null; p = p.Parent)
            yield return p;
    }

    /// <summary>Gets the text this node contributes, with element boundaries ignored.</summary>
    public abstract string TextContent { get; }
}

/// <summary>A run of decoded text.</summary>
/// <param name="text">The text, already decoded from HTML character references.</param>
public sealed class HtmlText(string text) : HtmlNode
{
    /// <summary>Gets or sets the decoded text.</summary>
    public string Text { get; set; } = text ?? string.Empty;

    /// <inheritdoc/>
    public override HtmlNode Clone() => new HtmlText(Text);

    /// <inheritdoc/>
    public override string TextContent => Text;

    /// <inheritdoc/>
    public override string ToString() => Text;
}

/// <summary>An attribute of an element. Names are stored in lower case.</summary>
/// <param name="Name">The lower-case attribute name.</param>
/// <param name="Value">The decoded attribute value.</param>
public sealed record HtmlAttribute(string Name, string Value);

/// <summary>An element with an ordered attribute list and child nodes.</summary>
public sealed class HtmlElement : HtmlNode
{
    private readonly List<HtmlAttribute> _attributes = [];
    private readonly List<HtmlNode> _children = [];

    /// <summary>Creates an element.</summary>
    /// <param name="name">The tag name; it is stored in lower case.</param>
    public HtmlElement(string name) => Name = name.ToLowerInvariant();

    /// <summary>Gets the lower-case tag name.</summary>
    public string Name { get; private set; }

    /// <summary>Gets the attributes in source order.</summary>
    public IReadOnlyList<HtmlAttribute> Attributes => _attributes;

    /// <summary>Gets the child nodes in document order.</summary>
    public IReadOnlyList<HtmlNode> Children => _children;

    /// <summary>Gets whether the element is a void element (no children and no end tag), such as br, img and hr.</summary>
    public bool IsVoid => HtmlTags.IsVoid(Name);

    /// <summary>Gets whether the element is a report field: a span with a data-field attribute.</summary>
    public bool IsField => Name == "span" && GetAttribute("data-field") is not null;

    /// <summary>Gets the value of the id attribute, or null.</summary>
    public string? Id => GetAttribute("id");

    /// <summary>Gets the class names from the class attribute.</summary>
    public IReadOnlyList<string> Classes =>
        GetAttribute("class") is { } c ? c.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) : [];

    /// <summary>Renames the element, keeping attributes and children.</summary>
    /// <param name="name">The new tag name.</param>
    public void Rename(string name) => Name = name.ToLowerInvariant();

    /// <summary>Returns the value of an attribute.</summary>
    /// <param name="name">The attribute name, compared without case.</param>
    /// <returns>The decoded value, or null when the attribute is absent.</returns>
    public string? GetAttribute(string name)
    {
        foreach (var a in _attributes)
            if (string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase))
                return a.Value;
        return null;
    }

    /// <summary>Sets an attribute, replacing an existing value in place or appending a new attribute.</summary>
    /// <param name="name">The attribute name.</param>
    /// <param name="value">The value; null removes the attribute.</param>
    public void SetAttribute(string name, string? value)
    {
        name = name.ToLowerInvariant();
        int i = _attributes.FindIndex(a => a.Name == name);
        if (value is null)
        {
            if (i >= 0) _attributes.RemoveAt(i);
            return;
        }
        if (i >= 0) _attributes[i] = new HtmlAttribute(name, value);
        else _attributes.Add(new HtmlAttribute(name, value));
    }

    /// <summary>Removes an attribute.</summary>
    /// <param name="name">The attribute name.</param>
    public void RemoveAttribute(string name) => SetAttribute(name, null);

    /// <summary>Checks whether the class attribute lists a class.</summary>
    /// <param name="className">The class name, compared with case.</param>
    /// <returns>True when the class is present.</returns>
    public bool HasClass(string className) => Classes.Contains(className, StringComparer.Ordinal);

    /// <summary>Appends a child, detaching it from any previous parent.</summary>
    /// <param name="node">The node to append.</param>
    /// <returns>The appended node.</returns>
    public T Append<T>(T node) where T : HtmlNode
    {
        Insert(_children.Count, node);
        return node;
    }

    /// <summary>Inserts a child at a position, detaching it from any previous parent.</summary>
    /// <param name="index">The position among the children.</param>
    /// <param name="node">The node to insert.</param>
    public void Insert(int index, HtmlNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (node == this || Ancestors().Contains(node as HtmlElement))
            throw new InvalidOperationException("A node cannot contain itself.");
        if (node.Parent is { } old)
        {
            int oldIndex = old._children.IndexOf(node);
            old._children.RemoveAt(oldIndex);
            if (old == this && oldIndex < index) index--;
        }
        _children.Insert(Math.Clamp(index, 0, _children.Count), node);
        node.Parent = this;
    }

    internal int IndexOfChild(HtmlNode node) => _children.IndexOf(node);

    /// <summary>Removes a child.</summary>
    /// <param name="node">The child to remove.</param>
    public void RemoveChild(HtmlNode node)
    {
        if (_children.Remove(node))
            node.Parent = null;
    }

    /// <summary>Removes all children.</summary>
    public void ClearChildren()
    {
        foreach (var c in _children) c.Parent = null;
        _children.Clear();
    }

    /// <summary>Replaces this element by its children in its parent.</summary>
    public void Unwrap()
    {
        if (Parent is not { } parent) return;
        int i = Index;
        foreach (var c in _children.ToArray())
            parent.Insert(i++, c);
        Remove();
    }

    /// <summary>Enumerates all descendants in document order.</summary>
    /// <returns>The descendants.</returns>
    public IEnumerable<HtmlNode> Descendants()
    {
        foreach (var c in _children.ToArray())
        {
            yield return c;
            if (c is HtmlElement e)
                foreach (var d in e.Descendants())
                    yield return d;
        }
    }

    /// <summary>Enumerates descendant elements in document order.</summary>
    /// <returns>The elements.</returns>
    public IEnumerable<HtmlElement> Elements() => Descendants().OfType<HtmlElement>();

    /// <inheritdoc/>
    public override HtmlNode Clone() => CloneShallow(true);

    /// <summary>Copies the element with its attributes, and optionally its children.</summary>
    /// <param name="deep">Whether the children are copied too.</param>
    /// <returns>The copy.</returns>
    public HtmlElement CloneShallow(bool deep)
    {
        var copy = new HtmlElement(Name);
        copy._attributes.AddRange(_attributes);
        if (deep)
            foreach (var c in _children)
                copy.Append(c.Clone());
        return copy;
    }

    /// <inheritdoc/>
    public override string TextContent
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var c in _children) sb.Append(c.TextContent);
            return sb.ToString();
        }
    }

    /// <inheritdoc/>
    public override string ToString() => $"<{Name}>";
}

/// <summary>An editable HTML fragment: the content of a body element.</summary>
public sealed class HtmlDocument
{
    /// <summary>Creates an empty fragment.</summary>
    public HtmlDocument() => Root = new HtmlElement("body");

    /// <summary>Creates a fragment around an existing body element.</summary>
    /// <param name="root">The root element; its tag name is not serialized.</param>
    public HtmlDocument(HtmlElement root) => Root = root;

    /// <summary>Gets the root element. Its children are the fragment content.</summary>
    public HtmlElement Root { get; }

    /// <summary>Creates a deep copy of the fragment.</summary>
    /// <returns>The copy.</returns>
    public HtmlDocument Clone() => new((HtmlElement)Root.Clone());

    /// <summary>Gets whether the fragment has no text, pictures, fields or tables.</summary>
    public bool IsEmpty => !Root.Descendants().Any(n =>
        n is HtmlText t && t.Text.Trim().Length > 0 || n is HtmlElement e && (e.Name is "img" or "table" or "hr" || e.IsField));
}
