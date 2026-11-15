using Em.Editing;

namespace Em.Controls.Html.Editing;

/// <summary>The tool groups of the HTML editor toolbar (plan 5.5). A hidden tool is also disabled: its commands and
/// shortcuts do nothing and pasted content of that kind is dropped or flattened.</summary>
[Flags]
public enum HtmlEditorTools
{
    /// <summary>No tools.</summary>
    None = 0,
    /// <summary>Undo and redo.</summary>
    History = 1 << 0,
    /// <summary>Normal, headings and quote.</summary>
    BlockStyle = 1 << 1,
    /// <summary>Classes from the consumer stylesheet.</summary>
    ClassStyle = 1 << 2,
    /// <summary>Font family and size.</summary>
    Font = 1 << 3,
    /// <summary>Bold, italic, underline and strikethrough.</summary>
    TextStyle = 1 << 4,
    /// <summary>Subscript and superscript.</summary>
    Script = 1 << 5,
    /// <summary>Text colour and highlight.</summary>
    Color = 1 << 6,
    /// <summary>Paragraph alignment.</summary>
    Alignment = 1 << 7,
    /// <summary>Indent and outdent.</summary>
    Indent = 1 << 8,
    /// <summary>The Paragraph dialog.</summary>
    Paragraph = 1 << 9,
    /// <summary>Bulleted and numbered lists.</summary>
    List = 1 << 10,
    /// <summary>Links.</summary>
    Link = 1 << 11,
    /// <summary>Tables.</summary>
    Table = 1 << 12,
    /// <summary>Embedded pictures.</summary>
    Picture = 1 << 13,
    /// <summary>Report field chips.</summary>
    Field = 1 << 14,
    /// <summary>Clear formatting.</summary>
    ClearFormat = 1 << 15,
    /// <summary>Find and replace.</summary>
    Find = 1 << 16,
    /// <summary>The Source view toggle.</summary>
    Source = 1 << 17,
    /// <summary>The Paper view toggle.</summary>
    PaperView = 1 << 18,
    /// <summary>All tools.</summary>
    All = (1 << 19) - 1,
}

/// <summary>The command catalog of the HTML editor, shared by the toolbar, the context menu and the shortcuts.</summary>
public static class HtmlCommands
{
#pragma warning disable CS1591 // Command identifiers are self-describing constants documented by the catalog below.
    public const string Undo = "undo", Redo = "redo", BlockStyle = "block-style", ClassStyle = "class-style",
        FontFamily = "font-family", FontSize = "font-size", Bold = "bold", Italic = "italic", Underline = "underline",
        Strikethrough = "strikethrough", Subscript = "subscript", Superscript = "superscript", FontColor = "font-color",
        Highlight = "highlight", AlignLeft = "align-left", AlignCenter = "align-center", AlignRight = "align-right",
        AlignJustify = "align-justify", Outdent = "outdent", Indent = "indent", Paragraph = "paragraph", Bullets = "bullets",
        Numbering = "numbering", Link = "link", Unlink = "unlink", Table = "table", InsertTable = "insert-table",
        InsertRowAbove = "insert-row-above", InsertRowBelow = "insert-row-below", InsertColumnLeft = "insert-column-left",
        InsertColumnRight = "insert-column-right", DeleteRow = "delete-row", DeleteColumn = "delete-column",
        MergeCells = "merge-cells", SplitCell = "split-cell", ColumnWidth = "column-width", CellShading = "cell-shading",
        DeleteTable = "delete-table", Picture = "picture", Field = "field", ClearFormat = "clear-format", Find = "find",
        Replace = "replace", Source = "source", PaperView = "paper-view", Copy = "copy", Cut = "cut", Paste = "paste",
        PastePlain = "paste-plain", SelectAll = "select-all";
#pragma warning restore CS1591

