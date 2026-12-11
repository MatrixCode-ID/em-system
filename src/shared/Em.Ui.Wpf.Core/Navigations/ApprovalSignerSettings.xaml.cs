using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Data;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Em.Api.Core.Models;
using Em.Ui.Core.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Shared;
using Microsoft.Extensions.DependencyInjection;
using Em.Ui.Wpf.Dialogs;

namespace Em.Ui.Wpf.Navigations;

/// <summary>Configures primary and backup signers; changes affect only future requests.</summary>
public partial class ApprovalSignerSettings : UserControl, INavigationBody {
   private Point _dragStart;
   /// <summary>Creates the System Approval Editor.</summary>
   public ApprovalSignerSettings(EmApp app) { InitializeComponent(); Vm.EmApp = app; }
   /// <summary>Screen view model.</summary>
   public ApprovalSignerSettingsVm Vm => (ApprovalSignerSettingsVm)DataContext;
   /// <inheritdoc />
   public Task OnNavigatingIn(INavigation sender, NavigatingEventArgs args) => Vm.RefreshCommand();
   /// <inheritdoc />
   public Task OnNavigatingAway(INavigation sender, NavigatingEventArgs args) => Task.CompletedTask;
   /// <inheritdoc />
   public Task OnReloadRequested(INavigation sender, NavigationEventArgs args) => Vm.RefreshCommand();
   /// <inheritdoc />
   public Task OnRelease(INavigation sender) => Task.CompletedTask;
   private void OnDragStart(object sender, MouseButtonEventArgs args) => _dragStart = args.GetPosition(this);
   // A set card's step list never scrolls itself; the wheel scrolls the column of cards.
   private void OnSetWheel(object sender, MouseWheelEventArgs args) {
      if (args.Handled || sender is not DependencyObject source) return;
      args.Handled = true;
      var parent = VisualTreeHelper.GetParent(source) as UIElement;
      parent?.RaiseEvent(new MouseWheelEventArgs(args.MouseDevice, args.Timestamp, args.Delta) { RoutedEvent = MouseWheelEvent, Source = sender });
   }
   private void OnPoolDoubleClick(object sender, MouseButtonEventArgs args) {
      if (args.ClickCount != 2 || sender is not FrameworkElement { DataContext: ApprovalPoolItem item }) return;
      var command = Vm.Commands[nameof(Vm.AddToSelectedStepCommand)];
      if (command?.CanExecute(item) == true) command.Execute(item);
   }
   private void OnPoolMove(object sender, MouseEventArgs args) {
      if (args.LeftButton != MouseButtonState.Pressed || Vm.IsBusy || sender is not FrameworkElement { DataContext: ApprovalPoolItem { Active: true } item } || (item.Skip && !Vm.SkipEnabled)) return;
      var point = args.GetPosition(this);
      if (Math.Abs(point.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(point.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
      DragDrop.DoDragDrop((DependencyObject)sender, item, DragDropEffects.Copy);
   }
   private void OnDragOver(object sender, DragEventArgs args) {
      args.Effects = !Vm.IsBusy && sender is FrameworkElement { DataContext: ApprovalSignerStepVm step } &&
         args.Data.GetData(typeof(ApprovalPoolItem)) is ApprovalPoolItem { Active: true } item && step.Accepts(item) ? DragDropEffects.Copy : DragDropEffects.None;
      args.Handled = true;
   }
   private void OnDrop(object sender, DragEventArgs args) {
      if (sender is FrameworkElement { DataContext: ApprovalSignerStepVm step } && args.Data.GetData(typeof(ApprovalPoolItem)) is ApprovalPoolItem item) {
         var command = Vm.Commands[nameof(Vm.DropSignerCommand)]; var input = new ApprovalSignerDrop(step, item);
         if (command?.CanExecute(input) == true) command.Execute(input);
      }
      args.Handled = true;
   }
}
/// <summary>One user, the static Dynamic Signer or the static Skip offered by the pool.</summary>
public sealed record ApprovalPoolItem(string? UserId, string Name, bool Active, bool Dynamic = false, bool Skip = false) {
   /// <summary>Explicit display text, also marking inactive users.</summary>
   public string Caption => Name + (Active ? string.Empty : " · inactive");
   /// <summary>Short avatar text derived from the display name.</summary>
   public string Initials => Dynamic ? "DS" : Skip ? string.Empty : string.Concat(Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(x => x[0])).ToUpperInvariant();
}
/// <summary>A selected signer keeps its owning step so its commands are unambiguous.</summary>
public sealed record ApprovalAssignedSigner(ApprovalSignerStepVm Step, ApprovalPoolItem User) {
   /// <summary>Whether this chip represents the primary signer.</summary>
   public bool IsPrimary => ReferenceEquals(Step.Primary, this);
   /// <summary>Role label beneath the user's name.</summary>
   public string Caption => IsPrimary ? (User.Skip ? "Step is passed over" : User.Dynamic ? "Dynamic signer" : "Signer") : "Four-eyes backup";
   /// <summary>Compact marker for dynamic or inactive identities.</summary>
   public string Marker => User.Dynamic ? "DS" : User.Skip || User.Active ? string.Empty : "!";
   /// <summary>Whether the chip is the Skip assignment, which has no backups and cannot be promoted.</summary>
   public bool IsSkip => User.Skip;
   /// <summary>Whether the chip offers the Make signer action.</summary>
   public bool CanPromote => !User.Skip;
}
/// <summary>One drag operation from the user pool to a step.</summary>
public sealed record ApprovalSignerDrop(ApprovalSignerStepVm Step, ApprovalPoolItem User);
/// <summary>Converts a System definition to its step and alternate set count, for example <c>5 steps · 1 alternate set</c>.</summary>
public sealed class ApprovalDefinitionCaptionConverter : IValueConverter {
   /// <summary>Formats the caption of an approval capability.</summary>
   public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) {
      if (value is not ApprovalCapability capability) return string.Empty;
      var sets = capability.AlternateSets?.Length ?? 0;
      return $"{capability.Steps.Length} steps" + (sets == 0 ? string.Empty : $" · {sets} alternate {(sets == 1 ? "set" : "sets")}");
   }
   /// <summary>Not supported; the caption is display only.</summary>
   public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
/// <summary>The main set or one declared alternate set of the selected definition, shown as one card.</summary>
public sealed class ApprovalSignerSetVm : MvvmModelBase {
   /// <summary>Creates a card; a null set is the main set.</summary>
   public ApprovalSignerSetVm(ApprovalSignerSettingsVm owner, ApprovalAlternateSet? set) {
      Owner = owner; Set = set;
      RegisterCommand(nameof(ToggleExpandedCommand), ToggleExpandedCommand, ToggleExpandedCommandAllowed);
   }
   /// <summary>Owning editor.</summary>
   public ApprovalSignerSettingsVm Owner { get; }
   /// <summary>The declared alternate set; null for the main set.</summary>
   public ApprovalAlternateSet? Set { get; }
   /// <summary>Whether this card is an alternate set.</summary>
   public bool IsAlternate => Set is not null;
   /// <summary>Card title: <c>Main</c> or the declared set title.</summary>
   public string Title => Set?.Title ?? "Main";
   /// <summary>Card description shown under the title.</summary>
   public string Description => Set is null ? "Used when the request names no set." : Set.Description;
   /// <summary>Chip next to the title.</summary>
   public string KindText => Set is null ? "Default" : "Alternate set";
   /// <summary>Steps of the set, identical in name, level and order to the main set.</summary>
   public ObservableCollection<ApprovalSignerStepVm> Steps { get; } = [];
   /// <summary>Whether the step table is shown; every card opens expanded.</summary>
   public bool IsExpanded { get => Get(true); set => Set(value); }
   /// <summary>The selected step when it belongs to this card; kept in step with the editor's selection.</summary>
   public ApprovalSignerStepVm? SelectedStep {
      get => Get<ApprovalSignerStepVm?>();
      set { if (Set(value) && value is not null) Owner.SelectedStep = value; }
   }
   /// <summary>Number of alternate steps without a user, DS or Skip.</summary>
   public int NotSetCount => IsAlternate ? Steps.Count(x => x.IsEmpty) : 0;
   /// <summary>Whether the warning chip is shown.</summary>
   public bool HasNotSet => NotSetCount > 0;
   /// <summary>Warning chip text, for example <c>1 step not set</c>.</summary>
   public string NotSetText => NotSetCount == 1 ? "1 step not set" : $"{NotSetCount} steps not set";
   /// <summary>Opening or closing a card is always allowed.</summary>
   public bool ToggleExpandedCommandAllowed() => true;
   /// <summary>Opens or closes the card; the state is not saved.</summary>
   public void ToggleExpandedCommand() => IsExpanded = !IsExpanded;
   internal void Refresh() { NotifyChanged(nameof(NotSetCount)); NotifyChanged(nameof(HasNotSet)); NotifyChanged(nameof(NotSetText)); }
}
/// <summary>Draft signers for one server-declared step in one set.</summary>
public sealed class ApprovalSignerStepVm : MvvmModelBase {
   /// <summary>Creates a draft for one declared step of the main set.</summary>
   public ApprovalSignerStepVm(ApprovalSignerSettingsVm owner, ApprovalSystemStep step) : this(owner, null, step) { }
   /// <summary>Creates a draft for one declared step of a set card; a null card means the main set.</summary>
   public ApprovalSignerStepVm(ApprovalSignerSettingsVm owner, ApprovalSignerSetVm? set, ApprovalSystemStep step) {
      Owner = owner; Set = set; Step = step; Backups.CollectionChanged += (_, _) => Changed();
   }
   /// <summary>Owning editor.</summary>
   public ApprovalSignerSettingsVm Owner { get; }
   /// <summary>Owning set card; null when the step was created without one (main set).</summary>
   public ApprovalSignerSetVm? Set { get; }
   /// <summary>Whether the step belongs to an alternate set, where Skip is allowed.</summary>
   public bool IsAlternate => Set?.IsAlternate == true;
   /// <summary>Server-declared level and name.</summary>
   public ApprovalSystemStep Step { get; }
   /// <summary>Primary signer, followed by ordered backups in the same chip row.</summary>
   public ObservableCollection<ApprovalAssignedSigner> Candidates { get; } = [];
   /// <summary>Exactly one user, DS or (alternate sets only) Skip is required.</summary>
   public ApprovalAssignedSigner? Primary { get => Get<ApprovalAssignedSigner?>(); set { Set(value); Changed(); } }
   /// <summary>Ordered four-eyes backups.</summary>
   public ObservableCollection<ApprovalAssignedSigner> Backups { get; } = [];
   /// <summary>Current primary signer source.</summary>
   public string KindText => Primary is null ? (IsAlternate ? "Not set" : "Unassigned") : Primary.User.Skip ? "Skip" : Primary.User.Dynamic ? "Dynamic" : "User";
   /// <summary>Whether the row has no primary assignment.</summary>
   public bool IsEmpty => Primary is null;
   /// <summary>Whether an alternate step is still empty, which rejects requests naming the set.</summary>
   public bool IsNotSet => IsAlternate && Primary is null;
   /// <summary>Whether a main step is still empty.</summary>
   public bool IsUnassigned => !IsAlternate && Primary is null;
   /// <summary>Whether the step is passed over.</summary>
   public bool IsSkip => Primary?.User.Skip == true;
   /// <summary>Whether a pool item may be assigned here: Skip only on alternate steps.</summary>
   public bool Accepts(ApprovalPoolItem item) => item.Active && (!item.Skip || IsAlternate);
   private void Changed() {
      Candidates.Clear(); if (Primary is not null) Candidates.Add(Primary);
      foreach (var user in Backups) Candidates.Add(user);
      foreach (var name in new[] { nameof(KindText), nameof(IsEmpty), nameof(IsNotSet), nameof(IsUnassigned), nameof(IsSkip) }) NotifyChanged(name);
      Set?.Refresh(); Owner.Changed(this);
   }
}
/// <summary>Draft-only editing across definitions; Save writes changed definitions.</summary>
public sealed class ApprovalSignerSettingsVm : MvvmModelBase {
   private bool _loading;
   private readonly Dictionary<string, ApprovalSignerSetVm[]> _drafts = new();
   private readonly HashSet<string> _dirty = [];
   private readonly List<ApprovalPoolItem> _users = [];
   private IApprovalServices Service => EmApp!.ServiceProvider.GetRequiredService<IApprovalServices>();
   /// <summary>Creates the editor's commands.</summary>
   public ApprovalSignerSettingsVm() {
      RegisterCommand(nameof(RefreshCommand), RefreshCommand, RefreshCommandAllowed);
      RegisterCommand(nameof(RevertCommand), RevertCommand, RevertCommandAllowed);
      RegisterCommand(nameof(SaveCommand), SaveCommand, SaveCommandAllowed);
      RegisterCommand<ApprovalSignerDrop>(nameof(DropSignerCommand), DropSignerCommand, DropSignerCommandAllowed);
      RegisterCommand<ApprovalPoolItem>(nameof(AddToSelectedStepCommand), AddToSelectedStepCommand, AddToSelectedStepCommandAllowed);
      RegisterCommand<ApprovalAssignedSigner>(nameof(MakeSignerCommand), MakeSignerCommand, MakeSignerCommandAllowed);
      RegisterCommand<ApprovalAssignedSigner>(nameof(RemoveCommand), RemoveCommand, RemoveCommandAllowed);
   }
   /// <summary>Whether the current draft permits this action.</summary>
   public bool RefreshCommandAllowed() => !IsBusy;
   /// <summary>Whether the current draft permits this action.</summary>
   public bool RevertCommandAllowed() => !IsBusy && IsDirty;
   /// <summary>Whether the current draft permits this action.</summary>
   public bool SaveCommandAllowed() => !IsBusy && IsDirty;
   /// <summary>Whether the current draft permits this action.</summary>
   public bool DropSignerCommandAllowed(ApprovalSignerDrop input) => !IsBusy && input?.Step.Accepts(input.User) == true;
   /// <summary>Whether the current draft permits this action.</summary>
   public bool AddToSelectedStepCommandAllowed(ApprovalPoolItem user) => !IsBusy && SelectedStep is not null && user is not null && SelectedStep.Accepts(user);
   /// <summary>Whether the current draft permits this action.</summary>
   public bool MakeSignerCommandAllowed(ApprovalAssignedSigner input) => !IsBusy && input?.User.Active == true && !input.IsPrimary && !input.User.Skip;
   /// <summary>Whether the current draft permits this action.</summary>
   public bool RemoveCommandAllowed(ApprovalAssignedSigner input) => !IsBusy && input is not null;
   /// <summary>System definitions shown in the left rail.</summary>
   public ObservableCollection<ApprovalCapability> Definitions { get; } = [];
   /// <summary>Set cards of the current definition: Main first, then each declared alternate set.</summary>
   public ObservableCollection<ApprovalSignerSetVm> Sets { get; } = [];
   /// <summary>Current definition's main-set step table.</summary>
   public ObservableCollection<ApprovalSignerStepVm> Steps { get; } = [];
   /// <summary>Filtered pool; inactive users stay visible.</summary>
   public ObservableCollection<ApprovalPoolItem> Pool { get; } = [];
   /// <summary>Static unfiltered Dynamic Signer.</summary>
   public ApprovalPoolItem DynamicSigner { get; } = new(null, "Dynamic Signer", true, true);
   /// <summary>Static Skip, assignable to alternate set steps only.</summary>
   public ApprovalPoolItem SkipSigner { get; } = new(null, "Skip", true, false, true);
   /// <summary>Whether the selected definition declares alternate sets, which shows the Skip pool item.</summary>
   public bool HasAlternateSets => Sets.Count > 1;
   /// <summary>Whether Skip can be added now: only when the selected step belongs to an alternate set.</summary>
   public bool SkipEnabled => SelectedStep?.IsAlternate == true;
   /// <summary>Tooltip of the Skip pool item.</summary>
   public string SkipToolTip => SkipEnabled ? "The step is passed over for requests that name this set." : "Skip is for alternate sets only.";
   /// <summary>Selected definition; its unsaved draft is retained while switching.</summary>
   public ApprovalCapability? Selected { get => Get<ApprovalCapability?>(); set { if (Set(value) && !_loading) _ = LoadSelectionAsync(); } }
   /// <summary>Double-click adds to this selected step; one step is selected across all cards.</summary>
   public ApprovalSignerStepVm? SelectedStep {
      get => Get<ApprovalSignerStepVm?>();
      set {
         if (!Set(value)) return;
         foreach (var set in Sets) set.SelectedStep = value is not null && set.Steps.Contains(value) ? value : null;
         NotifyChanged(nameof(SkipEnabled)); NotifyChanged(nameof(SkipToolTip)); RaiseCommands();
      }
   }
   /// <summary>User filter.</summary>
   public string Search { get => Get(string.Empty); set { Set(value); Filter(); } }
   /// <summary>Whether a service operation is running.</summary>
   public new bool IsBusy { get => Get(false); private set { Set(value); RaiseCommands(); } }
   /// <summary>Whether any definition has unsaved changes.</summary>
   public bool IsDirty => _dirty.Count > 0;
   /// <summary>Last successful server refresh.</summary>
   public string RefreshedText { get => Get(string.Empty); private set => Set(value); }
   /// <summary>Number of pool users matching the filter.</summary>
   public string PoolCaption => $"{Pool.Count} of {_users.Count} users";
   /// <summary>Inline result or refusal.</summary>
   public string Message { get => Get(string.Empty); private set => Set(value); }
   private void RaiseCommands() { foreach (var command in Commands) command.RaiseCanExecuteChanged(); NotifyChanged(nameof(IsDirty)); }
   private void Filter() { Pool.Clear(); foreach (var user in _users.Where(x => x.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase))) Pool.Add(user); NotifyChanged(nameof(PoolCaption)); }
   internal void Changed(ApprovalSignerStepVm step) {
      if (_loading) return;
      var draft = _drafts.FirstOrDefault(x => x.Value.Any(s => s.Steps.Contains(step)));
      if (draft.Key is not null) _dirty.Add(draft.Key); RaiseCommands();
   }
   /// <summary>Reloads definitions; asks before discarding edited drafts.</summary>
   public async Task RefreshCommand() {
      if (IsBusy) return;
      if (IsDirty && DialogOwner?.ShowMboxDecideWarning("Discard unsaved signer changes and reload?", "Refresh") != MessageBoxResult.Yes) return;
      IsBusy = true; Message = string.Empty;
      try {
         var definitions = await Service.GetMeta_ApprovalCapabilities(); var name = Selected?.Name;
         _loading = true; _drafts.Clear(); _dirty.Clear(); Definitions.Clear();
         foreach (var definition in definitions.Where(x => x.Kind == ApprovalKind.System)) Definitions.Add(definition);
         Selected = Definitions.FirstOrDefault(x => x.Name == name) ?? Definitions.FirstOrDefault();
         await LoadAsync(); RefreshedText = $"Refreshed {DateTime.Now:HH:mm:ss}";
      } catch (Exception e) { Message = e.Message; } finally { _loading = false; IsBusy = false; }
   }
   /// <summary>Discards all unsaved drafts and reloads server settings.</summary>
   public Task RevertCommand() => RefreshCommand();
   private async Task LoadSelectionAsync() {
      if (IsBusy) return; IsBusy = true; Message = string.Empty; _loading = true;
      try { await LoadAsync(); } catch (Exception e) { Message = e.Message; } finally { _loading = false; IsBusy = false; }
   }
   private async Task LoadAsync() {
      SelectedStep = null; Sets.Clear(); Steps.Clear(); NotifyChanged(nameof(HasAlternateSets)); if (Selected is null) return;
      if (!_drafts.TryGetValue(Selected.Name, out var draft)) {
         var saved = await Service.GetMeta_ApprovalSignerSettings(Selected.Name);
         _users.Clear(); _users.AddRange(saved.Users.Select(x => new ApprovalPoolItem(x.UserId, x.Name, x.Active))); Filter();
         ApprovalPoolItem User(string id) => _users.FirstOrDefault(x => x.UserId == id) ?? new(id, id, false);
         var main = new ApprovalSignerSetVm(this, null);
         foreach (var step in saved.Steps.OrderBy(x => x.Level)) {
            var row = new ApprovalSignerStepVm(this, main, step); var setting = saved.Settings.SingleOrDefault(x => x.StepName == step.Name);
            if (setting is not null) {
               if (setting.Dynamic) row.Primary = new ApprovalAssignedSigner(row, DynamicSigner);
               else if (setting.UserId is { } primary) row.Primary = new ApprovalAssignedSigner(row, User(primary));
               foreach (var id in setting.Backups) row.Backups.Add(new ApprovalAssignedSigner(row, User(id)));
            }
            main.Steps.Add(row);
         }
         var cards = new List<ApprovalSignerSetVm> { main };
         foreach (var alternate in saved.AlternateSets ?? []) {
            var card = new ApprovalSignerSetVm(this, alternate);
            foreach (var step in saved.Steps.OrderBy(x => x.Level)) {
               var row = new ApprovalSignerStepVm(this, card, step);
               var setting = (saved.Alternates ?? []).SingleOrDefault(x => x.Set == alternate.Name && x.StepName == step.Name);
               if (setting is not null) {
                  if (setting.Skip) row.Primary = new ApprovalAssignedSigner(row, SkipSigner);
                  else if (setting.Dynamic) row.Primary = new ApprovalAssignedSigner(row, DynamicSigner);
                  else if (setting.UserId is { } primary) row.Primary = new ApprovalAssignedSigner(row, User(primary));
                  if (!setting.Skip) foreach (var id in setting.Backups) row.Backups.Add(new ApprovalAssignedSigner(row, User(id)));
               }
               card.Steps.Add(row);
            }
            cards.Add(card);
         }
         draft = cards.ToArray();
         _drafts.Add(Selected.Name, draft);
      }
      foreach (var card in draft) { card.IsExpanded = true; card.Refresh(); Sets.Add(card); }
      foreach (var row in draft[0].Steps) Steps.Add(row);
      NotifyChanged(nameof(HasAlternateSets));
      SelectedStep = Steps.FirstOrDefault();
   }
   /// <summary>Double-click adds to the selected step.</summary>
   public void AddToSelectedStepCommand(ApprovalPoolItem user) { if (SelectedStep is { } step) DropSignerCommand(new ApprovalSignerDrop(step, user)); }
   /// <summary>DS and Skip become primary; another user becomes a backup when a primary user exists.</summary>
   public void DropSignerCommand(ApprovalSignerDrop input) {
      if (!input.User.Active || IsBusy) return;
      var step = input.Step; SelectedStep = step;
      if (!step.Accepts(input.User)) { Message = "Skip is for alternate sets only."; return; }
      if (step.Primary?.User == input.User || (input.User.UserId is not null && step.Backups.Any(x => x.User.UserId == input.User.UserId))) { Message = "This user is already assigned to the selected step."; return; }
      if (input.User.Dynamic || input.User.Skip || step.Primary is null || step.IsSkip) MakeSignerCommand(new ApprovalAssignedSigner(step, input.User));
      else step.Backups.Add(new ApprovalAssignedSigner(step, input.User));
   }
   /// <summary>Promotes an assignment and demotes the previous primary user to backup; Skip clears the backups.</summary>
   public void MakeSignerCommand(ApprovalAssignedSigner input) {
      if (!input.User.Active || IsBusy) return; var step = input.Step;
      if (step.Primary?.User == input.User) return; var old = step.Primary;
      foreach (var candidate in step.Backups.Where(x => x.User.UserId == input.User.UserId).ToArray()) step.Backups.Remove(candidate);
      if (input.User.Skip) step.Backups.Clear();
      step.Primary = input;
      if (!input.User.Skip && old is { User.Dynamic: false, User.Skip: false } && !step.Backups.Any(x => x.User.UserId == old.User.UserId)) step.Backups.Insert(0, old);
   }
   /// <summary>Removes a draft assignment.</summary>
   public void RemoveCommand(ApprovalAssignedSigner input) { if (input.IsPrimary) input.Step.Primary = null; else input.Step.Backups.Remove(input); }
   /// <summary>Writes each edited definition; successful saves are removed from the dirty set.</summary>
   public async Task SaveCommand() {
      if (IsBusy || !IsDirty) return;
      if (_dirty.Any(name => _drafts[name][0].Steps.Any(x => x.Primary is null))) { Message = "Every Main step needs exactly one signer: a user or DS."; return; }
      IsBusy = true; Message = string.Empty;
      try {
         foreach (var name in _dirty.ToArray()) {
            var cards = _drafts[name];
            var main = cards[0].Steps.Select(x => new ApprovalSignerSetting(x.Step.Name,
               x.Primary!.User.Dynamic, x.Primary.User.UserId, x.Backups.Select(b => b.User.UserId!).ToArray())).ToArray();
            if (cards.Length == 1) await Service.PostMeta_ApprovalSignerSettings(name, main);
            else await Service.PostMeta_ApprovalSignerSettingSets(name, main, cards.Skip(1).SelectMany(card => card.Steps.Where(x => x.Primary is not null)
               .Select(x => new ApprovalSignerSettingAlt(card.Set!.Name, x.Step.Name, x.Primary!.User.Dynamic, x.Primary.User.Skip,
                  x.Primary.User.Dynamic || x.Primary.User.Skip ? null : x.Primary.User.UserId, x.Backups.Select(b => b.User.UserId!).ToArray()))).ToArray());
            _dirty.Remove(name);
         }
         Message = "Saved. New requests use these settings; running requests keep their snapshot until reinstated.";
      } catch (Exception e) { Message = e.Message; } finally { IsBusy = false; }
   }
}
