using System.Collections.ObjectModel;
using Em.Shared;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Windows
{
   /// <summary>
   /// What the status bar at the bottom of the main window shows. Reach it through
   /// <c>EmApp.MainWindow.Vm.StatusBar</c> and change it on the UI thread.
   /// </summary>
   /// <remarks>
   /// An item may be a string, a <see cref="System.Windows.UIElement"/>, or any object with a data template.
   /// Windows torn off from a tab do not show the bar.
   /// </remarks>
   public class MainStatusBarVm : NotifyPropertyBase
   {
      /// <summary>Whether the bar is shown. Defaults to <c>true</c>.</summary>
      public bool IsVisible {
         get => Get(true);
         set => Set(value);
      }

      /// <summary>The message at the left edge of the bar. Defaults to "Ready".</summary>
      public string? Text {
         get => Get<string?>("Ready");
         set => Set(value);
      }

      /// <summary>Items drawn right after <see cref="Text"/>.</summary>
      public ObservableCollection<object> LeftItems { get; } = [];

      /// <summary>Items drawn on the right, just before <see cref="SystemItems"/>.</summary>
      public ObservableCollection<object> RightItems { get; } = [];

      /// <summary>
      /// The fixed slots the engine owns, against the right edge of the bar: the UI scale (<see cref="Scale"/>,
      /// only when the host turned it on), the product version (<see cref="Version"/>), and the launcher update
      /// slot (<see cref="Updates"/>, only when an installed launcher started the process). Read-only to
      /// modules, so the slots never move.
      /// </summary>
      public ReadOnlyObservableCollection<object> SystemItems { get; }

      private readonly ObservableCollection<object> _systemItems;

      /// <summary>The product version slot.</summary>
      public StatusVersionItem Version { get; } = new();

      /// <summary>
      /// The UI scale slot, left of <see cref="Version"/>, or <c>null</c> when the host never called
      /// <c>EmAppBuilder.UseUiScale</c>.
      /// </summary>
      public StatusScaleItem? Scale { get; private set; }

      /// <summary>Creates the bar content with the engine's system slots.</summary>
      public MainStatusBarVm() : this(null) { }

      /// <summary>Creates the bar content with the engine's system slots, the UI scale slot included when given.</summary>
      /// <param name="scale">The application's UI scale, or <c>null</c> when it is off.</param>
      public MainStatusBarVm(UiScaleService? scale) {
         _systemItems = new(Updates.IsVisible ? [Version, Updates] : [Version]);
         SystemItems = new(_systemItems);
         if (scale is not null) UseScale(scale);
      }

      // The main window's view model is created by its XAML, before the window knows the application, so the
      // slot is added once the application is known. It always goes first, left of the version.
      internal void UseScale(UiScaleService scale) {
         if (Scale is not null) return;
         Scale = new StatusScaleItem(scale);
         _systemItems.Insert(0, Scale);
      }
      /// <summary>Update slot to the right of the product version.</summary>
      public StatusUpdateItem Updates { get; } = new();
   }
}