    /// <summary>Gets the commands in toolbar order. Table sub-commands name <see cref="Table"/> as their parent.</summary>
    public static IReadOnlyList<EditorCommand> All { get; } =
    [
        new(Undo, "Undo", "Undo", "History", "Home", "Ctrl+Z", true),
        new(Redo, "Redo", "Redo", "History", "Home", "Ctrl+Y", true),
        new(BlockStyle, "Paragraph style", "Styles", "BlockStyle", "Home", null, true),
        new(ClassStyle, "Class style", "Styles", "ClassStyle", "Home", null, true),
        new(FontFamily, "Font", "Bold", "Font", "Home", null, true),
        new(FontSize, "Font size", "FontSize", "Font", "Home", null, true),
        new(Bold, "Bold", "Bold", "TextStyle", "Home", "Ctrl+B", true),
        new(Italic, "Italic", "Italic", "TextStyle", "Home", "Ctrl+I", true),
        new(Underline, "Underline", "Underline", "TextStyle", "Home", "Ctrl+U", true),
        new(Strikethrough, "Strikethrough", "Strikethrough", "TextStyle", "Home", null, true),
        new(Subscript, "Subscript", "Subscript", "Script", "Home", "Ctrl+=", true),
        new(Superscript, "Superscript", "Superscript", "Script", "Home", "Ctrl+Shift+=", true),
        new(FontColor, "Text colour", "FontColor", "Color", "Home", null, true),
        new(Highlight, "Highlight", "Highlight", "Color", "Home", null, true),
        new(AlignLeft, "Align left", "AlignLeft", "Alignment", "Home", "Ctrl+L", true),
        new(AlignCenter, "Center", "AlignCenter", "Alignment", "Home", "Ctrl+E", true),
        new(AlignRight, "Align right", "AlignRight", "Alignment", "Home", "Ctrl+R", true),
        new(AlignJustify, "Justify", "AlignJustify", "Alignment", "Home", "Ctrl+J", true),
        new(Outdent, "Decrease indent", "IndentDecrease", "Indent", "Home", "Ctrl+Shift+M", true),
        new(Indent, "Increase indent", "IndentIncrease", "Indent", "Home", "Ctrl+M", true),
        new(Paragraph, "Paragraph…", "Paragraph", "Paragraph", "Home", null, true),
        new(Bullets, "Bullets", "ListBullet", "List", "Home", null, true),
        new(Numbering, "Numbering", "ListNumbered", "List", "Home", null, true),
        new(Link, "Link…", "Link", "Link", "Insert", "Ctrl+K", true),
        new(Unlink, "Remove link", "LinkOff", "Link", "Insert", null, true),
        new(Table, "Table", "Table", "Table", "Insert", null, true) { MenuOnly = false },
        new(InsertTable, "Insert table…", "Table", "Table", "Insert", null, true) { Parent = Table },
        new(InsertRowAbove, "Insert row above", "InsertRowAbove", "Table", "Insert", null, true) { Parent = Table },
        new(InsertRowBelow, "Insert row below", "InsertRowBelow", "Table", "Insert", null, true) { Parent = Table },
        new(InsertColumnLeft, "Insert column left", "InsertColumnLeft", "Table", "Insert", null, true) { Parent = Table },
        new(InsertColumnRight, "Insert column right", "InsertColumnRight", "Table", "Insert", null, true) { Parent = Table },
        new(DeleteRow, "Delete row", "DeleteRow", "Table", "Insert", null, true) { Parent = Table },
        new(DeleteColumn, "Delete column", "DeleteColumn", "Table", "Insert", null, true) { Parent = Table },
        new(MergeCells, "Merge cells", "Merge", "Table", "Insert", null, true) { Parent = Table },
        new(SplitCell, "Split cell", "SplitCells", "Table", "Insert", null, true) { Parent = Table },
        new(ColumnWidth, "Column width…", "BestFit", "Table", "Insert", null, true) { Parent = Table },
        new(CellShading, "Cell shading", "FillColor", "Table", "Insert", null, true) { Parent = Table },
        new(DeleteTable, "Delete table", "TrashError", "Table", "Insert", null, true) { Parent = Table },
        new(Picture, "Picture…", "Image", "Picture", "Insert", null, true),
        new(Field, "Field", "DataField", "Field", "Insert", null, true),
        new(ClearFormat, "Clear formatting", "ClearFormatting", "ClearFormat", "Home", "Ctrl+Space", true),
        new(Find, "Find", "Search", "Find", "Home", "Ctrl+F"),
        new(Replace, "Replace", "Replace", "Find", "Home", "Ctrl+H", true),
        new(Source, "Source view", "Code", "Source", "View"),
        new(PaperView, "Paper view", "Paper", "PaperView", "View"),
        new(Copy, "Copy", "Copy", "Clipboard", "Home", "Ctrl+C"),
        new(Cut, "Cut", "Cut", "Clipboard", "Home", "Ctrl+X", true),
        new(Paste, "Paste", "Paste", "Clipboard", "Home", "Ctrl+V", true),
        new(PastePlain, "Paste as plain text", "Paste", "Clipboard", "Home", "Ctrl+Shift+V", true),
        new(SelectAll, "Select all", "SelectAll", "Clipboard", "Home", "Ctrl+A"),
    ];

    /// <summary>Finds a command by identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The command, or null.</returns>
    public static EditorCommand? Get(string id) => All.FirstOrDefault(c => c.Id == id);

    /// <summary>Gets the tool group that controls a command, or <see cref="HtmlEditorTools.None"/> for commands that are
    /// always available (clipboard and select all).</summary>
    /// <param name="id">The command identifier.</param>
    /// <returns>The tool flag.</returns>
    public static HtmlEditorTools ToolOf(string id) => Get(id)?.Group switch
    {
        "History" => HtmlEditorTools.History,
        "BlockStyle" => HtmlEditorTools.BlockStyle,
        "ClassStyle" => HtmlEditorTools.ClassStyle,
        "Font" => HtmlEditorTools.Font,
        "TextStyle" => HtmlEditorTools.TextStyle,
        "Script" => HtmlEditorTools.Script,
        "Color" => HtmlEditorTools.Color,
        "Alignment" => HtmlEditorTools.Alignment,
        "Indent" => HtmlEditorTools.Indent,
        "Paragraph" => HtmlEditorTools.Paragraph,
        "List" => HtmlEditorTools.List,
        "Link" => HtmlEditorTools.Link,
        "Table" => HtmlEditorTools.Table,
        "Picture" => HtmlEditorTools.Picture,
        "Field" => HtmlEditorTools.Field,
        "ClearFormat" => HtmlEditorTools.ClearFormat,
        "Find" => HtmlEditorTools.Find,
        "Source" => HtmlEditorTools.Source,
        "PaperView" => HtmlEditorTools.PaperView,
        _ => HtmlEditorTools.None
    };
}
