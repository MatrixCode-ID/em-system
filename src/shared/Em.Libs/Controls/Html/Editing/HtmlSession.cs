using Em.Editing;
using Em.Controls.Html.Css;
using Em.Controls.Html.IO;
using Em.Controls.Html.Model;
using Em.Controls.Html.Parsing;

namespace Em.Controls.Html.Editing;

/// <summary>A selection: an anchor (where it started) and a focus (where the caret is).</summary>
/// <param name="Anchor">The fixed end.</param>
/// <param name="Focus">The moving end, where the caret is drawn.</param>
public readonly record struct HtmlSelection(HtmlPosition Anchor, HtmlPosition Focus)
{
    /// <summary>Creates a collapsed selection (a caret).</summary>
    /// <param name="caret">The caret position.</param>
    /// <returns>The selection.</returns>
    public static HtmlSelection Caret(HtmlPosition caret) => new(caret, caret);

    /// <summary>Gets whether the selection is a caret.</summary>
    public bool IsCollapsed => HtmlPosition.Compare(Anchor, Focus) == 0;

    /// <summary>Gets the start in document order.</summary>
    public HtmlPosition Start => HtmlPosition.Compare(Anchor, Focus) <= 0 ? Anchor : Focus;

    /// <summary>Gets the end in document order.</summary>
    public HtmlPosition End => HtmlPosition.Compare(Anchor, Focus) <= 0 ? Focus : Anchor;
}

/// <summary>The renderer-neutral editing session of the HTML editor (plan 5.1 Editing): the fragment, the selection,
/// commands, undo and redo, read-only and hidden-tool enforcement. The WPF control drives it; tests and server code can
/// use it directly.</summary>
public sealed partial class HtmlSession
{
    private readonly List<Snapshot> _undo = [];
    private readonly List<Snapshot> _redo = [];
    private HtmlSelection _selection;
    private string? _coalesce;
    private readonly List<HtmlElement> _pending = [];

    private sealed record Snapshot(string Html, int[] Anchor, int[] Focus);

    /// <summary>Creates a session.</summary>
    /// <param name="html">The initial fragment; null is empty.</param>
    public HtmlSession(string? html = null)
    {
        Document = new HtmlDocument();
        Load(html);
    }

    /// <summary>Gets the fragment being edited. Its root element stays the same object for the life of the session.</summary>
    public HtmlDocument Document { get; }

    /// <summary>Gets or sets whether commands that change the content are rejected.</summary>
    public bool IsReadOnly { get; set; }

    /// <summary>Gets or sets the visible tool groups. Commands of hidden tools are rejected, and pasted content of those
    /// kinds is dropped or flattened.</summary>
    public HtmlEditorTools Tools { get; set; } = HtmlEditorTools.All;

