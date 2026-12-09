using System.Collections.ObjectModel;
using System.IO;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Images;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Navigations;

/// <summary>What the public link dialog returned.</summary>
/// <param name="Remove">Remove the link instead of saving it.</param>
/// <param name="Folder">Public folder.</param>
/// <param name="FileName">Public file name.</param>
public sealed record ImageLinkChoice(bool Remove, string Folder, string FileName);

/// <summary>
/// View model of Image Editor: one image with its attributes, focus point, variants and public links. It works
/// through an <see cref="IImageClient"/>, so the same screen serves administrators and the users of a module; what
/// the client cannot do is hidden.
/// </summary>
public sealed class ImageEditorVm : MvvmModelBase
{
   private IImageClient? _client;
   private string? _imageId;
   private string? _editingVariantId;
   private ImageTree? _tree;

   /// <summary>Creates the view model.</summary>
   public ImageEditorVm() {
      Draft.CropChanged += () => OverlayChanged?.Invoke();
      RegisterCommand(nameof(RefreshCommand), RefreshCommand, () => IsNotBusy && _client is not null && !IsVariantEditorOpen);
      RegisterCommand(nameof(SaveCommand), SaveCommand, () => CanEditNow && IsDirty);
      RegisterCommand(nameof(DeleteCommand), DeleteCommand, () => CanBrowse && CanDelete);
      RegisterCommand(nameof(DownloadOriginalCommand), DownloadOriginalCommand, () => CanBrowse);
      RegisterCommand(nameof(LinkOriginalCommand), LinkOriginalCommand, () => CanBrowse && CanEditLinks);
      RegisterCommand(nameof(AddVariantCommand), AddVariantCommand, () => CanBrowse && CanEditVariants);
      RegisterCommand(nameof(EditVariantCommand), EditVariantCommand, () => CanBrowse && CanEditVariants && SelectedVariant is not null);
      RegisterCommand(nameof(RegenerateVariantCommand), RegenerateVariantCommand, () => CanBrowse && CanEditVariants && SelectedVariant is not null);
      RegisterCommand(nameof(DeleteVariantCommand), DeleteVariantCommand, () => CanBrowse && CanEditVariants && SelectedVariant is not null);
      RegisterCommand(nameof(DownloadVariantCommand), DownloadVariantCommand, () => CanBrowse && SelectedVariant is { HasResult: true });
      RegisterCommand(nameof(LinkVariantCommand), LinkVariantCommand, () => CanBrowse && CanEditLinks && SelectedVariant is not null);
      RegisterCommand(nameof(SaveVariantCommand), SaveVariantCommand, () => IsNotBusy && IsVariantEditorOpen);
      RegisterCommand(nameof(CloseEditorCommand), CloseEditorCommand, () => IsNotBusy);
   }

   /// <summary>Asks the view to confirm a destructive action: message, title.</summary>
   public Func<string, string, bool>? Confirm { get; set; }

   /// <summary>Asks the view where to save a download: proposed file name.</summary>
   public Func<string, string?>? PickSavePath { get; set; }

   /// <summary>Asks the view for a public link: subject, media type, current link, proposed file name, known folders.</summary>
   public Func<string, string, ImageLinkInfo?, string, string[], ImageLinkChoice?>? EditLink { get; set; }

   /// <summary>Raised when the focus point or the crop changed, so that the preview redraws its markers.</summary>
   public event Action? OverlayChanged;

   /// <summary>Client the editor works through.</summary>
   public IImageClient? Client { get => Get<IImageClient>(); private set => Set(value); }

   /// <summary>The image as last loaded.</summary>
   public ImageInfo? Image { get => Get<ImageInfo>(); private set => Set(value); }

   /// <summary>Id of the image, for the preview.</summary>
   public string? ImageId { get => Get<string>(); private set => Set(value); }

   /// <summary>Whether the image is loaded.</summary>
   public bool IsLoaded { get => Get<bool>(); private set => Set(value); }

   /// <summary>Message at the bottom of the screen.</summary>
   public string Status { get => Get<string>() ?? ""; private set => Set(value); }

