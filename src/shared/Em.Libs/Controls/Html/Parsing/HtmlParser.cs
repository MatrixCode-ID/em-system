using Em.Controls.Html.Model;

namespace Em.Controls.Html.Parsing;

/// <summary>Parses HTML into the editor's element tree. Parsing never throws on malformed markup.</summary>
public static class HtmlParser
{
    /// <summary>The deepest element nesting kept; deeper start tags are ignored and their text joins the current element.</summary>
    public const int MaxDepth = 200;

    /// <summary>Parses HTML and sanitizes it to the supported subset (plan decision D9).</summary>
    /// <param name="html">The fragment or full document; null is treated as empty.</param>
    /// <param name="options">The sanitizer options, or null for the defaults.</param>
    /// <returns>The fragment.</returns>
    public static HtmlDocument Parse(string? html, HtmlSanitizerOptions? options = null)
    {
        var doc = ParseUnsafe(html);
        HtmlSanitizer.Clean(doc.Root, options ?? HtmlSanitizerOptions.Default);
        return doc;
    }

    /// <summary>Builds the element tree without removing anything outside the subset. Only body content is kept.</summary>
    /// <param name="html">The markup.</param>
    /// <returns>The unsanitized fragment.</returns>
    public static HtmlDocument ParseUnsafe(string? html)
    {
        var root = new HtmlElement("body");
        var stack = new List<HtmlElement> { root };
        int ignoredDepth = 0;
        bool inHead = false;

        HtmlElement Current() => stack[^1];

        void CloseTo(int index)
        {
            if (index <= 0) return;
            stack.RemoveRange(index, stack.Count - index);
        }

        int Find(Func<string, bool> match, Func<string, bool>? boundary = null)
        {
            for (int i = stack.Count - 1; i > 0; i--)
            {
                if (match(stack[i].Name)) return i;
                if (boundary is not null && boundary(stack[i].Name)) return -1;
            }
            return -1;
        }

        foreach (var token in new HtmlTokenizer(html ?? string.Empty).Tokens())
        {
            switch (token.Kind)
            {
                case HtmlTokenKind.Text:
                    if (inHead) break;
                    var cur = Current();
                    if (cur.Children.Count > 0 && cur.Children[^1] is HtmlText last)
                        last.Text += token.Data;
                    else
                        cur.Append(new HtmlText(token.Data));
                    break;
                case HtmlTokenKind.StartTag:
                {
                    string name = token.Data;
                    if (name == "html") break;
                    if (name == "head") { inHead = true; break; }
                    if (name == "body")
                    {
                        inHead = false;
                        // a full document: keep only the body
                        root.ClearChildren();
                        CloseTo(1);
                        break;
                    }
                    if (inHead) break;
                    ImplyEndTags(name, stack, Find, CloseTo);
                    var el = new HtmlElement(name);
                    foreach (var a in token.Attributes)
                        el.SetAttribute(a.Key, a.Value);
                    if (stack.Count > MaxDepth)
                    {
                        if (!el.IsVoid && !token.SelfClosing) ignoredDepth++;
                        break;
                    }
                    Current().Append(el);
                    if (!el.IsVoid && !token.SelfClosing)
                        stack.Add(el);
                    break;
                }
                case HtmlTokenKind.EndTag:
                {
                    string name = token.Data;
                    if (name == "head") { inHead = false; break; }
                    if (name is "html" or "body" || inHead) break;
                    if (name == "br")
                    {
                        Current().Append(new HtmlElement("br"));
                        break;
                    }
                    int at = Find(n => n == name, IsScopeBoundary(name));
                    if (at > 0) CloseTo(at);
                    else if (ignoredDepth > 0) ignoredDepth--;
                    break;
                }
            }
        }
        return new HtmlDocument(root);
    }

    private static Func<string, bool>? IsScopeBoundary(string name) => name switch
    {
        "td" or "th" or "tr" or "tbody" or "thead" or "tfoot" or "caption" => n => n == "table",
        "li" => n => n is "ul" or "ol" or "table",
        "p" => n => n is "table" or "td" or "th" or "li" or "blockquote" or "div",
        _ => n => n is "table" && name is not "table"
    };

    private static void ImplyEndTags(string name, List<HtmlElement> stack,
        Func<Func<string, bool>, Func<string, bool>?, int> find, Action<int> closeTo)
    {
        bool closesP = HtmlTags.IsBlock(name) || name is "pre" or "section" or "article" or "header" or "footer" or "address"
            or "figure" or "dl" or "dd" or "dt" or "form" or "fieldset" or "center" or "main" or "nav" or "aside";
        if (closesP)
        {
            int p = find(n => n == "p", n => n is "table" or "td" or "th" or "li" or "blockquote" or "div" or "button");
            if (p > 0 && name is not "td" and not "th" and not "tr") closeTo(p);
        }
        switch (name)
        {
            case "li":
            {
                int li = find(n => n == "li", n => n is "ul" or "ol" or "table");
                if (li > 0) closeTo(li);
                break;
            }
            case "dd" or "dt":
            {
                int d = find(n => n is "dd" or "dt", n => n is "dl" or "table");
                if (d > 0) closeTo(d);
                break;
            }
            case "tr":
            {
                int tr = find(n => n is "tr", n => n == "table");
                if (tr > 0) closeTo(tr);
                break;
            }
            case "td" or "th":
            {
                int cell = find(n => n is "td" or "th", n => n is "tr" or "table");
                if (cell > 0) closeTo(cell);
                break;
            }
            case "thead" or "tbody" or "tfoot":
            {
                int sec = find(n => n is "thead" or "tbody" or "tfoot", n => n == "table");
                if (sec > 0) closeTo(sec);
                break;
            }
            case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
            {
                int h = find(HtmlTags.IsHeading, n => n is "table" or "td" or "th" or "li" or "div" or "blockquote");
                if (h > 0) closeTo(h);
                break;
            }
            case "a":
            {
                int a = find(n => n == "a", n => n is "table" or "td" or "th");
                if (a > 0) closeTo(a);
                break;
            }
        }
    }
}
