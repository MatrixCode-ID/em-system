using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Input;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Images;
using Em.Ui.Wpf.Shared;
using Em.Ui.Wpf.Windows;
using Microsoft.Win32;

namespace Em.Ui.Wpf.Dialogs;

/// <summary>What <see cref="ImagePicker.PickAsync"/> shows first and allows.</summary>
public sealed class ImagePickerOptions
{
   /// <summary>Title of the dialog.</summary>
   public string Title { get; set; } = "Choose image";

   /// <summary>Application selected when the dialog opens; ignored when the client is limited to one application.</summary>
   public string? Owner { get; set; }

   /// <summary>Tag selected when the dialog opens.</summary>
   public string? Tag { get; set; }

   /// <summary>Whether new images may be stored from the dialog, when the client can upload.</summary>
   public bool AllowUpload { get; set; } = true;

   /// <summary>Profile given to images stored from the dialog.</summary>
   public string? UploadProfile { get; set; }
}

/// <summary>Opens the image picker.</summary>
public static class ImagePicker
{
   /// <summary>Lets the user choose one image.</summary>
   /// <param name="owner">Window the dialog is centred on.</param>
   /// <param name="client">Client that reaches the server; <c>null</c> uses the administrator client.</param>
   /// <param name="options">Initial filter and what the dialog allows.</param>
   /// <returns>Id of the chosen image, or <c>null</c> when the dialog was cancelled.</returns>
   public static Task<string?> PickAsync(Window owner, IImageClient? client = null, ImagePickerOptions? options = null) {
      ArgumentNullException.ThrowIfNull(owner);
      var resolved = client ?? AdminImageClient.Default ?? throw new InvalidOperationException("No image client is available.");
      var dialog = new ImagePickerDialog(resolved, options ?? new ImagePickerOptions()) { Owner = owner };
      return Task.FromResult(dialog.ShowDialog() == true ? dialog.Vm.SelectedRow?.Id : null);
   }
}

/// <summary>Dialog that lists images with filters, search and paging and returns the chosen one.</summary>
public partial class ImagePickerDialog : EmWindow
{
   /// <summary>Creates the dialog without a client, for designers and XAML checks.</summary>
   public ImagePickerDialog() {
      InitializeComponent();
      Vm.MainWindow = this;
      Vm.RequestClose += result => DialogResult = result;
      Vm.PickUploadFiles = () => {
         var dialog = new OpenFileDialog { Title = "Add images", Multiselect = true, CheckFileExists = true,
            Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.tif;*.tiff;*.bmp;*.gif;*.heic;*.heif;*.psd;*.svg|All files|*.*" };
         return dialog.ShowDialog(this) == true ? dialog.FileNames : null;
      };
   }

   /// <summary>Creates the dialog and loads the first page.</summary>
   /// <param name="client">Client that reaches the server.</param>
   /// <param name="options">Initial filter and what the dialog allows.</param>
   public ImagePickerDialog(IImageClient client, ImagePickerOptions options) : this() {
      Title = options.Title;
      Vm.Attach(client, options);
      _ = Vm.LoadAsync();
   }

   /// <summary>View model of the dialog.</summary>
   public ImagePickerVm Vm => (ImagePickerVm)DataContext;

   private void OnRowDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ChangedButton == MouseButton.Left && Vm.ChooseCommandAllowed()) Vm.ChooseCommand();
   }
}

/// <summary>A choice of a filter in the image picker.</summary>
/// <param name="Value">Value sent to the server; <c>null</c> does not filter.</param>
/// <param name="Caption">Text shown.</param>
/// <param name="Unfiled">Only images that are not in a folder.</param>
public sealed record ImagePickerChoice(string? Value, string Caption, bool Unfiled = false);

/// <summary>View model of <see cref="ImagePickerDialog"/>.</summary>
public sealed class ImagePickerVm : MvvmModelBase
{
   /// <summary>Images per page.</summary>
   public const int PageSize = 40;

   private IImageClient? _client;
   private ImagePickerOptions _options = new();
   private ImageTree? _tree;
   private bool _filling;

   /// <summary>Creates the view model.</summary>
   public ImagePickerVm() {
      RegisterCommand(nameof(SearchCommand), SearchCommand, () => IsNotBusy && _client is not null);
      RegisterCommand(nameof(PreviousPageCommand), PreviousPageCommand, () => IsNotBusy && Page > 1);
      RegisterCommand(nameof(NextPageCommand), NextPageCommand, () => IsNotBusy && Page * PageSize < Total);
      RegisterCommand(nameof(ChooseCommand), ChooseCommand, ChooseCommandAllowed);
      RegisterCommand(nameof(UploadCommand), UploadCommand, () => IsNotBusy && CanUpload);
   }

