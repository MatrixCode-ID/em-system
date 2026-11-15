using System.Globalization;
using Em.Editing;
using Em.Controls.Html.Css;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;

namespace Em.Controls.Html.Editing;

/// <summary>The Special indent of the Paragraph dialog.</summary>
public enum HtmlSpecialIndent
{
    /// <summary>No first-line indent.</summary>
    None,
    /// <summary>The first line starts further right.</summary>
    FirstLine,
    /// <summary>The lines after the first start further right.</summary>
    Hanging,
}

/// <summary>Line spacing choices of the Paragraph dialog.</summary>
public enum HtmlLineSpacing
{
    /// <summary>The font's normal line height.</summary>
    Single,
    /// <summary>1.5 lines.</summary>
    OnePointFive,
    /// <summary>Two lines.</summary>
    Double,
    /// <summary>A multiple given by <see cref="HtmlParagraphFormat.LineSpacingValue"/>.</summary>
    Multiple,
}

/// <summary>The values of the Paragraph dialog. Lengths are CSS pixels.</summary>
public sealed record HtmlParagraphFormat
{
    /// <summary>Gets the alignment.</summary>
    public CssTextAlign Alignment { get; init; }
    /// <summary>Gets the left indent.</summary>
    public double LeftIndent { get; init; }
    /// <summary>Gets the right indent.</summary>
    public double RightIndent { get; init; }
    /// <summary>Gets the special indent kind.</summary>
    public HtmlSpecialIndent Special { get; init; }
    /// <summary>Gets the amount of the special indent.</summary>
    public double SpecialBy { get; init; }
    /// <summary>Gets the space before the paragraph.</summary>
    public double SpaceBefore { get; init; }
    /// <summary>Gets the space after the paragraph.</summary>
    public double SpaceAfter { get; init; }
    /// <summary>Gets the line spacing kind.</summary>
    public HtmlLineSpacing LineSpacing { get; init; }
    /// <summary>Gets the multiple for <see cref="HtmlLineSpacing.Multiple"/>.</summary>
    public double LineSpacingValue { get; init; } = 1;
}

/// <summary>The formatting at the caret or the start of the selection, for toolbar states.</summary>
public sealed record HtmlFormatState
{
    /// <summary>Gets whether the text is bold.</summary>
    public bool Bold { get; init; }
    /// <summary>Gets whether the text is italic.</summary>
    public bool Italic { get; init; }
    /// <summary>Gets whether the text is underlined.</summary>
    public bool Underline { get; init; }
    /// <summary>Gets whether the text is struck through.</summary>
    public bool Strikethrough { get; init; }
    /// <summary>Gets whether the text is subscript.</summary>
    public bool Subscript { get; init; }
    /// <summary>Gets whether the text is superscript.</summary>
    public bool Superscript { get; init; }
    /// <summary>Gets the block style: p, h1 to h6 or blockquote.</summary>
    public string BlockStyle { get; init; } = "p";
    /// <summary>Gets the class of the current block, or null.</summary>
    public string? ClassName { get; init; }
    /// <summary>Gets the first font family, or null when unknown.</summary>
    public string? FontFamily { get; init; }
    /// <summary>Gets the font size in points, or null when unknown.</summary>
    public double? FontSizePoints { get; init; }
    /// <summary>Gets the alignment.</summary>
    public CssTextAlign Alignment { get; init; }
    /// <summary>Gets "ul", "ol" or null.</summary>
    public string? List { get; init; }
    /// <summary>Gets whether the caret is in a table.</summary>
    public bool InTable { get; init; }
    /// <summary>Gets the address of the link at the caret, or null.</summary>
    public string? LinkHref { get; init; }
    /// <summary>Gets the picture when the selection is exactly one picture, or null.</summary>
    public HtmlElement? SelectedImage { get; init; }
}

public sealed partial class HtmlSession
{
    private static readonly string[] BoldTags = ["b", "strong"];

    private static string[] Equivalents(string tag) => tag switch
    {
        "b" => BoldTags,
        "i" => ["i", "em"],
        "s" => ["s", "strike", "del"],
        _ => [tag]
    };

    private static bool HasFormat(HtmlNode leaf, string tag) => HasFormatFrom(leaf.Parent, tag);

    private static bool HasFormatFrom(HtmlElement? start, string tag)
    {
        var names = Equivalents(tag);
        for (var p = start; p is not null && !HtmlTree.IsTextBlock(p); p = p.Parent)
        {
            if (names.Contains(p.Name)) return true;
            if (tag == "b" && CssDeclarations.Get(p.GetAttribute("style"), "font-weight") is { } w &&
                (w.Equals("bold", StringComparison.OrdinalIgnoreCase) || int.TryParse(w, out int n) && n >= 600))
                return true;
        }
        return false;
    }

