using System.Globalization;
using System.Text;
using Em.Controls.Html.Editing;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// The catalog of every text <see cref="HtmlEditor"/> shows: toolbar tooltips, menus, dialogs, the find bar and the
/// messages of rejected edits. Each text has a stable key and an English default. A host localizes the editor by setting
/// <see cref="HtmlEditor.TextResolver"/> to a function that returns its own text for a key (or null to keep the default),
/// for example by prefixing the key and looking it up in the host's language file. Keys never change meaning; texts with
/// placeholders use composite format items such as <c>{0}</c>.
/// </summary>
public static class HtmlEditorText
{
    private static readonly Dictionary<string, string> Fixed = new(StringComparer.Ordinal)
    {
        ["Toolbar.More"] = "More",
        ["Toolbar.Options"] = "{0} options",
        ["Toolbar.ParagraphStyle"] = "Paragraph style",
        ["Toolbar.ClassStyle"] = "Class style",
        ["Toolbar.Font"] = "Font",
        ["Toolbar.FontSize"] = "Font size",
        ["Toolbar.TextColour"] = "Text colour",
        ["Toolbar.Highlight"] = "Highlight",
        ["Toolbar.Table"] = "Table",
        ["Toolbar.Field"] = "Field",
        ["Toolbar.ReadOnly"] = "Read-only",
        ["Toolbar.NoClass"] = "(no class)",
        ["Toolbar.NoneClass"] = "(none)",
        ["Toolbar.NotInList"] = "{0} (not in list)",
        ["Toolbar.Points"] = "{0} pt",
        ["Toolbar.ParagraphStyleValue"] = "Paragraph style: {0}",
        ["Toolbar.ParagraphStyleClassValue"] = "Paragraph style: {0}, class .{1}",
        ["Toolbar.FontValue"] = "Font: {0}",
        ["Toolbar.FontSizeValue"] = "Font: {0}, {1} pt",
        ["Toolbar.Mixed"] = "(mixed)",
        ["Toolbar.ShortcutTip"] = "{0} ({1})",
        ["Block.Normal"] = "Normal",
        ["Block.Heading1"] = "Heading 1",
        ["Block.Heading2"] = "Heading 2",
        ["Block.Heading3"] = "Heading 3",
        ["Block.Quote"] = "Quote",
        ["Color.Automatic"] = "Automatic",
        ["Color.DarkRed"] = "Dark red",
        ["Color.Red"] = "Red",
        ["Color.Orange"] = "Orange",
        ["Color.Yellow"] = "Yellow",
        ["Color.LightGreen"] = "Light green",
        ["Color.Green"] = "Green",
        ["Color.LightBlue"] = "Light blue",
        ["Color.Blue"] = "Blue",
        ["Color.DarkBlue"] = "Dark blue",
        ["Color.Purple"] = "Purple",
        ["ColorRole.Primary"] = "Primary",
        ["ColorRole.OnPrimaryContainer"] = "On primary container",
        ["ColorRole.TertiaryContainer"] = "Tertiary container",
        ["ColorRole.OnTertiaryContainer"] = "On tertiary container",
        ["ColorRole.SecondaryContainer"] = "Secondary container",
        ["ColorRole.Error"] = "Error",
        ["ColorRole.Success"] = "Success",
        ["ColorRole.OnSurface"] = "On surface",
        ["ColorRole.OnSurfaceVariant"] = "On surface variant",
        ["ColorRole.Outline"] = "Outline",
        ["ColorPicker.AutomaticTheme"] = "Automatic (follows the theme)",
        ["ColorPicker.Theme"] = "Theme",
        ["ColorPicker.Standard"] = "Standard",
        ["ColorPicker.Recent"] = "Recent",
        ["ColorPicker.Apply"] = "Apply",
        ["ColorPicker.MoreColours"] = "More colours",
        ["Dialog.Ok"] = "OK",
        ["Dialog.Cancel"] = "Cancel",
        ["Dialog.MessageTitle"] = "HTML editor",
        ["Link.Title"] = "Link",
        ["Link.Address"] = "Address (http, https, mailto or #)",
        ["Link.Text"] = "Text",
        ["Link.Remove"] = "Remove link",
        ["Paragraph.Title"] = "Paragraph",
        ["Paragraph.General"] = "General",
        ["Paragraph.Alignment"] = "Alignment",
        ["Paragraph.Align.Left"] = "Left",
        ["Paragraph.Align.Center"] = "Center",
        ["Paragraph.Align.Right"] = "Right",
        ["Paragraph.Align.Justified"] = "Justified",
        ["Paragraph.Indentation"] = "Indentation",
        ["Paragraph.Left"] = "Left (px)",
        ["Paragraph.Right"] = "Right (px)",
        ["Paragraph.Special"] = "Special",
        ["Paragraph.Special.None"] = "None",
        ["Paragraph.Special.FirstLine"] = "First line",
        ["Paragraph.Special.Hanging"] = "Hanging",
        ["Paragraph.By"] = "By (px)",
        ["Paragraph.Spacing"] = "Spacing",
        ["Paragraph.Before"] = "Before (px)",
        ["Paragraph.After"] = "After (px)",
        ["Paragraph.LineSpacing"] = "Line spacing",
        ["Paragraph.LineSpacing.Single"] = "Single",
        ["Paragraph.LineSpacing.OneAndHalf"] = "1.5 lines",
        ["Paragraph.LineSpacing.Double"] = "Double",
        ["Paragraph.LineSpacing.Multiple"] = "Multiple",
        ["Paragraph.At"] = "At",
        ["Table.Insert"] = "Insert table",
        ["Table.Size"] = "{0} × {1}",
        ["ColumnWidth.Title"] = "Column width",
        ["ColumnWidth.Width"] = "Width (px, 0 for automatic)",
        ["AltText.Title"] = "Alternative text",
        ["AltText.Describe"] = "Describe the picture",
        ["Fields.Search"] = "Search fields",
        ["Fields.None"] = "No fields are offered.",
        ["Fields.NoMatch"] = "No matching fields.",
        ["Context.AltText"] = "Alt text…",
        ["Context.OriginalSize"] = "Original size",
        ["Context.Remove"] = "Remove",
        ["Find.Find"] = "Find",
        ["Find.ReplaceWith"] = "Replace with",
        ["Find.Previous"] = "Previous match",
        ["Find.Next"] = "Next match",
        ["Find.Replace"] = "Replace",
        ["Find.ReplaceAll"] = "Replace all",
        ["Find.Close"] = "Close find",
        ["Find.Empty"] = "— / —",
        ["Find.NoResults"] = "No results",
        ["Find.Found"] = "{0} found",
        ["Picture.Filter"] = "Pictures",
        ["Message.ValueNotAllowed"] = "The value is not allowed.",
        ["Message.FontSizeOutOfRange"] = "The font size is out of range.",
        ["Message.ColourNotValid"] = "The colour is not valid.",
        ["Message.UnknownBlockStyle"] = "Unknown block style.",
        ["Message.ClassNameNotValid"] = "The class name is not valid.",
        ["Message.LinkNotAllowed"] = "Only http, https, mailto and # links are allowed.",
        ["Message.CaretNotInTableFirst"] = "Place the caret in a table first.",
        ["Message.TableSizeOutOfRange"] = "The table size is out of range.",
        ["Message.CannotLeaveBlock"] = "The caret is not in a table or quote that can be left on that side.",
        ["Message.BlockHasContent"] = "The block already has content on that side.",
        ["Message.NoCellToMerge"] = "There is no cell to merge with.",
        ["Message.CellsNotRectangle"] = "The selected cells do not form a rectangle.",
        ["Message.CellNotMerged"] = "The cell is not merged.",
        ["Message.CaretNotInTable"] = "The caret is not in a table.",
        ["Message.FieldNameRequired"] = "A field name is required.",
        ["Message.PictureFormat"] = "Only PNG, JPEG and GIF pictures can be inserted.",
        ["Message.NotAPicture"] = "The element is not a picture.",
        ["Message.NotInContent"] = "The element is not in the content.",
        ["Message.ToolNotAvailable"] = "This tool is not available.",
        ["Message.ReadOnly"] = "The content is read-only.",
        ["Message.NothingToUndo"] = "Nothing to undo.",
        ["Message.NothingToRedo"] = "Nothing to redo.",
        ["Message.LinkAddressRequired"] = "A link address is required.",
    };

