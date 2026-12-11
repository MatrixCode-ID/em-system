using System.Globalization;
using Em.Api.Core.Models;

namespace Em.Ui.Wpf.Controls
{
   /// <summary>Colour family of a status chip on the Push Notification Manager.</summary>
   public enum PushTone
   {
      /// <summary>Neutral, for information without a judgement.</summary>
      Neutral,
      /// <summary>Something went right: configured, sent, done.</summary>
      Success,
      /// <summary>Something is in progress or switched on.</summary>
      Info,
      /// <summary>Something needs attention but did not fail: partly sent, a removed token, skipped.</summary>
      Warning,
      /// <summary>Something failed or is missing.</summary>
      Danger,
      /// <summary>Something that is waiting or switched off.</summary>
      Muted
   }

   /// <summary>Text and colour family of one status chip.</summary>
   /// <param name="Text">Upper-case caption shown in the chip.</param>
   /// <param name="Tone">Colour family of the chip.</param>
   public sealed record PushChip(string Text, PushTone Tone);

   /// <summary>Who a message written in the Send section goes to.</summary>
   public enum PushSendTarget
   {
      /// <summary>The device selected in the Devices table.</summary>
      SelectedDevice,
      /// <summary>Every device of one user.</summary>
      User,
      /// <summary>Every registered device, through the background queue.</summary>
      AllDevices
   }

   /// <summary>Display formats shared by the Push Notification Manager.</summary>
   internal static class PushFormat
   {
      private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;

      // The server writes every push time as UTC; JSON may bring it back without a kind.
      public static DateTime ToLocal(DateTime value) => value.Kind switch {
         DateTimeKind.Local => value,
         DateTimeKind.Utc => value.ToLocalTime(),
         _ => DateTime.SpecifyKind(value, DateTimeKind.Utc).ToLocalTime()
      };

      // Sent as a query value without a time zone suffix, so the server compares it with the stored UTC values as is.
      public static DateTime ToServerUtc(DateTime local) => DateTime.SpecifyKind(local.ToUniversalTime(), DateTimeKind.Unspecified);

      public static string Stamp(DateTime? utc) => utc is { } value ? ToLocal(value).ToString("dd-MMM-yy, HH:mm", Culture) : "";

      public static string StampSeconds(DateTime? utc) => utc is { } value ? ToLocal(value).ToString("dd-MMM-yy, HH:mm:ss", Culture) : "";

      public static string Date(DateTime local) => local.ToString("dd-MMM-yy", Culture);

      // Today's rows show the time only, as the queue list does; older rows add their date.
      public static string QueueTime(DateTime utc) {
         var local = ToLocal(utc);
         return local.Date == DateTime.Today ? local.ToString("HH:mm:ss", Culture) : local.ToString("dd-MMM-yy, HH:mm:ss", Culture);
      }

      public static string SortKey(DateTime utc) => ToLocal(utc).ToString("yyyy-MM-dd HH:mm:ss.fffffff", Culture);

      public static string Number(long value) => value.ToString("N0", Culture);

      public static string Token(string tail) => string.IsNullOrEmpty(tail) ? "" : "..." + tail;

      // Long ids keep their two ends, which is what people compare with the key file.
      public static string ShortId(string? id) => id is { Length: > 14 } value ? value[..8] + "..." + value[^4..] : id ?? "";

      public static string Plural(long count, string one, string many) => $"{Number(count)} {(count == 1 ? one : many)}";

      public static PushChip StateChip(PushMessageState state) => state switch {
         PushMessageState.Sent => new("SENT", PushTone.Success),
         PushMessageState.PartlySent => new("PARTLY SENT", PushTone.Warning),
         PushMessageState.Failed => new("FAILED", PushTone.Danger),
         PushMessageState.Skipped => new("SKIPPED", PushTone.Muted),
         PushMessageState.Sending => new("SENDING", PushTone.Info),
         _ => new(state.ToString().ToUpperInvariant(), PushTone.Neutral)
      };

      public static PushChip QueuedChip { get; } = new("QUEUED", PushTone.Muted);

      public static PushChip ResultChip(PushDeviceResult result) => result switch {
         PushDeviceResult.Sent => new("SENT", PushTone.Success),
         PushDeviceResult.TokenRemoved => new("TOKEN REMOVED", PushTone.Warning),
         _ => new("FAILED", PushTone.Danger)
      };

