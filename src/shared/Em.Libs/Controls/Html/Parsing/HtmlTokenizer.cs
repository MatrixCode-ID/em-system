using System.Globalization;
using System.Text;

namespace Em.Controls.Html.Parsing;

internal enum HtmlTokenKind { Text, StartTag, EndTag, Comment, Doctype }

internal sealed class HtmlToken(HtmlTokenKind kind, string data)
{
    public HtmlTokenKind Kind { get; } = kind;
    /// <summary>Text for text and comments, lower-case name for tags.</summary>
    public string Data { get; } = data;
    public List<KeyValuePair<string, string>> Attributes { get; } = [];
    public bool SelfClosing { get; set; }
}

/// <summary>A tolerant HTML tokenizer. Raw text elements (script, style, textarea, title) yield their content as one text token.</summary>
internal sealed class HtmlTokenizer(string source)
{
    private static readonly HashSet<string> RawText = ["script", "style", "textarea", "title", "xmp", "iframe", "noembed", "noframes", "plaintext"];
    private readonly string _s = source ?? string.Empty;
    private int _p;

    public IEnumerable<HtmlToken> Tokens()
    {
        var text = new StringBuilder();
        while (_p < _s.Length)
        {
            char c = _s[_p];
            if (c == '<' && _p + 1 < _s.Length)
            {
                char n = _s[_p + 1];
                if (n == '!' || n == '/' || n == '?' || char.IsAsciiLetter(n))
                {
                    if (text.Length > 0)
                    {
                        yield return new HtmlToken(HtmlTokenKind.Text, HtmlEntities.Decode(text.ToString(), false));
                        text.Clear();
                    }
                    var tok = ReadMarkup();
                    if (tok is null) continue;
                    yield return tok;
                    if (tok.Kind == HtmlTokenKind.StartTag && RawText.Contains(tok.Data) && !tok.SelfClosing)
                    {
                        int end = _s.IndexOf("</" + tok.Data, _p, StringComparison.OrdinalIgnoreCase);
                        if (end < 0) end = _s.Length;
                        var raw = _s[_p..end];
                        if (raw.Length > 0)
                            yield return new HtmlToken(HtmlTokenKind.Text, tok.Data is "textarea" or "title" ? HtmlEntities.Decode(raw, false) : raw);
                        _p = end;
                        if (_p < _s.Length)
                        {
                            int close = _s.IndexOf('>', _p);
                            _p = close < 0 ? _s.Length : close + 1;
                        }
                        yield return new HtmlToken(HtmlTokenKind.EndTag, tok.Data);
                    }
                    continue;
                }
            }
            text.Append(c);
            _p++;
        }
        if (text.Length > 0)
            yield return new HtmlToken(HtmlTokenKind.Text, HtmlEntities.Decode(text.ToString(), false));
    }