    private static void RemoveFormat(HtmlNode leaf, string tag)
    {
        var names = Equivalents(tag);
        for (var p = leaf.Parent; p is not null && !HtmlTree.IsTextBlock(p);)
        {
            var next = p.Parent;
            if (names.Contains(p.Name))
            {
                HtmlTree.Isolate(leaf, p).Unwrap();
            }
            else if (tag == "b" && HtmlTree.HasStyle(p, "font-weight"))
            {
                var iso = HtmlTree.Isolate(leaf, p);
                HtmlTree.SetStyle(iso, "font-weight", null);
                if (iso.Name == "span" && iso.Attributes.Count == 0) iso.Unwrap();
            }
            p = next;
        }
    }

    private static void Wrap(HtmlNode leaf, HtmlElement wrapper)
    {
        var parent = leaf.Parent!;
        parent.Insert(leaf.Index, wrapper);
        wrapper.Append(leaf);
    }

    // Selection kept across tree normalization as global character offsets.
    private int GlobalOffset(HtmlPosition p)
    {
        var (mark, cleanup) = Marker(p);
        int count = 0;
        foreach (var n in Document.Root.Descendants())
        {
            if (n == mark) break;
            if (n is HtmlText t && !InsideField(t)) count += t.Text.Length;
            else if (n is HtmlElement e && (HtmlTree.IsAtom(e) || HtmlTree.IsTextBlock(e))) count++;
        }
        cleanup();
        return count;
    }

    private HtmlPosition FromGlobalOffset(int offset)
    {
        int count = 0;
        HtmlPosition? last = null;
        foreach (var n in Document.Root.Descendants())
        {
            if (n is HtmlText t && !InsideField(t))
            {
                if (offset <= count + t.Text.Length) return new HtmlPosition(t, offset - count);
                count += t.Text.Length;
                last = new HtmlPosition(t, t.Text.Length);
            }
            else if (n is HtmlElement e && (HtmlTree.IsAtom(e) && !InsideField(e) || HtmlTree.IsTextBlock(e)))
            {
                if (offset <= count) return HtmlTree.IsAtom(e) ? HtmlPosition.Before(e) : new HtmlPosition(e, 0);
                count++;
                last = HtmlTree.IsAtom(e) ? HtmlPosition.After(e) : new HtmlPosition(e, 0);
            }
        }
        return last ?? new HtmlPosition(Document.Root, Document.Root.Children.Count);
    }

    private CommandResult RangeEdit(string commandId, Action<List<HtmlNode>> edit)
    {
        return Mutate(commandId, () =>
        {
            int a = GlobalOffset(_selection.Anchor), f = GlobalOffset(_selection.Focus);
            var leaves = HtmlTree.Leaves(_selection.Start, _selection.End);
            edit(leaves);
            HtmlTree.MergeSiblings(Document.Root);
            HtmlTree.CleanEmptyInline(Document.Root);
            _selection = new HtmlSelection(FromGlobalOffset(a), FromGlobalOffset(f));
            return CommandResult.Success;
        });
    }

    /// <summary>Toggles bold on the selection, or for the next typed text at a caret.</summary>
    /// <returns>The result.</returns>
    public CommandResult ToggleBold() => ToggleInline(HtmlCommands.Bold, "b");

    /// <summary>Toggles an inline formatting element on the selection (b, i, u, s, sub or sup). At a caret the format
    /// applies to the next typed text.</summary>
    /// <param name="commandId">The command identifier used for tool and read-only checks.</param>
    /// <param name="tag">The element name.</param>
    /// <returns>The result.</returns>
    public CommandResult ToggleInline(string commandId, string tag)
    {
        if (_selection.IsCollapsed)
        {
            var allowed = CanExecute(commandId);
            if (!allowed.Accepted) return allowed;
            int existing = _pending.FindIndex(p => p.Name == tag);
            if (existing >= 0) _pending.RemoveAt(existing);
            else _pending.Add(new HtmlElement(tag));
            return CommandResult.Success;
        }
        return RangeEdit(commandId, leaves =>
        {
            var texts = leaves.Where(l => l is HtmlText).ToList();
            if (texts.Count == 0) return;
            bool all = texts.All(l => HasFormat(l, tag));
            if (all)
            {
                foreach (var leaf in texts) RemoveFormat(leaf, tag);
                return;
            }
            var missing = texts.Where(l => !HasFormat(l, tag)).ToList();
            foreach (var leaf in missing)
            {
                if (tag == "sub") RemoveFormat(leaf, "sup");
                if (tag == "sup") RemoveFormat(leaf, "sub");
            }
            foreach (var target in HtmlTree.WrapTargets(missing))
                Wrap(target, new HtmlElement(tag));
        });
    }

