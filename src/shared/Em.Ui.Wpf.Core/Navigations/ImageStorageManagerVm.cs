using System.Collections.ObjectModel;
using System.IO;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Images;
using Em.Ui.Wpf.Dialogs;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Navigations;

/// <summary>One tab of Image Storage Manager.</summary>
/// <param name="Key">Identity of the tab.</param>
/// <param name="Title">Text of the tab.</param>
public sealed record ImageManagerTab(string Key, string Title);

/// <summary>What a node of the image tree stands for.</summary>
public enum ImageTreeNodeKind
{
   /// <summary>Every active image.</summary>
   All,
   /// <summary>One application.</summary>
   Owner,
   /// <summary>Images of an application that are in no folder.</summary>
   Unfiled,
   /// <summary>A management folder.</summary>
   Folder,
   /// <summary>Deleted images.</summary>
   Deleted
}

/// <summary>A node of the image tree: all images, an application, its unfiled images, a folder or the deleted images.</summary>
public sealed class ImageTreeNode : MvvmModelBase
{
   /// <summary>What the node stands for.</summary>
   public ImageTreeNodeKind Kind { get; init; }

   /// <summary>Application of the node; <c>null</c> for All and Deleted.</summary>
   public string? Owner { get; init; }

   /// <summary>The folder of a folder node.</summary>
   public ImageFolderInfo? Folder { get; init; }

   /// <summary>Text of the node.</summary>
   public string Caption { get; init; } = "";

   /// <summary>Number of images below the node.</summary>
   public int Count { get; init; }

   /// <summary>Child nodes.</summary>
   public ObservableCollection<ImageTreeNode> Children { get; } = [];

   /// <summary>Whether the node is expanded.</summary>
   public bool IsExpanded { get => Get<bool>(); set => Set(value); }

   /// <summary>Whether the node is selected.</summary>
   public bool IsSelected { get => Get<bool>(); set => Set(value); }

   /// <summary>Identity that survives a reload of the tree.</summary>
   public string Key => $"{Kind}|{Owner}|{Folder?.Id}";
}

/// <summary>A node of the public folder tree.</summary>
public sealed class ImageLinkFolderNode : MvvmModelBase
{
   /// <summary>Whether the node stands for every public link.</summary>
   public bool IsAll { get; init; }

   /// <summary>Path of the public folder; empty for the root.</summary>
   public string Path { get; init; } = "";

   /// <summary>Text of the node.</summary>
   public string Caption { get; init; } = "";

   /// <summary>Links in the folder and below it.</summary>
   public int Count { get; init; }

   /// <summary>Child folders.</summary>
   public ObservableCollection<ImageLinkFolderNode> Children { get; } = [];

   /// <summary>Whether the node is expanded.</summary>
   public bool IsExpanded { get => Get<bool>(); set => Set(value); }

   /// <summary>Whether the node is selected.</summary>
   public bool IsSelected { get => Get<bool>(); set => Set(value); }
}

/// <summary>What the upload dialog returned.</summary>
/// <param name="Owner">Application.</param>
/// <param name="FolderId">Folder, or <c>null</c>.</param>
/// <param name="Profile">Profile, or <c>null</c>.</param>
/// <param name="Tags">Tags.</param>
public sealed record ImageUploadChoice(string Owner, string? FolderId, string? Profile, string[] Tags);

/// <summary>
/// View model of Image Storage Manager: images by application and folder, public links, profiles and settings.
/// Every action is an administrator action of <see cref="IImageStorageServices"/>.
/// </summary>
public sealed partial class ImageStorageManagerVm : MvvmModelBase
{
   internal const int PageSize = 50;
   private IImageStorageServices? _service;
   private ImageTree? _tree;
   private bool _loaded;

   /// <summary>Creates the view model on a given service instead of the one of the application, for example in a test.</summary>
   /// <param name="service">Service the screen talks to.</param>
   public ImageStorageManagerVm(IImageStorageServices service) : this() => _service = service;