    private HtmlToken? ReadMarkup()
    {
        // at '<'
        if (Starts("<!--"))
        {
            int end = _s.IndexOf("-->", _p + 4, StringComparison.Ordinal);
            string body = end < 0 ? _s[(_p + 4)..] : _s[(_p + 4)..end];
            _p = end < 0 ? _s.Length : end + 3;
            return new HtmlToken(HtmlTokenKind.Comment, body);
        }
        if (Starts("<!") || Starts("<?"))
        {
            // doctype, CDATA, conditional comments, processing instructions
            if (Starts("<![CDATA["))
            {
                int endc = _s.IndexOf("]]>", _p, StringComparison.Ordinal);
                string cdata = endc < 0 ? _s[(_p + 9)..] : _s[(_p + 9)..endc];
                _p = endc < 0 ? _s.Length : endc + 3;
                return new HtmlToken(HtmlTokenKind.Text, cdata);
            }
            int end = _s.IndexOf('>', _p);
            string body = end < 0 ? _s[(_p + 2)..] : _s[(_p + 2)..end];
            _p = end < 0 ? _s.Length : end + 1;
            return new HtmlToken(body.StartsWith("doctype", StringComparison.OrdinalIgnoreCase) ? HtmlTokenKind.Doctype : HtmlTokenKind.Comment, body);
        }
        bool endTag = _s[_p + 1] == '/';
        _p += endTag ? 2 : 1;
        int nameStart = _p;
        while (_p < _s.Length && !char.IsWhiteSpace(_s[_p]) && _s[_p] != '>' && _s[_p] != '/')
            _p++;
        string name = _s[nameStart.._p].ToLowerInvariant();
        if (name.Length == 0)
        {
            // "</>" or "</ " : skip to '>'
            int gt = _s.IndexOf('>', _p);
            _p = gt < 0 ? _s.Length : gt + 1;
            return null;
        }
        // strip namespace prefixes like o:p -> o:p (kept; the sanitizer drops unknown tags)
        var token = new HtmlToken(endTag ? HtmlTokenKind.EndTag : HtmlTokenKind.StartTag, name);
        while (_p < _s.Length)
        {
            SkipSpace();
            if (_p >= _s.Length) break;
            char c = _s[_p];
            if (c == '>') { _p++; return token; }
            if (c == '/')
            {
                _p++;
                if (_p < _s.Length && _s[_p] == '>') { token.SelfClosing = true; _p++; return token; }
                continue;
            }
            int aStart = _p;
            while (_p < _s.Length && !char.IsWhiteSpace(_s[_p]) && _s[_p] != '>' && _s[_p] != '=' && !(_s[_p] == '/' && _p + 1 < _s.Length && _s[_p + 1] == '>'))
                _p++;
            string aName = _s[aStart.._p].ToLowerInvariant();
            if (aName.Length == 0) { _p++; continue; }
            SkipSpace();
            string value = string.Empty;
            if (_p < _s.Length && _s[_p] == '=')
            {
                _p++;
                SkipSpace();
                if (_p < _s.Length && (_s[_p] == '"' || _s[_p] == '\''))
                {
                    char q = _s[_p++];
                    int vEnd = _s.IndexOf(q, _p);
                    if (vEnd < 0) vEnd = _s.Length;
                    value = _s[_p..vEnd];
                    _p = Math.Min(_s.Length, vEnd + 1);
                }
                else
                {
                    int vStart = _p;
                    while (_p < _s.Length && !char.IsWhiteSpace(_s[_p]) && _s[_p] != '>')
                        _p++;
                    value = _s[vStart.._p];
                }
                value = HtmlEntities.Decode(value, true);
            }
            if (!endTag && token.Attributes.All(a => a.Key != aName))
                token.Attributes.Add(new(aName, value));
        }
        return token;
    }

    private bool Starts(string s) => string.CompareOrdinal(_s, _p, s, 0, s.Length) == 0 ||
        (_p + s.Length <= _s.Length && _s.AsSpan(_p, s.Length).Equals(s, StringComparison.OrdinalIgnoreCase));

    private void SkipSpace()
    {
        while (_p < _s.Length && char.IsWhiteSpace(_s[_p])) _p++;
    }
}

