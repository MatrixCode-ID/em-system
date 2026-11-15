namespace Em.Controls.Html.Css;

/// <summary>The colour roles the base CSS of the HTML editor is generated from.</summary>
/// <param name="Text">The default text colour (onSurface).</param>
/// <param name="Canvas">The content background (surfaceContainerLowest).</param>
/// <param name="Link">The link colour (primary).</param>
/// <param name="Rule">Rules, quote bars and default table lines (outlineVariant).</param>
/// <param name="HeaderFill">The fill of table header cells (surfaceContainerHigh).</param>
/// <param name="ChipFill">The fill of report field chips (secondaryContainer).</param>
/// <param name="ChipText">The text of report field chips (onSecondaryContainer).</param>
public sealed record HtmlBaseColors(CssColor Text, CssColor Canvas, CssColor Link, CssColor Rule, CssColor HeaderFill,
    CssColor ChipFill, CssColor ChipText);

/// <summary>Builds the base CSS of the HTML editor (plan section 5.4): the content font and the theme colours of text,
/// links, rules, table headers and field chips. Hosts usually replace it once per application so the editor matches
/// their printed output.</summary>
public static class HtmlBaseCss
{
    /// <summary>The default content font: Segoe UI 10pt. Content does not follow the UI font.</summary>
    public const string DefaultFont = "font-family: \"Segoe UI\", Arial, sans-serif; font-size: 10pt";

    /// <summary>Gets the light palette roles of the MatrixGrid Material Design 3 theme.</summary>
    public static HtmlBaseColors LightColors { get; } = new(
        CssColor.Parse("#191C20"), CssColor.Parse("#FFFFFF"), CssColor.Parse("#415F91"), CssColor.Parse("#C4C6D0"),
        CssColor.Parse("#E7E8EE"), CssColor.Parse("#DAE2F9"), CssColor.Parse("#131C2B"));

    /// <summary>Gets the dark palette roles of the MatrixGrid Material Design 3 theme.</summary>
    public static HtmlBaseColors DarkColors { get; } = new(
        CssColor.Parse("#E2E2E9"), CssColor.Parse("#0C0E13"), CssColor.Parse("#AAC7FF"), CssColor.Parse("#44474E"),
        CssColor.Parse("#282A2F"), CssColor.Parse("#3E4759"), CssColor.Parse("#DAE2F9"));

    /// <summary>Gets the built-in light base CSS.</summary>
    public static string Light { get; } = Create(LightColors);

    /// <summary>Gets the built-in dark base CSS.</summary>
    public static string Dark { get; } = Create(DarkColors);

    /// <summary>Generates a base stylesheet from palette roles.</summary>
    /// <param name="colors">The roles.</param>
    /// <param name="font">The body font declarations; null uses <see cref="DefaultFont"/>.</param>
    /// <returns>The CSS text.</returns>
    public static string Create(HtmlBaseColors colors, string? font = null) => $$"""
        body { {{font ?? DefaultFont}}; color: {{colors.Text}}; background-color: {{colors.Canvas}} }
        p { margin-top: 0; margin-bottom: 8px }
        a { color: {{colors.Link}} }
        hr { border: 0; border-top: 1px solid {{colors.Rule}} }
        blockquote { margin: 8px 0 8px 0; padding-left: 12px; border-left: 3px solid {{colors.Rule}} }
        th { background-color: {{colors.HeaderFill}} }
        span[data-field] { background-color: {{colors.ChipFill}}; color: {{colors.ChipText}}; border-radius: 4px; padding: 0 4px }
        """;
}
