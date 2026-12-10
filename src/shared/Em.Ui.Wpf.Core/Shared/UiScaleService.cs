using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Em.Ui.Wpf.Shared
{
   /// <summary>
   /// The user-controlled UI scale of a WPF application: one zoom factor applied to every window of the
   /// process (main window, tabs, menus, status bar, dialogs, detached windows). Turned on by the host through
   /// <see cref="EmAppBuilder.UseUiScale(Action{UiScaleOptions}?)"/> and reached through <c>EmApp.UiScale</c>.
   /// </summary>
   /// <remarks>
   /// The chosen step is stored per Windows user on this PC, under <c>EmApp.BaseRegKey\UiScale</c> (DWORD
   /// value <c>Percent</c>), and applied from the first window on, the login screen included. Members are
   /// meant for the UI thread; a call from another thread is marshalled to the dispatcher the service was
   /// created on.
   /// </remarks>
   public sealed class UiScaleService
   {
      /// <summary>The Registry subkey, under the application's base key, that holds the chosen step.</summary>
      public const string RegistrySubKey = "UiScale";

      /// <summary>The DWORD value inside <see cref="RegistrySubKey"/> that holds the chosen step, in percent.</summary>
      public const string RegistryValueName = "Percent";

      /// <summary>
      /// Turns off the size adjustment of one window: a window with a fixed <c>Width</c>/<c>Height</c> is
      /// normally enlarged or reduced with the scale so its content is not cut off. Set it to <c>false</c> on a
      /// window that restores a saved size of its own. The main window and detached windows never resize.
      /// </summary>
      public static readonly DependencyProperty ScalesWindowSizeProperty =
         DependencyProperty.RegisterAttached("ScalesWindowSize", typeof(bool), typeof(UiScaleService),
            new PropertyMetadata(true));

      /// <summary>Reads <see cref="ScalesWindowSizeProperty"/>.</summary>
      /// <param name="window">The window to read from.</param>
      /// <returns>Whether the window's own size follows the scale.</returns>
      public static bool GetScalesWindowSize(Window window) => (bool)window.GetValue(ScalesWindowSizeProperty);

      /// <summary>Sets <see cref="ScalesWindowSizeProperty"/>.</summary>
      /// <param name="window">The window to change.</param>
      /// <param name="value">Whether the window's own size follows the scale.</param>
      public static void SetScalesWindowSize(Window window, bool value) =>
         window.SetValue(ScalesWindowSizeProperty, value);

      // One application per process, so one scale per process: EmWindow and the class handler for plain
      // windows find the active service here, without a reference to the application.
      internal static UiScaleService? Current { get; set; }

      private static readonly DependencyProperty StateProperty =
         DependencyProperty.RegisterAttached("UiScaleState", typeof(ScaledWindow), typeof(UiScaleService));

      private static bool s_classHandlerRegistered;

      private readonly Func<RegistryKey>? _baseKey;
      private readonly Action<Exception>? _onWriteError;
      private readonly Dispatcher _dispatcher;
      private readonly List<WeakReference<Window>> _windows = [];

      /// <summary>Creates the service with its steps, the Registry key it stores the choice under, and an error sink.</summary>
      /// <param name="steps">The validated steps, ascending, containing 100.</param>
      /// <param name="baseKey">Opens the application's base Registry key; <c>null</c> keeps the choice for this session only.</param>
      /// <param name="onWriteError">Receives a failure to store the choice; the scale still applies for this session.</param>
      internal UiScaleService(IReadOnlyList<int> steps, Func<RegistryKey>? baseKey, Action<Exception>? onWriteError) {
         Steps = steps;
         _baseKey = baseKey;
         _onWriteError = onWriteError;
         _dispatcher = Dispatcher.CurrentDispatcher;
         Transform = new ScaleTransform(1, 1);
         StepUpCommand = new UiCommand("UiScaleStepUp", _ => StepUp());
         StepDownCommand = new UiCommand("UiScaleStepDown", _ => StepDown());
         ResetCommand = new UiCommand("UiScaleReset", _ => Reset());
      }

      /// <summary>The steps the user can choose from, in percent, ascending. 100 is always one of them.</summary>
      public IReadOnlyList<int> Steps { get; }

      /// <summary>The scale in force, in percent; always one of <see cref="Steps"/>. Starts at 100.</summary>
      public int Percent { get; private set; } = 100;

      /// <summary>The scale in force as a factor: 1.0 for 100%.</summary>
      public double Factor => Percent / 100.0;

      /// <summary>Whether a larger step exists.</summary>
      public bool CanStepUp => Percent < Steps[^1];

      /// <summary>Whether a smaller step exists.</summary>
      public bool CanStepDown => Percent > Steps[0];

      /// <summary>Raised on the UI thread after <see cref="Percent"/> has changed and every window follows it.</summary>
      public event EventHandler? Changed;

      /// <summary>Goes one step larger (Ctrl+=).</summary>
      public ICommand StepUpCommand { get; }

      /// <summary>Goes one step smaller (Ctrl+-).</summary>
      public ICommand StepDownCommand { get; }

      /// <summary>Goes back to 100% (Ctrl+0).</summary>
      public ICommand ResetCommand { get; }

      // Shared by every window and never frozen: changing ScaleX/ScaleY is enough for all of them to follow.
      internal ScaleTransform Transform { get; }

      /// <summary>
      /// Applies <paramref name="percent"/>, or the nearest step when it is not one of <see cref="Steps"/>, to
      /// every window and stores it for the next start.
      /// </summary>
      /// <param name="percent">The wanted scale in percent.</param>
      public void Set(int percent) {
         if (!_dispatcher.CheckAccess()) {
            _dispatcher.Invoke(() => Set(percent));
            return;
         }
         var step = Nearest(Steps, percent);
         if (step == Percent) return;
         Apply(step);
         Store(step);
         Changed?.Invoke(this, EventArgs.Empty);
      }

      /// <summary>Goes one step larger; nothing happens at the largest step.</summary>
      public void StepUp() {
         var index = IndexOf(Percent);
         if (index < Steps.Count - 1) Set(Steps[index + 1]);
      }

      /// <summary>Goes one step smaller; nothing happens at the smallest step.</summary>
      public void StepDown() {
         var index = IndexOf(Percent);
         if (index > 0) Set(Steps[index - 1]);
      }

      /// <summary>Goes back to 100%.</summary>
      public void Reset() => Set(100);

      private int IndexOf(int percent) {
         for (var i = 0; i < Steps.Count; i++) if (Steps[i] == percent) return i;
         return Steps.Count - 1;
      }

      /// <summary>The step of <paramref name="steps"/> nearest to <paramref name="percent"/>; the smaller one on a tie.</summary>
      internal static int Nearest(IReadOnlyList<int> steps, int percent) {
         var best = steps[0];
         foreach (var step in steps) {
            if (Math.Abs(step - percent) < Math.Abs(best - percent)) best = step;
         }
         return best;
      }

      #region Storage

      /// <summary>
      /// Reads the stored step and applies it without writing it back. A missing key or value, or one that is
      /// not a number, gives 100; a number in the allowed range but not a step gives the nearest step; a number
      /// outside the allowed range gives 100.
      /// </summary>
      internal void Load() {
         var step = 100;
         try {
            if (_baseKey is not null) {
               using var root = _baseKey();
               using var key = root.OpenSubKey(RegistrySubKey);
               step = ParseStored(key?.GetValue(RegistryValueName));
            }
         }
         catch (Exception x) {
            // An unreadable value is no reason to stop the application; it simply starts at 100%.
            _onWriteError?.Invoke(x);
         }
         Apply(step);
      }

      internal int ParseStored(object? value) {
         int? number = value switch {
            int i => i,
            string s when int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p) => p,
            _ => null
         };
         if (number is not { } n || n < UiScaleOptions.MinPercent || n > UiScaleOptions.MaxPercent) return 100;
         return Nearest(Steps, n);
      }

      private void Store(int step) {
         if (_baseKey is null) return;
         try {
            using var root = _baseKey();
            using var key = root.CreateSubKey(RegistrySubKey);
            key.SetValue(RegistryValueName, step, RegistryValueKind.DWord);
         }
         catch (Exception x) {
            _onWriteError?.Invoke(x);
         }
      }

      #endregion

      #region Windows

      // Changes the shared transform (every attached window follows at once) and resizes the fixed-size
      // windows by the ratio between the old and the new factor.
      private void Apply(int step) {
         var old = Factor;
         Percent = step;
         Transform.ScaleX = Transform.ScaleY = Factor;
         for (var i = _windows.Count - 1; i >= 0; i--) {
            if (!_windows[i].TryGetTarget(out var window)) {
               _windows.RemoveAt(i);
               continue;
            }
            if (window.GetValue(StateProperty) is ScaledWindow state) state.Update(window, old, Factor);
         }
      }

      /// <summary>
      /// Registers the class handler that scales every window of the process once it loads. Windows that
      /// attach themselves earlier (the main window and <c>EmWindow</c>, in <c>OnSourceInitialized</c>) are not
      /// attached twice.
      /// </summary>
      internal static void RegisterClassHandler() {
         if (s_classHandlerRegistered) return;
         s_classHandlerRegistered = true;
         EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => Current?.Attach((Window)sender)));
         // A popup inside a template (ComboBox dropdown, submenu, DatePicker) takes the transform of its
         // placement target by itself; a ContextMenu and a ToolTip open in a popup of their own and do not.
         EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent,
            new RoutedEventHandler((sender, _) => Current?.ScalePopupContent((FrameworkElement)sender)));
         EventManager.RegisterClassHandler(typeof(ToolTip), ToolTip.OpenedEvent,
            new RoutedEventHandler((sender, _) => Current?.ScalePopupContent((FrameworkElement)sender)));
      }

      /// <summary>
      /// Puts the shared transform on an open ContextMenu or ToolTip when its popup did not take the scale
      /// from its placement target. An element that already shows at the scale is left alone, so nothing is
      /// scaled twice.
      /// </summary>
      internal void ScalePopupContent(FrameworkElement element) {
         if (ReferenceEquals(element.LayoutTransform, Transform)) return;
         if (PresentationSource.FromVisual(element) is { RootVisual: { } top } && element.ActualWidth > 0) {
            var shown = element.TransformToAncestor(top).TransformBounds(new Rect(0, 0, element.ActualWidth, 1)).Width
               / element.ActualWidth;
            if (Math.Abs(shown - Factor) < 0.01) return;
         }
         if (element.LayoutTransform is not null && !element.LayoutTransform.Value.IsIdentity) return;
         element.LayoutTransform = Transform;
      }

      /// <summary>
      /// Scales <paramref name="window"/>: puts the shared transform on the root of its template, scales the
      /// caption height of its <see cref="WindowChrome"/>, and, for a window with an explicit size (not the
      /// main window or a detached window), its size. Calling it again for the same window does nothing.
      /// </summary>
      /// <param name="window">The window to scale.</param>
      /// <returns><c>true</c> when the transform is in place; <c>false</c> while the window has no template yet.</returns>
      internal bool Attach(Window window) {
         if (window.GetValue(StateProperty) is not ScaledWindow state) {
            state = new ScaledWindow(WindowChrome.GetWindowChrome(window));
            window.SetValue(StateProperty, state);
            _windows.Add(new WeakReference<Window>(window));
            state.Update(window, 1.0, Factor);
         }
         // A window whose template is not in place yet gets the transform when it loads (class handler).
         return state.PlaceTransform(window, Transform);
      }

      /// <summary>Adds the Ctrl+= / Ctrl+- / Ctrl+0 shortcuts (and their numeric keypad keys) to <paramref name="element"/>.</summary>
      internal void AddShortcuts(UIElement element) {
         element.InputBindings.Add(new KeyBinding(StepUpCommand, Key.OemPlus, ModifierKeys.Control));
         element.InputBindings.Add(new KeyBinding(StepUpCommand, Key.Add, ModifierKeys.Control));
         element.InputBindings.Add(new KeyBinding(StepDownCommand, Key.OemMinus, ModifierKeys.Control));
         element.InputBindings.Add(new KeyBinding(StepDownCommand, Key.Subtract, ModifierKeys.Control));
         element.InputBindings.Add(new KeyBinding(ResetCommand, Key.D0, ModifierKeys.Control));
         element.InputBindings.Add(new KeyBinding(ResetCommand, Key.NumPad0, ModifierKeys.Control));
      }

      // What the service changed on one window, so a later step can be applied as a ratio.
      private sealed class ScaledWindow(WindowChrome? chrome)
      {
         private readonly double _captionHeight = chrome?.CaptionHeight ?? 0;
         private bool _placed;

         // The transform goes on the root of the window's template (not the window itself, which WPF does
         // not lay out through a LayoutTransform), so the hand-made title row of EmWindow scales too.
         public bool PlaceTransform(Window window, ScaleTransform transform) {
            if (_placed) return true;
            window.ApplyTemplate();
            if (VisualTreeHelper.GetChildrenCount(window) == 0 ||
                VisualTreeHelper.GetChild(window, 0) is not FrameworkElement root) return false;
            root.LayoutTransform = transform;
            _placed = true;
            return true;
         }

         public void Update(Window window, double oldFactor, double newFactor) {
            // Ideal text formatting keeps scaled glyphs sharp; Display formatting snaps glyphs to the pixel grid
            // before the transform and blurs them afterwards. At 100% the window's own setting is left alone.
            if (newFactor == 1.0) window.ClearValue(TextOptions.TextFormattingModeProperty);
            else TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);

            // The caption drag area is measured in window units, not in the scaled ones of the title row.
            if (WindowChrome.GetWindowChrome(window) is { } current && _captionHeight > 0) {
               var height = _captionHeight * newFactor;
               if (current.CaptionHeight != height) {
                  if (current.IsFrozen) current = (WindowChrome)current.Clone();
                  current.CaptionHeight = height;
                  WindowChrome.SetWindowChrome(window, current);
               }
            }

            if (oldFactor == newFactor || !GetScalesWindowSize(window) ||
                window.WindowState != WindowState.Normal) return;
            var ratio = newFactor / oldFactor;
            var sizeToContent = window.SizeToContent;
            var width = sizeToContent is SizeToContent.Manual or SizeToContent.Height && !double.IsNaN(window.Width);
            var scaleHeight = sizeToContent is SizeToContent.Manual or SizeToContent.Width && !double.IsNaN(window.Height);
            if (!width && !scaleHeight) return;

            var area = SystemParameters.WorkArea;
            var oldWidth = window.ActualWidth > 0 ? window.ActualWidth : window.Width;
            var oldHeight = window.ActualHeight > 0 ? window.ActualHeight : window.Height;
            if (width) {
               if (window.MinWidth > 0) window.MinWidth = Math.Min(window.MinWidth * ratio, area.Width);
               window.Width = Math.Min(window.Width * ratio, area.Width);
            }
            if (scaleHeight) {
               if (window.MinHeight > 0) window.MinHeight = Math.Min(window.MinHeight * ratio, area.Height);
               window.Height = Math.Min(window.Height * ratio, area.Height);
            }
            // Keep the window centred where it was placed (CenterOwner or CenterScreen already ran).
            if (!double.IsNaN(window.Left) && width && !double.IsNaN(oldWidth))
               window.Left += (oldWidth - window.Width) / 2;
            if (!double.IsNaN(window.Top) && scaleHeight && !double.IsNaN(oldHeight))
               window.Top += (oldHeight - window.Height) / 2;
         }
      }

      #endregion
   }
}