   /// <summary>Creates the view model.</summary>
   public ImageStorageManagerVm() {
      Tabs = [new("images", "Images"), new("links", "Public links"), new("profiles", "Profiles"), new("settings", "Settings")];
      RegisterCommand(nameof(RefreshCommand), RefreshCommand, () => CanBrowse);
      RegisterCommand(nameof(SearchCommand), SearchCommand, () => CanBrowse);
      RegisterCommand(nameof(PreviousPageCommand), PreviousPageCommand, () => CanBrowse && Page > 1);
      RegisterCommand(nameof(NextPageCommand), NextPageCommand, () => CanBrowse && Page * PageSize < Total);
      RegisterCommand(nameof(UploadCommand), UploadCommand, () => CanBrowse && !IsDeletedView);
      RegisterCommand(nameof(OpenCommand), OpenCommand, () => CanBrowse && SelectedImages.Count == 1);
      RegisterCommand(nameof(MoveCommand), MoveCommand, () => CanBrowse && !IsDeletedView && SelectedImages.Count > 0);
      RegisterCommand(nameof(TagsCommand), TagsCommand, () => CanBrowse && !IsDeletedView && SelectedImages.Count > 0);
      RegisterCommand(nameof(DeleteCommand), DeleteCommand, () => CanBrowse && !IsDeletedView && SelectedImages.Count > 0);
      RegisterCommand(nameof(RestoreCommand), RestoreCommand, () => CanBrowse && IsDeletedView && SelectedImages.Count > 0);
      RegisterCommand(nameof(PurgeCommand), PurgeCommand, () => CanBrowse && IsDeletedView && SelectedImages.Count > 0);
      RegisterCommand(nameof(NewFolderCommand), NewFolderCommand, () => CanBrowse && SelectedNode?.Owner is not null);
      RegisterCommand(nameof(RenameFolderCommand), RenameFolderCommand, () => CanBrowse && SelectedNode?.Folder is not null);
      RegisterCommand(nameof(DeleteFolderCommand), DeleteFolderCommand, () => CanBrowse && SelectedNode?.Folder is not null);
      RegisterLinkCommands();
      RegisterProfileCommands();
      RegisterCommand(nameof(SaveSettingsCommand), SaveSettingsCommand, () => CanBrowse && Settings is not null);
   }

   #region View hooks

   /// <summary>Asks the view to confirm a destructive action: message, title.</summary>
   public Func<string, string, bool>? Confirm { get; set; }

   /// <summary>Asks the view for image files to store.</summary>
   public Func<string[]?>? PickUploadFiles { get; set; }

   /// <summary>Asks the view for one line of text: title, caption, initial text.</summary>
   public Func<string, string, string, string?>? AskText { get; set; }

   /// <summary>Asks the view where new images go: file count, tree, profile names, application, folder.</summary>
   public Func<int, ImageTree, string[], string?, string?, ImageUploadChoice?>? AskUpload { get; set; }

   /// <summary>Asks the view for one choice: title, label, help, choices, confirm text.</summary>
   public Func<string, string, string, ImagePickerChoice[], string, ImagePickerChoice?>? AskChoice { get; set; }

   /// <summary>Asks the view for a public link: subject, media type, current link, proposed file name, known folders.</summary>
   public Func<string, string, ImageLinkInfo?, string, string[], ImageLinkChoice?>? EditLink { get; set; }

   /// <summary>Copies text to the clipboard.</summary>
   public Action<string>? CopyText { get; set; }

   /// <summary>Opens an address in the browser.</summary>
   public Action<string>? OpenUrl { get; set; }

   #endregion

   /// <summary>Tabs of the screen.</summary>
   public ImageManagerTab[] Tabs { get; }

