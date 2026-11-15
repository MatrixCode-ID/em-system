using System.Globalization;
using System.Text;
using Em.Controls.Html.Model;

namespace Em.Controls.Html.Css;

/// <summary>The colour scheme a stylesheet is evaluated for.</summary>
public enum CssColorScheme
{
    /// <summary>Light theme.</summary>
    Light,
    /// <summary>Dark theme.</summary>
    Dark,
}

/// <summary>A specificity triple: id selectors, class/attribute/pseudo-class selectors, type selectors.</summary>
/// <param name="Ids">The number of id selectors.</param>
/// <param name="Classes">The number of class, attribute and pseudo-class selectors.</param>
/// <param name="Types">The number of type selectors.</param>
public readonly record struct CssSpecificity(int Ids, int Classes, int Types) : IComparable<CssSpecificity>
{
    /// <inheritdoc/>
    public int CompareTo(CssSpecificity other) =>
        Ids != other.Ids ? Ids.CompareTo(other.Ids) : Classes != other.Classes ? Classes.CompareTo(other.Classes) : Types.CompareTo(other.Types);
}

/// <summary>One complex selector of the supported set: type, class, id, attribute presence or equality,
/// :first-child, :last-child and :nth-child, joined by descendant or child combinators.</summary>
public sealed class CssSelector
{
    private readonly List<(Compound Part, char Combinator)> _parts; // combinator before this part: ' ', '>' or '\0' for the first

    private CssSelector(List<(Compound, char)> parts, string text)
    {
        _parts = parts;
        Text = text;
        int ids = 0, classes = 0, types = 0;
        foreach (var (p, _) in parts)
        {
            ids += p.Id is null ? 0 : 1;
            classes += p.Classes.Count + p.Attributes.Count + p.Pseudo.Count;
            types += p.Type is null ? 0 : 1;
        }
        Specificity = new CssSpecificity(ids, classes, types);
    }

    /// <summary>Gets the selector text as written.</summary>
    public string Text { get; }

    /// <summary>Gets the specificity.</summary>
    public CssSpecificity Specificity { get; }

    /// <summary>Gets the type selector and class of a selector that is a single compound with exactly one class and no
    /// other conditions (for example ".note" or "td.num"), used to list class styles; otherwise null.</summary>
    public (string? Element, string ClassName)? SimpleClass =>
        _parts.Count == 1 && _parts[0].Part is { Classes.Count: 1, Id: null, Attributes.Count: 0, Pseudo.Count: 0 } p
            ? (p.Type, p.Classes[0]) : null;

    /// <summary>Checks whether the selector matches an element.</summary>
    /// <param name="element">The element.</param>
    /// <returns>True when it matches.</returns>
    public bool Matches(HtmlElement element) => Match(element, _parts.Count - 1);

    private bool Match(HtmlElement element, int index)
    {
        if (!_parts[index].Part.Matches(element)) return false;
        if (index == 0) return true;
        char combinator = _parts[index].Combinator;
        if (combinator == '>')
            return element.Parent is { } parent && Match(parent, index - 1);
        for (var a = element.Parent; a is not null; a = a.Parent)
            if (Match(a, index - 1)) return true;
        return false;
    }

    /// <summary>Parses one complex selector.</summary>
    /// <param name="text">The selector text.</param>
    /// <returns>The selector, or null when it uses unsupported syntax.</returns>
    public static CssSelector? TryParse(string text)
    {
        var s = text.Trim();
        if (s.Length == 0) return null;
        var parts = new List<(Compound, char)>();
        int i = 0;
        char combinator = '\0';
        while (i < s.Length)
        {
            bool space = false;
            while (i < s.Length && char.IsWhiteSpace(s[i])) { i++; space = true; }
            if (i >= s.Length) break;
            if (s[i] == '>')
            {
                if (parts.Count == 0) return null;
                combinator = '>';
                i++;
                continue;
            }
            if (s[i] is '+' or '~' or ',') return null;
            if (parts.Count > 0 && combinator == '\0')
            {
                if (!space) return null;
                combinator = ' ';
            }
            var compound = Compound.Parse(s, ref i);
            if (compound is null) return null;
            parts.Add((compound, parts.Count == 0 ? '\0' : combinator));
            combinator = '\0';
        }
        if (parts.Count == 0 || combinator == '>') return null;
        return new CssSelector(parts, s);
    }

    /// <inheritdoc/>
    public override string ToString() => Text;

    private sealed class Compound
    {
        public string? Type;
        public string? Id;
        public List<string> Classes = [];
        public List<(string Name, string? Value)> Attributes = [];
        public List<(string Kind, int A, int B)> Pseudo = [];