    private CommandResult SetInlineStyle(string commandId, string property, string? value)
    {
        if (value is not null && !CssProperties.IsSafeValue(value)) return CommandResult.Rejected("The value is not allowed.");
        if (_selection.IsCollapsed)
        {
            var allowed = CanExecute(commandId);
            if (!allowed.Accepted) return allowed;
            _pending.RemoveAll(p => p.Name == "span" && HtmlTree.HasStyle(p, property));
            if (value is not null)
            {
                var span = new HtmlElement("span");
                HtmlTree.SetStyle(span, property, value);
                _pending.Add(span);
            }
            return CommandResult.Success;
        }
        return RangeEdit(commandId, leaves =>
        {
            foreach (var leaf in leaves.OfType<HtmlText>())
            {
                for (var p = leaf.Parent; p is not null && !HtmlTree.IsTextBlock(p);)
                {
                    var next = p.Parent;
                    if (HtmlTree.HasStyle(p, property))
                    {
                        var iso = HtmlTree.Isolate(leaf, p);
                        HtmlTree.SetStyle(iso, property, null);
                        if (iso.Name == "span" && iso.Attributes.Count == 0) iso.Unwrap();
                    }
                    p = next;
                }
                if (value is null) continue;
                if (leaf.Parent is { Name: "span" } sp && !sp.IsField && sp.Children.Count == 1)
                    HtmlTree.SetStyle(sp, property, value);
                else
                {
                    var span = new HtmlElement("span");
                    HtmlTree.SetStyle(span, property, value);
                    Wrap(leaf, span);
                }
            }
        });
    }

    /// <summary>Sets the font family of the selection; null removes it.</summary>
    /// <param name="family">The family name.</param>
    /// <returns>The result.</returns>
    public CommandResult SetFontFamily(string? family) =>
        SetInlineStyle(HtmlCommands.FontFamily, "font-family", string.IsNullOrWhiteSpace(family) ? null : family.Contains(' ') && !family.Contains(',') ? "\"" + family.Trim('"') + "\"" : family);