   /// <summary>Asks the view to close with a result.</summary>
   public event Action<bool>? RequestClose;

   /// <summary>Asks the view for files to store.</summary>
   public Func<string[]?>? PickUploadFiles { get; set; }

   /// <summary>Client the list comes from.</summary>
   public IImageClient? Client { get => Get<IImageClient>(); private set => Set(value); }

   /// <summary>Applications to choose from.</summary>
   public ObservableCollection<ImagePickerChoice> Applications { get; } = [];

   /// <summary>Folders of the chosen application.</summary>
   public ObservableCollection<ImagePickerChoice> Folders { get; } = [];

   /// <summary>Tags to choose from.</summary>
   public ObservableCollection<ImagePickerChoice> Tags { get; } = [];

   /// <summary>Images of the page.</summary>
   public ObservableCollection<ImageListItem> Rows { get; } = [];

   /// <summary>Chosen application.</summary>
   public ImagePickerChoice? SelectedApplication {
      get => Get<ImagePickerChoice>();
      set => Set(value, changed => {
         if (_filling) return;
         FillFolders();
         _ = SearchCommand();
      });
   }

   /// <summary>Chosen folder.</summary>
   public ImagePickerChoice? SelectedFolder { get => Get<ImagePickerChoice>(); set => Set(value, changed => { if (!_filling) _ = SearchCommand(); }); }

   /// <summary>Chosen tag.</summary>
   public ImagePickerChoice? SelectedTag { get => Get<ImagePickerChoice>(); set => Set(value, changed => { if (!_filling) _ = SearchCommand(); }); }