internal static class HtmlEntities
{
    private static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = " ",
        ["copy"] = "©", ["reg"] = "®", ["trade"] = "™", ["mdash"] = "—", ["ndash"] = "–", ["hellip"] = "…",
        ["lsquo"] = "‘", ["rsquo"] = "’", ["ldquo"] = "“", ["rdquo"] = "”", ["sbquo"] = "‚", ["bdquo"] = "„",
        ["laquo"] = "«", ["raquo"] = "»", ["bull"] = "•", ["middot"] = "·", ["deg"] = "°", ["plusmn"] = "±",
        ["times"] = "×", ["divide"] = "÷", ["euro"] = "€", ["pound"] = "£", ["yen"] = "¥", ["cent"] = "¢",
        ["sect"] = "§", ["para"] = "¶", ["frac12"] = "½", ["frac14"] = "¼", ["frac34"] = "¾", ["sup2"] = "²",
        ["sup3"] = "³", ["micro"] = "µ", ["iexcl"] = "¡", ["iquest"] = "¿", ["shy"] = "­", ["ensp"] = " ",
        ["emsp"] = " ", ["thinsp"] = " ", ["zwnj"] = "‌", ["zwj"] = "‍", ["larr"] = "←",
        ["rarr"] = "→", ["uarr"] = "↑", ["darr"] = "↓", ["harr"] = "↔", ["le"] = "≤", ["ge"] = "≥", ["ne"] = "≠",
        ["infin"] = "∞", ["check"] = "✓", ["dagger"] = "†", ["Dagger"] = "‡", ["permil"] = "‰", ["prime"] = "′",
        ["Prime"] = "″", ["acute"] = "´", ["cedil"] = "¸", ["ordf"] = "ª", ["ordm"] = "º", ["not"] = "¬",
        ["Agrave"] = "À", ["Aacute"] = "Á", ["Acirc"] = "Â", ["Atilde"] = "Ã", ["Auml"] = "Ä", ["Aring"] = "Å",
        ["AElig"] = "Æ", ["Ccedil"] = "Ç", ["Egrave"] = "È", ["Eacute"] = "É", ["Ecirc"] = "Ê", ["Euml"] = "Ë",
        ["Igrave"] = "Ì", ["Iacute"] = "Í", ["Icirc"] = "Î", ["Iuml"] = "Ï", ["Ntilde"] = "Ñ", ["Ograve"] = "Ò",
        ["Oacute"] = "Ó", ["Ocirc"] = "Ô", ["Otilde"] = "Õ", ["Ouml"] = "Ö", ["Oslash"] = "Ø", ["Ugrave"] = "Ù",
        ["Uacute"] = "Ú", ["Ucirc"] = "Û", ["Uuml"] = "Ü", ["Yacute"] = "Ý", ["szlig"] = "ß", ["agrave"] = "à",
        ["aacute"] = "á", ["acirc"] = "â", ["atilde"] = "ã", ["auml"] = "ä", ["aring"] = "å", ["aelig"] = "æ",
        ["ccedil"] = "ç", ["egrave"] = "è", ["eacute"] = "é", ["ecirc"] = "ê", ["euml"] = "ë", ["igrave"] = "ì",
        ["iacute"] = "í", ["icirc"] = "î", ["iuml"] = "ï", ["ntilde"] = "ñ", ["ograve"] = "ò", ["oacute"] = "ó",
        ["ocirc"] = "ô", ["otilde"] = "õ", ["ouml"] = "ö", ["oslash"] = "ø", ["ugrave"] = "ù", ["uacute"] = "ú",
        ["ucirc"] = "û", ["uuml"] = "ü", ["yacute"] = "ý", ["yuml"] = "ÿ",
    };

    public static string Decode(string s, bool attribute)
    {
        if (s.IndexOf('&') < 0) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c != '&') { sb.Append(c); continue; }
            int j = i + 1;
            if (j < s.Length && s[j] == '#')
            {
                j++;
                bool hex = j < s.Length && (s[j] == 'x' || s[j] == 'X');
                if (hex) j++;
                int start = j;
                while (j < s.Length && (hex ? char.IsAsciiHexDigit(s[j]) : char.IsAsciiDigit(s[j]))) j++;
                if (j > start && int.TryParse(s.AsSpan(start, j - start), hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out int cp))
                {
                    if (cp == 0 || cp > 0x10FFFF || cp is >= 0xD800 and <= 0xDFFF) cp = 0xFFFD;
                    sb.Append(char.ConvertFromUtf32(cp));
                    if (j < s.Length && s[j] == ';') j++;
                    i = j - 1;
                    continue;
                }
                sb.Append(c);
                continue;
            }
            int nameStart = j;
            while (j < s.Length && char.IsAsciiLetterOrDigit(s[j]) && j - nameStart < 32) j++;
            if (j > nameStart && Named.TryGetValue(s[nameStart..j], out var value))
            {
                bool semicolon = j < s.Length && s[j] == ';';
                // In attributes, legacy entities without ';' followed by '=' or alnum stay literal.
                if (semicolon || !attribute || j >= s.Length || !(s[j] == '=' || char.IsAsciiLetterOrDigit(s[j])))
                {
                    sb.Append(value);
                    i = semicolon ? j : j - 1;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