   /// <summary>Selected tab.</summary>
   public ImageManagerTab? SelectedTab {
      get => Get<ImageManagerTab>() ?? Tabs[0];
      set => Set(value, changed => {
         foreach (var name in (string[])[nameof(IsImagesTab), nameof(IsLinksTab), nameof(IsProfilesTab), nameof(IsSettingsTab)]) NotifyChanged(name);
         if (_loaded && IsNotBusy) _ = LoadTabAsync();
      });
   }

   /// <summary>Whether the Images tab is shown.</summary>
   public bool IsImagesTab => SelectedTab?.Key == "images";

   /// <summary>Whether the Public links tab is shown.</summary>
   public bool IsLinksTab => SelectedTab?.Key == "links";

   /// <summary>Whether the Profiles tab is shown.</summary>
   public bool IsProfilesTab => SelectedTab?.Key == "profiles";

   /// <summary>Whether the Settings tab is shown.</summary>
   public bool IsSettingsTab => SelectedTab?.Key == "settings";

   /// <summary>Message at the bottom of the screen.</summary>
   public string Status { get => Get<string>() ?? ""; private set => Set(value); }

   /// <summary>Whether the screen accepts actions.</summary>
   public bool CanBrowse => IsNotBusy && !IsProfileEditorOpen;

   /// <summary>Administrator client used by thumbnails.</summary>
   public IImageClient? Client => AdminImageClient.Default;

   #region Images

   /// <summary>Roots of the image tree.</summary>
   public ObservableCollection<ImageTreeNode> Nodes { get; } = [];

   /// <summary>Selected node of the image tree.</summary>
   public ImageTreeNode? SelectedNode {
      get => Get<ImageTreeNode>();
      set => Set(value, changed => {
         NotifyChanged(nameof(IsDeletedView));
         NotifyChanged(nameof(IsActiveView));
         NotifyChanged(nameof(ListCaption));
         UpdateState();
         if (_loaded && IsNotBusy && value is not null) { Page = 1; _ = LoadImagesAsync(); }
      });
   }

   /// <summary>Whether deleted images are listed.</summary>
   public bool IsDeletedView => SelectedNode?.Kind == ImageTreeNodeKind.Deleted;

   /// <summary>Whether active images are listed.</summary>
   public bool IsActiveView => !IsDeletedView;

   /// <summary>Images of the current page.</summary>
   public ObservableCollection<ImageListItem> Images { get; } = [];

   /// <summary>Selected images.</summary>
   public List<ImageListItem> SelectedImages { get; private set; } = [];

   /// <summary>Text searched in image names.</summary>
   public string Search { get => Get<string>() ?? ""; set => Set(value); }

   /// <summary>Tags to filter by; the first entry means no filter.</summary>
   public ObservableCollection<string> TagChoices { get; } = [];

   /// <summary>Chosen tag filter.</summary>
   public string? SelectedTag {
      get => Get<string>();
      set => Set(value, changed => { if (_loaded && IsNotBusy) { Page = 1; _ = LoadImagesAsync(); } });
   }

   /// <summary>Current page, from 1.</summary>
   public int Page { get => Get(1); private set => Set(value); }

   /// <summary>Images that match the filter.</summary>
   public int Total { get => Get<int>(); private set => Set(value); }

   /// <summary>Position in the list.</summary>
   public string PageCaption => Total == 0 ? "No images" : $"{(Page - 1) * PageSize + 1:N0}–{Math.Min(Page * PageSize, Total):N0} of {Total:N0}";

   /// <summary>Heading of the list.</summary>
   public string ListCaption => (SelectedNode?.Kind) switch {
      ImageTreeNodeKind.Deleted => "DELETED IMAGES",
      ImageTreeNodeKind.Owner => (SelectedNode.Owner ?? "").ToUpperInvariant(),
      ImageTreeNodeKind.Unfiled => (SelectedNode.Owner + " · unfiled").ToUpperInvariant(),
      ImageTreeNodeKind.Folder => (SelectedNode.Owner + " · " + SelectedNode.Caption).ToUpperInvariant(),
      _ => "ALL IMAGES"
   };