        public bool Matches(HtmlElement e)
        {
            if (Type is not null && Type != e.Name) return false;
            if (Id is not null && e.Id != Id) return false;
            foreach (var c in Classes)
                if (!e.HasClass(c)) return false;
            foreach (var (n, v) in Attributes)
            {
                var actual = e.GetAttribute(n);
                if (actual is null || (v is not null && actual != v)) return false;
            }
            foreach (var (kind, a, b) in Pseudo)
            {
                var siblings = e.Parent?.Children.OfType<HtmlElement>().ToList() ?? [e];
                int pos = siblings.IndexOf(e) + 1;
                bool ok = kind switch
                {
                    "first-child" => pos == 1,
                    "last-child" => pos == siblings.Count,
                    _ => a == 0 ? pos == b : (pos - b) % a == 0 && (pos - b) / a >= 0
                };
                if (!ok) return false;
            }
            return true;
        }

        public static Compound? Parse(string s, ref int i)
        {
            var c = new Compound();
            bool any = false;
            if (i < s.Length && (s[i] == '*' || IsNameStart(s[i])))
            {
                if (s[i] == '*') i++;
                else c.Type = Name(s, ref i).ToLowerInvariant();
                any = true;
            }
            while (i < s.Length)
            {
                char ch = s[i];
                if (ch == '.')
                {
                    i++;
                    var n = Name(s, ref i);
                    if (n.Length == 0) return null;
                    c.Classes.Add(n);
                }
                else if (ch == '#')
                {
                    i++;
                    var n = Name(s, ref i);
                    if (n.Length == 0) return null;
                    c.Id = n;
                }
                else if (ch == '[')
                {
                    int end = s.IndexOf(']', i);
                    if (end < 0) return null;
                    var body = s[(i + 1)..end].Trim();
                    i = end + 1;
                    int eq = body.IndexOf('=');
                    if (eq < 0)
                    {
                        if (!body.All(x => char.IsAsciiLetterOrDigit(x) || x is '-' or '_')) return null;
                        c.Attributes.Add((body.ToLowerInvariant(), null));
                    }
                    else
                    {
                        if (eq > 0 && body[eq - 1] is '~' or '|' or '^' or '$' or '*') return null;
                        var v = body[(eq + 1)..].Trim();
                        if (v.Length >= 2 && (v[0] is '"' or '\'') && v[^1] == v[0]) v = v[1..^1];
                        c.Attributes.Add((body[..eq].Trim().ToLowerInvariant(), v));
                    }
                }
                else if (ch == ':')
                {
                    if (i + 1 < s.Length && s[i + 1] == ':') return null; // pseudo-elements
                    i++;
                    var n = Name(s, ref i).ToLowerInvariant();
                    if (n is "first-child" or "last-child")
                        c.Pseudo.Add((n, 0, 0));
                    else if (n == "nth-child" && i < s.Length && s[i] == '(')
                    {
                        int end = s.IndexOf(')', i);
                        if (end < 0) return null;
                        var arg = s[(i + 1)..end].Trim().ToLowerInvariant().Replace(" ", string.Empty);
                        i = end + 1;
                        if (!NthChild(arg, out int a, out int b)) return null;
                        c.Pseudo.Add(("nth-child", a, b));
                    }
                    else return null;
                }
                else break;
                any = true;
            }
            return any ? c : null;
        }

        private static bool NthChild(string arg, out int a, out int b)
        {
            a = 0; b = 0;
            switch (arg)
            {
                case "odd": a = 2; b = 1; return true;
                case "even": a = 2; b = 0; return true;
                case "n": a = 1; b = 0; return true;
            }
            int n = arg.IndexOf('n');
            if (n < 0) return int.TryParse(arg, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out b);
            string aText = arg[..n];
            a = aText switch { "" or "+" => 1, "-" => -1, _ => int.TryParse(aText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int x) ? x : int.MinValue };
            if (a == int.MinValue) return false;
            string bText = arg[(n + 1)..];
            return bText.Length == 0 || int.TryParse(bText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out b);
        }

        private static bool IsNameStart(char c) => char.IsAsciiLetter(c) || c is '_' or '-' || c > 127;

        private static string Name(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] is '-' or '_' || s[i] > 127)) i++;
            return s[start..i];
        }
    }
}

/// <summary>A style rule: selectors, declarations, the colour scheme it is limited to, and its source order.</summary>
/// <param name="Selectors">The selectors of the rule's selector list.</param>
/// <param name="Declarations">The declarations.</param>
/// <param name="Scheme">The colour scheme from an enclosing media query, or null for both.</param>
/// <param name="Order">The position of the rule in its stylesheet.</param>
public sealed record CssRule(IReadOnlyList<CssSelector> Selectors, IReadOnlyList<CssDeclaration> Declarations, CssColorScheme? Scheme, int Order);

/// <summary>A parsed stylesheet. Unsupported at-rules and rules with unsupported selectors are skipped; unsupported
/// properties are kept in the rules and ignored by the renderer.</summary>
public sealed class CssStylesheet
{
    private CssStylesheet(IReadOnlyList<CssRule> rules) => Rules = rules;

    /// <summary>Gets an empty stylesheet.</summary>
    public static CssStylesheet Empty { get; } = new([]);

    /// <summary>Gets the rules in source order.</summary>
    public IReadOnlyList<CssRule> Rules { get; }