      public static string ResultText(PushDeviceResult result, string? error, int attempts) => result switch {
         PushDeviceResult.Sent => "Delivered to FCM",
         PushDeviceResult.TokenRemoved => string.Equals(error, "UNREGISTERED", StringComparison.OrdinalIgnoreCase)
            ? "UNREGISTERED: app removed" : $"{error ?? "Token rejected"}: token removed",
         _ => attempts > 1 ? $"{error ?? "Error"} after {attempts} retries" : error ?? "Error"
      };

      public static string TargetKind(PushTargetKind kind) => kind switch {
         PushTargetKind.Device => "Device",
         PushTargetKind.User => "User",
         _ => "Broadcast"
      };
   }

   /// <summary>One registered device in the Devices table.</summary>
   public sealed class PushDeviceRow
   {
      /// <summary>Creates the row from the device view.</summary>
      /// <param name="device">The device as the server returns it, without its address.</param>
      public PushDeviceRow(vi_PushDevice device) {
         Device = device;
         LastSeenText = PushFormat.Stamp(device.cPushDeviceLastSeen);
         RegisteredText = PushFormat.Stamp(device.datestamp);
         LastSeen = PushFormat.SortKey(device.cPushDeviceLastSeen);
         Registered = PushFormat.SortKey(device.datestamp);
      }

      /// <summary>The device as the server returns it.</summary>
      public vi_PushDevice Device { get; }
      /// <summary>Id of the device row.</summary>
      public string Id => Device.cPushDeviceId;
      /// <summary>Id of the owning user.</summary>
      public string UserId => Device.cUserId;
      /// <summary>Account of the owning user.</summary>
      public string Account => Device.cvUserAccount;
      /// <summary>Full name of the owning user.</summary>
      public string Name => Device.cvUserName ?? "";
      /// <summary>Device model.</summary>
      public string DeviceName => Device.cPushDeviceName;
      /// <summary>Platform, for example <c>android</c>.</summary>
      public string Platform => Device.cPushDevicePlatform;
      /// <summary>Application id of the host that registered the device.</summary>
      public string AppId => Device.cPushDeviceAppId;
      /// <summary>Last characters of the token, with a leading ellipsis.</summary>
      public string Token => PushFormat.Token(Device.cvPushDeviceAddressTail);
      /// <summary>Sortable last-seen time; the table shows <see cref="LastSeenText"/>.</summary>
      public string LastSeen { get; }
      /// <summary>Sortable registration time; the table shows <see cref="RegisteredText"/>.</summary>
      public string Registered { get; }
      /// <summary>Last-seen time as shown.</summary>
      public string LastSeenText { get; }
      /// <summary>Registration time as shown.</summary>
      public string RegisteredText { get; }
      /// <summary>Empty value of the actions column, whose cells show the delete button.</summary>
      public string Actions => "";
      /// <summary>Device, account and token in one line, for the recipient field and confirmations.</summary>
      public string Caption => $"{DeviceName} · {Account} · token {Token}";
   }

   /// <summary>One message in the Queue tab: waiting or being sent (live), or stored in the history.</summary>
   public sealed class PushHistoryRow
   {
      /// <summary>Creates a row for a message that is still in the queue or being sent.</summary>
      /// <param name="item">The queue item.</param>
      public PushHistoryRow(PushQueueItem item) {
         Id = item.MessageId;
         QueuedAtUtc = item.QueuedAtUtc;
         Source = item.Source;
         TargetKind = item.TargetKind;
         Target = item.Target;
         Title = item.Title;
         IsLive = true;
         Chip = item.Sending ? PushFormat.StateChip(PushMessageState.Sending) : PushFormat.QueuedChip;
         Queued = PushFormat.SortKey(item.QueuedAtUtc);
         QueuedText = PushFormat.QueueTime(item.QueuedAtUtc);
      }

      /// <summary>Creates a row for a stored message.</summary>
      /// <param name="message">The stored message.</param>
      public PushHistoryRow(ta_PushMessage message) {
         Message = message;
         Id = message.cPushMessageId;
         QueuedAtUtc = message.cPushMessageQueuedAt;
         Source = message.cPushMessageSource;
         TargetKind = (PushTargetKind)message.cPushMessageTargetKind;
         Target = message.cPushMessageTarget;
         Title = message.cPushMessageTitle;
         Devices = message.cPushMessageDeviceCount;
         Chip = PushFormat.StateChip((PushMessageState)message.cPushMessageState);
         Queued = PushFormat.SortKey(message.cPushMessageQueuedAt);
         QueuedText = PushFormat.QueueTime(message.cPushMessageQueuedAt);
      }