   /// <summary>Called by the view when the selection of the list changed.</summary>
   /// <param name="items">Selected rows.</param>
   public void SetSelection(IEnumerable<ImageListItem> items) {
      SelectedImages = [.. items];
      UpdateState();
   }

   /// <summary>Loads the screen for the first time.</summary>
   public async Task LoadAsync() {
      _service ??= EmApp?.ServiceProvider.GetService(typeof(IImageStorageServices)) as IImageStorageServices;
      if (_service is null) { Status = "Image Storage is not available in this application."; return; }
      await RunAsync("Loading images...", async () => {
         await LoadTreeAsync();
         await LoadImagesCoreAsync();
         _loaded = true;
      });
      if (!IsImagesTab) await LoadTabAsync();
   }

   /// <summary>Reloads the current tab.</summary>
   public Task RefreshCommand() => _loaded ? LoadTabAsync() : LoadAsync();

   private Task LoadTabAsync() => SelectedTab?.Key switch {
      "links" => RunAsync("Loading public links...", async () => { await LoadLinkFoldersAsync(); await LoadLinksCoreAsync(); }),
      "profiles" => RunAsync("Loading profiles...", LoadProfilesCoreAsync),
      "settings" => RunAsync("Loading settings...", LoadSettingsCoreAsync),
      _ => RunAsync("Loading images...", async () => { await LoadTreeAsync(); await LoadImagesCoreAsync(); })
   };

   private async Task LoadTreeAsync() {
      var selected = SelectedNode?.Key;
      var expanded = Flatten(Nodes).Where(x => x.IsExpanded).Select(x => x.Key).ToHashSet();
      var first = Nodes.Count == 0;
      _tree = await _service!.GetMeta_ImageTree();
      var tags = await _service.GetMeta_ImageTags();
      var tag = SelectedTag;
      TagChoices.Clear();
      TagChoices.Add(AllTags);
      foreach (var item in tags) TagChoices.Add(item.Name);
      Set(TagChoices.Contains(tag ?? "") ? tag : AllTags, null, nameof(SelectedTag));

      Nodes.Clear();
      Nodes.Add(new ImageTreeNode { Kind = ImageTreeNodeKind.All, Caption = "All images", Count = _tree.TotalImages });
      foreach (var owner in _tree.Owners) {
         var node = new ImageTreeNode { Kind = ImageTreeNodeKind.Owner, Owner = owner.Owner, Caption = owner.Owner, Count = owner.ImageCount, IsExpanded = first };
         node.Children.Add(new ImageTreeNode { Kind = ImageTreeNodeKind.Unfiled, Owner = owner.Owner, Caption = "Unfiled", Count = owner.UnfiledCount });
         AddFolders(node, owner, null);
         Nodes.Add(node);
      }
      Nodes.Add(new ImageTreeNode { Kind = ImageTreeNodeKind.Deleted, Caption = "Deleted", Count = _tree.DeletedImages });
      foreach (var node in Flatten(Nodes)) if (expanded.Contains(node.Key)) node.IsExpanded = true;
      var target = Flatten(Nodes).FirstOrDefault(x => x.Key == selected) ?? Nodes[0];
      target.IsSelected = true;
      Set<ImageTreeNode?>(target, null, nameof(SelectedNode));
      foreach (var name in (string[])[nameof(IsDeletedView), nameof(IsActiveView), nameof(ListCaption)]) NotifyChanged(name);
   }

   internal const string AllTags = "(all tags)";

   private static void AddFolders(ImageTreeNode parent, ImageOwnerNode owner, string? parentId) {
      foreach (var folder in owner.Folders.Where(x => x.ParentId == parentId).OrderBy(x => x.Order).ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) {
         var node = new ImageTreeNode { Kind = ImageTreeNodeKind.Folder, Owner = owner.Owner, Folder = folder, Caption = folder.Name, Count = folder.ImageCount };
         AddFolders(node, owner, folder.Id);
         parent.Children.Add(node);
      }
   }