    /// <summary>Gets or sets one indent step in CSS pixels. Must be greater than zero.</summary>
    public double IndentStep
    {
        get;
        set => field = value > 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "The indent step must be greater than zero.");
    } = 40;

    /// <summary>
    /// Gets or sets the longest <see cref="Html"/> an edit may produce, in characters; 0, the default, means no limit.
    /// An edit that makes the fragment longer than the limit is rejected and undone, and
    /// <see cref="SourceLengthExceeded"/> is raised. Edits that do not lengthen the fragment, undo and redo stay
    /// allowed, and <see cref="Load"/> keeps longer content as it is.
    /// </summary>
    public int MaxSourceLength
    {
        get;
        set => field = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "The maximum length cannot be negative.");
    }

    /// <summary>Raised when an edit is rejected because the fragment would exceed <see cref="MaxSourceLength"/>.</summary>
    public event EventHandler? SourceLengthExceeded;

    /// <summary>Gets or sets the largest picture accepted, in bytes.</summary>
    public int MaxImageBytes { get; set; } = 1024 * 1024;

    /// <summary>Gets or sets the deepest list nesting reached by Indent.</summary>
    public int MaxListDepth { get; set; } = 8;

    /// <summary>Gets or sets an additional picture URL rule passed to the sanitizer.</summary>
    public Func<string, bool>? AllowImageUrl { get; set; }

    /// <summary>Gets or sets the selection. Positions outside the fragment are clamped to its end.</summary>
    public HtmlSelection Selection
    {
        get => _selection;
        set
        {
            var a = Valid(value.Anchor);
            var f = Valid(value.Focus);
            _selection = new HtmlSelection(a, f);
            _coalesce = null;
            _pending.Clear();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Gets whether the content differs from the last <see cref="Load"/> or <see cref="AcceptChanges"/>.</summary>
    public bool HasChanges { get; private set; }

    /// <summary>Gets whether there is a change to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Gets whether there is a change to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Raised after the content changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised after the selection changes.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>Gets the content as a canonical HTML fragment.</summary>
    public string Html => HtmlSerializer.Serialize(Document);

    /// <summary>Gets the sanitizer options that follow the visible tools.</summary>
    public HtmlSanitizerOptions SanitizerOptions => new()
    {
        AllowImages = Tools.HasFlag(HtmlEditorTools.Picture),
        AllowLinks = Tools.HasFlag(HtmlEditorTools.Link),
        AllowTables = Tools.HasFlag(HtmlEditorTools.Table),
        AllowFields = Tools.HasFlag(HtmlEditorTools.Field),
        AllowImageUrl = AllowImageUrl,
    };

    /// <summary>Replaces the content, clears undo history and the change flag, and puts the caret at the start.
    /// Loading is not subject to hidden tools: stored content is shown as it is.</summary>
    /// <param name="html">The fragment; null is empty.</param>
    public void Load(string? html)
    {
        var parsed = HtmlParser.Parse(html, new HtmlSanitizerOptions { AllowImageUrl = AllowImageUrl });
        ReplaceContent(parsed.Root);
        _undo.Clear();
        _redo.Clear();
        HasChanges = false;
        _selection = HtmlSelection.Caret(FirstCaret());
        _coalesce = null;
        _pending.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Marks the current content as unchanged.</summary>
    public void AcceptChanges() => HasChanges = false;

    private void ReplaceContent(HtmlElement source)
    {
        Document.Root.ClearChildren();
        foreach (var c in source.Children.ToArray())
            Document.Root.Append(c);
    }

    private HtmlPosition FirstCaret()
    {
        var text = Document.Root.Descendants().OfType<HtmlText>().FirstOrDefault(t => !InsideField(t));
        if (text is not null) return new HtmlPosition(text, 0);
        var block = Document.Root.Elements().FirstOrDefault(HtmlTree.IsTextBlock);
        return block is not null ? new HtmlPosition(block, 0) : new HtmlPosition(Document.Root, 0);
    }

    private static bool InsideField(HtmlNode n) => n.Ancestors().Any(a => a.IsField);

    private HtmlPosition Valid(HtmlPosition p) =>
        p.Node is not null && p.IsValidIn(Document.Root) ? HtmlTree.Normalize(p) : new HtmlPosition(Document.Root, Document.Root.Children.Count);

    // ------------------------------------------------------------------------------------------------ guards

    /// <summary>Checks whether a command can run now: read-only mode rejects mutating commands, hidden tools reject
    /// their commands.</summary>
    /// <param name="commandId">The command identifier.</param>
    /// <returns>The result; rejected results carry the reason.</returns>
    public CommandResult CanExecute(string commandId)
    {
        var command = HtmlCommands.Get(commandId);
        if (command is null) return CommandResult.Rejected($"Unknown command '{commandId}'.");
        var tool = HtmlCommands.ToolOf(commandId);
        if (tool != HtmlEditorTools.None && !Tools.HasFlag(tool)) return CommandResult.Rejected("This tool is not available.");
        if (IsReadOnly && command.MutatesDocument && commandId is not HtmlCommands.Undo and not HtmlCommands.Redo)
            return CommandResult.Rejected("The content is read-only.");
        if (IsReadOnly && commandId is HtmlCommands.Undo or HtmlCommands.Redo) return CommandResult.Rejected("The content is read-only.");
        if (commandId == HtmlCommands.Undo && !CanUndo) return CommandResult.Rejected("Nothing to undo.");
        if (commandId == HtmlCommands.Redo && !CanRedo) return CommandResult.Rejected("Nothing to redo.");
        return CommandResult.Success;
    }

    private CommandResult Mutate(string commandId, Func<CommandResult> change, string? coalesceKey = null)
    {
        var allowed = CanExecute(commandId);
        if (!allowed.Accepted) return allowed;
        var before = Capture();
        bool coalesce = coalesceKey is not null && coalesceKey == _coalesce && _undo.Count > 0;
        CommandResult result;
        try
        {
            result = change();
        }
        catch
        {
            Restore(before);
            throw;
        }
        if (!result.Accepted)
        {
            Restore(before);
            return result;
        }
        var html = Html;
        if (MaxSourceLength > 0 && html.Length > MaxSourceLength && html.Length > before.Html.Length)
        {
            Restore(before);
            SourceLengthExceeded?.Invoke(this, EventArgs.Empty);
            return CommandResult.Rejected($"The content cannot be longer than {MaxSourceLength} characters.");
        }
        if (html == before.Html)
        {
            _coalesce = coalesceKey;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
            return result;
        }
        if (!coalesce)
        {
            _undo.Add(before);
            if (_undo.Count > 500) _undo.RemoveAt(0);
        }
        _redo.Clear();
        _coalesce = coalesceKey;
        HasChanges = true;
        Changed?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
        return result;
    }

    private Snapshot Capture() => new(Html, HtmlTree.PathOf(_selection.Anchor), HtmlTree.PathOf(_selection.Focus));

    private void Restore(Snapshot s)
    {
        ReplaceContent(HtmlParser.Parse(s.Html, new HtmlSanitizerOptions { AllowImageUrl = AllowImageUrl }).Root);
        _selection = new HtmlSelection(HtmlTree.FromPath(Document.Root, s.Anchor), HtmlTree.FromPath(Document.Root, s.Focus));
    }

    /// <summary>Undoes the last change.</summary>
    /// <returns>The result.</returns>
    public CommandResult Undo()
    {
        var allowed = CanExecute(HtmlCommands.Undo);
        if (!allowed.Accepted) return allowed;
        var current = Capture();
        var s = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add(current);
        Restore(s);
        AfterHistory();
        return CommandResult.Success;
    }

    /// <summary>Redoes the last undone change.</summary>
    /// <returns>The result.</returns>
    public CommandResult Redo()
    {
        var allowed = CanExecute(HtmlCommands.Redo);
        if (!allowed.Accepted) return allowed;
        var current = Capture();
        var s = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add(current);
        Restore(s);
        AfterHistory();
        return CommandResult.Success;
    }

    private void AfterHistory()
    {
        _coalesce = null;
        _pending.Clear();
        HasChanges = true;
        Changed?.Invoke(this, EventArgs.Empty);
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SetCaret(HtmlPosition p) => _selection = HtmlSelection.Caret(HtmlTree.Normalize(p));

    // ------------------------------------------------------------------------------------------------ selection

    /// <summary>Selects the whole fragment.</summary>
    public void SelectAll() =>
        Selection = new HtmlSelection(new HtmlPosition(Document.Root, 0), new HtmlPosition(Document.Root, Document.Root.Children.Count));

    /// <summary>Gets the selected content as an HTML fragment.</summary>
    /// <returns>The fragment, empty for a caret.</returns>
    public string GetSelectedHtml()
    {
        if (_selection.IsCollapsed) return string.Empty;
        var copy = Document.Clone();
        var start = HtmlTree.FromPath(copy.Root, HtmlTree.PathOf(_selection.Start));
        var end = HtmlTree.FromPath(copy.Root, HtmlTree.PathOf(_selection.End));
        // Mark the range, then delete what lies outside it.
        var eb = HtmlTree.Boundary(end);
        var endMark = new HtmlElement(HtmlTree.MarkName);
        eb.Parent.Insert(eb.Index, endMark);
        var sb = HtmlTree.Boundary(start);
        var startMark = new HtmlElement(HtmlTree.MarkName);
        sb.Parent.Insert(sb.Index, startMark);
        HtmlTree.DeleteRange(HtmlPosition.Before(endMark), new HtmlPosition(copy.Root, copy.Root.Children.Count), merge: false);
        HtmlTree.DeleteRange(new HtmlPosition(copy.Root, 0), HtmlPosition.After(startMark), merge: false);
        foreach (var m in copy.Root.Elements().Where(e => e.Name == HtmlTree.MarkName).ToList()) m.Remove();
        foreach (var t in copy.Root.Descendants().OfType<HtmlText>().Where(t => t.Text.Length == 0).ToList()) t.Remove();
        HtmlTree.CleanEmptyInline(copy.Root);
        return HtmlSerializer.Serialize(copy);
    }

    /// <summary>Gets the selected content as plain text.</summary>
    /// <returns>The text.</returns>
    public string GetSelectedText() => HtmlPlainText.ToPlainText(GetSelectedHtml()).Trim('\n', '\t');

    // ------------------------------------------------------------------------------------------------ dispatch

    /// <summary>Runs a command of the catalog that needs no dialog.</summary>
    /// <param name="commandId">The identifier from <see cref="HtmlCommands"/>.</param>
    /// <param name="argument">An optional argument: a tag for block style, a class, a font family or size, a colour,
    /// a URL, an integer pair for insert table, a width, a field name.</param>
    /// <returns>The result.</returns>
    public CommandResult Execute(string commandId, object? argument = null) => commandId switch
    {
        HtmlCommands.Undo => Undo(),
        HtmlCommands.Redo => Redo(),
        HtmlCommands.Bold => ToggleBold(),
        HtmlCommands.Italic => ToggleInline(HtmlCommands.Italic, "i"),
        HtmlCommands.Underline => ToggleInline(HtmlCommands.Underline, "u"),
        HtmlCommands.Strikethrough => ToggleInline(HtmlCommands.Strikethrough, "s"),
        HtmlCommands.Subscript => ToggleInline(HtmlCommands.Subscript, "sub"),
        HtmlCommands.Superscript => ToggleInline(HtmlCommands.Superscript, "sup"),
        HtmlCommands.BlockStyle => SetBlockStyle(argument as string ?? "p"),
        HtmlCommands.ClassStyle => SetClass(argument as string),
        HtmlCommands.FontFamily => SetFontFamily(argument as string),
        HtmlCommands.FontSize => SetFontSize(argument as string),
        HtmlCommands.FontColor => SetTextColor(argument as string),
        HtmlCommands.Highlight => SetHighlight(argument as string),
        HtmlCommands.AlignLeft => Align(CssTextAlign.Left),
        HtmlCommands.AlignCenter => Align(CssTextAlign.Center),
        HtmlCommands.AlignRight => Align(CssTextAlign.Right),
        HtmlCommands.AlignJustify => Align(CssTextAlign.Justify),
        HtmlCommands.Indent => Indent(),
        HtmlCommands.Outdent => Outdent(),
        HtmlCommands.Paragraph when argument is HtmlParagraphFormat f => ApplyParagraphFormat(f),
        HtmlCommands.Bullets => ToggleList(false),
        HtmlCommands.Numbering => ToggleList(true),
        HtmlCommands.Link => argument is string href ? InsertLink(href) : CommandResult.Rejected("A link address is required."),
        HtmlCommands.Unlink => RemoveLink(),
        HtmlCommands.InsertTable when argument is (int rows, int cols) => InsertTable(rows, cols),
        HtmlCommands.InsertTable => InsertTable(2, 2),
        HtmlCommands.InsertRowAbove => InsertRow(false),
        HtmlCommands.InsertRowBelow => InsertRow(true),
        HtmlCommands.InsertColumnLeft => InsertColumn(false),
        HtmlCommands.InsertColumnRight => InsertColumn(true),
        HtmlCommands.DeleteRow => DeleteRow(),
        HtmlCommands.DeleteColumn => DeleteColumn(),
        HtmlCommands.MergeCells => MergeCells(),
        HtmlCommands.SplitCell => SplitCell(),
        HtmlCommands.ColumnWidth when argument is double w => SetColumnWidth(w),
        HtmlCommands.CellShading => SetCellShading(argument as string),
        HtmlCommands.DeleteTable => DeleteTable(),
        HtmlCommands.Field when argument is HtmlField field => InsertField(field.Name, field.Caption),
        HtmlCommands.ClearFormat => ClearFormatting(),
        HtmlCommands.SelectAll => SelectAllCommand(),
        HtmlCommands.PastePlain when argument is string text => PastePlainText(text),
        HtmlCommands.Paste when argument is string html => PasteHtml(html),
        _ => CommandResult.Rejected($"The command '{commandId}' needs an argument or a dialog.")
    };

    private CommandResult SelectAllCommand()
    {
        SelectAll();
        return CommandResult.Success;
    }
}

/// <summary>A report field offered by the consumer for insertion as a chip.</summary>
/// <param name="Name">The field name stored in data-field.</param>
/// <param name="Caption">The caption shown in the chip and the menu.</param>
/// <param name="Group">An optional group heading in the Insert Field menu.</param>
public sealed record HtmlField(string Name, string Caption, string? Group = null);