   /// <summary>Display name.</summary>
   public string Name { get => Get<string>() ?? ""; set => Set(value, _ => Touch()); }

   /// <summary>Alternative text.</summary>
   public string Alt { get => Get<string>() ?? ""; set => Set(value, _ => Touch()); }

   /// <summary>Tags separated by commas.</summary>
   public string TagsText { get => Get<string>() ?? ""; set => Set(value, _ => Touch()); }

   /// <summary>Folders of the application.</summary>
   public ObservableCollection<ImagePickerChoice> Folders { get; } = [];

   /// <summary>Chosen folder.</summary>
   public ImagePickerChoice? SelectedFolder { get => Get<ImagePickerChoice>(); set => Set(value, _ => Touch()); }

   /// <summary>Horizontal focus point, 0 (left) to 1 (right).</summary>
   public double FocusX { get => Get(0.5); private set => Set(value); }

   /// <summary>Vertical focus point, 0 (top) to 1 (bottom).</summary>
   public double FocusY { get => Get(0.5); private set => Set(value); }

   /// <summary>Focus point as text.</summary>
   public string FocusCaption => $"Focus point: {FocusX:P0} from the left, {FocusY:P0} from the top";

   /// <summary>Whether attributes differ from what was loaded.</summary>
   public bool IsDirty { get => Get<bool>(); private set => Set(value, _ => RaiseCommands()); }

   /// <summary>Variants of the image.</summary>
   public ObservableCollection<ImageVariantInfo> Variants { get; } = [];

   /// <summary>Selected variant.</summary>
   public ImageVariantInfo? SelectedVariant { get => Get<ImageVariantInfo>(); set => Set(value, _ => RaiseCommands()); }

   /// <summary>Fields of the variant being added or edited.</summary>
   public ImageVariantDraft Draft { get; } = new();

   /// <summary>Whether the variant editor is open.</summary>
   public bool IsVariantEditorOpen { get => Get<bool>(); private set => Set(value, _ => { RaiseCommands(); OverlayChanged?.Invoke(); }); }

   /// <summary>Title of the variant editor.</summary>
   public string VariantEditorTitle => _editingVariantId is null ? "NEW VARIANT" : "VARIANT";

   /// <summary>Whether attributes can be changed.</summary>
   public bool CanEdit => _client?.CanEdit == true && Image?.State == ImageState.Active;

   /// <summary>Whether variants can be changed.</summary>
   public bool CanEditVariants => _client?.CanEditVariants == true && Image?.State == ImageState.Active;

   /// <summary>Whether public links can be changed.</summary>
   public bool CanEditLinks => _client?.CanEditLinks == true && Image?.State == ImageState.Active;

   /// <summary>Whether the image can be deleted.</summary>
   public bool CanDelete => _client?.CanDelete == true && Image?.State == ImageState.Active;

   /// <summary>Whether the screen accepts actions.</summary>
   public bool CanBrowse => IsLoaded && IsNotBusy && !IsVariantEditorOpen;

   /// <summary>Whether attributes can be typed now.</summary>
   public bool CanEditNow => CanBrowse && CanEdit;

   /// <summary>Whether the image is deleted.</summary>
   public bool IsDeleted => Image?.State == ImageState.Deleted;

   /// <summary>Whether the image carries a warning (an SVG with active content).</summary>
   public bool HasWarning => !string.IsNullOrEmpty(Image?.Warning);

   /// <summary>Facts about the original.</summary>
   public string OriginalCaption => Image is not { } image ? ""
      : $"{image.FileName} · {image.Mime} · {image.Width:N0} × {image.Height:N0} px · {CdnManagerVm.FormatSize(image.Bytes)} · version {image.Version}";

   /// <summary>Public address of the original, or a note that there is none.</summary>
   public string OriginalLinkCaption => Image?.OriginalLink is { } link ? link.Url : "No public link";

   /// <summary>Whether the original has a public link.</summary>
   public bool HasOriginalLink => Image?.OriginalLink is not null;

