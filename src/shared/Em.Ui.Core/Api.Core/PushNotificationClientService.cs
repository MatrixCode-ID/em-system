using Em.Api.Core.Models;
using Em.Shared;
using Em.Ui.Core.Shared;

namespace Em.Ui.Core;

/// <summary>
/// Shared push notification proxy for WPF, MAUI and other UI hosts. Resolves the active client on every call, so it
/// always follows the current connection and session.
/// </summary>
[Module(Defaults.AdministrativeToolsModuleName)]
public sealed class PushNotificationClientService(IEmApp app, Func<ApiClient?> activeClient) : ServiceUiBase(app), IPushNotificationServices
{
   // Sending from the manager waits for Firebase to answer for every device of the target.
   private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(150);

   private void Prepare() => ApiClient = activeClient();

   /// <inheritdoc />
   public Task PostMeta_PushDeviceRegister(PushDeviceRegistration registration) {
      Prepare(); return PostAsync(nameof(PostMeta_PushDeviceRegister), registration);
   }
   /// <inheritdoc />
   public Task PostMeta_PushDeviceUnregister(PushDeviceUnregistration registration) {
      Prepare(); return PostAsync(nameof(PostMeta_PushDeviceUnregister), registration);
   }
   /// <inheritdoc />
   public Task<PushStatusInfo> GetMeta_PushStatus() {
      Prepare(); return GetAsync<PushStatusInfo>(nameof(GetMeta_PushStatus));
   }
   /// <inheritdoc />
   public Task<PushStatusInfo> PostGetMeta_PushCredentialSave(PushCredentialUpload upload) {
      Prepare(); return PostAsync<PushStatusInfo>(nameof(PostGetMeta_PushCredentialSave), upload);
   }
   /// <inheritdoc />
   public Task<PushStatusInfo> PostGetMeta_PushCredentialDelete(long expectedRevision) {
      Prepare(); return PostAsync<PushStatusInfo>(nameof(PostGetMeta_PushCredentialDelete), expectedRevision);
   }
   /// <inheritdoc />
   public Task<PushDevicePage> GetMeta_PushDevices(string? search, int page, int pageSize) {
      Prepare(); return GetAsync<PushDevicePage>(nameof(GetMeta_PushDevices), search!, page, pageSize);
   }
   /// <inheritdoc />
   public Task PostMeta_PushDeviceDelete(string pushDeviceId) {
      Prepare(); return PostAsync(nameof(PostMeta_PushDeviceDelete), pushDeviceId);
   }
   /// <inheritdoc />
   public Task<PushSendReport> PostGetMeta_PushManagerSend(PushManagerSendRequest request) {
      Prepare(); return PostAsync<PushSendReport>(SendTimeout, nameof(PostGetMeta_PushManagerSend), request);
   }
   /// <inheritdoc />
   public Task<PushBroadcastQueued> PostGetMeta_PushBroadcast(PushBroadcastRequest request) {
      Prepare(); return PostAsync<PushBroadcastQueued>(nameof(PostGetMeta_PushBroadcast), request);
   }
   /// <inheritdoc />
   public Task<PushQueueInfo> GetMeta_PushQueue() {
      Prepare(); return GetAsync<PushQueueInfo>(nameof(GetMeta_PushQueue));
   }
   /// <inheritdoc />
   public Task<PushHistoryPage> GetMeta_PushHistory(DateTime? from, DateTime? to, int? state, string? search, int page, int pageSize) {
      Prepare(); return GetAsync<PushHistoryPage>(nameof(GetMeta_PushHistory), from!, to!, state!, search!, page, pageSize);
   }
   /// <inheritdoc />
   public Task<PushHistoryMessage> GetMeta_PushHistoryMessage(string pushMessageId) {
      Prepare(); return GetAsync<PushHistoryMessage>(nameof(GetMeta_PushHistoryMessage), pushMessageId);
   }
   /// <inheritdoc />
   public Task<int> PostGetMeta_PushHistoryClear() {
      Prepare(); return PostAsync<int>(nameof(PostGetMeta_PushHistoryClear));
   }
}
