using System.Windows;
using System.Windows.Media;

namespace Em.Ui.Wpf.Controls;

/// <summary>The built-in palette of the MatrixGrid controls.</summary>
public enum GridThemeMode
{
    /// <summary>The light palette.</summary>
    Light,
    /// <summary>The dark palette.</summary>
    Dark
}

/// <summary>Selects the built-in palette for MatrixGrid controls inside an element.</summary>
public static class GridTheme
{
    /// <summary>Identifies the GridTheme.Mode attached property.</summary>
    public static readonly DependencyProperty ModeProperty = DependencyProperty.RegisterAttached(
        "Mode", typeof(GridThemeMode), typeof(GridTheme),
        new FrameworkPropertyMetadata(GridThemeMode.Light, FrameworkPropertyMetadataOptions.Inherits, ApplyMode),
        value => value is GridThemeMode.Light or GridThemeMode.Dark);

    private static readonly DependencyProperty PaletteProperty = DependencyProperty.RegisterAttached(
        "Palette", typeof(ResourceDictionary), typeof(GridTheme));

    /// <summary>
    /// Gets or sets whether the controls use the palette supplied by the hosting application. When true, no built-in
    /// Light or Dark palette is merged into elements, popups or dialogs, so the <c>MatrixGrid.Brush.*</c> resources the
    /// host places in its application resources apply everywhere and follow the host theme. Set it before the first
    /// control is created. The default is false, which keeps the built-in palettes.
    /// </summary>
    public static bool UseHostPalette { get; set; }

    /// <summary>The resource key of the surface brush that tells a dark palette from a light one.</summary>
    internal const string SurfaceKey = "MatrixGrid.Brush.SurfaceContainerLowest";

    /// <summary>
    /// Checks whether an element shows a dark palette: the luminance of the surface brush it resolves, so palettes
    /// supplied by the host (<see cref="UseHostPalette"/>) count too, or its <see cref="ModeProperty"/> when no
    /// palette brush is found.
    /// </summary>
    internal static bool IsDark(FrameworkElement element) =>
        element.TryFindResource(SurfaceKey) is SolidColorBrush { Color: var c }
            ? 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B < 128
            : GetMode(element) == GridThemeMode.Dark;

    /// <summary>Gets the palette of an element.</summary>
    /// <param name="element">The element.</param>
    /// <returns>The palette mode.</returns>
    public static GridThemeMode GetMode(FrameworkElement element) => (GridThemeMode)element.GetValue(ModeProperty);
    /// <summary>Sets the palette of an element and of the MatrixGrid controls inside it.</summary>
    /// <param name="element">The element.</param>
    /// <param name="value">The palette mode.</param>
    public static void SetMode(FrameworkElement element, GridThemeMode value)
    {
        element.SetValue(ModeProperty, value);
        if (element.GetValue(PaletteProperty) is null)
            ApplyPalette(element, value);
    }

    private static void ApplyMode(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is FrameworkElement element
            && (element.ReadLocalValue(ModeProperty) != DependencyProperty.UnsetValue || element.GetValue(PaletteProperty) is not null))
            ApplyPalette(element, (GridThemeMode)args.NewValue);
    }

    private static void ApplyPalette(FrameworkElement target, GridThemeMode mode)
    {
        if (target.GetValue(PaletteProperty) is ResourceDictionary previous)
            target.Resources.MergedDictionaries.Remove(previous);
        if (UseHostPalette)
        {
            target.ClearValue(PaletteProperty);
            return;
        }
        var palette = new ResourceDictionary
        {
            Source = new Uri($"/Em.Ui.Wpf.Controls;component/Themes/{mode}.xaml", UriKind.Relative)
        };
        target.Resources.MergedDictionaries.Add(palette);
        target.SetValue(PaletteProperty, palette);
    }
}