    /// <summary>Lists the classes a user can apply from this stylesheet: selectors made of one class, optionally with
    /// an element name (".note", "td.num"). Each class appears once, with the element it is limited to (null for any).</summary>
    /// <returns>The classes in source order.</returns>
    public IReadOnlyList<(string ClassName, string? Element)> ClassStyles()
    {
        var result = new List<(string, string?)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Rules)
            foreach (var s in r.Selectors)
                if (s.SimpleClass is { } sc && seen.Add(sc.ClassName))
                    result.Add((sc.ClassName, sc.Element));
        return result;
    }

    /// <summary>Parses CSS text.</summary>
    /// <param name="css">The stylesheet text; null is empty.</param>
    /// <returns>The stylesheet.</returns>
    public static CssStylesheet Parse(string? css)
    {
        if (string.IsNullOrWhiteSpace(css)) return Empty;
        var rules = new List<CssRule>();
        var text = CssDeclarations.StripComments(css);
        int order = 0;
        ParseBlock(text, 0, text.Length, null, rules, ref order);
        return new CssStylesheet(rules);
    }

    private static void ParseBlock(string s, int start, int end, CssColorScheme? scheme, List<CssRule> rules, ref int order)
    {
        int i = start;
        while (i < end)
        {
            while (i < end && (char.IsWhiteSpace(s[i]) || s[i] == ';')) i++;
            if (i >= end) break;
            if (s[i] == '@')
            {
                int brace = IndexOutsideQuotes(s, '{', i, end);
                int semi = IndexOutsideQuotes(s, ';', i, end);
                if (brace < 0 || (semi >= 0 && semi < brace))
                {
                    i = semi < 0 ? end : semi + 1;
                    continue;
                }
                int close = MatchingBrace(s, brace, end);
                string prelude = s[(i + 1)..brace].Trim().ToLowerInvariant();
                if (prelude.StartsWith("media", StringComparison.Ordinal) && MediaMatches(prelude[5..], out var mediaScheme))
                {
                    var inner = scheme;
                    if (mediaScheme is not null)
                    {
                        if (scheme is not null && scheme != mediaScheme) { i = close + 1; continue; }
                        inner = mediaScheme;
                    }
                    ParseBlock(s, brace + 1, close, inner, rules, ref order);
                }
                i = close + 1;
                continue;
            }
            int open = IndexOutsideQuotes(s, '{', i, end);
            if (open < 0) break;
            int closeRule = MatchingBrace(s, open, end);
            string selectorText = s[i..open];
            var declarations = CssDeclarations.Parse(s[(open + 1)..closeRule]);
            var selectors = new List<CssSelector>();
            bool valid = true;
            foreach (var part in CssDeclarations.Split(selectorText, ','))
            {
                var sel = CssSelector.TryParse(part);
                if (sel is null) { valid = false; break; }
                selectors.Add(sel);
            }
            if (valid && selectors.Count > 0)
                rules.Add(new CssRule(selectors, declarations, scheme, order++));
            i = closeRule + 1;
        }
    }

    private static bool MediaMatches(string query, out CssColorScheme? scheme)
    {
        scheme = null;
        var q = query.Replace(" ", string.Empty);
        if (q.Contains("print", StringComparison.Ordinal) && !q.Contains("screen", StringComparison.Ordinal)) return false;
        if (q.Contains("prefers-color-scheme:dark", StringComparison.Ordinal)) scheme = CssColorScheme.Dark;
        else if (q.Contains("prefers-color-scheme:light", StringComparison.Ordinal)) scheme = CssColorScheme.Light;
        else if (q.Contains('(')) return false; // other media features are not evaluated
        return true;
    }

    private static int IndexOutsideQuotes(string s, char target, int start, int end)
    {
        char quote = '\0';
        for (int i = start; i < end; i++)
        {
            char c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') quote = c;
            else if (c == target) return i;
        }
        return -1;
    }

    private static int MatchingBrace(string s, int open, int end)
    {
        int depth = 0;
        char quote = '\0';
        for (int i = open; i < end; i++)
        {
            char c = s[i];
            if (quote != '\0') { if (c == quote) quote = '\0'; continue; }
            if (c is '"' or '\'') quote = c;
            else if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return i;
        }
        return end;
    }

    /// <summary>Writes the stylesheet back as CSS text (used by tests and diagnostics).</summary>
    /// <returns>The CSS text.</returns>
    public override string ToString()
    {
        var sb = new StringBuilder();
        foreach (var r in Rules)
        {
            if (r.Scheme is { } sc) sb.Append("@media (prefers-color-scheme: ").Append(sc == CssColorScheme.Dark ? "dark" : "light").Append(") { ");
            sb.Append(string.Join(", ", r.Selectors.Select(x => x.Text))).Append(" { ").Append(CssDeclarations.Write(r.Declarations)).Append(" }");
            if (r.Scheme is not null) sb.Append(" }");
            sb.AppendLine();
        }
        return sb.ToString();
    }
}
