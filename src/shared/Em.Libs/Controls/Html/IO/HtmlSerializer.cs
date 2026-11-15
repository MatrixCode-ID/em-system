using System.Text;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.IO;

/// <summary>Writes the element tree as a canonical HTML fragment: lower-case tags, double-quoted attributes in their
/// stored order, escaped text, and no added whitespace, so that serializing a parsed fragment again gives the same text.</summary>
public static class HtmlSerializer
{
    /// <summary>Serializes the content of a fragment (the root element itself is not written).</summary>
    /// <param name="document">The fragment.</param>
    /// <returns>The HTML text.</returns>
    public static string Serialize(HtmlDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return SerializeChildren(document.Root);
    }

    /// <summary>Serializes the children of an element.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The HTML text.</returns>
    public static string SerializeChildren(HtmlElement element)
    {
        var sb = new StringBuilder();
        foreach (var c in element.Children) Write(sb, c);
        return sb.ToString();
    }

    /// <summary>Serializes one node with its descendants.</summary>
    /// <param name="node">The node.</param>
    /// <returns>The HTML text.</returns>
    public static string Serialize(HtmlNode node)
    {
        var sb = new StringBuilder();
        Write(sb, node);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, HtmlNode node)
    {
        if (node is HtmlText t)
        {
            EscapeText(sb, t.Text);
            return;
        }
        var e = (HtmlElement)node;
        sb.Append('<').Append(e.Name);
        foreach (var a in e.Attributes)
        {
            sb.Append(' ').Append(a.Name).Append("=\"");
            EscapeAttribute(sb, a.Value);
            sb.Append('"');
        }
        sb.Append('>');
        if (e.IsVoid) return;
        foreach (var c in e.Children) Write(sb, c);
        sb.Append("</").Append(e.Name).Append('>');
    }

    /// <summary>Escapes text content: ampersand, angle brackets and no-break spaces.</summary>
    /// <param name="sb">The output.</param>
    /// <param name="text">The text.</param>
    internal static void EscapeText(StringBuilder sb, string text)
    {
        foreach (char c in text)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case ' ': sb.Append("&nbsp;"); break;
                default: sb.Append(c); break;
            }
        }
    }

    private static void EscapeAttribute(StringBuilder sb, string text)
    {
        foreach (char c in text)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '"': sb.Append("&quot;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case ' ': sb.Append("&nbsp;"); break;
                default: sb.Append(c); break;
            }
        }
    }

    /// <summary>Encodes text for safe use as HTML content.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The encoded text.</returns>
    public static string Encode(string? text)
    {
        var sb = new StringBuilder();
        EscapeText(sb, text ?? string.Empty);
        return sb.ToString().Replace("\"", "&quot;", StringComparison.Ordinal);
    }
}