    /// <summary>Sets the font size of the selection; a plain number is read as points. Null removes it.</summary>
    /// <param name="size">The size, for example "12" or "14px".</param>
    /// <returns>The result.</returns>
    public CommandResult SetFontSize(string? size)
    {
        if (string.IsNullOrWhiteSpace(size)) return SetInlineStyle(HtmlCommands.FontSize, "font-size", null);
        var s = size.Trim();
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double pt))
        {
            if (pt is <= 0 or > 400) return CommandResult.Rejected("The font size is out of range.");
            s = pt.ToString("0.##", CultureInfo.InvariantCulture) + "pt";
        }
        return SetInlineStyle(HtmlCommands.FontSize, "font-size", s);
    }

    /// <summary>Sets the text colour; null (Automatic) removes it so the text follows the theme.</summary>
    /// <param name="color">A CSS colour.</param>
    /// <returns>The result.</returns>
    public CommandResult SetTextColor(string? color) =>
        color is not null && !CssColor.TryParse(color, out _) ? CommandResult.Rejected("The colour is not valid.") :
        SetInlineStyle(HtmlCommands.FontColor, "color", Canonical(color));

    /// <summary>Sets the highlight (background of the selected text); null removes it.</summary>
    /// <param name="color">A CSS colour.</param>
    /// <returns>The result.</returns>
    public CommandResult SetHighlight(string? color) =>
        color is not null && !CssColor.TryParse(color, out _) ? CommandResult.Rejected("The colour is not valid.") :
        SetInlineStyle(HtmlCommands.Highlight, "background-color", Canonical(color));

    private static string? Canonical(string? color) => color is null ? null : CssColor.Parse(color).ToHex();

    /// <summary>Removes inline character formatting from the selection. Links and fields are kept.</summary>
    /// <returns>The result.</returns>
    public CommandResult ClearFormatting()
    {
        if (_selection.IsCollapsed)
        {
            var allowed = CanExecute(HtmlCommands.ClearFormat);
            if (allowed.Accepted) _pending.Clear();
            return allowed;
        }
        return RangeEdit(HtmlCommands.ClearFormat, leaves =>
        {
            foreach (var leaf in leaves)
            {
                for (var p = leaf.Parent; p is not null && !HtmlTree.IsTextBlock(p);)
                {
                    var next = p.Parent;
                    if (p.Name is "b" or "strong" or "i" or "em" or "u" or "s" or "strike" or "del" or "sub" or "sup" or "code" ||
                        p.Name == "span" && !p.IsField)
                        HtmlTree.Isolate(leaf, p).Unwrap();
                    p = next;
                }
            }
        });
    }

    // ------------------------------------------------------------------------------------------------ blocks

    private void WrapLooseInline(HtmlElement container)
    {
        if (container.Name is not ("body" or "blockquote" or "div")) return;
        bool hasBlocks = container.Children.Any(c => c is HtmlElement e && HtmlTags.IsBlock(e.Name));
        if (!hasBlocks && container.Name != "body") return;
        HtmlElement? run = null;
        foreach (var c in container.Children.ToArray())
        {
            bool inline = c is HtmlText || c is HtmlElement e && !HtmlTags.IsBlock(e.Name);
            if (!inline) { run = null; continue; }
            if (c is HtmlText t && t.Text.All(HtmlSanitizer.IsHtmlSpace) && run is null) continue;
            if (run is null)
            {
                run = new HtmlElement("p");
                container.Insert(c.Index, run);
            }
            run.Append(c);
        }
    }

    private List<HtmlElement> SelectedBlocks()
    {
        foreach (var c in new[] { Document.Root }.Concat(Document.Root.Elements().Where(e => e.Name is "blockquote" or "div")).ToList())
            WrapLooseInline(c);
        var start = _selection.Start;
        var end = _selection.End;
        if (!start.IsValidIn(Document.Root)) start = FirstCaret();
        if (!end.IsValidIn(Document.Root)) end = start;
        var first = HtmlTree.Block(HtmlTree.Normalize(start).Node);
        var result = new List<HtmlElement>();
        if (first.Name != "body") result.Add(first);
        if (!_selection.IsCollapsed)
        {
            foreach (var e in Document.Root.Elements())
            {
                if (!HtmlTree.IsTextBlock(e) || e.Name == "body" || result.Contains(e)) continue;
                if (e.Elements().Any(x => HtmlTree.IsTextBlock(x) && x.Name is not "td" and not "th")) continue;
                if (HtmlPosition.Compare(HtmlPosition.After(e), start) > 0 && HtmlPosition.Compare(HtmlPosition.Before(e), end) < 0)
                    result.Add(e);
            }
        }
        // Prefer the innermost blocks: drop blocks that contain other selected blocks.
        result.RemoveAll(b => result.Any(o => o != b && o.Ancestors().Contains(b)));
        result.Sort((x, y) => HtmlPosition.Compare(HtmlPosition.Before(x), HtmlPosition.Before(y)));
        if (result.Count == 0 && _selection.IsCollapsed)
        {
            var p = EnsureInBlock(_selection.Focus);
            var b = HtmlTree.Block(p.Node);
            if (b.Name != "body") result.Add(b);
            SetCaret(p);
        }
        return result;
    }

    private CommandResult BlockEdit(string commandId, Action<List<HtmlElement>> edit) => Mutate(commandId, () =>
    {
        int a = GlobalOffset(_selection.Anchor), f = GlobalOffset(_selection.Focus);
        var blocks = SelectedBlocks();
        if (blocks.Count == 0) return CommandResult.Success;
        a = GlobalOffset(_selection.Anchor);
        f = GlobalOffset(_selection.Focus);
        edit(blocks);
        HtmlTree.MergeText(Document.Root);
        _selection = new HtmlSelection(FromGlobalOffset(a), FromGlobalOffset(f));
        return CommandResult.Success;
    });

    /// <summary>Sets the block style of the selected paragraphs: "p" (Normal), "h1" to "h6", or "blockquote" (Quote, a
    /// toggle). Normal also lifts the paragraphs out of a quote.</summary>
    /// <param name="tag">The style.</param>
    /// <returns>The result.</returns>
    public CommandResult SetBlockStyle(string tag)
    {
        tag = tag.ToLowerInvariant();
        if (tag != "p" && tag != "blockquote" && !HtmlTags.IsHeading(tag)) return CommandResult.Rejected("Unknown block style.");
        return BlockEdit(HtmlCommands.BlockStyle, blocks =>
        {
            if (tag == "blockquote")
            {
                bool allQuoted = blocks.All(b => b.Name == "blockquote" || b.Ancestors().Any(a => a.Name == "blockquote"));
                if (allQuoted)
                {
                    foreach (var b in blocks)
                    {
                        if (b.Name == "blockquote") b.Rename("p");
                        else HtmlTree.Ancestor(b, e => e.Name == "blockquote")?.Unwrap();
                    }
                    return;
                }
                foreach (var group in Groups(blocks.Where(b => b.Name is not ("td" or "th" or "caption" or "li"))))
                {
                    var quote = new HtmlElement("blockquote");
                    group[0].Parent!.Insert(group[0].Index, quote);
                    foreach (var b in group) quote.Append(b);
                }
                return;
            }
            foreach (var b in blocks)
            {
                if (b.Name is "p" or "div" || HtmlTags.IsHeading(b.Name) || b.Name == "blockquote")
                    b.Rename(tag);
                else if (b.Name is "li" or "td" or "th" or "caption" && tag != "p")
                {
                    var inner = new HtmlElement(tag);
                    foreach (var c in b.Children.Where(c => c is HtmlText || c is HtmlElement e && !HtmlTags.IsBlock(e.Name)).ToArray()) inner.Append(c);
                    b.Insert(0, inner);
                }
                if (tag == "p") HtmlTree.Ancestor(b, e => e.Name == "blockquote")?.Unwrap();
            }
        });
    }

    private static IEnumerable<List<HtmlElement>> Groups(IEnumerable<HtmlElement> blocks)
    {
        var group = new List<HtmlElement>();
        foreach (var b in blocks)
        {
            if (group.Count > 0 && (group[^1].Parent != b.Parent || group[^1].Index + 1 != b.Index))
            {
                yield return group;
                group = [];
            }
            group.Add(b);
        }
        if (group.Count > 0) yield return group;
    }

    /// <summary>Applies a class from the consumer stylesheet, replacing the element's classes. The target follows the
    /// class's element: a cell for "td"/"th", a row for "tr", a table for "table", the paragraph otherwise.</summary>
    /// <param name="className">The class name; null removes the class attribute.</param>
    /// <param name="element">The element the class is limited to, or null.</param>
    /// <returns>The result.</returns>
    public CommandResult SetClass(string? className, string? element = null)
    {
        if (className is not null && !className.All(c => char.IsLetterOrDigit(c) || c is '-' or '_'))
            return CommandResult.Rejected("The class name is not valid.");
        return BlockEdit(HtmlCommands.ClassStyle, blocks =>
        {
            var targets = element switch
            {
                "td" or "th" => blocks.Select(b => HtmlTree.Ancestor(b, e => e.Name is "td" or "th")),
                "tr" => blocks.Select(b => HtmlTree.Ancestor(b, e => e.Name == "tr")),
                "table" => blocks.Select(b => HtmlTree.Ancestor(b, e => e.Name == "table")),
                null => blocks.Select(b => (HtmlElement?)b),
                var name => blocks.Select(b => HtmlTree.Ancestor(b, e => e.Name == name)),
            };
            foreach (var t in targets.OfType<HtmlElement>().Distinct().ToList())
                t.SetAttribute("class", className);
        });
    }

    /// <summary>Aligns the selected paragraphs. Left alignment removes the property.</summary>
    /// <param name="alignment">The alignment.</param>
    /// <returns>The result.</returns>
    public CommandResult Align(CssTextAlign alignment)
    {
        string id = alignment switch
        {
            CssTextAlign.Center => HtmlCommands.AlignCenter,
            CssTextAlign.Right => HtmlCommands.AlignRight,
            CssTextAlign.Justify => HtmlCommands.AlignJustify,
            _ => HtmlCommands.AlignLeft
        };
        return BlockEdit(id, blocks =>
        {
            foreach (var b in blocks)
                HtmlTree.SetStyle(b, "text-align", alignment == CssTextAlign.Left ? null : alignment.ToString().ToLowerInvariant());
        });
    }

    private static double Pixels(HtmlElement e, string property)
    {
        var v = CssDeclarations.Get(e.GetAttribute("style"), property);
        return v is not null && CssLength.TryParse(v, 16, out var l) && l.Kind == CssLengthKind.Pixels ? l.Value : 0;
    }

    private static string Px(double v) => v.ToString("0.##", CultureInfo.InvariantCulture) + "px";

    private static double MarginLeft(HtmlElement e) => Pixels(e, "margin-left");

    private static void ShiftMargin(HtmlElement e, double delta)
    {
        double next = Math.Max(0, MarginLeft(e) + delta);
        HtmlTree.SetStyle(e, "margin-left", next <= 0.001 ? null : Px(next));
    }

    /// <summary>Indents the selected paragraphs by <see cref="IndentStep"/>, or nests the selected list items one level.</summary>
    /// <returns>The result.</returns>
    public CommandResult Indent() => BlockEdit(HtmlCommands.Indent, blocks =>
    {
        foreach (var b in blocks)
        {
            if (b.Name == "li") IndentListItem(b);
            else if (b.Name is not ("td" or "th" or "caption")) ShiftMargin(b, IndentStep);
        }
    });

    /// <summary>Outdents the selected paragraphs by <see cref="IndentStep"/> (never below zero), or lifts the selected
    /// list items one level (out of the list at the top level).</summary>
    /// <returns>The result.</returns>
    public CommandResult Outdent() => BlockEdit(HtmlCommands.Outdent, blocks =>
    {
        foreach (var b in blocks.AsEnumerable().Reverse())
        {
            if (b.Name == "li") OutdentListItem(b);
            else if (b.Name is not ("td" or "th" or "caption")) ShiftMargin(b, -IndentStep);
        }
    });

    private static int ListDepth(HtmlElement li) => li.Ancestors().Count(a => a.Name is "ul" or "ol");

    private void IndentListItem(HtmlElement li)
    {
        var list = li.Parent!;
        if (ListDepth(li) >= MaxListDepth) return;
        var previous = li.PreviousSibling as HtmlElement;
        while (previous is not null && previous.Name != "li") previous = previous.PreviousSibling as HtmlElement;
        if (previous is not null)
        {
            var sub = previous.Children.OfType<HtmlElement>().LastOrDefault(c => c.Name is "ul" or "ol");
            if (sub is null || sub != previous.Children[^1])
            {
                sub = list.CloneShallow(false);
                sub.RemoveAttribute("id");
                sub.RemoveAttribute("start");
                previous.Append(sub);
            }
            sub.Append(li);
            // The item's own sub-list follows it at the same new level.
            if (li.Children.OfType<HtmlElement>().LastOrDefault() is { Name: "ul" or "ol" } own && own == li.Children[^1])
                foreach (var c in own.Children.ToArray()) sub.Append(c);
            if (li.Children.Count > 0 && li.Children[^1] is HtmlElement { Name: "ul" or "ol" } empty && empty.Children.Count == 0) empty.Remove();
        }
        else
        {
            var sub = list.CloneShallow(false);
            sub.RemoveAttribute("id");
            sub.RemoveAttribute("start");
            var wrapper = new HtmlElement("li");
            wrapper.SetAttribute("style", "list-style-type:none");
            list.Insert(li.Index, wrapper);
            wrapper.Append(sub);
            sub.Append(li);
        }
    }

    private void OutdentListItem(HtmlElement li)
    {
        var list = li.Parent!;
        if (list.Name is not ("ul" or "ol")) return;
        var following = list.Children.Skip(li.Index + 1).ToArray();
        if (list.Parent is { Name: "li" } parentLi && parentLi.Parent is { } grand)
        {
            if (following.Length > 0)
            {
                var rest = list.CloneShallow(false);
                foreach (var f in following) rest.Append(f);
                li.Append(rest);
            }
            grand.Insert(parentLi.Index + 1, li);
            if (list.Children.Count == 0) list.Remove();
            if (parentLi.Children.Count == 0 || parentLi.GetAttribute("style") == "list-style-type:none" && !parentLi.Children.Any())
                parentLi.Remove();
            else if (parentLi.GetAttribute("style") == "list-style-type:none" && parentLi.Children.All(c => c is HtmlElement { Name: "ul" or "ol" } l && l.Children.Count == 0))
                parentLi.Remove();
            return;
        }
        // Top level: the item leaves the list as a paragraph; later items continue in a new list.
        var container = list.Parent!;
        int at = list.Index + 1;
        if (following.Length > 0)
        {
            var rest = list.CloneShallow(false);
            rest.RemoveAttribute("id");
            if (list.Name == "ol")
            {
                int start = int.TryParse(list.GetAttribute("start"), out int s) ? s : 1;
                rest.SetAttribute("start", (start + li.Index + 1).ToString(CultureInfo.InvariantCulture));
            }
            foreach (var f in following) rest.Append(f);
            container.Insert(at, rest);
        }
        var nested = li.Children.OfType<HtmlElement>().Where(c => c.Name is "ul" or "ol").ToList();
        if (li.Children.Any(c => c is HtmlElement e && HtmlTags.IsBlock(e.Name) && e.Name is not ("ul" or "ol")))
        {
            foreach (var c in li.Children.ToArray()) container.Insert(at++, c);
            li.Remove();
        }
        else
        {
            li.Rename("p");
            foreach (var n in nested) n.Remove();
            container.Insert(at++, li);
            foreach (var n in nested) container.Insert(at++, n);
        }
        if (list.Children.Count == 0) list.Remove();
        SetCaret(FirstCaretIn(li.Parent is not null ? li : container));
    }

    /// <summary>Turns the selected paragraphs into a bulleted or numbered list, switches the list type, or removes the
    /// list when the selection is already that kind of list.</summary>
    /// <param name="ordered">True for numbering, false for bullets.</param>
    /// <returns>The result.</returns>
    public CommandResult ToggleList(bool ordered)
    {
        string tag = ordered ? "ol" : "ul";
        return BlockEdit(ordered ? HtmlCommands.Numbering : HtmlCommands.Bullets, blocks =>
        {
            var items = blocks.Select(b => b.Name == "li" ? b : HtmlTree.Ancestor(b, e => e.Name == "li") ?? b).Distinct().ToList();
            if (items.All(i => i.Name == "li" && i.Parent?.Name == tag))
            {
                foreach (var li in items.AsEnumerable().Reverse())
                    while (li.Name == "li" && li.Parent is { Name: "ul" or "ol" }) OutdentListItem(li);
                return;
            }
            foreach (var li in items.Where(i => i.Name == "li" && i.Parent is { } l && l.Name != tag))
                li.Parent!.Rename(tag);
            foreach (var group in Groups(items.Where(i => i.Name != "li" && i.Name is not ("td" or "th" or "caption"))))
            {
                var parent = group[0].Parent!;
                int index = group[0].Index;
                var previousList = index > 0 ? parent.Children[index - 1] as HtmlElement : null;
                var list = previousList?.Name == tag ? previousList : null;
                if (list is null)
                {
                    list = new HtmlElement(tag);
                    parent.Insert(index, list);
                }
                foreach (var b in group)
                {
                    HtmlElement li;
                    if (b.Name is "p" or "div")
                    {
                        b.Rename("li");
                        HtmlTree.SetStyle(b, "margin-left", null);
                        li = b;
                    }
                    else
                    {
                        li = new HtmlElement("li");
                        li.Append(b);
                    }
                    list.Append(li);
                }
                // Join a following list of the same type.
                if (list.NextSibling is HtmlElement next && next.Name == tag)
                    foreach (var c in next.Children.ToArray()) list.Append(c);
                if (list.NextSibling is HtmlElement emptyNext && emptyNext.Name == tag && emptyNext.Children.Count == 0) emptyNext.Remove();
            }
        });
    }

    /// <summary>Applies the Paragraph dialog values to the selected paragraphs.</summary>
    /// <param name="format">The values.</param>
    /// <returns>The result.</returns>
    public CommandResult ApplyParagraphFormat(HtmlParagraphFormat format)
    {
        ArgumentNullException.ThrowIfNull(format);
        return BlockEdit(HtmlCommands.Paragraph, blocks =>
        {
            foreach (var b in blocks)
            {
                HtmlTree.SetStyle(b, "text-align", format.Alignment == CssTextAlign.Left ? null : format.Alignment.ToString().ToLowerInvariant());
                HtmlTree.SetStyle(b, "margin-left", format.LeftIndent > 0 ? Px(format.LeftIndent) : null);
                HtmlTree.SetStyle(b, "margin-right", format.RightIndent > 0 ? Px(format.RightIndent) : null);
                switch (format.Special)
                {
                    case HtmlSpecialIndent.FirstLine when format.SpecialBy > 0:
                        HtmlTree.SetStyle(b, "text-indent", Px(format.SpecialBy));
                        HtmlTree.SetStyle(b, "padding-left", null);
                        break;
                    case HtmlSpecialIndent.Hanging when format.SpecialBy > 0:
                        HtmlTree.SetStyle(b, "text-indent", Px(-format.SpecialBy));
                        HtmlTree.SetStyle(b, "padding-left", Px(format.SpecialBy));
                        break;
                    default:
                        HtmlTree.SetStyle(b, "text-indent", null);
                        HtmlTree.SetStyle(b, "padding-left", null);
                        break;
                }
                HtmlTree.SetStyle(b, "margin-top", format.SpaceBefore > 0 ? Px(format.SpaceBefore) : b.Name == "p" ? null : null);
                HtmlTree.SetStyle(b, "margin-bottom", format.SpaceAfter >= 0 ? Px(format.SpaceAfter) : null);
                HtmlTree.SetStyle(b, "line-height", format.LineSpacing switch
                {
                    HtmlLineSpacing.OnePointFive => "1.5",
                    HtmlLineSpacing.Double => "2",
                    HtmlLineSpacing.Multiple when format.LineSpacingValue > 0 => format.LineSpacingValue.ToString("0.##", CultureInfo.InvariantCulture),
                    _ => null
                });
            }
        });
    }

    /// <summary>Reads the Paragraph dialog values from the first selected paragraph's own style.</summary>
    /// <param name="styles">An optional resolver used for values set by stylesheets (spacing after).</param>
    /// <returns>The values.</returns>
    public HtmlParagraphFormat GetParagraphFormat(HtmlStyleResolver? styles = null)
    {
        var block = HtmlTree.Block(HtmlTree.Normalize(_selection.Start).Node);
        var computed = styles?.Resolve(block);
        double indent = Pixels(block, "text-indent");
        double lineHeight = double.TryParse(CssDeclarations.Get(block.GetAttribute("style"), "line-height"), NumberStyles.Float, CultureInfo.InvariantCulture, out double lh) ? lh : 0;
        string? after = CssDeclarations.Get(block.GetAttribute("style"), "margin-bottom");
        return new HtmlParagraphFormat
        {
            Alignment = computed?.TextAlign ?? (CssDeclarations.Get(block.GetAttribute("style"), "text-align") switch
            {
                "center" => CssTextAlign.Center,
                "right" => CssTextAlign.Right,
                "justify" => CssTextAlign.Justify,
                _ => CssTextAlign.Left
            }),
            LeftIndent = Pixels(block, "margin-left"),
            RightIndent = Pixels(block, "margin-right"),
            Special = indent > 0 ? HtmlSpecialIndent.FirstLine : indent < 0 ? HtmlSpecialIndent.Hanging : HtmlSpecialIndent.None,
            SpecialBy = Math.Abs(indent),
            SpaceBefore = Pixels(block, "margin-top"),
            SpaceAfter = after is not null ? Pixels(block, "margin-bottom") : computed?.Margin.Bottom.Resolve(0) ?? 0,
            LineSpacing = lineHeight switch
            {
                0 => HtmlLineSpacing.Single,
                1.5 => HtmlLineSpacing.OnePointFive,
                2 => HtmlLineSpacing.Double,
                _ => HtmlLineSpacing.Multiple
            },
            LineSpacingValue = lineHeight > 0 ? lineHeight : 1,
        };
    }

    // ------------------------------------------------------------------------------------------------ links

    /// <summary>Inserts or changes a link. With a selection the selected text becomes the link; at a caret inside a link
    /// the address changes; otherwise the text (or the address) is inserted as a new link.</summary>
    /// <param name="href">An http, https, mailto or # address.</param>
    /// <param name="text">The link text for a new link.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertLink(string href, string? text = null)
    {
        var safe = HtmlSanitizer.SafeHref(href);
        if (safe is null) return CommandResult.Rejected("Only http, https, mailto and # links are allowed.");
        if (_selection.IsCollapsed)
        {
            return Mutate(HtmlCommands.Link, () =>
            {
                var existing = HtmlTree.Ancestor(HtmlTree.Normalize(_selection.Focus).Node, e => e.Name == "a");
                if (existing is not null)
                {
                    existing.SetAttribute("href", safe);
                    return CommandResult.Success;
                }
                var a = new HtmlElement("a");
                a.SetAttribute("href", safe);
                var t = a.Append(new HtmlText(string.IsNullOrEmpty(text) ? safe : text));
                InsertInline(a);
                SetCaret(HtmlPosition.After(a));
                _ = t;
                return CommandResult.Success;
            });
        }
        return RangeEdit(HtmlCommands.Link, leaves =>
        {
            foreach (var leaf in leaves)
            {
                for (var p = leaf.Parent; p is not null && !HtmlTree.IsTextBlock(p);)
                {
                    var next = p.Parent;
                    if (p.Name == "a") HtmlTree.Isolate(leaf, p).Unwrap();
                    p = next;
                }
                var a = new HtmlElement("a");
                a.SetAttribute("href", safe);
                Wrap(leaf, a);
            }
        });
    }

    /// <summary>Removes the links at the caret or in the selection, keeping their text.</summary>
    /// <returns>The result.</returns>
    public CommandResult RemoveLink() => Mutate(HtmlCommands.Unlink, () =>
    {
        int a = GlobalOffset(_selection.Anchor), f = GlobalOffset(_selection.Focus);
        var links = new HashSet<HtmlElement>();
        if (HtmlTree.Ancestor(HtmlTree.Normalize(_selection.Focus).Node, e => e.Name == "a") is { } atCaret) links.Add(atCaret);
        if (!_selection.IsCollapsed)
            foreach (var leaf in HtmlTree.Leaves(_selection.Start, _selection.End))
                if (HtmlTree.Ancestor(leaf, e => e.Name == "a") is { } l) links.Add(l);
        foreach (var l in links) l.Unwrap();
        HtmlTree.MergeText(Document.Root);
        _selection = new HtmlSelection(FromGlobalOffset(a), FromGlobalOffset(f));
        return CommandResult.Success;
    });

    // ------------------------------------------------------------------------------------------------ state

    /// <summary>Gets the formatting at the caret or the start of the selection.</summary>
    /// <param name="styles">An optional resolver for computed values (font, alignment, bold from stylesheets).</param>
    /// <returns>The state.</returns>
    public HtmlFormatState GetFormatState(HtmlStyleResolver? styles = null)
    {
        var start = HtmlTree.Normalize(_selection.Start);
        HtmlNode probe = start.Node;
        if (start.Node is HtmlElement el && el.Children.Count > 0)
            probe = start.Offset < el.Children.Count ? el.Children[start.Offset] : el.Children[^1];
        var element = probe as HtmlElement ?? probe.Parent ?? Document.Root;
        if (HtmlTree.IsAtom(element) && element.Parent is not null && probe == element) element = element.Parent;
        var computed = styles?.Resolve(element);
        var block = HtmlTree.Block(element);
        bool Has(string tag) => _pending.Any(p => Equivalents(tag).Contains(p.Name)) ||
                                HasFormatFrom(probe is HtmlText pt ? pt.Parent : element, tag);
        HtmlElement? image = null;
        if (!_selection.IsCollapsed && start.Node is HtmlElement se && start.Offset < se.Children.Count &&
            se.Children[start.Offset] is HtmlElement { Name: "img" } img && HtmlPosition.Compare(HtmlPosition.After(img), _selection.End) == 0)
            image = img;
        var list = HtmlTree.Ancestor(element, e => e.Name is "ul" or "ol");
        return new HtmlFormatState
        {
            Bold = Has("b") || computed?.Bold == true && !HtmlTags.IsHeading(block.Name) && block.Name != "th",
            Italic = Has("i") || computed?.Italic == true,
            Underline = Has("u") || computed?.TextDecoration.HasFlag(CssTextDecoration.Underline) == true && HtmlTree.Ancestor(element, e => e.Name == "a") is null,
            Strikethrough = Has("s") || computed?.TextDecoration.HasFlag(CssTextDecoration.LineThrough) == true,
            Subscript = Has("sub"),
            Superscript = Has("sup"),
            BlockStyle = HtmlTags.IsHeading(block.Name) ? block.Name :
                block.Name == "blockquote" || block.Ancestors().Any(a => a.Name == "blockquote") ? "blockquote" : "p",
            ClassName = block.GetAttribute("class"),
            FontFamily = computed?.FontFamilies.FirstOrDefault() ?? CssDeclarations.Get(element.GetAttribute("style"), "font-family")?.Trim('"'),
            FontSizePoints = computed is null ? null : Math.Round(computed.FontSize * 72 / 96 * 2) / 2,
            Alignment = computed?.TextAlign ?? CssTextAlign.Left,
            List = list?.Name,
            InTable = HtmlTree.Ancestor(element, e => e.Name is "td" or "th") is not null,
            LinkHref = HtmlTree.Ancestor(element, e => e.Name == "a")?.GetAttribute("href"),
            SelectedImage = image,
        };
    }
}