   /// <summary>Whether a variant is still waiting, so the view keeps refreshing.</summary>
   public bool NeedsPolling => IsLoaded && Variants.Any(x => x.State is ImageVariantState.Pending or ImageVariantState.Processing or ImageVariantState.Outdated);

   /// <summary>Opens an image.</summary>
   /// <param name="client">Client to work through.</param>
   /// <param name="imageId">Id of the image.</param>
   public Task LoadAsync(IImageClient client, string imageId) {
      _client = client;
      _imageId = imageId;
      Client = client;
      return ReloadAsync();
   }

   /// <summary>Loads the image again.</summary>
   public Task ReloadAsync() => RunAsync("Loading image...", async () => {
      Apply(await _client!.GetAsync(_imageId!), keepDraft: false);
      try { _tree = await _client.TreeAsync(); }
      catch (ActionException) { _tree = null; }
      FillFolders();
      IsLoaded = true;
      Status = "";
   });

   /// <summary>Reloads the image.</summary>
   public Task RefreshCommand() => ReloadAsync();

   /// <summary>Refreshes the variants without a wait overlay; used by the view while variants are being generated.</summary>
   public async Task PollAsync() {
      if (IsBusy || !IsLoaded || IsVariantEditorOpen || _client is null || _imageId is null) return;
      try { Apply(await _client.GetAsync(_imageId), keepDraft: true); }
      catch (Exception) { /* the next tick tries again */ }
   }

   private void Apply(ImageInfo image, bool keepDraft) {
      var selected = SelectedVariant?.Id;
      Image = image;
      ImageId = image.Id;
      Variants.Clear();
      foreach (var variant in image.Variants) Variants.Add(variant);
      SelectedVariant = Variants.FirstOrDefault(x => x.Id == selected);
      if (!keepDraft || !IsDirty) {
         Name = image.Name;
         Alt = image.Alt ?? "";
         TagsText = string.Join(", ", image.Tags);
         FocusX = image.FocusX;
         FocusY = image.FocusY;
         if (Folders.Count > 0) SelectedFolder = Folders.FirstOrDefault(x => x.Value == image.FolderId) ?? Folders[0];
         IsDirty = false;
      }
      NavigationEntry?.SetTitle(ImageNavigationPayload.TitleOf(image.Name));
      foreach (var name in (string[])[nameof(CanEdit), nameof(CanEditVariants), nameof(CanEditLinks), nameof(CanDelete), nameof(IsDeleted), nameof(HasWarning),
                  nameof(OriginalCaption), nameof(OriginalLinkCaption), nameof(HasOriginalLink), nameof(FocusCaption), nameof(NeedsPolling)]) NotifyChanged(name);
      RaiseCommands();
      OverlayChanged?.Invoke();
   }

   private void FillFolders() {
      Folders.Clear();
      Folders.Add(new ImagePickerChoice(null, "(not in a folder)"));
      if (Image is { } image && _tree?.Owners.FirstOrDefault(x => x.Owner == image.Owner) is { } node)
         foreach (var (folder, path) in ImagePickerVm.Flatten(node.Folders, null, "")) Folders.Add(new ImagePickerChoice(folder.Id, path));
      if (Image?.FolderId is { } id && Folders.All(x => x.Value != id)) Folders.Add(new ImagePickerChoice(id, Image.FolderName ?? id));
      var dirty = IsDirty;
      SelectedFolder = Folders.FirstOrDefault(x => x.Value == Image?.FolderId) ?? Folders[0];
      IsDirty = dirty;
   }

   private void Touch() {
      if (IsLoaded && IsNotBusy) IsDirty = true;
   }

   /// <summary>Moves the focus point; saved with the other attributes.</summary>
   /// <param name="x">0 (left) to 1 (right).</param>
   /// <param name="y">0 (top) to 1 (bottom).</param>
   public void SetFocus(double x, double y) {
      if (!CanEditNow) return;
      FocusX = Math.Round(Math.Clamp(x, 0, 1), 4);
      FocusY = Math.Round(Math.Clamp(y, 0, 1), 4);
      NotifyChanged(nameof(FocusCaption));
      IsDirty = true;
      OverlayChanged?.Invoke();
   }

