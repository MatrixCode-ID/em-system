using Em.Shared;

namespace Em.Api.Core.Models;

/// <summary>
/// Push notifications through Firebase Cloud Messaging: device registration for the signed-in user, and the
/// Push Notification Manager (service account key, devices, queue, history and sending from the manager).
/// </summary>
/// <remarks>
/// Modules do not send through HTTP: they call <c>IPushNotificationSender</c> in <c>Em.Api.Core</c>. The register
/// and unregister actions need no claim, only a session of a stored user, and act only on that user's devices.
/// </remarks>
public interface IPushNotificationServices : IServices
{
   /// <summary>Claim of the Push Notification Manager, in the administrative tools module.</summary>
   const string ManagerClaim = "Push Notification Manager Access";

   /// <summary>Registers or refreshes the caller's device. A token held by another user moves to the caller.</summary>
   /// <remarks>Built-in system accounts, an empty or too long address and addresses other than registration tokens answer 400.</remarks>
   Task PostMeta_PushDeviceRegister(PushDeviceRegistration registration);

   /// <summary>Removes the caller's device. A device that belongs to someone else is left alone without an error.</summary>
   Task PostMeta_PushDeviceUnregister(PushDeviceUnregistration registration);

   /// <summary>Key information, service switch and counters since startup.</summary>
   Task<PushStatusInfo> GetMeta_PushStatus();

   /// <summary>Validates and stores a service account key, encrypted. An invalid key answers 400 and is not stored.</summary>
   Task<PushStatusInfo> PostGetMeta_PushCredentialSave(PushCredentialUpload upload);

   /// <summary>Removes the stored key; sending is skipped afterwards.</summary>
   /// <param name="expectedRevision">Revision the manager last read; a different stored revision answers 409.</param>
   Task<PushStatusInfo> PostGetMeta_PushCredentialDelete(long expectedRevision);

   /// <summary>One page of registered devices, most recently seen first.</summary>
   /// <param name="search">Text looked for in the account, user name and device name.</param>
   /// <param name="page">Page number, starting at 1.</param>
   /// <param name="pageSize">Rows per page, 1 to 200.</param>
   Task<PushDevicePage> GetMeta_PushDevices(string? search, int page, int pageSize);

   /// <summary>Removes one registered device.</summary>
   Task PostMeta_PushDeviceDelete(string pushDeviceId);

   /// <summary>Sends a title and body to one device or every device of one user, now, bypassing the queue.</summary>
   Task<PushSendReport> PostGetMeta_PushManagerSend(PushManagerSendRequest request);

   /// <summary>Queues a title and body for every registered device. A broadcast already running answers 409.</summary>
   Task<PushBroadcastQueued> PostGetMeta_PushBroadcast(PushBroadcastRequest request);

   /// <summary>The background queue: waiting messages, the job being sent and the worker state.</summary>
   Task<PushQueueInfo> GetMeta_PushQueue();

   /// <summary>One page of the stored history, newest first.</summary>
   /// <param name="from">Earliest queue time, inclusive; <c>null</c> for no limit.</param>
   /// <param name="to">Latest queue time, inclusive; <c>null</c> for no limit.</param>
   /// <param name="state">A <see cref="PushMessageState"/> value; <c>null</c> for every state.</param>
   /// <param name="search">Text looked for in the target, title and source.</param>
   /// <param name="page">Page number, starting at 1.</param>
   /// <param name="pageSize">Rows per page, 1 to 200.</param>
   Task<PushHistoryPage> GetMeta_PushHistory(DateTime? from, DateTime? to, int? state, string? search, int page, int pageSize);

   /// <summary>One stored message with its result per device; 404 when it does not exist.</summary>
   Task<PushHistoryMessage> GetMeta_PushHistoryMessage(string pushMessageId);

   /// <summary>Removes the whole stored history and returns how many messages were removed. The queue is not touched.</summary>
   Task<int> PostGetMeta_PushHistoryClear();
}
