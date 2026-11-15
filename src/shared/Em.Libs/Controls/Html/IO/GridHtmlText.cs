using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
namespace Em.Controls.Html.IO;

/// <summary>Converts the text of grid columns whose text format is HTML. Text without tags counts as plain text.
/// Plain-text results are cached per string instance, so data providers can call <see cref="ToPlainText"/> for every
/// row when they sort, filter or search HTML columns.</summary>
public static partial class GridHtmlText
{
    private static readonly ConditionalWeakTable<string, string> PlainCache = new();

    /// <summary>Checks whether text contains an HTML tag; text without tags is treated as plain text.</summary>
    /// <param name="text">The text.</param>
    /// <returns>True when the text contains an opening or closing tag, a comment or a character reference.</returns>
    public static bool IsMarkup(string? text) => !string.IsNullOrEmpty(text) && Markup().IsMatch(text);

    /// <summary>Returns the plain text of an HTML fragment, or the text itself when it has no markup.</summary>
    /// <param name="text">The fragment.</param>
    /// <returns>The plain text.</returns>
    public static string ToPlainText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;
        if (!IsMarkup(text))
            return text;
        return PlainCache.GetValue(text, static html => HtmlPlainText.ToPlainText(html));
    }

    /// <summary>Returns an HTML fragment for the text: the text itself when it has markup, otherwise the text as
    /// paragraphs with its line breaks.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The fragment.</returns>
    public static string ToHtml(string? text) =>
        string.IsNullOrEmpty(text) ? string.Empty : IsMarkup(text) ? text : HtmlPlainText.FromPlainText(text);

    [GeneratedRegex(@"<(?:/?[A-Za-z][A-Za-z0-9]*(?:\s[^<>]*)?/?>|!--)|&(?:#\d+|#x[0-9A-Fa-f]+|[A-Za-z][A-Za-z0-9]+);", RegexOptions.CultureInvariant)]
    private static partial Regex Markup();
}