   /// <summary>Saves name, alternative text, folder, tags and focus point.</summary>
   public Task SaveCommand() => RunAsync("Saving image...", async () => {
      var image = Image!;
      var saved = await _client!.SaveAsync(new ImageSave {
         Id = image.Id, Name = Name.Trim(), Alt = Alt.Trim(), Owner = image.Owner, FolderId = SelectedFolder?.Value, FocusX = FocusX, FocusY = FocusY,
         Tags = [.. TagsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
      });
      IsDirty = false;
      Apply(saved, keepDraft: false);
      Status = "Image saved.";
   });

   /// <summary>Deletes the image and closes the tab.</summary>
   public async Task DeleteCommand() {
      if (Image is not { } image) return;
      var links = image.Variants.Count(x => x.Link is not null) + (image.OriginalLink is null ? 0 : 1);
      var note = links > 0 ? $" Its {links} public link(s) stop working at once." : "";
      if (Confirm?.Invoke($"Delete image '{image.Name}'?{note} An administrator can restore it from Deleted in Image Storage Manager.", "Delete image") != true) return;
      if (await RunAsync("Deleting image...", () => _client!.DeleteAsync([image.Id])) && NavigationEntry is { } entry) await entry.Close();
   }

   /// <summary>Saves the original to a file.</summary>
   public Task DownloadOriginalCommand() => Image is { } image ? DownloadAsync(null, image.FileName) : Task.CompletedTask;

   /// <summary>Saves the selected variant to a file.</summary>
   public Task DownloadVariantCommand() => Image is { } image && SelectedVariant is { } variant
      ? DownloadAsync(variant.Name, ImageNames.SuggestFileName(image.Name, variant.Name, variant.Mime)) : Task.CompletedTask;

   private async Task DownloadAsync(string? variant, string fileName) {
      if (PickSavePath?.Invoke(fileName) is not { } path) return;
      await RunAsync("Downloading...", async () => {
         await using var source = await _client!.DownloadAsync(_imageId!, variant, false);
         await using var target = File.Create(path);
         await source.CopyToAsync(target);
         Status = "Saved to " + path;
      });
   }

   /// <summary>Sets, changes or removes the public link of the original.</summary>
   public Task LinkOriginalCommand() => Image is { } image
      ? LinkAsync(null, image.Name + " · original", image.Mime, image.OriginalLink, ImageNames.SuggestFileName(image.Name, null, image.Mime)) : Task.CompletedTask;

   /// <summary>Sets, changes or removes the public link of the selected variant.</summary>
   public Task LinkVariantCommand() {
      if (Image is not { } image || SelectedVariant is not { } variant) return Task.CompletedTask;
      var mime = variant.Mime ?? ImageNames.MimeOf(variant.Spec.Format);
      return LinkAsync(variant.Id, image.Name + " · " + variant.Name, mime, variant.Link, ImageNames.SuggestFileName(image.Name, variant.Name, mime));
   }

   private async Task LinkAsync(string? variantId, string subject, string mime, ImageLinkInfo? current, string suggested) {
      string[] folders = [];
      await RunAsync("Loading public folders...", async () => folders = await _client!.LinkFoldersAsync());
      if (EditLink?.Invoke(subject, mime, current, suggested, folders) is not { } choice) return;
      await RunAsync("Saving public link...", async () => {
         if (choice.Remove) {
            if (current is not null) await _client!.RemoveLinkAsync(current.Id);
            Status = "Public link removed.";
         }
         else {
            var saved = await _client!.SaveLinkAsync(new ImageLinkSave { ImageId = _imageId!, VariantId = variantId, Folder = choice.Folder, FileName = choice.FileName });
            Status = "Public link: " + saved.Url;
         }
         var status = Status;
         Apply(await _client!.GetAsync(_imageId!), keepDraft: true);
         Status = status;
      });
   }

   /// <summary>Opens the variant editor for a new variant.</summary>
   public void AddVariantCommand() {
      if (Image is not { } image) return;
      _editingVariantId = null;
      Draft.Load("", new ImageVariantSpec { Width = Math.Min(1600, Math.Max(1, image.Width)) }, image.Width, image.Height, canRename: true);
      NotifyChanged(nameof(VariantEditorTitle));
      IsVariantEditorOpen = true;
   }

   /// <summary>Opens the variant editor for the selected variant. A variant that comes from a profile becomes a manual one when saved.</summary>
   public void EditVariantCommand() {
      if (Image is not { } image || SelectedVariant is not { } variant) return;
      if (variant.Source == ImageVariantSource.Profile && Confirm?.Invoke(
             $"Variant '{variant.Name}' comes from profile '{image.ProfileName}'. Saving a change turns it into a manual variant: later changes of the profile no longer reach it. Edit it?",
             "Edit profile variant") != true) return;
      _editingVariantId = variant.Id;
      Draft.Load(variant.Name, variant.Spec.Clone(), image.Width, image.Height, canRename: false);
      NotifyChanged(nameof(VariantEditorTitle));
      IsVariantEditorOpen = true;
   }

   /// <summary>Saves the variant in the editor; it is generated in the background.</summary>
   public async Task SaveVariantCommand() {
      var spec = Draft.ToSpec();
      if ((_editingVariantId is null ? ImageNames.ValidateVariantName(Draft.Name.Trim()) : null) is { } nameError) { Status = nameError; return; }
      if (spec.Validate() is { } specError) { Status = specError; return; }
      if (await RunAsync("Saving variant...", async () => {
             var saved = await _client!.SaveVariantAsync(new ImageVariantSave { Id = _editingVariantId, ImageId = _imageId!, Name = Draft.Name.Trim(), Spec = spec });
             Apply(await _client.GetAsync(_imageId!), keepDraft: true);
             SelectedVariant = Variants.FirstOrDefault(x => x.Id == saved.Id);
             Status = $"Variant '{saved.Name}' is being generated.";
          })) IsVariantEditorOpen = false;
   }

   /// <summary>Closes the variant editor without saving.</summary>
   public void CloseEditorCommand() => IsVariantEditorOpen = false;

   /// <summary>Queues the selected variant to be generated again.</summary>
   public Task RegenerateVariantCommand() => SelectedVariant is not { } variant ? Task.CompletedTask : RunAsync("Queueing variant...", async () => {
      await _client!.RegenerateVariantAsync(variant.Id);
      Apply(await _client.GetAsync(_imageId!), keepDraft: true);
      Status = $"Variant '{variant.Name}' is being generated again.";
   });

   /// <summary>Deletes the selected variant and its public link.</summary>
   public async Task DeleteVariantCommand() {
      if (SelectedVariant is not { } variant) return;
      var note = variant.Link is { } link ? $" Its public link {link.Path} stops working at once." : "";
      if (Confirm?.Invoke($"Delete variant '{variant.Name}'?{note}", "Delete variant") != true) return;
      await RunAsync("Deleting variant...", async () => {
         await _client!.DeleteVariantAsync(variant.Id);
         Apply(await _client.GetAsync(_imageId!), keepDraft: true);
         Status = $"Variant '{variant.Name}' deleted.";
      });
   }

   private async Task<bool> RunAsync(string caption, Func<Task> action) {
      if (IsBusy || _client is null || _imageId is null) return false;
      try {
         IsBusy = InWaiting = true;
         WaiterText = caption;
         RaiseCommands();
         await action();
         return true;
      }
      catch (ActionException ex) {
         Status = ex.Message.Replace("Server Error: ", "");
      }
      catch (Exception ex) {
         Status = "The operation did not complete: " + ex.Message;
      }
      finally {
         InWaiting = IsBusy = false;
         RaiseCommands();
      }
      return false;
   }

   private void RaiseCommands() {
      NotifyChanged(nameof(CanBrowse));
      NotifyChanged(nameof(CanEditNow));
      NotifyChanged(nameof(NeedsPolling));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}
