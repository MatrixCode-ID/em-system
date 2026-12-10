using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json.Serialization;

namespace Em.Api.Core.Models;

/// <summary>Database row of one application installation bound to one user for push notifications.</summary>
/// <remarks>The full address never leaves the server: it is excluded from JSON, and the manager reads <see cref="vi_PushDevice"/>.</remarks>
[Table("ta_PushDevice")]
public class ta_PushDevice
{
   /// <summary>Row ULID.</summary>
   [Key, MaxLength(26)] public string cPushDeviceId { get; set; } = "";
   /// <summary>User the device currently belongs to.</summary>
   [MaxLength(26)] public string cUserId { get; set; } = "";
   /// <summary>Installation ULID created once by the application; unique.</summary>
   [MaxLength(26)] public string cPushDeviceInstallId { get; set; } = "";
   /// <summary>Kind of address, see <see cref="PushAddressKind"/>.</summary>
   public int cPushDeviceAddressKind { get; set; } = (int)PushAddressKind.RegistrationToken;
   /// <summary>The address as issued by Firebase. Never serialized.</summary>
   [MaxLength(4096), JsonIgnore] public string cPushDeviceAddress { get; set; } = "";
   /// <summary>SHA-256 of the address in lowercase hex; unique, so one address belongs to one user.</summary>
   [MaxLength(64)] public string cPushDeviceAddressHash { get; set; } = "";
   /// <summary>Platform of the device, for example <c>android</c>.</summary>
   [MaxLength(20)] public string cPushDevicePlatform { get; set; } = "";
   /// <summary>Application id of the host; empty when the host has none.</summary>
   [MaxLength(100)] public string cPushDeviceAppId { get; set; } = "";
   /// <summary>Device model shown in the manager; may be empty.</summary>
   [MaxLength(255)] public string cPushDeviceName { get; set; } = "";
   /// <summary>Last registration or refresh; devices unseen for too long are removed.</summary>
   public DateTime cPushDeviceLastSeen { get; set; }
   /// <summary>Last change.</summary>
   public DateTime ustamp { get; set; }
   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }
}

/// <summary>Row of view <c>vi_PushDevice</c>: a push device without its full address, with the owning user.</summary>
[Table("vi_PushDevice")]
public class vi_PushDevice
{
   /// <summary>Row ULID.</summary>
   [Key, MaxLength(26)] public string cPushDeviceId { get; set; } = "";
   /// <summary>User the device belongs to.</summary>
   [MaxLength(26)] public string cUserId { get; set; } = "";
   /// <summary>Installation ULID.</summary>
   [MaxLength(26)] public string cPushDeviceInstallId { get; set; } = "";
   /// <summary>Kind of address, see <see cref="PushAddressKind"/>.</summary>
   public int cPushDeviceAddressKind { get; set; }
   /// <summary>SHA-256 of the address.</summary>
   [MaxLength(64)] public string cPushDeviceAddressHash { get; set; } = "";
   /// <summary>Platform of the device.</summary>
   [MaxLength(20)] public string cPushDevicePlatform { get; set; } = "";
   /// <summary>Application id of the host.</summary>
   [MaxLength(100)] public string cPushDeviceAppId { get; set; } = "";
   /// <summary>Device model.</summary>
   [MaxLength(255)] public string cPushDeviceName { get; set; } = "";
   /// <summary>Last registration or refresh.</summary>
   public DateTime cPushDeviceLastSeen { get; set; }
   /// <summary>Last change.</summary>
   public DateTime ustamp { get; set; }
   /// <summary>Registration time of the row.</summary>
   public DateTime datestamp { get; set; }
   /// <summary>Last 8 characters of the address, enough to tell devices apart.</summary>
   [MaxLength(8)] public string cvPushDeviceAddressTail { get; set; } = "";
   /// <summary>Account of the owning user.</summary>
   [MaxLength(50)] public string cvUserAccount { get; set; } = "";
   /// <summary>Full name of the owning user's contact.</summary>
   public string? cvUserName { get; set; }
}

/// <summary>Database row of one push message after it was processed (the history; queued messages live in memory).</summary>
[Table("ta_PushMessage")]
public class ta_PushMessage
{
   /// <summary>Message ULID.</summary>
   [Key, MaxLength(26)] public string cPushMessageId { get; set; } = "";
   /// <summary>Module that sent the message, or <c>Manager · account</c>; may be empty.</summary>
   [MaxLength(100)] public string cPushMessageSource { get; set; } = "";
   /// <summary>Kind of target, see <see cref="PushTargetKind"/>.</summary>
   public int cPushMessageTargetKind { get; set; }
   /// <summary>Target text for display: account, device name or "All devices".</summary>
   [MaxLength(255)] public string cPushMessageTarget { get; set; } = "";
   /// <summary>Target user for a user or device target.</summary>
   [MaxLength(26)] public string? cUserId { get; set; }
   /// <summary>Notification title.</summary>
   [MaxLength(255)] public string cPushMessageTitle { get; set; } = "";
   /// <summary>Notification body as sent.</summary>
   public string cPushMessageBody { get; set; } = "";
   /// <summary>Navigation opened on tap (<c>em.nav</c>, then <c>em.arg</c> after a space), when the message had one.</summary>
   [MaxLength(255)] public string? cPushMessageNavigation { get; set; }
   /// <summary>Outcome, see <see cref="PushMessageState"/>.</summary>
   public int cPushMessageState { get; set; }
   /// <summary>Devices addressed.</summary>
   public int cPushMessageDeviceCount { get; set; }
   /// <summary>Devices that accepted the message.</summary>
   public int cPushMessageSentCount { get; set; }
   /// <summary>Devices whose token was removed because Firebase no longer knows it.</summary>
   public int cPushMessageRemovedCount { get; set; }
   /// <summary>Devices that failed for another reason.</summary>
   public int cPushMessageFailedCount { get; set; }
   /// <summary>When the message entered the queue.</summary>
   public DateTime cPushMessageQueuedAt { get; set; }
   /// <summary>When processing finished; <c>null</c> while a broadcast is sending.</summary>
   public DateTime? cPushMessageFinishedAt { get; set; }
   /// <summary>Last change.</summary>
   public DateTime ustamp { get; set; }
   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }
}

/// <summary>Database row of the result of one push message on one device.</summary>
[Table("ta_PushMessageDevice")]
public class ta_PushMessageDevice
{
   /// <summary>Row ULID.</summary>
   [Key, MaxLength(26)] public string cPushMessageDeviceId { get; set; } = "";
   /// <summary>Message the result belongs to.</summary>
   [MaxLength(26)] public string cPushMessageId { get; set; } = "";
   /// <summary>Device row at send time; the row may since have been removed.</summary>
   [MaxLength(26)] public string? cPushDeviceId { get; set; }
   /// <summary>Device name at send time.</summary>
   [MaxLength(255)] public string cPushMessageDeviceName { get; set; } = "";
   /// <summary>Last 8 characters of the address at send time.</summary>
   [MaxLength(8)] public string cPushMessageDeviceTokenTail { get; set; } = "";
   /// <summary>Result, see <see cref="PushDeviceResult"/>.</summary>
   public int cPushMessageDeviceResult { get; set; }
   /// <summary>Firebase error code when the device did not receive the message.</summary>
   [MaxLength(100)] public string? cPushMessageDeviceError { get; set; }
   /// <summary>Send attempts, including retries.</summary>
   public int cPushMessageDeviceAttempts { get; set; } = 1;
   /// <summary>Last change.</summary>
   public DateTime ustamp { get; set; }
   /// <summary>Creation time.</summary>
   public DateTime datestamp { get; set; }
}
