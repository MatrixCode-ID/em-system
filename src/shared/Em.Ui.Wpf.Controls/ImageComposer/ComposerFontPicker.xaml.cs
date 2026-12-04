using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Em.Ui.Wpf.Controls;

/// <summary>
/// The image composer's font drop-down: a field showing the chosen font and a popup with a search box over a plain
/// list of font names, each drawn in its own font. Type to filter, Down to move into the list, Enter or a click to
/// choose and Escape to close.
/// </summary>
public partial class ComposerFontPicker : UserControl
{
   /// <summary>Identifies <see cref="SelectedFont"/>.</summary>
   public static readonly DependencyProperty SelectedFontProperty = DependencyProperty.Register(nameof(SelectedFont), typeof(string),
      typeof(ComposerFontPicker), new FrameworkPropertyMetadata(ComposerTextItem.DefaultFontFamily, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));
   /// <summary>Identifies <see cref="Fonts"/>.</summary>
   public static readonly DependencyProperty FontsProperty = DependencyProperty.Register(nameof(Fonts), typeof(IReadOnlyList<string>),
      typeof(ComposerFontPicker), new PropertyMetadata(null, (d, _) => ((ComposerFontPicker)d).ApplyFilter()));

   /// <summary>Creates the picker.</summary>
   public ComposerFontPicker() => InitializeComponent();

   /// <summary>The chosen font family name; binds two-way by default.</summary>
   public string SelectedFont { get => (string)GetValue(SelectedFontProperty); set => SetValue(SelectedFontProperty, value); }
   /// <summary>The font names the list offers. When null the list is the installed fonts of <see cref="ImageComposerVm.FontFamilies"/>.</summary>
   public IReadOnlyList<string>? Fonts { get => (IReadOnlyList<string>?)GetValue(FontsProperty); set => SetValue(FontsProperty, value); }
   /// <summary>Whether the drop-down is open.</summary>
   public bool IsDropDownOpen { get => DropDown.IsOpen; set => DropDown.IsOpen = value; }

   /// <summary>Returns the names that contain the trimmed search text, ignoring case; every name when the text is blank.</summary>
   /// <param name="fonts">The font names to filter.</param>
   /// <param name="search">The search text.</param>
   /// <returns>The matching names in their original order.</returns>
   public static IReadOnlyList<string> Filter(IReadOnlyList<string> fonts, string? search) {
      ArgumentNullException.ThrowIfNull(fonts);
      return search?.Trim() is { Length: > 0 } text ? fonts.Where(name => name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToArray() : fonts;
   }

   private void ApplyFilter() => List.ItemsSource = Filter(Fonts ?? ImageComposerVm.FontFamilies, Search.Text);

   private void OnOpened(object? sender, EventArgs e) {
      Search.Text = "";
      ApplyFilter();
      List.SelectedItem = SelectedFont;
      if (List.SelectedItem is { } current) List.ScrollIntoView(current);
      Dispatcher.InvokeAsync(() => Keyboard.Focus(Search), DispatcherPriority.Input);
   }
   private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
   private void OnSearchKey(object sender, KeyEventArgs e) {
      if (e.Key == Key.Escape) { Close(); e.Handled = true; }
      else if (e.Key == Key.Enter && List.Items.Count > 0) { Pick((string)List.Items[0]!); e.Handled = true; }
      else if (e.Key == Key.Down && List.Items.Count > 0) {
         List.SelectedIndex = Math.Max(0, List.SelectedIndex);
         List.ScrollIntoView(List.SelectedItem);
         (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) as UIElement ?? List).Focus();
         e.Handled = true;
      }
   }
   private void OnListKey(object sender, KeyEventArgs e) {
      if (e.Key == Key.Escape) { Close(); e.Handled = true; }
      else if (e.Key == Key.Enter && List.SelectedItem is string name) { Pick(name); e.Handled = true; }
   }
   private void OnListClick(object sender, MouseButtonEventArgs e) {
      if (ItemsControl.ContainerFromElement(List, e.OriginalSource as DependencyObject) is ListBoxItem { Content: string name }) {
         Pick(name); e.Handled = true;
      }
   }
   private void Pick(string name) { SelectedFont = name; Close(); }
   private void Close() { DropDown.IsOpen = false; Toggle.Focus(); }
}