   internal static IEnumerable<ImageTreeNode> Flatten(IEnumerable<ImageTreeNode> nodes) {
      foreach (var node in nodes) {
         yield return node;
         foreach (var child in Flatten(node.Children)) yield return child;
      }
   }

   private Task LoadImagesAsync() => RunAsync("Loading images...", LoadImagesCoreAsync);

   private async Task LoadImagesCoreAsync() {
      var node = SelectedNode;
      var tag = SelectedTag is null or AllTags ? null : SelectedTag;
      var search = string.IsNullOrWhiteSpace(Search) ? null : Search.Trim();
      var page = await _service!.GetMeta_Images(node?.Owner, node?.Folder?.Id, node?.Kind == ImageTreeNodeKind.Unfiled, node?.Kind == ImageTreeNodeKind.Deleted,
         search, tag, Page, PageSize);
      if (page.Items.Length == 0 && page.Total > 0 && Page > 1) {
         Page = Math.Max(1, (page.Total + PageSize - 1) / PageSize);
         page = await _service.GetMeta_Images(node?.Owner, node?.Folder?.Id, node?.Kind == ImageTreeNodeKind.Unfiled, node?.Kind == ImageTreeNodeKind.Deleted,
            search, tag, Page, PageSize);
      }
      Images.Clear();
      foreach (var item in page.Items) Images.Add(item);
      SelectedImages = [];
      Total = page.Total;
      NotifyChanged(nameof(PageCaption));
   }

   /// <summary>Searches from the first page.</summary>
   public Task SearchCommand() { Page = 1; return LoadImagesAsync(); }

   /// <summary>Shows the previous page.</summary>
   public Task PreviousPageCommand() { Page = Math.Max(1, Page - 1); return LoadImagesAsync(); }

   /// <summary>Shows the next page.</summary>
   public Task NextPageCommand() { Page++; return LoadImagesAsync(); }

   /// <summary>Asks for files and stores them.</summary>
   public Task UploadCommand() => PickUploadFiles?.Invoke() is { Length: > 0 } files ? UploadFilesAsync(files) : Task.CompletedTask;

   /// <summary>Stores files, after asking for application, folder, profile and tags.</summary>
   /// <param name="files">Paths of the files.</param>
   public async Task UploadFilesAsync(string[] files) {
      if (!CanBrowse || IsDeletedView || _tree is null || files.Length == 0) return;
      string[] profiles = [];
      if (!await RunAsync("Loading profiles...", async () => profiles = [.. (await _service!.GetMeta_ImageProfiles()).Where(x => x.IsActive).Select(x => x.Name)])) return;
      if (AskUpload?.Invoke(files.Length, _tree, profiles, SelectedNode?.Owner, SelectedNode?.Folder?.Id) is not { } choice) return;
      var stored = 0;
      var failures = new List<string>();
      await RunAsync("Uploading...", async () => {
         foreach (var file in files) {
            WaiterText = $"Uploading {stored + failures.Count + 1:N0} of {files.Length:N0}...";
            try {
               await using var stream = File.OpenRead(file);
               await _service!.PostGetMeta_ImageUpload(new ImageUploadRequest {
                  FileName = Path.GetFileName(file), Owner = choice.Owner, FolderId = choice.FolderId, Profile = choice.Profile, Tags = choice.Tags
               }, stream);
               stored++;
            }
            catch (Exception ex) when (ex is ActionException or IOException or UnauthorizedAccessException) {
               failures.Add($"{Path.GetFileName(file)}: {ex.Message.Replace("Server Error: ", "")}");
            }
         }
         await LoadTreeAsync();
         await LoadImagesCoreAsync();
         Status = failures.Count == 0 ? $"{stored:N0} image(s) stored."
            : $"{stored:N0} image(s) stored, {failures.Count:N0} refused. {string.Join(" ", failures.Take(3))}";
      });
   }

