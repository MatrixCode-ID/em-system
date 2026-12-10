using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Em.Shared;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Windows
{
   /// <summary>
   /// The UI scale slot of the status bar, left of the product version: the scale in force (<c>110%</c>); a
   /// click opens the menu of steps with the active one checked.
   /// </summary>
   /// <remarks>Drawn by the data template inside the default <c>EmStatusBar</c> style.</remarks>
   public class StatusScaleItem : NotifyPropertyBase
   {
      private readonly UiScaleService _scale;

      /// <summary>Creates the slot for an application's UI scale.</summary>
      /// <param name="scale">The UI scale the slot shows and changes.</param>
      public StatusScaleItem(UiScaleService scale) {
         _scale = scale;
         SelectCommand = new UiCommand("SelectUiScaleCommand", p => {
            if (p is int percent) _scale.Set(percent);
         });
         Options = [.. scale.Steps.Select(step => new StatusScaleOption(this, step))];
         scale.Changed += (_, _) => {
            OnPropertyChanged(nameof(Text));
            OnPropertyChanged(nameof(ToolTip));
            foreach (var option in Options) option.Refresh();
         };
      }

      /// <summary>The short text in the bar, e.g. <c>110%</c>.</summary>
      public string Text => _scale.Percent + "%";

      /// <summary>The tooltip text: the scale and its shortcuts.</summary>
      public string ToolTip => $"UI scale {_scale.Percent}%\nCtrl+= / Ctrl+- / Ctrl+0";

      /// <summary>The steps of the menu, smallest first.</summary>
      public IReadOnlyList<StatusScaleOption> Options { get; }

      /// <summary>Applies the step given as the command parameter (an <see cref="int"/> percent).</summary>
      public ICommand SelectCommand { get; }

      internal int Percent => _scale.Percent;
   }

   /// <summary>One step of the UI scale menu.</summary>
   public class StatusScaleOption : NotifyPropertyBase
   {
      private readonly StatusScaleItem _owner;

      internal StatusScaleOption(StatusScaleItem owner, int percent) {
         _owner = owner;
         Percent = percent;
      }

      /// <summary>The step in percent.</summary>
      public int Percent { get; }

      /// <summary>The menu text, e.g. <c>110%</c>.</summary>
      public string Text => Percent + "%";

      /// <summary>Whether this step is the scale in force.</summary>
      public bool IsSelected => _owner.Percent == Percent;

      /// <summary>Applies this step.</summary>
      public ICommand SelectCommand => _owner.SelectCommand;

      internal void Refresh() => OnPropertyChanged(nameof(IsSelected));
   }

   /// <summary>
   /// Opens the <see cref="FrameworkElement.ContextMenu"/> of a button on a left click, above the button, the
   /// way a status bar menu opens. Keyboard users open it with Enter or Space on the focused button.
   /// </summary>
   public static class StatusMenu
   {
      /// <summary>Identifies the <c>OpensOnClick</c> attached property.</summary>
      public static readonly DependencyProperty OpensOnClickProperty =
         DependencyProperty.RegisterAttached("OpensOnClick", typeof(bool), typeof(StatusMenu),
            new PropertyMetadata(false, OnOpensOnClickChanged));

      /// <summary>Reads the <c>OpensOnClick</c> attached property.</summary>
      /// <param name="button">The button to read from.</param>
      /// <returns>Whether a click opens the button's context menu.</returns>
      public static bool GetOpensOnClick(ButtonBase button) => (bool)button.GetValue(OpensOnClickProperty);

      /// <summary>Sets the <c>OpensOnClick</c> attached property.</summary>
      /// <param name="button">The button to change.</param>
      /// <param name="value">Whether a click opens the button's context menu.</param>
      public static void SetOpensOnClick(ButtonBase button, bool value) => button.SetValue(OpensOnClickProperty, value);

      private static void OnOpensOnClickChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
         if (d is not ButtonBase button) return;
         button.Click -= Open;
         if (e.NewValue is true) button.Click += Open;
      }

      private static void Open(object sender, RoutedEventArgs e) {
         if (sender is not ButtonBase { ContextMenu: { } menu } button) return;
         // Opened through IsOpen, the menu gets no placement target by itself, and its DataContext and
         // position are read through that target.
         menu.PlacementTarget = button;
         menu.Placement = PlacementMode.Top;
         menu.IsOpen = true;
      }
   }
}