   /// <summary>Text looked for in the image name.</summary>
   public string Search { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Selected image.</summary>
   public ImageListItem? SelectedRow { get => Get<ImageListItem>(); set => Set(value, _ => RaiseCommands()); }

   /// <summary>Page number, starting at 1.</summary>
   public int Page { get => Get<int>(1); private set => Set(value); }

   /// <summary>Images that match the filter.</summary>
   public int Total { get => Get<int>(); private set => Set(value); }

   /// <summary>Message below the filters.</summary>
   public string Status { get => Get<string>() ?? ""; private set => Set(value); }

   /// <summary>Whether the application can be chosen: not when the client is limited to one.</summary>
   public bool CanChooseApplication => _client?.Owner is null;

   /// <summary>Whether the dialog offers Upload.</summary>
   public bool CanUpload => _client is { CanUpload: true } && _options.AllowUpload;

   /// <summary>Whether the list is empty after loading.</summary>
   public bool IsEmpty => IsNotBusy && Rows.Count == 0;

   /// <summary>Text of the pager.</summary>
   public string PageCaption => Total == 0 ? "No images" : $"Page {Page} of {Math.Max(1, (Total + PageSize - 1) / PageSize)} · {Total:N0} images";

   /// <summary>Sets the client and the options before the first load.</summary>
   public void Attach(IImageClient client, ImagePickerOptions options) {
      _client = client;
      _options = options;
      Client = client;
      NotifyChanged(nameof(CanChooseApplication));
      NotifyChanged(nameof(CanUpload));
      RaiseCommands();
   }

   /// <summary>Loads the filters and the first page.</summary>
   public Task LoadAsync() => RunAsync("Loading images...", async () => {
      var client = _client!;
      _tree = await client.TreeAsync();
      var tags = await client.TagsAsync();
      _filling = true;
      try {
         Applications.Clear();
         if (client.Owner is null) Applications.Add(new ImagePickerChoice(null, "All applications"));
         foreach (var node in _tree.Owners) Applications.Add(new ImagePickerChoice(node.Owner, node.Owner));
         var wanted = client.Owner ?? _options.Owner;
         if (wanted is not null && Applications.All(x => x.Value != wanted)) Applications.Add(new ImagePickerChoice(wanted, wanted));
         SelectedApplication = Applications.FirstOrDefault(x => x.Value == wanted) ?? Applications.FirstOrDefault();
         Tags.Clear();
         Tags.Add(new ImagePickerChoice(null, "All tags"));
         foreach (var tag in tags) Tags.Add(new ImagePickerChoice(tag.Name, tag.Name));
         SelectedTag = Tags.FirstOrDefault(x => x.Value == _options.Tag) ?? Tags[0];
         FillFolders();
      }
      finally { _filling = false; }
      Page = 1;
      await ListAsync();
   });

   private void FillFolders() {
      var was = _filling;
      _filling = true;
      try {
         Folders.Clear();
         Folders.Add(new ImagePickerChoice(null, "All folders"));
         if (SelectedApplication?.Value is { } owner && _tree?.Owners.FirstOrDefault(x => x.Owner == owner) is { } node) {
            Folders.Add(new ImagePickerChoice(null, "Unfiled", true));
            foreach (var (folder, path) in Flatten(node.Folders, null, "")) Folders.Add(new ImagePickerChoice(folder.Id, path));
         }
         SelectedFolder = Folders[0];
      }
      finally { _filling = was; }
   }

   internal static IEnumerable<(ImageFolderInfo Folder, string Path)> Flatten(ImageFolderInfo[] folders, string? parent, string prefix) {
      foreach (var folder in folders.Where(x => x.ParentId == parent).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) {
         var path = prefix + folder.Name;
         yield return (folder, path);
         foreach (var child in Flatten(folders, folder.Id, path + " / ")) yield return child;
      }
   }

   private async Task ListAsync() {
      var page = await _client!.ListAsync(new ImageListQuery {
         Owner = SelectedApplication?.Value, FolderId = SelectedFolder?.Value, Unfiled = SelectedFolder?.Unfiled == true,
         Search = Search.Trim().Length == 0 ? null : Search.Trim(), Tag = SelectedTag?.Value, Page = Page, PageSize = PageSize
      });
      Rows.Clear();
      foreach (var row in page.Items) Rows.Add(row);
      Total = page.Total;
      Page = page.Page;
      SelectedRow = null;
      Status = "";
      NotifyChanged(nameof(PageCaption));
   }

   /// <summary>Applies the filters and shows the first page.</summary>
   public Task SearchCommand() => RunAsync("Loading images...", () => { Page = 1; return ListAsync(); });

   /// <summary>Shows the previous page.</summary>
   public Task PreviousPageCommand() => RunAsync("Loading images...", () => { Page--; return ListAsync(); });

   /// <summary>Shows the next page.</summary>
   public Task NextPageCommand() => RunAsync("Loading images...", () => { Page++; return ListAsync(); });

   /// <summary>Closes the dialog with the selected image.</summary>
   public void ChooseCommand() => RequestClose?.Invoke(true);

   /// <summary>Whether an image is selected.</summary>
   public bool ChooseCommandAllowed() => IsNotBusy && SelectedRow is not null;

   /// <summary>Stores new images in the chosen application and folder, then selects the last one.</summary>
   public async Task UploadCommand() {
      var owner = _client?.Owner ?? SelectedApplication?.Value;
      if (owner is null) {
         Status = "Choose an application first: a new image belongs to one application.";
         return;
      }
      if (PickUploadFiles?.Invoke() is not { Length: > 0 } files) return;
      ImageInfo? last = null;
      await RunAsync("Storing images...", async () => {
         foreach (var file in files) {
            WaiterText = "Storing " + Path.GetFileName(file) + "...";
            await using var stream = File.OpenRead(file);
            last = await _client!.UploadAsync(new ImageUploadRequest {
               FileName = Path.GetFileName(file), Owner = owner, FolderId = SelectedFolder?.Value, Profile = _options.UploadProfile
            }, stream);
         }
         Page = 1;
         await ListAsync();
      });
      if (last is not null) SelectedRow = Rows.FirstOrDefault(x => x.Id == last.Id);
   }

   private async Task RunAsync(string caption, Func<Task> action) {
      if (IsBusy || _client is null) return;
      try {
         IsBusy = InWaiting = true;
         WaiterText = caption;
         RaiseCommands();
         await action();
      }
      catch (ActionException ex) {
         Status = ex.Message.Replace("Server Error: ", "");
      }
      catch (Exception ex) {
         Status = "The images could not be loaded: " + ex.Message;
      }
      finally {
         InWaiting = IsBusy = false;
         RaiseCommands();
      }
   }

   private void RaiseCommands() {
      NotifyChanged(nameof(IsEmpty));
      NotifyChanged(nameof(PageCaption));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}