    private static readonly Dictionary<string, string> MessageKeys = Fixed
        .Where(p => p.Key.StartsWith("Message.", StringComparison.Ordinal))
        .ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    /// <summary>Gets every key with its English default: the fixed texts and one <c>Command.*</c> label per command of
    /// <see cref="HtmlCommands.All"/>.</summary>
    public static IReadOnlyDictionary<string, string> Defaults { get; } = Build();

    private static Dictionary<string, string> Build()
    {
        var all = new Dictionary<string, string>(Fixed, StringComparer.Ordinal);
        foreach (var command in HtmlCommands.All)
            all[CommandKey(command.Id)] = command.Label;
        return all;
    }

    /// <summary>Gets the key of a command label, for example <c>Command.InsertRowAbove</c> for <c>insert-row-above</c>.</summary>
    /// <param name="commandId">A command identifier of <see cref="HtmlCommands"/>.</param>
    /// <returns>The key.</returns>
    public static string CommandKey(string commandId)
    {
        ArgumentNullException.ThrowIfNull(commandId);
        var name = new StringBuilder("Command.");
        bool upper = true;
        foreach (char c in commandId)
        {
            if (c == '-') { upper = true; continue; }
            name.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return name.ToString();
    }

    /// <summary>Resolves a key with an optional host resolver, falling back to the English default.</summary>
    internal static string Get(Func<string, string?>? resolver, string key) =>
        resolver?.Invoke(key) is { Length: > 0 } text ? text : Defaults.TryGetValue(key, out var fallback) ? fallback : key;

    /// <summary>Formats a resolved text with the current culture.</summary>
    internal static string Format(Func<string, string?>? resolver, string key, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, Get(resolver, key), args);

    /// <summary>Gets the key of a known message of a rejected edit, or null for any other text.</summary>
    internal static string? MessageKey(string message) => MessageKeys.GetValueOrDefault(message);
}