   /// <summary>Opens the selected image in Image Editor.</summary>
   public Task OpenCommand() => SelectedImages is [var image] ? OpenImageAsync(image.Id, image.Name) : Task.CompletedTask;

   /// <summary>Opens an image in Image Editor.</summary>
   /// <param name="imageId">Id of the image.</param>
   /// <param name="name">Name for the tab title.</param>
   public Task OpenImageAsync(string imageId, string? name) => NavigationEntry is { } entry
      ? entry.NavigateTo(Em.Ui.Wpf.Core.EmApp.ImageEditorNavigationName, ImageNavigationPayload.Open(imageId, null, name)) : Task.CompletedTask;

   /// <summary>Moves the selected images to a folder of their application.</summary>
   public async Task MoveCommand() {
      var images = SelectedImages;
      if (images.Count == 0 || _tree is null) return;
      var owners = images.Select(x => x.Owner).Distinct().ToArray();
      if (owners.Length != 1) { Status = "Select images of one application to move them; a folder belongs to one application."; return; }
      var choices = new List<ImagePickerChoice> { new(null, "(not in a folder)") };
      if (_tree.Owners.FirstOrDefault(x => x.Owner == owners[0]) is { } node)
         choices.AddRange(ImagePickerVm.Flatten(node.Folders, null, "").Select(x => new ImagePickerChoice(x.Folder.Id, x.Path)));
      if (AskChoice?.Invoke("Move to folder", "Folder", $"Move {images.Count:N0} image(s) of '{owners[0]}' to this folder. Public links are not affected.", [.. choices], "Move") is not { } choice) return;
      await MoveImagesAsync([.. images.Select(x => x.Id)], choice.Value);
   }

   /// <summary>Moves images to a folder; used by Move and by drag and drop onto the tree.</summary>
   /// <param name="imageIds">Ids of the images.</param>
   /// <param name="folderId">Target folder, or <c>null</c> for none.</param>
   public Task MoveImagesAsync(string[] imageIds, string? folderId) => RunAsync("Moving images...", async () => {
      await _service!.PostMeta_ImagesMove(new ImageBatchRequest { ImageIds = imageIds, FolderId = folderId });
      await LoadTreeAsync();
      await LoadImagesCoreAsync();
      Status = $"{imageIds.Length:N0} image(s) moved.";
   });

   /// <summary>Whether images dragged from the list can be dropped on a node.</summary>
   /// <param name="node">Target node.</param>
   public bool CanDropImagesOn(ImageTreeNode? node) => CanBrowse && !IsDeletedView && SelectedImages.Count > 0
      && node is { Kind: ImageTreeNodeKind.Folder or ImageTreeNodeKind.Unfiled } && SelectedImages.All(x => x.Owner == node.Owner);

   /// <summary>Moves the selected images onto a node of the tree.</summary>
   /// <param name="node">Target node.</param>
   public Task DropImagesOnAsync(ImageTreeNode node) => CanDropImagesOn(node)
      ? MoveImagesAsync([.. SelectedImages.Select(x => x.Id)], node.Folder?.Id) : Task.CompletedTask;

   /// <summary>Whether a folder can be dropped on a node.</summary>
   /// <param name="folder">Folder being dragged.</param>
   /// <param name="target">Target node.</param>
   public bool CanDropFolderOn(ImageTreeNode? folder, ImageTreeNode? target) {
      if (!CanBrowse || folder?.Folder is null || target is not { Kind: ImageTreeNodeKind.Folder or ImageTreeNodeKind.Owner } || target.Owner != folder.Owner) return false;
      if (target.Folder?.Id == folder.Folder.ParentId) return false;
      return !Flatten([folder]).Contains(target);
   }

