using System.Collections.ObjectModel;
using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Wpf.Core;
using Em.Ui.Wpf.Shared;

namespace Em.Ui.Wpf.Controls
{
   /// <summary>
   /// State and commands of the <see cref="PushNotificationManager"/>: the key status and counters, the device list, the
   /// queue and its history with the selected message, and the Send section.
   /// </summary>
   public sealed class PushNotificationManagerVm : MvvmModelBase
   {
      private const int PageSize = 50;
      private const int UserSuggestions = 50;
      private const int DeviceOwnerPageSize = 200;
      private static readonly TimeSpan SearchDelay = TimeSpan.FromMilliseconds(400);

      private EmApp? _app;
      private IPushNotificationServices? _service;
      private PushStatusInfo? _status;
      private List<PushQueueItem> _queueItems = [];
      private List<PushUserOption>? _allUsers;
      private string? _pendingUserId;
      private string? _userFilledFromDeviceId;
      private bool _applyingUser;
      private int _detailVersion;
      private int _deviceSearchVersion;
      private int _historyFilterVersion;
      private bool _released;

      /// <summary>Creates the view model; <see cref="Attach"/> gives it the application to call.</summary>
      public PushNotificationManagerVm() {
         RegisterCommand(nameof(RefreshCommand), RefreshCommand, RefreshCommandAllowed);
         RegisterCommand(nameof(RefreshStatusCommand), RefreshStatusCommand, RefreshStatusCommandAllowed);
         RegisterCommand(nameof(UploadKeyCommand), UploadKeyCommand, UploadKeyCommandAllowed);
         RegisterCommand(nameof(RemoveKeyCommand), RemoveKeyCommand, RemoveKeyCommandAllowed);
         RegisterCommand(nameof(DeleteDeviceCommand), DeleteDeviceCommand, DeleteDeviceCommandAllowed);
         RegisterCommand(nameof(DevicePreviousCommand), DevicePreviousCommand, DevicePreviousCommandAllowed);
         RegisterCommand(nameof(DeviceNextCommand), DeviceNextCommand, DeviceNextCommandAllowed);
         RegisterCommand(nameof(RefreshQueueCommand), RefreshQueueCommand, RefreshQueueCommandAllowed);
         RegisterCommand(nameof(HistoryPreviousCommand), HistoryPreviousCommand, HistoryPreviousCommandAllowed);
         RegisterCommand(nameof(HistoryNextCommand), HistoryNextCommand, HistoryNextCommandAllowed);
         RegisterCommand(nameof(ClearHistoryCommand), ClearHistoryCommand, ClearHistoryCommandAllowed);
         RegisterCommand(nameof(SendCommand), SendCommand, SendCommandAllowed);

         StateOptions = [
            new(null, "All statuses"),
            new(PushMessageState.Sending, "Sending"),
            new(PushMessageState.Sent, "Sent"),
            new(PushMessageState.PartlySent, "Partly sent"),
            new(PushMessageState.Failed, "Failed"),
            new(PushMessageState.Skipped, "Skipped")
         ];
         SelectedState = StateOptions[0];
         // The default filter is not a change: cancel the history reload it scheduled, so opening the screen reads it once.
         _historyFilterVersion++;
      }

      /// <summary>Gives the view model the application whose push service it calls.</summary>
      /// <param name="app">The running application.</param>
      public void Attach(EmApp app) => _app = app;

      /// <summary>Creates the view model with an explicit service, for tests and other hosts.</summary>
      /// <param name="service">The push notification service to call.</param>
      public PushNotificationManagerVm(IPushNotificationServices service) : this() => _service = service;

      private IPushNotificationServices Service =>
         _service ?? _app?.ServiceProvider.GetService(typeof(IPushNotificationServices)) as IPushNotificationServices
         ?? throw new InvalidOperationException("Push notifications are not available in this application.");

      private bool CanCall => _service is not null || _app is not null;

      #region Callbacks set by the view

      /// <summary>Asks for the key file and returns its text, or <c>null</c> when the user cancels.</summary>
      public Func<string?>? PickKeyFile { get; set; }

      /// <summary>Asks whether to remove the stored key.</summary>
      public Func<bool>? ConfirmRemoveKey { get; set; }

      /// <summary>Asks whether to delete a device.</summary>
      public Func<PushDeviceRow, bool>? ConfirmDeleteDevice { get; set; }

      /// <summary>Asks whether to clear the history; receives the text that names what is deleted.</summary>
      public Func<string, bool>? ConfirmClearHistory { get; set; }

      /// <summary>Asks whether to send to every device; receives the device count, the title and the body.</summary>
      public Func<int, string, string, bool>? ConfirmBroadcast { get; set; }

      #endregion

      #region Screen

      /// <summary>Whether the screen has been read once.</summary>
      public bool IsLoaded { get => Get<bool>(); private set => Set(value); }

