using System.Text;

namespace Em.Controls.Html.Css;

/// <summary>One CSS declaration: a property, its value text and whether it is marked !important.</summary>
/// <param name="Property">The lower-case property name.</param>
/// <param name="Value">The value text, trimmed, without the !important flag.</param>
/// <param name="Important">Whether the declaration is marked !important.</param>
public sealed record CssDeclaration(string Property, string Value, bool Important = false)
{
    /// <inheritdoc/>
    public override string ToString() => Property + ":" + Value + (Important ? " !important" : string.Empty);
}

/// <summary>Parses and writes CSS declaration lists such as the content of a style attribute.</summary>
public static class CssDeclarations
{
    /// <summary>Parses a declaration list. Malformed declarations are skipped.</summary>
    /// <param name="text">The text, for example "color: red; margin-left: 40px".</param>
    /// <returns>The declarations in source order.</returns>
    public static List<CssDeclaration> Parse(string? text)
    {
        var result = new List<CssDeclaration>();
        if (string.IsNullOrWhiteSpace(text)) return result;
        foreach (var part in Split(StripComments(text), ';'))
        {
            int colon = part.IndexOf(':');
            if (colon <= 0) continue;
            string name = part[..colon].Trim().ToLowerInvariant();
            string value = part[(colon + 1)..].Trim();
            if (name.Length == 0 || value.Length == 0 || !IsIdent(name)) continue;
            bool important = false;
            int bang = value.LastIndexOf('!');
            if (bang >= 0 && value[(bang + 1)..].Trim().Equals("important", StringComparison.OrdinalIgnoreCase))
            {
                important = true;
                value = value[..bang].Trim();
            }
            if (value.Length == 0) continue;
            result.Add(new CssDeclaration(name, value, important));
        }
        return result;
    }

    /// <summary>Writes declarations in the canonical form used by the serializer: "name:value;name:value".</summary>
    /// <param name="declarations">The declarations.</param>
    /// <returns>The text, empty when there are no declarations.</returns>
    public static string Write(IEnumerable<CssDeclaration> declarations) =>
        string.Join(";", declarations.Select(d => d.ToString()));

    /// <summary>Returns the value of the last declaration of a property in a style attribute.</summary>
    /// <param name="style">The style attribute text.</param>
    /// <param name="property">The property name.</param>
    /// <returns>The value, or null when the property is not set.</returns>
    public static string? Get(string? style, string property) =>
        Parse(style).LastOrDefault(d => d.Property == property)?.Value;

    /// <summary>Sets or removes one property in a style attribute, keeping the other declarations in order.</summary>
    /// <param name="style">The style attribute text.</param>
    /// <param name="property">The property name.</param>
    /// <param name="value">The new value; null removes the property.</param>
    /// <returns>The new style text, or null when no declarations remain.</returns>
    public static string? Set(string? style, string property, string? value)
    {
        var list = Parse(style);
        int at = list.FindIndex(d => d.Property == property);
        list.RemoveAll(d => d.Property == property);
        if (value is not null)
        {
            var decl = new CssDeclaration(property, value);
            if (at >= 0 && at <= list.Count) list.Insert(at, decl);
            else list.Add(decl);
        }
        return list.Count == 0 ? null : Write(list);
    }

    internal static string StripComments(string text)
    {
        if (!text.Contains("/*", StringComparison.Ordinal)) return text;
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? text.Length : end + 1;
                sb.Append(' ');
                continue;
            }
            sb.Append(text[i]);
        }
        return sb.ToString();
    }

    internal static IEnumerable<string> Split(string text, char separator)
    {
        int depth = 0, start = 0;
        char quote = '\0';
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (quote != '\0')
            {
                if (c == '\\') { i++; continue; }
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '"' or '\'') quote = c;
            else if (c == '(') depth++;
            else if (c == ')') depth = Math.Max(0, depth - 1);
            else if (c == separator && depth == 0)
            {
                yield return text[start..i];
                start = i + 1;
            }
        }
        if (start < text.Length) yield return text[start..];
    }

    private static bool IsIdent(string s)
    {
        foreach (char c in s)
            if (!(char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'))
                return false;
        return true;
    }
}

/// <summary>The CSS properties the HTML editor understands (plan section 5.3).</summary>
public static class CssProperties
{
    private static readonly HashSet<string> Supported =
    [
        "font-family", "font-size", "font-weight", "font-style", "color", "background-color", "text-decoration",
        "text-decoration-line", "text-align", "text-indent", "line-height", "vertical-align", "white-space",
        "margin", "margin-top", "margin-right", "margin-bottom", "margin-left",
        "padding", "padding-top", "padding-right", "padding-bottom", "padding-left",
        "border", "border-top", "border-right", "border-bottom", "border-left",
        "border-width", "border-style", "border-color",
        "border-top-width", "border-right-width", "border-bottom-width", "border-left-width",
        "border-top-style", "border-right-style", "border-bottom-style", "border-left-style",
        "border-top-color", "border-right-color", "border-bottom-color", "border-left-color",
        "border-radius", "width", "min-width", "max-width", "height",
        "border-collapse", "border-spacing", "table-layout",
        "list-style-type", "list-style-position", "list-style", "display",
        "page-break-before", "page-break-after", "page-break-inside", "break-before", "break-after", "break-inside",
    ];

    /// <summary>Gets the supported property names.</summary>
    public static IReadOnlyCollection<string> All => Supported;

    /// <summary>Checks whether the renderer understands a property.</summary>
    /// <param name="property">The lower-case property name.</param>
    /// <returns>True when the property is supported.</returns>
    public static bool IsSupported(string property) => Supported.Contains(property);

    /// <summary>Checks whether a value is safe to keep in an inline style: no url(), expression() or script URLs.</summary>
    /// <param name="value">The declaration value.</param>
    /// <returns>True when the value is safe.</returns>
    public static bool IsSafeValue(string value) =>
        value.IndexOf("url(", StringComparison.OrdinalIgnoreCase) < 0 &&
        value.IndexOf("expression", StringComparison.OrdinalIgnoreCase) < 0 &&
        value.IndexOf("javascript:", StringComparison.OrdinalIgnoreCase) < 0 &&
        value.IndexOf('<') < 0 && value.IndexOf('\\') < 0;
}
