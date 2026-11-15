using System.Globalization;
using Em.Editing;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;

namespace Em.Controls.Html.Editing;

public sealed partial class HtmlSession
{
    private const string TypingKey = "typing";

    /// <summary>Types text at the caret, replacing the selection. Line feeds start new paragraphs.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = new string(text.Where(c => !char.IsControl(c) || c is '\n' or '\t').ToArray()).Replace('\t', ' ');
        if (text.Length == 0) return CommandResult.Success;
        var pending = _pending.ToList();
        return Mutate(HtmlCommands.Paste, () =>
        {
            DeleteSelectionCore();
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) InsertParagraphCore();
                if (lines[i].Length > 0) InsertTextCore(lines[i], i == 0 ? pending : []);
            }
            return CommandResult.Success;
        }, text.Contains(' ') || text.Contains('\n') ? null : TypingKey);
    }

    private void InsertTextCore(string text, IReadOnlyList<HtmlElement> pending)
    {
        var caret = EnsureInBlock(_selection.Focus);
        if (pending.Count > 0)
        {
            // Pending formatting from a caret toggle wraps the new text.
            var (parent, index) = HtmlTree.Boundary(caret);
            HtmlElement outer = pending[0].CloneShallow(false), inner = outer;
            foreach (var p in pending.Skip(1))
                inner = inner.Append(p.CloneShallow(false));
            var node = inner.Append(new HtmlText(text));
            parent.Insert(index, outer);
            SetCaret(new HtmlPosition(node, text.Length));
            return;
        }
        caret = HtmlTree.Snap(caret);
        if (caret.Node is HtmlText t)
        {
            t.Text = t.Text[..caret.Offset] + text + t.Text[caret.Offset..];
            SetCaret(new HtmlPosition(t, caret.Offset + text.Length));
        }
        else
        {
            var e = (HtmlElement)caret.Node;
            var n = new HtmlText(text);
            e.Insert(caret.Offset, n);
            SetCaret(new HtmlPosition(n, text.Length));
        }
    }

    /// <summary>Puts a position inside a text block: content typed directly into the body or a list gets a paragraph.</summary>
    private HtmlPosition EnsureInBlock(HtmlPosition p)
    {
        p = HtmlTree.Normalize(p);
        var container = p.Node as HtmlElement ?? p.Node.Parent!;
        if (container.Name is "body" or "blockquote" or "div" && p.Node is HtmlElement && !HasInlineAround(container, p.Offset))
        {
            var para = new HtmlElement("p");
            container.Insert(p.Offset, para);
            return new HtmlPosition(para, 0);
        }
        if (container.Name is "ul" or "ol")
        {
            var li = new HtmlElement("li");
            container.Insert(p.Node is HtmlElement ? p.Offset : container.Children.Count, li);
            return new HtmlPosition(li, 0);
        }
        if (container.Name is "table" or "tbody" or "thead" or "tfoot" or "tr")
        {
            var cell = container.Descendants().OfType<HtmlElement>().FirstOrDefault(c => c.Name is "td" or "th");
            if (cell is not null) return new HtmlPosition(cell, 0);
        }
        return p;
    }

    private static bool HasInlineAround(HtmlElement container, int offset)
    {
        bool Inline(int i) => i >= 0 && i < container.Children.Count &&
                              (container.Children[i] is HtmlText || container.Children[i] is HtmlElement e && !HtmlTags.IsBlock(e.Name));
        return Inline(offset - 1) || Inline(offset);
    }

    /// <summary>Starts a new paragraph at the caret (Enter). In a list it starts a new item; Enter in an empty item leaves
    /// the list, and Enter in an empty last paragraph of a quote leaves the quote. In a table cell it adds a row below the current row and moves the caret to the same column; Enter in an
    /// empty last row removes that row and moves the caret to a paragraph after the table. When the table tool is hidden,
    /// Enter in a cell inserts a line break instead, as it always does in a caption.</summary>
    /// <returns>The result.</returns>
    public CommandResult InsertParagraph() => Mutate(HtmlCommands.Paste, () =>
    {
        DeleteSelectionCore();
        InsertParagraphCore();
        return CommandResult.Success;
    });

    private void InsertParagraphCore()
    {
        var caret = EnsureInBlock(_selection.Focus);
        var block = HtmlTree.Block(caret.Node);
        if (block.Name != "li" && Tools.HasFlag(HtmlEditorTools.Table) && CurrentCell(caret) is { } cell)
        {
            EnterInCell(cell);
            return;
        }
        if (block.Name is "td" or "th" or "caption" or "body")
        {
            if (block.Name == "body")
            {
                var para = new HtmlElement("p");
                var (bp, bi) = HtmlTree.Boundary(caret);
                bp.Insert(bi, para);
                SetCaret(new HtmlPosition(para, 0));
                return;
            }
            InsertLineBreakCore();
            return;
        }
        if (block.Name == "li" && IsEmptyBlock(block))
        {
            OutdentListItem(block);
            return;
        }
        if (block.Parent is { Name: "blockquote" } quote && IsEmptyBlock(block) && Neighbour(block, true) is null)
        {
            // Enter in an empty last paragraph of a quote leaves the quote, like an empty list item leaves the list.
            block.Remove();
            quote.Parent!.Insert(quote.Index + 1, block);
            if (!quote.Children.Any(n => n is not HtmlText t || !string.IsNullOrWhiteSpace(t.Text))) quote.Remove();
            SetCaret(new HtmlPosition(block, 0));
            return;
        }
        var boundary = HtmlTree.Boundary(caret);
        int index = HtmlTree.SplitUpTo(boundary, block);
        var right = block.CloneShallow(false);
        right.RemoveAttribute("id");
        foreach (var c in block.Children.Skip(index).ToArray()) right.Append(c);
        block.Parent!.Insert(block.Index + 1, right);
        // A heading continues as a normal paragraph when split at its end.
        if (HtmlTags.IsHeading(block.Name) && IsEmptyBlock(right)) right.Rename("p");
        HtmlTree.CleanEmptyInline(block);
        HtmlTree.CleanEmptyInline(right);
        // Keep nested lists in the new item.
        SetCaret(FirstCaretIn(right));
    }

    private static bool IsEmptyBlock(HtmlElement block) =>
        !block.Descendants().Any(n => n is HtmlText t && t.Text.Length > 0 || n is HtmlElement e && HtmlTree.IsAtom(e) && e.Name != "br" ||
                                      n is HtmlElement { Name: "ul" or "ol" or "table" });

    private static HtmlPosition FirstCaretIn(HtmlElement e)
    {
        foreach (var n in e.Descendants())
        {
            if (n is HtmlText t && !t.Ancestors().Any(a => a.IsField)) return new HtmlPosition(t, 0);
            if (n is HtmlElement x && HtmlTree.IsAtom(x)) return HtmlPosition.Before(x);
            if (n is HtmlElement { Name: "ul" or "ol" or "table" or "p" }) break;
        }
        return new HtmlPosition(e, 0);
    }

    private static HtmlPosition LastCaretIn(HtmlElement e)
    {
        foreach (var n in e.Descendants().Reverse())
        {
            if (n is HtmlText t && !t.Ancestors().Any(a => a.IsField)) return new HtmlPosition(t, t.Text.Length);
            if (n is HtmlElement x && HtmlTree.IsAtom(x) && !x.Ancestors().Any(a => a.IsField)) return x.Name == "br" ? HtmlPosition.Before(x) : HtmlPosition.After(x);
        }
        return new HtmlPosition(e, e.Children.Count);
    }

    /// <summary>Inserts a line break at the caret (Shift+Enter).</summary>
    /// <returns>The result.</returns>
    public CommandResult InsertLineBreak() => Mutate(HtmlCommands.Paste, () =>
    {
        DeleteSelectionCore();
        InsertLineBreakCore();
        return CommandResult.Success;
    });

    private void InsertLineBreakCore()
    {
        var caret = EnsureInBlock(_selection.Focus);
        var (parent, index) = HtmlTree.Boundary(caret);
        var br = new HtmlElement("br");
        parent.Insert(index, br);
        SetCaret(HtmlTree.Snap(HtmlPosition.After(br)));
        if (_selection.Focus.Node is HtmlElement)
            SetCaret(HtmlPosition.After(br));
    }

    /// <summary>Deletes the selection, or the character, picture, field or line break before the caret (Backspace).
    /// At the start of a block it joins the block to the previous one; at the start of a list item it leaves the list.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteBackward() => Mutate(HtmlCommands.Cut, () =>
    {
        if (!_selection.IsCollapsed) { DeleteSelectionCore(); return CommandResult.Success; }
        var caret = HtmlTree.Normalize(_selection.Focus);
        if (caret.Node is HtmlText t && caret.Offset > 0)
        {
            int start = PreviousGrapheme(t.Text, caret.Offset);
            t.Text = t.Text[..start] + t.Text[caret.Offset..];
            SetCaret(new HtmlPosition(t, start));
            if (t.Text.Length == 0) CollapseEmpty(t);
            return CommandResult.Success;
        }
        var block = HtmlTree.Block(caret.Node);
        var prev = PreviousLeaf(caret, block);
        if (prev is HtmlText pt)
        {
            int start = PreviousGrapheme(pt.Text, pt.Text.Length);
            pt.Text = pt.Text[..start];
            SetCaret(new HtmlPosition(pt, start));
            if (pt.Text.Length == 0) CollapseEmpty(pt);
            return CommandResult.Success;
        }
        if (prev is HtmlElement atom)
        {
            var parent = atom.Parent!;
            int at = atom.Index;
            atom.Remove();
            SetCaret(HtmlTree.Snap(new HtmlPosition(parent, at)));
            return CommandResult.Success;
        }
        // At the start of the block.
        if (block.Name == "li") { OutdentListItem(block); return CommandResult.Success; }
        if (MarginLeft(block) > 0) { ShiftMargin(block, -IndentStep); return CommandResult.Success; }
        if (block.Name is "td" or "th" or "body" or "caption") return CommandResult.Success;
        var previous = PreviousBlock(block);
        if (previous is null || previous.Name is "td" or "th" || HtmlTree.Ancestor(previous, e => e.Name == "table") is not null &&
            HtmlTree.Ancestor(block, e => e.Name == "table") != HtmlTree.Ancestor(previous, e => e.Name == "table"))
        {
            if (previous is null && block.Name is not "p" && block.Parent is { Name: "body" }) block.Rename("p");
            return CommandResult.Success;
        }
        var join = LastCaretIn(previous);
        MergeBlockInto(block, previous);
        SetCaret(HtmlTree.Snap(join));
        return CommandResult.Success;
    });

    /// <summary>Deletes the selection, or the character or atom after the caret (Delete). At the end of a block it joins
    /// the next block into this one.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteForward() => Mutate(HtmlCommands.Cut, () =>
    {
        if (!_selection.IsCollapsed) { DeleteSelectionCore(); return CommandResult.Success; }
        var caret = HtmlTree.Normalize(_selection.Focus);
        if (caret.Node is HtmlText t && caret.Offset < t.Text.Length)
        {
            int end = NextGrapheme(t.Text, caret.Offset);
            t.Text = t.Text[..caret.Offset] + t.Text[end..];
            if (t.Text.Length == 0) CollapseEmpty(t);
            return CommandResult.Success;
        }
        var block = HtmlTree.Block(caret.Node);
        var next = NextLeaf(caret, block);
        if (next is HtmlText nt)
        {
            int end = NextGrapheme(nt.Text, 0);
            nt.Text = nt.Text[end..];
            if (nt.Text.Length == 0) CollapseEmpty(nt);
            return CommandResult.Success;
        }
        if (next is HtmlElement atom)
        {
            atom.Remove();
            return CommandResult.Success;
        }
        if (block.Name is "td" or "th" or "body" or "caption") return CommandResult.Success;
        var following = NextBlock(block);
        if (following is null || following.Name is "td" or "th" || HtmlTree.Ancestor(following, e => e.Name == "table") is not null &&
            HtmlTree.Ancestor(following, e => e.Name == "table") != HtmlTree.Ancestor(block, e => e.Name == "table"))
            return CommandResult.Success;
        MergeBlockInto(following, block);
        SetCaret(HtmlTree.Snap(caret));
        return CommandResult.Success;
    });

    private void CollapseEmpty(HtmlText t)
    {
        var parent = t.Parent!;
        int index = t.Index;
        // Keep the caret where the text was; remove empty inline wrappers around it.
        var inline = parent;
        while (inline.Parent is not null && !HtmlTags.IsBlock(inline.Name) && inline.Name != "body" && inline.Children.Count == 1 && !inline.IsField)
        {
            index = inline.Index;
            var up = inline.Parent;
            inline.Remove();
            inline = up;
        }
        if (t.Parent is not null && t.Text.Length == 0)
        {
            index = t.Index;
            t.Remove();
            inline = parent;
        }
        SetCaret(HtmlTree.Snap(new HtmlPosition(inline, Math.Min(index, inline.Children.Count))));
    }

    private static int PreviousGrapheme(string s, int offset)
    {
        if (offset <= 0) return 0;
        var starts = StringInfo.ParseCombiningCharacters(s[..offset]);
        return starts.Length == 0 ? 0 : starts[^1];
    }

    private static int NextGrapheme(string s, int offset)
    {
        if (offset >= s.Length) return s.Length;
        var starts = StringInfo.ParseCombiningCharacters(s[offset..]);
        return starts.Length > 1 ? offset + starts[1] : s.Length;
    }

    private static HtmlNode? PreviousLeaf(HtmlPosition caret, HtmlElement block)
    {
        var (mark, cleanup) = Marker(caret);
        HtmlNode? result = null;
        foreach (var n in block.Descendants())
        {
            if (n == mark) break;
            if (n.Ancestors().Any(a => a.IsField)) continue;
            if (n is HtmlText t && t.Text.Length > 0) result = t;
            else if (n is HtmlElement e && HtmlTree.IsAtom(e)) result = e;
            else if (n is HtmlElement { Name: "p" or "li" or "ul" or "ol" or "table" or "div" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" }) result = null;
        }
        cleanup();
        return result;
    }

    private static HtmlNode? NextLeaf(HtmlPosition caret, HtmlElement block)
    {
        var (mark, cleanup) = Marker(caret);
        HtmlNode? result = null;
        bool after = false;
        foreach (var n in block.Descendants())
        {
            if (n == mark) { after = true; continue; }
            if (!after || n.Ancestors().Any(a => a.IsField)) continue;
            if (n is HtmlElement { Name: "p" or "li" or "ul" or "ol" or "table" or "div" or "blockquote" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" }) break;
            if (n is HtmlText t && t.Text.Length > 0) { result = t; break; }
            if (n is HtmlElement e && HtmlTree.IsAtom(e)) { result = e; break; }
        }
        cleanup();
        return result;
    }

    private static (HtmlNode Mark, Action Cleanup) Marker(HtmlPosition caret)
    {
        var (parent, index) = HtmlTree.Boundary(caret);
        var mark = new HtmlText(string.Empty);
        parent.Insert(index, mark);
        return (mark, () =>
        {
            var p = mark.Parent;
            mark.Remove();
            if (p is not null) HtmlTree.MergeText(p);
        });
    }

    private HtmlElement? PreviousBlock(HtmlElement block)
    {
        HtmlElement? previous = null;
        foreach (var e in Document.Root.Elements())
        {
            if (e == block) return previous;
            if (block.Ancestors().Contains(e)) continue;
            if (HtmlTree.IsTextBlock(e) && !e.Elements().Any(HtmlTree.IsTextBlock)) previous = e;
        }
        return previous;
    }

    private HtmlElement? NextBlock(HtmlElement block)
    {
        bool after = false;
        foreach (var e in Document.Root.Elements())
        {
            if (e == block) { after = true; continue; }
            if (!after || block.Ancestors().Contains(e) || e.Ancestors().Contains(block)) continue;
            if (HtmlTree.IsTextBlock(e) && !e.Elements().Any(HtmlTree.IsTextBlock)) return e;
        }
        return null;
    }

    private static void MergeBlockInto(HtmlElement source, HtmlElement target)
    {
        // Nested lists of the source item stay under the target item.
        foreach (var c in source.Children.ToArray())
            target.Append(c);
        var parent = source.Parent;
        source.Remove();
        if (parent is not null && parent.Name is "ul" or "ol" or "blockquote" && parent.Children.Count == 0) parent.Remove();
        HtmlTree.MergeSiblings(target);
    }

    /// <summary>Deletes the selected content.</summary>
    /// <returns>The result.</returns>
    public CommandResult DeleteSelection() => Mutate(HtmlCommands.Cut, () => { DeleteSelectionCore(); return CommandResult.Success; });

    private void DeleteSelectionCore()
    {
        if (_selection.IsCollapsed) return;
        var caret = HtmlTree.DeleteRange(_selection.Start, _selection.End);
        SetCaret(caret);
    }

    /// <summary>Cuts the selection: returns its HTML and deletes it.</summary>
    /// <param name="html">The cut HTML.</param>
    /// <returns>The result.</returns>
    public CommandResult Cut(out string html)
    {
        html = GetSelectedHtml();
        return DeleteSelection();
    }

    /// <summary>Pastes HTML at the caret after cleaning it (Word and browser markup) and sanitizing it with the visible
    /// tools: hidden kinds of content are dropped or flattened.</summary>
    /// <param name="html">The clipboard HTML, a CF_HTML block or a plain fragment.</param>
    /// <returns>The result.</returns>
    public CommandResult PasteHtml(string html)
    {
        var fragment = HtmlParser.Parse(HtmlPasteCleaner.Clean(html, SanitizerOptions), SanitizerOptions with { MaxImageBytes = MaxImageBytes });
        if (!Tools.HasFlag(HtmlEditorTools.TextStyle) || !Tools.HasFlag(HtmlEditorTools.Font) || !Tools.HasFlag(HtmlEditorTools.Color))
            StripHiddenFormatting(fragment.Root);
        return Mutate(HtmlCommands.Paste, () =>
        {
            DeleteSelectionCore();
            InsertFragment(fragment.Root);
            return CommandResult.Success;
        });
    }

    private void StripHiddenFormatting(HtmlElement root)
    {
        foreach (var e in root.Elements().ToList())
        {
            if (!Tools.HasFlag(HtmlEditorTools.TextStyle) && e.Name is "b" or "strong" or "i" or "em" or "u" or "s" or "del") e.Unwrap();
            else if (!Tools.HasFlag(HtmlEditorTools.Script) && e.Name is "sub" or "sup") e.Unwrap();
            if (e.Parent is null) continue;
            if (!Tools.HasFlag(HtmlEditorTools.Font)) { HtmlTree.SetStyle(e, "font-family", null); HtmlTree.SetStyle(e, "font-size", null); }
            if (!Tools.HasFlag(HtmlEditorTools.Color)) { HtmlTree.SetStyle(e, "color", null); HtmlTree.SetStyle(e, "background-color", null); }
            if (e.Name == "span" && e.Attributes.Count == 0) e.Unwrap();
        }
    }

    /// <summary>Pastes plain text: each line becomes a paragraph (Ctrl+Shift+V).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The result.</returns>
    public CommandResult PastePlainText(string text)
    {
        text = (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');
        if (!text.Contains('\n')) return Mutate(HtmlCommands.PastePlain, () =>
        {
            DeleteSelectionCore();
            InsertTextCore(text.Replace('\t', ' '), []);
            return CommandResult.Success;
        });
        var fragment = HtmlParser.Parse(HtmlPlainText.FromPlainText(text));
        return Mutate(HtmlCommands.PastePlain, () =>
        {
            DeleteSelectionCore();
            InsertFragment(fragment.Root);
            return CommandResult.Success;
        });
    }

    private void InsertFragment(HtmlElement source)
    {
        var nodes = source.Children.ToList();
        if (nodes.Count == 0) return;
        bool hasBlocks = nodes.Any(n => n is HtmlElement e && HtmlTags.IsBlock(e.Name));
        var caret = EnsureInBlock(_selection.Focus);
        if (!hasBlocks)
        {
            var (parent, index) = HtmlTree.Boundary(caret);
            foreach (var n in nodes) parent.Insert(index++, n);
            var last = nodes[^1];
            SetCaret(last is HtmlText lt ? new HtmlPosition(lt, lt.Text.Length) : HtmlPosition.After(last));
            HtmlTree.MergeText(parent);
            SetCaret(HtmlTree.Snap(_selection.Focus));
            return;
        }
        var block = HtmlTree.Block(caret.Node);
        if (block.Name is "td" or "th" or "caption" or "li")
        {
            // Blocks pasted into a cell or list item go inside it, after splitting at the caret.
            var (bp, bi) = HtmlTree.Boundary(caret);
            int at = HtmlTree.SplitUpTo((bp, bi), block);
            foreach (var n in nodes) block.Insert(at++, n);
            SetCaret(LastCaretIn(nodes.OfType<HtmlElement>().LastOrDefault() ?? block));
            return;
        }
        HtmlElement container;
        int insertAt;
        if (block.Name == "body")
        {
            var (bp, bi) = HtmlTree.Boundary(caret);
            container = bp;
            insertAt = bi;
        }
        else
        {
            var boundary = HtmlTree.Boundary(caret);
            int split = HtmlTree.SplitUpTo(boundary, block);
            var right = block.CloneShallow(false);
            foreach (var c in block.Children.Skip(split).ToArray()) right.Append(c);
            container = block.Parent!;
            insertAt = block.Index + 1;
            container.Insert(insertAt, right);
            if (IsEmptyBlock(right)) right.Remove();
            if (IsEmptyBlock(block) && !block.Children.OfType<HtmlElement>().Any(e => e.Name == "br"))
            {
                insertAt = block.Index;
                block.Remove();
            }
        }
        foreach (var n in nodes) container.Insert(insertAt++, n);
        var lastEl = nodes.OfType<HtmlElement>().LastOrDefault();
        SetCaret(lastEl is not null ? LastCaretIn(lastEl) : new HtmlPosition(container, insertAt));
    }

    /// <summary>Replaces the whole content with edited source as one undoable change (leaving Source view). The markup
    /// is sanitized; hidden tools do not apply, as for stored content.</summary>
    /// <param name="html">The new fragment.</param>
    /// <returns>The result.</returns>
    public CommandResult SetHtml(string? html)
    {
        var parsed = HtmlParser.Parse(html, new HtmlSanitizerOptions { AllowImageUrl = AllowImageUrl });
        return Mutate(HtmlCommands.Paste, () =>
        {
            ReplaceContent(parsed.Root);
            SetCaret(FirstCaret());
            return CommandResult.Success;
        });
    }

    /// <summary>Inserts a report field chip at the caret.</summary>
    /// <param name="name">The field name.</param>
    /// <param name="caption">The caption shown in the chip.</param>
    /// <returns>The result.</returns>
    public CommandResult InsertField(string name, string caption)
    {
        if (string.IsNullOrWhiteSpace(name)) return CommandResult.Rejected("A field name is required.");
        return Mutate(HtmlCommands.Field, () =>
        {
            DeleteSelectionCore();
            var span = new HtmlElement("span");
            span.SetAttribute("data-field", name.Trim());
            span.Append(new HtmlText(string.IsNullOrEmpty(caption) ? name.Trim() : caption));
            InsertInline(span);
            return CommandResult.Success;
        });
    }

    private void InsertInline(HtmlElement element)
    {
        var caret = EnsureInBlock(_selection.Focus);
        var (parent, index) = HtmlTree.Boundary(caret);
        parent.Insert(index, element);
        SetCaret(HtmlPosition.After(element));
    }

    /// <summary>Inserts a picture embedded as a data URI. Only PNG, JPEG and GIF files are accepted (checked by
    /// signature), up to <see cref="MaxImageBytes"/>.</summary>
    /// <param name="data">The file bytes.</param>
    /// <param name="alt">The alternative text.</param>
    /// <returns>The result; rejected for other formats or files that are too large.</returns>
    public CommandResult InsertImage(byte[] data, string? alt = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (HtmlImageFormat.Detect(data) == HtmlImageKind.None)
            return CommandResult.Rejected("Only PNG, JPEG and GIF pictures can be inserted.");
        if (data.Length > MaxImageBytes)
            return CommandResult.Rejected($"The picture is larger than {MaxImageBytes / 1024} KB.");
        return Mutate(HtmlCommands.Picture, () =>
        {
            DeleteSelectionCore();
            var img = new HtmlElement("img");
            img.SetAttribute("src", HtmlImageFormat.ToDataUri(data));
            if (!string.IsNullOrEmpty(alt)) img.SetAttribute("alt", alt);
            InsertInline(img);
            return CommandResult.Success;
        });
    }

    /// <summary>Sets the displayed size of a picture in CSS pixels; null removes the attribute.</summary>
    /// <param name="image">The img element.</param>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <returns>The result.</returns>
    public CommandResult SetImageSize(HtmlElement image, double? width, double? height) => Mutate(HtmlCommands.Picture, () =>
    {
        if (image.Name != "img") return CommandResult.Rejected("The element is not a picture.");
        image.SetAttribute("width", width is { } w ? Math.Max(1, (int)Math.Round(w)).ToString(CultureInfo.InvariantCulture) : null);
        image.SetAttribute("height", height is { } h ? Math.Max(1, (int)Math.Round(h)).ToString(CultureInfo.InvariantCulture) : null);
        HtmlTree.SetStyle(image, "width", null);
        HtmlTree.SetStyle(image, "height", null);
        return CommandResult.Success;
    });

    /// <summary>Sets the alternative text of a picture.</summary>
    /// <param name="image">The img element.</param>
    /// <param name="alt">The text; null or empty removes it.</param>
    /// <returns>The result.</returns>
    public CommandResult SetImageAlt(HtmlElement image, string? alt) => Mutate(HtmlCommands.Picture, () =>
    {
        if (image.Name != "img") return CommandResult.Rejected("The element is not a picture.");
        image.SetAttribute("alt", string.IsNullOrEmpty(alt) ? null : alt);
        return CommandResult.Success;
    });

    /// <summary>Removes an element such as a selected picture.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The result.</returns>
    public CommandResult RemoveElement(HtmlElement element) => Mutate(HtmlCommands.Cut, () =>
    {
        if (element.Parent is null) return CommandResult.Rejected("The element is not in the content.");
        var parent = element.Parent;
        int index = element.Index;
        element.Remove();
        SetCaret(HtmlTree.Snap(new HtmlPosition(parent, index)));
        return CommandResult.Success;
    });

    // ------------------------------------------------------------------------------------------------ find

    /// <summary>Finds the next occurrence of text after a position, wrapping around to the start.</summary>
    /// <param name="query">The text to find.</param>
    /// <param name="matchCase">Whether case must match.</param>
    /// <param name="wholeWord">Whether the match must be a whole word.</param>
    /// <param name="backwards">Whether to search towards the start.</param>
    /// <returns>The matching range, or null.</returns>
    public HtmlSelection? Find(string query, bool matchCase = false, bool wholeWord = false, bool backwards = false)
    {
        if (string.IsNullOrEmpty(query)) return null;
        var matches = FindAll(query, matchCase, wholeWord);
        if (matches.Count == 0) return null;
        var from = backwards ? _selection.Start : _selection.End;
        if (backwards)
        {
            for (int i = matches.Count - 1; i >= 0; i--)
                if (HtmlPosition.Compare(matches[i].End, from) <= 0 && !(HtmlPosition.Compare(matches[i].Start, _selection.Start) == 0 && !_selection.IsCollapsed))
                    return matches[i];
            return matches[^1];
        }
        foreach (var m in matches)
            if (HtmlPosition.Compare(m.Start, from) >= 0) return m;
        return matches[0];
    }

    /// <summary>Finds every occurrence of text. A match stays inside one block and may cross formatting.</summary>
    /// <param name="query">The text to find.</param>
    /// <param name="matchCase">Whether case must match.</param>
    /// <param name="wholeWord">Whether the match must be a whole word.</param>
    /// <returns>The matches in document order.</returns>
    public IReadOnlyList<HtmlSelection> FindAll(string query, bool matchCase = false, bool wholeWord = false)
    {
        var result = new List<HtmlSelection>();
        if (string.IsNullOrEmpty(query)) return result;
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        foreach (var block in Document.Root.Elements().Where(e => HtmlTree.IsTextBlock(e)).Prepend(Document.Root))
        {
            var map = new List<(HtmlText Node, int Offset)>();
            var sb = new System.Text.StringBuilder();
            foreach (var n in block.Children.SelectMany(c => c is HtmlElement ce ? ce.Descendants().Prepend(ce) : new[] { c }))
            {
                if (n is HtmlElement e && HtmlTree.IsTextBlock(e)) break;
                if (n is not HtmlText t || t.Ancestors().Any(a => a.IsField)) continue;
                for (int i = 0; i < t.Text.Length; i++)
                {
                    sb.Append(t.Text[i]);
                    map.Add((t, i));
                }
            }
            var text = sb.ToString();
            int at = 0;
            while ((at = text.IndexOf(query, at, comparison)) >= 0)
            {
                int end = at + query.Length;
                bool ok = !wholeWord || (at == 0 || !char.IsLetterOrDigit(text[at - 1])) && (end >= text.Length || !char.IsLetterOrDigit(text[end]));
                if (ok)
                {
                    var s = new HtmlPosition(map[at].Node, map[at].Offset);
                    var last = map[end - 1];
                    result.Add(new HtmlSelection(s, new HtmlPosition(last.Node, last.Offset + 1)));
                }
                at = end > at ? end : at + 1;
            }
        }
        return result;
    }

    /// <summary>Replaces the current selection when it matches the query, then selects the next match.</summary>
    /// <param name="query">The text to find.</param>
    /// <param name="replacement">The replacement text.</param>
    /// <param name="matchCase">Whether case must match.</param>
    /// <param name="wholeWord">Whether the match must be a whole word.</param>
    /// <returns>The result.</returns>
    public CommandResult Replace(string query, string replacement, bool matchCase = false, bool wholeWord = false)
    {
        var current = FindAll(query, matchCase, wholeWord).FirstOrDefault(m =>
            HtmlPosition.Compare(m.Start, _selection.Start) == 0 && HtmlPosition.Compare(m.End, _selection.End) == 0);
        if (current.Anchor.Node is null)
        {
            if (Find(query, matchCase, wholeWord) is { } next) Selection = next;
            return CommandResult.Success;
        }
        var r = Mutate(HtmlCommands.Replace, () =>
        {
            DeleteSelectionCore();
            if (replacement.Length > 0) InsertTextCore(replacement, []);
            return CommandResult.Success;
        });
        if (r.Accepted && Find(query, matchCase, wholeWord) is { } after) _selection = after;
        return r;
    }

    /// <summary>Replaces every occurrence as one undo step.</summary>
    /// <param name="query">The text to find.</param>
    /// <param name="replacement">The replacement text.</param>
    /// <param name="matchCase">Whether case must match.</param>
    /// <param name="wholeWord">Whether the match must be a whole word.</param>
    /// <returns>The number of replacements.</returns>
    public int ReplaceAll(string query, string replacement, bool matchCase = false, bool wholeWord = false)
    {
        int count = 0;
        Mutate(HtmlCommands.Replace, () =>
        {
            var matches = FindAll(query, matchCase, wholeWord);
            foreach (var m in matches.Reverse())
            {
                _selection = m;
                DeleteSelectionCore();
                if (replacement.Length > 0) InsertTextCore(replacement, []);
                count++;
            }
            return CommandResult.Success;
        });
        return count;
    }
}