      /// <summary>The line under the toolbar: what was loaded, or what went wrong.</summary>
      public string StatusLine { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>When the screen was last read, shown under the Refresh caption.</summary>
      public string LoadedAtText { get => Get<string>() ?? ""; private set => Set(value, _ => NotifyChanged(nameof(HasLoadedAt))); }

      /// <summary>Whether <see cref="LoadedAtText"/> has a value.</summary>
      public bool HasLoadedAt => LoadedAtText.Length > 0;

      /// <summary>Index of the selected tab of the right card: 0 Devices, 1 Queue.</summary>
      public int SelectedTabIndex { get => Get<int>(); set => Set(value, _ => NotifyChanged(nameof(IsQueueTab))); }

      /// <summary>Whether the Queue tab is selected.</summary>
      public bool IsQueueTab => SelectedTabIndex == 1;

      #endregion

      #region Status

      /// <summary>Whether a service account key is stored.</summary>
      public bool IsConfigured { get => Get<bool>(); private set => Set(value, _ => { NotifyChanged(nameof(IsNotConfigured)); UpdateSendHints(); }); }

      /// <summary>Whether no service account key is stored.</summary>
      public bool IsNotConfigured => !IsConfigured;

      /// <summary>CONFIGURED or NOT CONFIGURED.</summary>
      public PushChip KeyChip { get => Get<PushChip>() ?? new("NOT CONFIGURED", PushTone.Danger); private set => Set(value); }

      /// <summary>SERVICE ON or SERVICE OFF.</summary>
      public PushChip ServiceChip { get => Get<PushChip>() ?? new("SERVICE ON", PushTone.Info); private set => Set(value); }

      /// <summary>Firebase project of the stored key.</summary>
      public string ProjectId { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Service account email of the stored key.</summary>
      public string ClientEmail { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Id of the stored private key; never the key itself.</summary>
      public string PrivateKeyId { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>When and by whom the key was last changed.</summary>
      public string LastChangedText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>When the counters started.</summary>
      public string StartedAtText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Messages accepted into the queue since startup.</summary>
      public string EnqueuedText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Deliveries since startup.</summary>
      public string SentText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Failed deliveries since startup.</summary>
      public string FailedText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Removed tokens since startup.</summary>
      public string RemovedText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Skipped messages since startup.</summary>
      public string SkippedText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Messages dropped because the queue was full, since startup.</summary>
      public string DroppedText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Whether a broadcast ran since startup.</summary>
      public bool HasLastBroadcast { get => Get<bool>(); private set => Set(value); }

      /// <summary>DONE or RUNNING for the last broadcast.</summary>
      public PushChip? LastBroadcastChip { get => Get<PushChip?>(); private set => Set(value); }

      /// <summary>When, by whom and to how many devices the last broadcast was sent.</summary>
      public string LastBroadcastText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>The outcome of the last broadcast so far.</summary>
      public string LastBroadcastResultText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Whether the sender reported an error since startup.</summary>
      public bool HasLastError { get => Get<bool>(); private set => Set(value); }

      /// <summary>The last error of the sender with its time.</summary>
      public string LastErrorText { get => Get<string>() ?? ""; private set => Set(value); }

      private void ApplyStatus(PushStatusInfo status) {
         _status = status;
         IsConfigured = status.Configured;
         KeyChip = status.Configured ? new("CONFIGURED", PushTone.Success) : new("NOT CONFIGURED", PushTone.Danger);
         ServiceChip = status.ServiceEnabled ? new("SERVICE ON", PushTone.Info) : new("SERVICE OFF", PushTone.Muted);
         ProjectId = status.ProjectId ?? "";
         ClientEmail = status.ClientEmail ?? "";
         PrivateKeyId = PushFormat.ShortId(status.PrivateKeyId);
         LastChangedText = status.UpdatedAtUtc is { } changed
            ? string.IsNullOrEmpty(status.UpdatedBy) ? PushFormat.Stamp(changed) : $"{PushFormat.Stamp(changed)} by {status.UpdatedBy}"
            : "";
         StartedAtText = $"Counted since the server started, {PushFormat.Stamp(status.StartedAtUtc)}";
         EnqueuedText = PushFormat.Number(status.Enqueued);
         SentText = PushFormat.Number(status.Sent);
         FailedText = PushFormat.Number(status.Failed);
         RemovedText = PushFormat.Number(status.Removed);
         SkippedText = PushFormat.Number(status.Skipped);
         DroppedText = PushFormat.Number(status.Dropped);

         if (status.LastBroadcast is { } broadcast) {
            HasLastBroadcast = true;
            LastBroadcastChip = broadcast.Running ? new("RUNNING", PushTone.Info) : new("DONE", PushTone.Success);
            var by = string.IsNullOrEmpty(broadcast.StartedBy) ? "" : $" by {broadcast.StartedBy}";
            LastBroadcastText = $"{PushFormat.Stamp(broadcast.QueuedAtUtc)}{by} · {PushFormat.Plural(broadcast.Devices, "device", "devices")} of {PushFormat.Plural(broadcast.Users, "user", "users")}";
            LastBroadcastResultText = $"{PushFormat.Number(broadcast.Sent)} sent{(broadcast.Running ? " so far" : "")} · " +
               $"{PushFormat.Plural(broadcast.Removed, "token", "tokens")} removed · {PushFormat.Number(broadcast.Failed)} failed";
         }
         else {
            HasLastBroadcast = false;
            LastBroadcastChip = null;
            LastBroadcastText = LastBroadcastResultText = "";
         }

         HasLastError = !string.IsNullOrEmpty(status.LastError);
         LastErrorText = HasLastError
            ? status.LastErrorAtUtc is { } at ? $"Last error: {status.LastError} at {PushFormat.Stamp(at)}" : $"Last error: {status.LastError}"
            : "";
         UpdateStatusLine();
      }

      private void UpdateStatusLine() {
         StatusLine = IsConfigured
            ? $"Loaded {PushFormat.Plural(AllDevices, "device", "devices")}. Key and service changes apply at once, without a restart."
            : "No key stored: messages are skipped. Devices still register when users sign in.";
      }

      #endregion

      #region Devices

      /// <summary>The devices of the current page.</summary>
      public ObservableCollection<PushDeviceRow> Devices { get; } = [];

      /// <summary>The selected device; it is the recipient of the Selected device target.</summary>
      public PushDeviceRow? SelectedDevice {
         get => Get<PushDeviceRow?>();
         set => Set(value, row => {
            // Only a different device fills in its account, so reloading the list keeps a user picked by hand.
            if (row is not null && row.Id != _userFilledFromDeviceId) {
               _userFilledFromDeviceId = row.Id;
               SelectUserOf(row);
            }
            UpdateSendHints();
         });
      }

      /// <summary>Text searched in the account, name and device name.</summary>
      public string DeviceSearch { get => Get<string>() ?? ""; set => Set(value, _ => ScheduleDeviceSearch()); }

      /// <summary>Current page of the device list, from 1.</summary>
      public int DevicePage { get => Get(1); private set => Set(value); }

      /// <summary>Devices that match the search.</summary>
      public int DeviceTotal { get => Get<int>(); private set => Set(value); }

      /// <summary>Every registered device, without the search.</summary>
      public int AllDevices { get => Get<int>(); private set => Set(value, _ => { NotifyChanged(nameof(DeviceBadgeText)); UpdateSendHints(); }); }

      /// <summary>Count shown on the Devices tab.</summary>
      public string DeviceBadgeText => PushFormat.Number(AllDevices);

      /// <summary>Which rows of how many the list shows.</summary>
      public string DeviceRangeText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>The current page of how many pages.</summary>
      public string DevicePageText { get => Get<string>() ?? "Page 1 of 1"; private set => Set(value); }

      private int DevicePages => Math.Max(1, (DeviceTotal + PageSize - 1) / PageSize);

      private async Task LoadDevicesAsync() {
         var search = string.IsNullOrWhiteSpace(DeviceSearch) ? null : DeviceSearch.Trim();
         var page = await Service.GetMeta_PushDevices(search, DevicePage, PageSize);
         if (page.Items.Count == 0 && DevicePage > 1 && page.Total > 0) {
            DevicePage = Math.Max(1, (page.Total + PageSize - 1) / PageSize);
            page = await Service.GetMeta_PushDevices(search, DevicePage, PageSize);
         }

         var selectedId = SelectedDevice?.Id;
         Devices.Clear();
         foreach (var device in page.Items) Devices.Add(new PushDeviceRow(device));
         DeviceTotal = page.Total;
         if (page.AllDevices != AllDevices && _allUsers is not null) {
            // The device owners may have changed: read the recipient list again.
            _allUsers = null;
            if (IsUserTarget) _ = EnsureUsersAsync();
         }
         AllDevices = page.AllDevices;
         SelectedDevice = Devices.FirstOrDefault(row => row.Id == selectedId);

         var first = page.Total == 0 ? 0 : (DevicePage - 1) * PageSize + 1;
         var last = (DevicePage - 1) * PageSize + page.Items.Count;
         DeviceRangeText = page.Total == 0
            ? search is null ? "No device is registered yet. Devices register when users sign in on the app." : "No device matches the search."
            : $"{PushFormat.Number(first)}–{PushFormat.Number(last)} of {PushFormat.Number(page.Total)} · devices not seen for 60 days are removed automatically (server default)";
         DevicePageText = $"Page {DevicePage} of {DevicePages}";
         RaiseCommandsChanged();
      }

      private async void ScheduleDeviceSearch() {
         var version = ++_deviceSearchVersion;
         await Task.Delay(SearchDelay);
         while (IsBusy && !_released) await Task.Delay(200);
         if (version != _deviceSearchVersion || _released || !CanCall) return;
         DevicePage = 1;
         await RunAsync(null, LoadDevicesAsync);
      }

      /// <summary>Deletes a device after confirmation: the row of a context menu, or the selected device.</summary>
      /// <param name="parameter">The row the menu was opened on; <c>null</c> for the selected device.</param>
      public Task DeleteDeviceCommand(object? parameter) {
         if ((parameter as PushDeviceRow ?? SelectedDevice) is not { } row) return Task.CompletedTask;
         if (ConfirmDeleteDevice?.Invoke(row) != true) return Task.CompletedTask;
         return RunAsync("Deleting the device...", async () => {
            await Service.PostMeta_PushDeviceDelete(row.Id);
            await LoadDevicesAsync();
            StatusLine = $"Deleted {row.DeviceName} of {row.Account}.";
         });
      }

      /// <summary>A device can be deleted when one is chosen and nothing else runs.</summary>
      /// <param name="parameter">The row the menu was opened on, if any.</param>
      public bool DeleteDeviceCommandAllowed(object? parameter) => IsNotBusy && (parameter is PushDeviceRow || SelectedDevice is not null);

      /// <summary>Shows the previous page of devices.</summary>
      public Task DevicePreviousCommand() {
         DevicePage--;
         return RunAsync(null, LoadDevicesAsync);
      }

      /// <summary>There is a previous page of devices.</summary>
      public bool DevicePreviousCommandAllowed() => IsNotBusy && DevicePage > 1;

      /// <summary>Shows the next page of devices.</summary>
      public Task DeviceNextCommand() {
         DevicePage++;
         return RunAsync(null, LoadDevicesAsync);
      }

      /// <summary>There is a next page of devices.</summary>
      public bool DeviceNextCommandAllowed() => IsNotBusy && DevicePage < DevicePages;

      #endregion

      #region Queue

      /// <summary>Messages waiting in the queue.</summary>
      public string QueueCountText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Capacity of the queue.</summary>
      public string QueueCapacityText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>How full the queue is, 0 to 100.</summary>
      public double QueuePercent { get => Get<double>(); private set => Set(value); }

      /// <summary>Count shown on the Queue tab.</summary>
      public string QueueBadgeText { get => Get<string>() ?? "0"; private set => Set(value); }

      /// <summary>Whether a message is being sent now.</summary>
      public bool HasCurrentJob { get => Get<bool>(); private set => Set(value); }

      /// <summary>Kind and title of the message being sent.</summary>
      public string CurrentJobTitle { get => Get<string>() ?? "Nothing is being sent"; private set => Set(value); }

      /// <summary>Progress of the message being sent.</summary>
      public string CurrentJobProgressText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Progress of the message being sent, 0 to 100.</summary>
      public double CurrentJobPercent { get => Get<double>(); private set => Set(value); }

      /// <summary>RUNNING or SKIPPING.</summary>
      public PushChip WorkerChip { get => Get<PushChip>() ?? new("RUNNING", PushTone.Success); private set => Set(value); }

      /// <summary>What the worker does with queued messages.</summary>
      public string WorkerText { get => Get<string>() ?? ""; private set => Set(value); }

      private async Task LoadQueueAsync() {
         var queue = await Service.GetMeta_PushQueue();
         _queueItems = queue.Items;
         QueueCountText = PushFormat.Number(queue.Count);
         QueueBadgeText = PushFormat.Number(queue.Count);
         QueueCapacityText = $"of {PushFormat.Number(queue.Capacity)}";
         QueuePercent = queue.Capacity > 0 ? Math.Min(100, queue.Count * 100.0 / queue.Capacity) : 0;

         if (queue.Current is { } job) {
            HasCurrentJob = true;
            CurrentJobTitle = $"{PushFormat.TargetKind(job.TargetKind)} · {job.Title}";
            CurrentJobProgressText = $"{PushFormat.Number(job.Processed)} of {PushFormat.Plural(job.Total, "device", "devices")} · {PushFormat.Number(job.Failed)} failed";
            CurrentJobPercent = job.Total > 0 ? Math.Min(100, job.Processed * 100.0 / job.Total) : 0;
         }
         else {
            HasCurrentJob = false;
            CurrentJobTitle = "Nothing is being sent";
            CurrentJobProgressText = "Messages appear here while they are sent.";
            CurrentJobPercent = 0;
         }

         (WorkerChip, WorkerText) = queue.WorkerState switch {
            PushWorkerState.SkippingServiceOff => (new PushChip("SKIPPING", PushTone.Warning),
               "The push service is off: queued messages are skipped, not kept. Turn the service on to send them."),
            PushWorkerState.SkippingNoKey => (new PushChip("SKIPPING", PushTone.Warning),
               "No key is stored: queued messages are skipped, not kept. Upload a key to send them."),
            _ => (new PushChip("RUNNING", PushTone.Success),
               "Queued messages are sent at once. When the service is off or no key is stored they are skipped, not kept.")
         };
      }

      /// <summary>Reads the queue and the history again.</summary>
      public Task RefreshQueueCommand() => RunAsync("Loading the queue...", async () => {
         await LoadQueueAsync();
         await LoadHistoryAsync();
      });

      /// <summary>The queue can be read when nothing else runs.</summary>
      public bool RefreshQueueCommandAllowed() => IsNotBusy;

      #endregion

      #region History

      /// <summary>The choices of the status filter.</summary>
      public IReadOnlyList<PushStateOption> StateOptions { get; }

      /// <summary>The chosen status filter.</summary>
      public PushStateOption? SelectedState { get => Get<PushStateOption?>(); set => Set(value, _ => ScheduleHistoryFilter()); }

      /// <summary>First day of the history shown; <c>null</c> for no lower limit.</summary>
      public DateTime? HistoryFrom { get => Get<DateTime?>(); set => Set(value, _ => ScheduleHistoryFilter()); }

      /// <summary>Last day of the history shown; <c>null</c> for no upper limit.</summary>
      public DateTime? HistoryTo { get => Get<DateTime?>(); set => Set(value, _ => ScheduleHistoryFilter()); }

      /// <summary>Text searched in the target, the title and the source.</summary>
      public string HistorySearch { get => Get<string>() ?? ""; set => Set(value, _ => ScheduleHistoryFilter()); }

      /// <summary>Messages of the current page: on the first page the queued and sending ones come first.</summary>
      public ObservableCollection<PushHistoryRow> HistoryRows { get; } = [];

      /// <summary>The selected message, shown in the detail panel.</summary>
      public PushHistoryRow? SelectedHistory { get => Get<PushHistoryRow?>(); set => Set(value, row => _ = ShowDetailAsync(row)); }

      /// <summary>Current page of the history, from 1.</summary>
      public int HistoryPage { get => Get(1); private set => Set(value); }

      /// <summary>Stored messages that match the filters.</summary>
      public int HistoryTotal { get => Get<int>(); private set => Set(value); }

      /// <summary>Every stored message, without the filters.</summary>
      public int AllMessages { get => Get<int>(); private set => Set(value); }

      /// <summary>Which rows of how many the history shows.</summary>
      public string HistoryRangeText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>The current page of how many pages.</summary>
      public string HistoryPageText { get => Get<string>() ?? "Page 1 of 1"; private set => Set(value); }

      private int HistoryPages => Math.Max(1, (HistoryTotal + PageSize - 1) / PageSize);

      private bool HasHistoryFilter => HistoryFrom is not null || HistoryTo is not null || SelectedState?.State is not null || !string.IsNullOrWhiteSpace(HistorySearch);

      private async Task LoadHistoryAsync() {
         var search = string.IsNullOrWhiteSpace(HistorySearch) ? null : HistorySearch.Trim();
         var from = HistoryFrom is { } start ? PushFormat.ToServerUtc(start.Date) : (DateTime?)null;
         var to = HistoryTo is { } end ? PushFormat.ToServerUtc(end.Date.AddDays(1).AddTicks(-1)) : (DateTime?)null;
         var state = SelectedState?.State is { } value ? (int)value : (int?)null;

         var page = await Service.GetMeta_PushHistory(from, to, state, search, HistoryPage, PageSize);
         if (page.Items.Count == 0 && HistoryPage > 1 && page.Total > 0) {
            HistoryPage = Math.Max(1, (page.Total + PageSize - 1) / PageSize);
            page = await Service.GetMeta_PushHistory(from, to, state, search, HistoryPage, PageSize);
         }

         var live = HistoryPage == 1 ? _queueItems.Where(item => MatchesFilter(item, search)).Select(item => new PushHistoryRow(item)).ToList() : [];
         var liveIds = live.Select(row => row.Id).ToHashSet(StringComparer.Ordinal);
         var previous = SelectedHistory;

         // The grid may clear its selection while the rows are replaced; that must not clear the detail.
         _suppressDetail = true;
         try {
            HistoryRows.Clear();
            foreach (var row in live) HistoryRows.Add(row);
            foreach (var message in page.Items.Where(message => !liveIds.Contains(message.cPushMessageId))) HistoryRows.Add(new PushHistoryRow(message));
         }
         finally { _suppressDetail = false; }
         HistoryTotal = page.Total;
         AllMessages = page.AllMessages;

         // Keep the selected message; read its detail again only when it changed state in the meantime.
         var selected = previous is null ? null : HistoryRows.FirstOrDefault(row => row.Id == previous.Id);
         SetSelectedHistoryQuietly(selected);
         if (selected is null) {
            if (previous is not null) _ = ShowDetailAsync(null);
         }
         else if (previous!.IsLive != selected.IsLive || previous.Status != selected.Status) _ = ShowDetailAsync(selected);

         var first = page.Total == 0 ? 0 : (HistoryPage - 1) * PageSize + 1;
         var last = (HistoryPage - 1) * PageSize + page.Items.Count;
         HistoryRangeText = page.Total == 0 && live.Count == 0
            ? HasHistoryFilter ? "No message matches the filters." : "No message has been sent yet."
            : $"{PushFormat.Number(first)}–{PushFormat.Number(last)} of {PushFormat.Number(page.Total)} · queued and sending first · history is kept 30 days (server default), then removed automatically";
         HistoryPageText = $"Page {HistoryPage} of {HistoryPages}";
         RaiseCommandsChanged();
      }

      private bool MatchesFilter(PushQueueItem item, string? search) {
         if (SelectedState?.State is { } state && !(state == PushMessageState.Sending && item.Sending)) return false;
         var local = PushFormat.ToLocal(item.QueuedAtUtc).Date;
         if (HistoryFrom is { } from && local < from.Date) return false;
         if (HistoryTo is { } to && local > to.Date) return false;
         return search is null
            || item.Target.Contains(search, StringComparison.OrdinalIgnoreCase)
            || item.Title.Contains(search, StringComparison.OrdinalIgnoreCase)
            || item.Source.Contains(search, StringComparison.OrdinalIgnoreCase);
      }

      private void SetSelectedHistoryQuietly(PushHistoryRow? row) {
         // Through the storage, so selecting the same message again does not read its detail a second time.
         if (ReferenceEquals(SelectedHistory, row)) return;
         _suppressDetail = true;
         try { SelectedHistory = row; }
         finally { _suppressDetail = false; }
      }

      private bool _suppressDetail;

      private async void ScheduleHistoryFilter() {
         var version = ++_historyFilterVersion;
         await Task.Delay(SearchDelay);
         while (IsBusy && !_released) await Task.Delay(200);
         if (version != _historyFilterVersion || _released || !CanCall || !IsLoaded) return;
         HistoryPage = 1;
         await RunAsync(null, LoadHistoryAsync);
      }

      /// <summary>Shows the previous page of the history.</summary>
      public Task HistoryPreviousCommand() {
         HistoryPage--;
         return RunAsync(null, LoadHistoryAsync);
      }

      /// <summary>There is a previous page of the history.</summary>
      public bool HistoryPreviousCommandAllowed() => IsNotBusy && HistoryPage > 1;

      /// <summary>Shows the next page of the history.</summary>
      public Task HistoryNextCommand() {
         HistoryPage++;
         return RunAsync(null, LoadHistoryAsync);
      }

      /// <summary>There is a next page of the history.</summary>
      public bool HistoryNextCommandAllowed() => IsNotBusy && HistoryPage < HistoryPages;

      /// <summary>Deletes the whole stored history after confirmation.</summary>
      public async Task ClearHistoryCommand() {
         if (!CanCall || AllMessages == 0) return;
         string message;
         try {
            // The history is ordered newest first, so the last row of the unfiltered list is the oldest message.
            var oldest = await Service.GetMeta_PushHistory(null, null, null, null, AllMessages, 1);
            var since = oldest.Items.FirstOrDefault() is { } first ? $" since {PushFormat.Date(PushFormat.ToLocal(first.cPushMessageQueuedAt))}" : "";
            message = $"Deletes all {PushFormat.Plural(AllMessages, "message", "messages")} recorded{since}, with the result of every device. Messages still in the queue or being sent are not affected.";
         }
         catch (Exception) {
            message = $"Deletes all {PushFormat.Plural(AllMessages, "message", "messages")} of the history, with the result of every device. Messages still in the queue or being sent are not affected.";
         }
         if (ConfirmClearHistory?.Invoke(message) != true) return;

         await RunAsync("Clearing the history...", async () => {
            var removed = await Service.PostGetMeta_PushHistoryClear();
            HistoryPage = 1;
            await LoadQueueAsync();
            await LoadHistoryAsync();
            StatusLine = $"Removed {PushFormat.Plural(removed, "message", "messages")} from the history.";
         });
      }

      /// <summary>The history can be cleared when it holds a message and nothing else runs.</summary>
      public bool ClearHistoryCommandAllowed() => IsNotBusy && AllMessages > 0;

      #endregion

      #region Message detail

      /// <summary>Whether a message is selected.</summary>
      public bool HasDetail { get => Get<bool>(); private set => Set(value, _ => NotifyChanged(nameof(HasNoDetail))); }

      /// <summary>Whether no message is selected.</summary>
      public bool HasNoDetail => !HasDetail;

      /// <summary>Status chip of the selected message.</summary>
      public PushChip? DetailChip { get => Get<PushChip?>(); private set => Set(value); }

      /// <summary>Title of the selected message.</summary>
      public string DetailTitle { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Body of the selected message.</summary>
      public string DetailBody { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Source of the selected message.</summary>
      public string DetailSource { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Target of the selected message.</summary>
      public string DetailTarget { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>When the selected message was queued.</summary>
      public string DetailQueued { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>When the selected message finished, with how long it took.</summary>
      public string DetailFinished { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>What tapping the notification opens.</summary>
      public string DetailNavigation { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Counts of the results of the selected message.</summary>
      public string DetailDevicesSummary { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>A note shown instead of results, for a message that has none yet.</summary>
      public string DetailDevicesNote { get => Get<string>() ?? ""; private set => Set(value, _ => NotifyChanged(nameof(HasDetailDevicesNote))); }

      /// <summary>Whether <see cref="DetailDevicesNote"/> has a value.</summary>
      public bool HasDetailDevicesNote => DetailDevicesNote.Length > 0;

      /// <summary>The result of the selected message on every device.</summary>
      public ObservableCollection<PushDeviceResultRow> DetailDevices { get; } = [];

      /// <summary>Whether a token was removed while sending the selected message.</summary>
      public bool HasRemovedToken { get => Get<bool>(); private set => Set(value); }

      private async Task ShowDetailAsync(PushHistoryRow? row) {
         if (_suppressDetail) return;
         var version = ++_detailVersion;
         DetailDevices.Clear();
         HasRemovedToken = false;
         if (row is null) {
            HasDetail = false;
            return;
         }

         HasDetail = true;
         DetailChip = row.Chip;
         DetailTitle = row.Title;
         DetailSource = row.Source;
         DetailTarget = row.TargetText;
         DetailQueued = PushFormat.StampSeconds(row.QueuedAtUtc);
         DetailNavigation = "The app";
         DetailDevicesSummary = "";

         if (row.IsLive) {
            DetailBody = "";
            DetailFinished = "";
            DetailDevicesNote = row.Chip.Text == "SENDING"
               ? "Being sent now; the result of every device appears when it finishes."
               : "Waiting in the queue; the result of every device appears when it is sent.";
            return;
         }

         var message = row.Message!;
         DetailBody = message.cPushMessageBody;
         DetailNavigation = string.IsNullOrEmpty(message.cPushMessageNavigation) ? "The app" : message.cPushMessageNavigation;
         DetailFinished = message.cPushMessageFinishedAt is { } finished
            ? $"{PushFormat.StampSeconds(finished)} · {Duration(finished - message.cPushMessageQueuedAt)}"
            : "";
         DetailDevicesSummary = $"{PushFormat.Number(message.cPushMessageSentCount)} sent · {PushFormat.Plural(message.cPushMessageRemovedCount, "token", "tokens")} removed · {PushFormat.Number(message.cPushMessageFailedCount)} failed";
         DetailDevicesNote = "Loading the result of every device...";
         if (!CanCall) return;

         try {
            var detail = await Service.GetMeta_PushHistoryMessage(row.Id);
            if (version != _detailVersion) return;
            foreach (var device in detail.Devices) DetailDevices.Add(new PushDeviceResultRow(device));
            HasRemovedToken = DetailDevices.Any(device => device.Result == PushDeviceResult.TokenRemoved);
            DetailDevicesNote = DetailDevices.Count == 0
               ? (PushMessageState)message.cPushMessageState == PushMessageState.Skipped
                  ? "The message was skipped: the service was off or no key was stored."
                  : "No device was addressed."
               : "";
         }
         catch (Exception ex) {
            if (version != _detailVersion) return;
            DetailDevicesNote = ex is ActionException action ? action.Message.Replace("Server Error: ", "") : "The result of every device could not be read.";
         }
      }

      private static string Duration(TimeSpan span) => span.TotalSeconds < 1 ? "under 1 s"
         : span.TotalMinutes < 1 ? $"{(int)span.TotalSeconds} s"
         : span.TotalHours < 1 ? $"{(int)span.TotalMinutes} min {span.Seconds} s"
         : $"{(int)span.TotalHours} h {span.Minutes} min";

      #endregion

      #region Send

      /// <summary>Who the message goes to.</summary>
      public PushSendTarget SendTarget {
         get => Get(PushSendTarget.SelectedDevice);
         set => Set(value, target => {
            NotifyChanged(nameof(IsDeviceTarget));
            NotifyChanged(nameof(IsUserTarget));
            NotifyChanged(nameof(IsNotUserTarget));
            NotifyChanged(nameof(IsAllTarget));
            ClearSendResult();
            if (target == PushSendTarget.User) _ = EnsureUsersAsync();
            UpdateSendHints();
         });
      }

      /// <summary>Whether the selected device is the target.</summary>
      public bool IsDeviceTarget { get => SendTarget == PushSendTarget.SelectedDevice; set { if (value) SendTarget = PushSendTarget.SelectedDevice; } }

      /// <summary>Whether one user is the target.</summary>
      public bool IsUserTarget { get => SendTarget == PushSendTarget.User; set { if (value) SendTarget = PushSendTarget.User; } }

      /// <summary>Whether the target is not one user, so the recipient is a read-only text.</summary>
      public bool IsNotUserTarget => !IsUserTarget;

      /// <summary>Whether every device is the target.</summary>
      public bool IsAllTarget { get => SendTarget == PushSendTarget.AllDevices; set { if (value) SendTarget = PushSendTarget.AllDevices; } }

      /// <summary>The recipient of the device and all-devices targets.</summary>
      public string RecipientText { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>The active accounts with at least one registered device offered for the user target, filtered by <see cref="UserText"/>.</summary>
      public ObservableCollection<PushUserOption> UserOptions { get; } = [];

      /// <summary>The chosen user.</summary>
      public PushUserOption? SelectedUser {
         get => Get<PushUserOption?>();
         set => Set(value, _ => UpdateSendHints());
      }

      /// <summary>Text typed in the user box; filters <see cref="UserOptions"/>.</summary>
      public string UserText {
         get => Get<string>() ?? "";
         set => Set(value, text => {
            if (_applyingUser) return;
            if (SelectedUser is { } user && string.Equals(user.Account, text, StringComparison.OrdinalIgnoreCase)) return;
            FilterUsers(text);
         });
      }

      /// <summary>Title of the message.</summary>
      public string SendTitle { get => Get<string>() ?? ""; set => Set(value, _ => UpdateSendHints()); }

      /// <summary>Body of the message.</summary>
      public string SendBody { get => Get<string>() ?? ""; set => Set(value, _ => UpdateSendHints()); }

      /// <summary>Outcome chip of the last send, if any.</summary>
      public PushChip? SendResultChip { get => Get<PushChip?>(); private set => Set(value, chip => NotifyChanged(nameof(HasSendResultChip))); }

      /// <summary>Whether <see cref="SendResultChip"/> has a value.</summary>
      public bool HasSendResultChip => SendResultChip is not null;

      /// <summary>The outcome of the last send, or a hint about the next one.</summary>
      public string SendNote { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>Tooltip of the Send button: what it does, or why it is unavailable.</summary>
      public string SendHelp { get => Get<string>() ?? ""; private set => Set(value); }

      /// <summary>The result of the last send on every device.</summary>
      public ObservableCollection<PushDeviceResultRow> SendResults { get; } = [];

      /// <summary>Whether the last send has device results.</summary>
      public bool HasSendResults { get => Get<bool>(); private set => Set(value); }

      private bool _hasSendResult;

      private void ClearSendResult() {
         _hasSendResult = false;
         SendResultChip = null;
         SendResults.Clear();
         HasSendResults = false;
      }

      private void UpdateSendHints() {
         RecipientText = SendTarget switch {
            PushSendTarget.SelectedDevice => SelectedDevice?.Caption ?? "Select a device in the Devices list",
            PushSendTarget.AllDevices => $"Every registered device · {PushFormat.Plural(AllDevices, "device", "devices")}",
            _ => ""
         };
         if (!_hasSendResult) {
            SendNote = IsConfigured && SendTarget == PushSendTarget.AllDevices
               ? $"{PushFormat.Plural(AllDevices, "device is", "devices are")} queued after you confirm."
               : "";
         }
         SendHelp = !IsConfigured ? "Sending is off until a key is uploaded."
            : SendTarget == PushSendTarget.SelectedDevice && SelectedDevice is null ? "Select a device in the Devices list first."
            : SendTarget == PushSendTarget.User && SelectedUser is null ? "Pick an active account with a device first."
            : SendTarget == PushSendTarget.AllDevices && AllDevices == 0 ? "No device is registered."
            : string.IsNullOrWhiteSpace(SendTitle) || string.IsNullOrWhiteSpace(SendBody) ? "Write a title and a body first."
            : SendTarget == PushSendTarget.AllDevices ? "Queue the message for every device after a confirmation."
            : "Send the message now and show the result of every device.";
         RaiseCommandsChanged();
      }

      private async Task EnsureUsersAsync() {
         if (_allUsers is not null || _app is null) return;
         try {
            if (_app.ServiceProvider.GetService(typeof(ICredentialServices)) is not ICredentialServices credentials) return;
            var withDevices = await DeviceOwnersAsync();
            var users = await credentials.GetVi_Users();
            _allUsers = users
               .Where(user => user.cUserState == UserState.Active && user.cUserId != Defaults.DebuggerUserId && user.cUserId != Defaults.AdminUserId)
               .Where(user => withDevices.Contains(user.cUserId))
               .OrderBy(user => user.cUserAccount, StringComparer.OrdinalIgnoreCase)
               .Select(user => new PushUserOption(user.cUserId, user.cUserAccount, user.cContactFullName))
               .ToList();
            if (_pendingUserId is { } pending && _allUsers.FirstOrDefault(user => user.UserId == pending) is { } found) ApplyUser(found);
            else FilterUsers(UserText);
         }
         catch (Exception ex) {
            StatusLine = ex is ActionException action ? action.Message.Replace("Server Error: ", "") : "The account list could not be read.";
         }
      }

      /// <summary>Ids of the users that own at least one registered device, read page by page from the device list.</summary>
      private async Task<HashSet<string>> DeviceOwnersAsync() {
         var owners = new HashSet<string>(StringComparer.Ordinal);
         for (var page = 1; ; page++) {
            var result = await Service.GetMeta_PushDevices(null, page, DeviceOwnerPageSize);
            foreach (var device in result.Items) owners.Add(device.cUserId);
            if (result.Items.Count < DeviceOwnerPageSize || page * DeviceOwnerPageSize >= result.Total) return owners;
         }
      }

      private void FilterUsers(string text) {
         if (_allUsers is null) return;
         var term = text.Trim();
         var matches = _allUsers
            .Where(user => term.Length == 0
               || user.Account.Contains(term, StringComparison.OrdinalIgnoreCase)
               || user.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            .Take(UserSuggestions)
            .ToList();
         var selected = SelectedUser;
         UserOptions.Clear();
         foreach (var user in matches) UserOptions.Add(user);
         if (selected is not null && !UserOptions.Contains(selected)) SelectedUser = null;
      }

      private void SelectUserOf(PushDeviceRow row) {
         _pendingUserId = row.UserId;
         if (_allUsers?.FirstOrDefault(user => user.UserId == row.UserId) is { } user) ApplyUser(user);
         else {
            // Not loaded yet, or not an active account: show the account and pick it when the list arrives.
            _applyingUser = true;
            try {
               SelectedUser = null;
               UserText = row.Account;
            }
            finally { _applyingUser = false; }
         }
      }

      private void ApplyUser(PushUserOption user) {
         _applyingUser = true;
         try {
            if (!UserOptions.Contains(user)) UserOptions.Insert(0, user);
            SelectedUser = user;
            UserText = user.Account;
         }
         finally { _applyingUser = false; }
      }

      /// <summary>
      /// Sends the message: to the selected device or user at once, showing the result of every device, or to every
      /// device through the queue after a confirmation that names the number of devices.
      /// </summary>
      public async Task SendCommand() {
         var title = SendTitle.Trim();
         var body = SendBody.Trim();

         if (SendTarget == PushSendTarget.AllDevices) {
            if (ConfirmBroadcast?.Invoke(AllDevices, title, body) != true) return;
            await RunAsync("Queueing the message...", async () => {
               var queued = await Service.PostGetMeta_PushBroadcast(new PushBroadcastRequest { Title = title, Body = body });
               ClearSendResult();
               _hasSendResult = true;
               SendResultChip = new("QUEUED", PushTone.Info);
               SendNote = $"{PushFormat.Plural(queued.Devices, "device", "devices")} of {PushFormat.Plural(queued.Users, "user", "users")} queued at {PushFormat.Stamp(DateTime.UtcNow)}. The Status card shows the progress.";
               await LoadStatusAsync();
               await LoadQueueAsync();
               await LoadHistoryAsync();
            });
            return;
         }

         var request = new PushManagerSendRequest {
            Target = SendTarget == PushSendTarget.User ? PushTargetKind.User : PushTargetKind.Device,
            PushDeviceId = SendTarget == PushSendTarget.SelectedDevice ? SelectedDevice?.Id : null,
            UserId = SendTarget == PushSendTarget.User ? SelectedUser?.UserId : null,
            Title = title,
            Body = body
         };
         await RunAsync("Sending the message...", async () => {
            var report = await Service.PostGetMeta_PushManagerSend(request);
            ShowSendReport(report);
            if (report.Devices.Any(device => device.Result == PushDeviceResult.TokenRemoved)) await LoadDevicesAsync();
            await LoadStatusAsync();
            await LoadQueueAsync();
            await LoadHistoryAsync();
         });
      }

      /// <summary>A message can be sent with a key, a recipient, a title and a body, while nothing else runs.</summary>
      public bool SendCommandAllowed() => IsNotBusy && IsConfigured
         && !string.IsNullOrWhiteSpace(SendTitle) && !string.IsNullOrWhiteSpace(SendBody)
         && SendTarget switch {
            PushSendTarget.SelectedDevice => SelectedDevice is not null,
            PushSendTarget.User => SelectedUser is not null,
            _ => AllDevices > 0
         };

      private void ShowSendReport(PushSendReport report) {
         ClearSendResult();
         _hasSendResult = true;
         foreach (var device in report.Devices) SendResults.Add(new PushDeviceResultRow(device));
         var sent = report.Devices.Count(device => device.Result == PushDeviceResult.Sent);
         var removed = report.Devices.Count(device => device.Result == PushDeviceResult.TokenRemoved);
         var failed = report.Devices.Count(device => device.Result == PushDeviceResult.Failed);
         var time = PushFormat.Stamp(DateTime.UtcNow);

         if (report.Skipped) {
            SendResultChip = new("SKIPPED", PushTone.Muted);
            SendNote = string.IsNullOrEmpty(report.Note) ? $"Skipped at {time}." : $"{report.Note} · {time}";
         }
         else if (report.Devices.Count == 0) {
            SendResultChip = new("NO DEVICES", PushTone.Muted);
            SendNote = string.IsNullOrEmpty(report.Note) ? $"No device is registered for this user · {time}" : $"{report.Note} · {time}";
         }
         else if (report.Devices.Count == 1) {
            var device = SendResults[0];
            var sentTo = report.Devices[0];
            SendResultChip = device.Chip;
            SendNote = $"{sentTo.DeviceName} {PushFormat.Token(sentTo.TokenTail)} · {time}";
            HasSendResults = device.IsFailure || device.Result == PushDeviceResult.TokenRemoved;
            if (!HasSendResults) SendResults.Clear();
         }
         else {
            SendResultChip = sent == report.Devices.Count ? new("SENT", PushTone.Success)
               : sent == 0 ? new("FAILED", PushTone.Danger)
               : new PushChip("PARTLY SENT", PushTone.Warning);
            SendNote = $"{PushFormat.Number(sent)} sent · {PushFormat.Plural(removed, "token", "tokens")} removed · {PushFormat.Number(failed)} failed · {time}";
            HasSendResults = true;
         }
      }

      #endregion

      #region Loading and the key

      /// <summary>Reads the status, the devices, the queue and the history.</summary>
      public Task ReloadAsync() => RunAsync("Loading push notifications...", async () => {
         await LoadStatusAsync();
         await LoadDevicesAsync();
         await LoadQueueAsync();
         await LoadHistoryAsync();
         IsLoaded = true;
         LoadedAtText = PushFormat.Stamp(DateTime.UtcNow);
         UpdateStatusLine();
      });

      private async Task LoadStatusAsync() => ApplyStatus(await Service.GetMeta_PushStatus());

      /// <summary>
      /// Reads the status and the queue again without the wait overlay, and the history when asked; used after the
      /// service switch changes and while the Queue tab is in view. Does nothing while another operation runs.
      /// </summary>
      /// <param name="history">Whether to read the history too.</param>
      public async Task RefreshSilentlyAsync(bool history) {
         if (IsBusy || !IsLoaded || !CanCall || _released) return;
         try {
            IsBusy = true;
            await LoadStatusAsync();
            var hadLive = _queueItems.Count > 0;
            await LoadQueueAsync();
            if (history && HistoryPage == 1 && (hadLive || _queueItems.Count > 0)) await LoadHistoryAsync();
         }
         catch (Exception) {
            // A missed refresh is retried by the next one; the explicit Refresh reports errors.
         }
         finally {
            IsBusy = false;
            RaiseCommandsChanged();
         }
      }

      /// <summary>Reads everything again.</summary>
      public Task RefreshCommand() => ReloadAsync();

      /// <summary>The screen can be read when nothing else runs.</summary>
      public bool RefreshCommandAllowed() => IsNotBusy;

      /// <summary>Reads the status card again.</summary>
      public Task RefreshStatusCommand() => RunAsync("Loading the status...", LoadStatusAsync);

      /// <summary>The status can be read when nothing else runs.</summary>
      public bool RefreshStatusCommandAllowed() => IsNotBusy;

      /// <summary>Uploads a service account key chosen by the user; it replaces the stored key.</summary>
      public async Task UploadKeyCommand() {
         if (PickKeyFile?.Invoke() is not { Length: > 0 } json) return;
         await RunAsync("Checking the key with Google...", async () => {
            ApplyStatus(await Service.PostGetMeta_PushCredentialSave(new PushCredentialUpload { Json = json, ExpectedRevision = _status?.Revision ?? 0 }));
            await LoadQueueAsync();
            StatusLine = $"The key of project {ProjectId} is stored and used at once.";
         });
      }

      /// <summary>A key can be uploaded when nothing else runs.</summary>
      public bool UploadKeyCommandAllowed() => IsNotBusy;

      /// <summary>Removes the stored key after confirmation.</summary>
      public async Task RemoveKeyCommand() {
         if (ConfirmRemoveKey?.Invoke() != true) return;
         await RunAsync("Removing the key...", async () => {
            ApplyStatus(await Service.PostGetMeta_PushCredentialDelete(_status?.Revision ?? 0));
            await LoadQueueAsync();
            StatusLine = "The key is removed: messages are skipped until a key is uploaded again.";
         });
      }

      /// <summary>The key can be removed when one is stored and nothing else runs.</summary>
      public bool RemoveKeyCommandAllowed() => IsNotBusy && IsConfigured;

      /// <summary>Stops the pending searches; called when the screen closes.</summary>
      public void Release() {
         _released = true;
         _deviceSearchVersion++;
         _historyFilterVersion++;
         _detailVersion++;
      }

      private async Task RunAsync(string? caption, Func<Task> action) {
         if (IsBusy || !CanCall) return;
         try {
            IsBusy = true;
            if (caption is not null) {
               WaiterText = caption;
               InWaiting = true;
            }
            RaiseCommandsChanged();
            await action();
         }
         catch (ActionException ex) {
            StatusLine = ex.Message.Replace("Server Error: ", "");
         }
         catch (Exception ex) {
            StatusLine = "The operation did not complete. Refresh to read the current state.";
            if (EmApp is not null) AlertError(ex);
         }
         finally {
            InWaiting = IsBusy = false;
            RaiseCommandsChanged();
         }
      }

      private void RaiseCommandsChanged() {
         foreach (var command in Commands) command.RaiseCanExecuteChanged();
      }

      #endregion
   }
}