      /// <summary>History id of the message.</summary>
      public string Id { get; }
      /// <summary>The stored message; <c>null</c> for a message that is still in the queue.</summary>
      public ta_PushMessage? Message { get; }
      /// <summary>Whether the row comes from the queue rather than the stored history.</summary>
      public bool IsLive { get; }
      /// <summary>When the message was queued, in UTC.</summary>
      public DateTime QueuedAtUtc { get; }
      /// <summary>Sortable queue time; the table shows <see cref="QueuedText"/>.</summary>
      public string Queued { get; }
      /// <summary>Queue time as shown.</summary>
      public string QueuedText { get; }
      /// <summary>Sending module or manager account.</summary>
      public string Source { get; }
      /// <summary>Kind of target.</summary>
      public PushTargetKind TargetKind { get; }
      /// <summary>Target text, prefixed with its kind.</summary>
      public string Target { get; }
      /// <summary>Title of the message.</summary>
      public string Title { get; }
      /// <summary>Devices addressed; <c>null</c> while the message is still in the queue.</summary>
      public int? Devices { get; }
      /// <summary>Status chip of the message.</summary>
      public PushChip Chip { get; }
      /// <summary>Status caption, the value of the status column.</summary>
      public string Status => Chip.Text;
      /// <summary>Target as shown in the list, prefixed with its kind.</summary>
      public string TargetText => TargetKind == PushTargetKind.AllDevices ? "All devices" : $"{PushFormat.TargetKind(TargetKind)} · {Target}";
   }

   /// <summary>Result of a message on one device, in the detail panel or below the Send button.</summary>
   public sealed class PushDeviceResultRow
   {
      /// <summary>Creates the row from a stored result.</summary>
      /// <param name="device">The stored result.</param>
      public PushDeviceResultRow(ta_PushMessageDevice device) {
         var result = (PushDeviceResult)device.cPushMessageDeviceResult;
         Name = device.cPushMessageDeviceName;
         Token = "token " + PushFormat.Token(device.cPushMessageDeviceTokenTail);
         Result = result;
         Chip = PushFormat.ResultChip(result);
         Detail = PushFormat.ResultText(result, device.cPushMessageDeviceError, device.cPushMessageDeviceAttempts);
      }

      /// <summary>Creates the row from the result of a message sent from the manager.</summary>
      /// <param name="device">The result as the send action returns it.</param>
      public PushDeviceResultRow(PushSendDeviceResult device) {
         Name = string.IsNullOrEmpty(device.Account) ? device.DeviceName : $"{device.DeviceName} · {device.Account}";
         Token = "token " + PushFormat.Token(device.TokenTail);
         Result = device.Result;
         Chip = PushFormat.ResultChip(device.Result);
         Detail = PushFormat.ResultText(device.Result, device.Error, 1);
      }

      /// <summary>Device name.</summary>
      public string Name { get; }
      /// <summary>Last characters of the token.</summary>
      public string Token { get; }
      /// <summary>Outcome.</summary>
      public PushDeviceResult Result { get; }
      /// <summary>Outcome chip.</summary>
      public PushChip Chip { get; }
      /// <summary>What happened, with the Firebase error code when the message was not sent.</summary>
      public string Detail { get; }
      /// <summary>Whether the message failed on this device.</summary>
      public bool IsFailure => Result == PushDeviceResult.Failed;
   }

   /// <summary>An active account with a registered device, offered by the User target of the Send section.</summary>
   /// <param name="UserId">Id of the user.</param>
   /// <param name="Account">Account name, the text of the editable box.</param>
   /// <param name="Name">Full name, shown next to the account.</param>
   public sealed record PushUserOption(string UserId, string Account, string Name);

   /// <summary>One choice of the status filter of the history.</summary>
   /// <param name="State">The state filtered on; <c>null</c> for every state.</param>
   /// <param name="Caption">Text shown in the list.</param>
   public sealed record PushStateOption(PushMessageState? State, string Caption);
}