   /// <summary>Moves a folder below another folder or to the top of its application.</summary>
   /// <param name="folder">Folder being moved.</param>
   /// <param name="target">Target node.</param>
   public Task DropFolderOnAsync(ImageTreeNode folder, ImageTreeNode target) => !CanDropFolderOn(folder, target) ? Task.CompletedTask
      : RunAsync("Moving folder...", async () => {
         await _service!.PostGetMeta_ImageFolderSave(new ImageFolderSave { Id = folder.Folder!.Id, Owner = folder.Owner!, ParentId = target.Folder?.Id, Name = folder.Folder.Name });
         await LoadTreeAsync();
         Status = $"Folder '{folder.Caption}' moved.";
      });

   /// <summary>Adds or removes tags on the selected images.</summary>
   public async Task TagsCommand() {
      var images = SelectedImages;
      if (images.Count == 0) return;
      if (AskText?.Invoke("Tags", $"Tags to add to {images.Count:N0} image(s), separated by commas. Put '-' before a tag to remove it, for example: summer, -draft", "") is not { } text) return;
      var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
      var add = parts.Where(x => !x.StartsWith('-')).ToArray();
      var remove = parts.Where(x => x.StartsWith('-')).Select(x => x[1..].Trim()).Where(x => x.Length > 0).ToArray();
      if (add.Length == 0 && remove.Length == 0) return;
      await RunAsync("Saving tags...", async () => {
         await _service!.PostMeta_ImagesTag(new ImageBatchRequest { ImageIds = [.. images.Select(x => x.Id)], AddTags = add, RemoveTags = remove });
         await LoadTreeAsync();
         await LoadImagesCoreAsync();
         Status = $"Tags of {images.Count:N0} image(s) changed.";
      });
   }

   /// <summary>Deletes the selected images; they can be restored from Deleted.</summary>
   public async Task DeleteCommand() {
      var images = SelectedImages;
      if (images.Count == 0) return;
      var links = images.Sum(x => x.LinkCount);
      var note = links > 0 ? $" Their {links:N0} public link(s) answer 404 at once; a copy in a CDN lasts until its cache expires." : "";
      if (Confirm?.Invoke($"Delete {images.Count:N0} image(s)?{note} Deleted images stay in Deleted until they are restored or deleted permanently.", "Delete images") != true) return;
      await BatchAsync("Deleting images...", images, _service!.PostMeta_ImagesDelete, "deleted");
   }

   /// <summary>Restores the selected deleted images.</summary>
   public Task RestoreCommand() => SelectedImages is { Count: > 0 } images ? BatchAsync("Restoring images...", images, _service!.PostMeta_ImagesRestore, "restored") : Task.CompletedTask;

   /// <summary>Deletes the selected deleted images for good.</summary>
   public async Task PurgeCommand() {
      var images = SelectedImages;
      if (images.Count == 0) return;
      if (Confirm?.Invoke($"Delete {images.Count:N0} image(s) permanently? The originals, their variants and their public links are removed and cannot be restored.", "Delete permanently") != true) return;
      await BatchAsync("Deleting images permanently...", images, _service!.PostMeta_ImagesPurge, "deleted permanently");
   }

   private Task BatchAsync(string caption, List<ImageListItem> images, Func<ImageBatchRequest, Task> action, string done) => RunAsync(caption, async () => {
      await action(new ImageBatchRequest { ImageIds = [.. images.Select(x => x.Id)] });
      await LoadTreeAsync();
      await LoadImagesCoreAsync();
      Status = $"{images.Count:N0} image(s) {done}.";
   });

