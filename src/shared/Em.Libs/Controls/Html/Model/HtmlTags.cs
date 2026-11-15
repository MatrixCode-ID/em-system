namespace Em.Controls.Html.Model;

/// <summary>Tag classification of the HTML subset the editor supports.</summary>
public static class HtmlTags
{
    private static readonly HashSet<string> Void = ["br", "img", "hr", "area", "base", "col", "embed", "input", "link", "meta", "source", "track", "wbr"];

    private static readonly HashSet<string> BlockSet =
        ["p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "ul", "ol", "li", "blockquote", "hr", "table", "thead", "tbody", "tfoot", "tr", "th", "td", "caption"];

    private static readonly HashSet<string> InlineSet = ["span", "b", "strong", "i", "em", "u", "s", "strike", "del", "sub", "sup", "a", "img", "code", "br"];

    /// <summary>Gets the block elements of the subset.</summary>
    public static IReadOnlyCollection<string> Blocks => BlockSet;

    /// <summary>Gets the inline elements of the subset.</summary>
    public static IReadOnlyCollection<string> Inlines => InlineSet;

    /// <summary>Checks whether a tag is a void element.</summary>
    /// <param name="name">The lower-case tag name.</param>
    /// <returns>True for void elements.</returns>
    public static bool IsVoid(string name) => Void.Contains(name);

    /// <summary>Checks whether a tag is a block element of the subset.</summary>
    /// <param name="name">The lower-case tag name.</param>
    /// <returns>True for block elements.</returns>
    public static bool IsBlock(string name) => BlockSet.Contains(name);

    /// <summary>Checks whether a tag is part of the supported subset.</summary>
    /// <param name="name">The lower-case tag name.</param>
    /// <returns>True for supported block and inline elements.</returns>
    public static bool IsSupported(string name) => BlockSet.Contains(name) || InlineSet.Contains(name);

    /// <summary>Checks whether a tag holds editable text directly (paragraph-like): p, div, headings, li, td, th, caption, blockquote.</summary>
    /// <param name="name">The lower-case tag name.</param>
    /// <returns>True for text blocks.</returns>
    public static bool IsTextBlock(string name) =>
        name is "p" or "div" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" or "li" or "td" or "th" or "caption" or "blockquote";

    /// <summary>Checks whether a tag is a heading.</summary>
    /// <param name="name">The lower-case tag name.</param>
    /// <returns>True for h1 to h6.</returns>
    public static bool IsHeading(string name) => name.Length == 2 && name[0] == 'h' && name[1] is >= '1' and <= '6';
}