   /// <summary>Creates a folder below the selected application or folder.</summary>
   public async Task NewFolderCommand() {
      if (SelectedNode is not { Owner: { } owner } node) return;
      var parent = node.Folder;
      if (AskText?.Invoke("New folder", parent is null ? $"Name of the new folder of '{owner}'." : $"Name of the new folder below '{parent.Name}'.", "") is not { } name
          || string.IsNullOrWhiteSpace(name)) return;
      await RunAsync("Creating folder...", async () => {
         await _service!.PostGetMeta_ImageFolderSave(new ImageFolderSave { Owner = owner, ParentId = parent?.Id, Name = name.Trim() });
         node.IsExpanded = true;
         await LoadTreeAsync();
         Status = $"Folder '{name.Trim()}' created.";
      });
   }

   /// <summary>Renames the selected folder.</summary>
   public async Task RenameFolderCommand() {
      if (SelectedNode?.Folder is not { } folder) return;
      if (AskText?.Invoke("Rename folder", "New name of the folder. Public links are not affected.", folder.Name) is not { } name
          || string.IsNullOrWhiteSpace(name) || name.Trim() == folder.Name) return;
      await RunAsync("Renaming folder...", async () => {
         await _service!.PostGetMeta_ImageFolderSave(new ImageFolderSave { Id = folder.Id, Owner = folder.Owner, ParentId = folder.ParentId, Name = name.Trim() });
         await LoadTreeAsync();
         Status = $"Folder renamed to '{name.Trim()}'.";
      });
   }

   /// <summary>Deletes the selected folder; only an empty folder can be deleted.</summary>
   public async Task DeleteFolderCommand() {
      if (SelectedNode?.Folder is not { } folder) return;
      if (Confirm?.Invoke($"Delete folder '{folder.Name}'? Only a folder without images and without folders in it can be deleted.", "Delete folder") != true) return;
      await RunAsync("Deleting folder...", async () => {
         await _service!.PostMeta_ImageFolderDelete(folder.Id);
         await LoadTreeAsync();
         await LoadImagesCoreAsync();
         Status = $"Folder '{folder.Name}' deleted.";
      });
   }

   #endregion

   #region Settings

   /// <summary>Settings being edited.</summary>
   public ImageSettings? Settings { get => Get<ImageSettings>(); private set => Set(value); }

   /// <summary>Totals of the store.</summary>
   public ImageStatus? StoreStatus { get => Get<ImageStatus>(); private set => Set(value); }

   /// <summary>Totals of the store as text.</summary>
   public string StoreCaption => StoreStatus is not { } s ? ""
      : $"{s.Images:N0} images ({s.DeletedImages:N0} deleted) · originals {CdnManagerVm.FormatSize(s.OriginalBytes)} · variants {CdnManagerVm.FormatSize(s.VariantBytes)} · "
        + $"{s.VariantsWaiting:N0} variant(s) waiting, {s.VariantsFailed:N0} failed · {s.Links:N0} public link(s) · {s.Profiles:N0} profile(s) · bucket '{s.Bucket}'"
        + (s.StorageAvailable ? "" : " · Object Storage is switched off: images cannot be stored or served until it is switched on.");

   private async Task LoadSettingsCoreAsync() {
      Settings = await _service!.GetMeta_ImageSettings();
      StoreStatus = await _service.GetMeta_ImageStatus();
      NotifyChanged(nameof(StoreCaption));
   }

   /// <summary>Saves the settings; they apply at once.</summary>
   public async Task SaveSettingsCommand() {
      if (Settings is not { } settings) return;
      if (settings.Validate() is { } error) { Status = error; return; }
      await RunAsync("Saving settings...", async () => {
         Settings = await _service!.PostGetMeta_ImageSettingsSave(settings);
         Status = "Settings saved.";
      });
   }

   #endregion

   private async Task<bool> RunAsync(string caption, Func<Task> action) {
      if (IsBusy || _service is null) return false;
      try {
         IsBusy = InWaiting = true;
         WaiterText = caption;
         UpdateState();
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
         UpdateState();
      }
      return false;
   }

   private void UpdateState() {
      NotifyChanged(nameof(CanBrowse));
      foreach (var command in Commands) command.RaiseCanExecuteChanged();
   }
}
