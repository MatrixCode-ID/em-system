using System.Security.Cryptography;
using System.Text;
using Em.Api.Core.Models;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>Registration rules and row changes of <c>ta_PushDevice</c>, shared by the actions and the sender.</summary>
internal static class PushDevices
{
   /// <summary>Longest address accepted.</summary>
   public const int MaxAddressLength = 4096;

   /// <summary>SHA-256 of an address in lowercase hex, the unique key of the address.</summary>
   public static string Hash(string address) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(address)));

   /// <summary>The last 8 characters of an address: enough to tell devices apart, never the whole token.</summary>
   public static string Tail(string address) => address.Length <= 8 ? address : address[^8..];

   /// <summary>Checks a registration and returns it trimmed, with display fields cut to their column size.</summary>
   /// <exception cref="ActionException">400 for a missing or invalid installation id, an empty or too long address, or an address kind other than a registration token.</exception>
   public static PushDeviceRegistration Normalize(PushDeviceRegistration? registration) {
      if (registration is null) throw new ActionException("The device registration is required.", 400);
      if (!TryUlid(registration.InstallId, out var installId)) throw new ActionException("The installation id must be a ULID.", 400);
      if (registration.AddressKind != PushAddressKind.RegistrationToken)
         throw new ActionException("Only Firebase registration tokens are accepted as device addresses.", 400);
      var address = (registration.Address ?? "").Trim();
      if (address.Length == 0) throw new ActionException("The device address is empty.", 400);
      if (address.Length > MaxAddressLength) throw new ActionException($"The device address is longer than {MaxAddressLength} characters.", 400);
      return new PushDeviceRegistration {
         InstallId = installId, AddressKind = PushAddressKind.RegistrationToken, Address = address,
         Platform = Cut(Clean(registration.Platform).ToLowerInvariant(), 20),
         AppId = Cut(Clean(registration.AppId), 100),
         DeviceName = Cut(Clean(registration.DeviceName), 255)
      };
   }

   /// <summary>
   /// Binds a normalized registration to <paramref name="userId"/> in one transaction: rows of the same installation
   /// or the same address are replaced, so one address and one installation belong to one user only.
   /// </summary>
   /// <remarks>Locks the installation key, then the address key; a deadlock is answered by the caller retrying.</remarks>
   public static async Task RegisterAsync(ApiCoreContext db, string userId, PushDeviceRegistration registration, DateTime now, CancellationToken ct) {
      var hash = Hash(registration.Address);
      await using var tx = await db.Database.BeginTransactionAsync(ct);
      var rows = new List<ta_PushDevice>();
      rows.AddRange(await Locked(db, nameof(ta_PushDevice.cPushDeviceInstallId), registration.InstallId).AsTracking().ToListAsync(ct));
      foreach (var row in await Locked(db, nameof(ta_PushDevice.cPushDeviceAddressHash), hash).AsTracking().ToListAsync(ct))
         if (rows.All(r => r.cPushDeviceId != row.cPushDeviceId)) rows.Add(row);

      // The caller's own row of this installation keeps its id and registration time.
      var own = rows.FirstOrDefault(r => r.cPushDeviceInstallId == registration.InstallId && r.cUserId == userId);
      var others = rows.Where(r => r != own).ToList();
      if (others.Count > 0) {
         db.ta_PushDevices.RemoveRange(others);
         await db.SaveChangesAsync(ct);
      }
      if (own is null) {
         own = new ta_PushDevice { cPushDeviceId = Ulid.NewUlid().ToString(), cUserId = userId, cPushDeviceInstallId = registration.InstallId, datestamp = now };
         db.ta_PushDevices.Add(own);
      }
      own.cPushDeviceAddressKind = (int)PushAddressKind.RegistrationToken;
      own.cPushDeviceAddress = registration.Address;
      own.cPushDeviceAddressHash = hash;
      own.cPushDevicePlatform = registration.Platform;
      own.cPushDeviceAppId = registration.AppId;
      own.cPushDeviceName = registration.DeviceName;
      own.cPushDeviceLastSeen = now;
      own.ustamp = now;
      await db.SaveChangesAsync(ct);
      await tx.CommitAsync(ct);
   }

   /// <summary>Removes the rows of <paramref name="userId"/> matching the installation or the address; rows of other users stay.</summary>
   public static Task<int> UnregisterAsync(ApiCoreContext db, string userId, string? installId, string? address, CancellationToken ct) {
      var install = TryUlid(installId, out var normalized) ? normalized : "";
      var hash = string.IsNullOrWhiteSpace(address) ? "" : Hash(address.Trim());
      return db.ta_PushDevices
         .Where(x => x.cUserId == userId && ((install != "" && x.cPushDeviceInstallId == install) || (hash != "" && x.cPushDeviceAddressHash == hash)))
         .ExecuteDeleteAsync(ct);
   }

   /// <summary>Removes device rows by id, for example after Firebase answered that their tokens are no longer registered.</summary>
   public static async Task<int> DeleteAsync(ApiCoreContext db, IReadOnlyCollection<string> ids, CancellationToken ct) {
      var removed = 0;
      foreach (var chunk in ids.Distinct().Chunk(500))
         removed += await db.ta_PushDevices.Where(x => chunk.Contains(x.cPushDeviceId)).ExecuteDeleteAsync(ct);
      return removed;
   }

   private static IQueryable<ta_PushDevice> Locked(ApiCoreContext db, string column, string value) =>
      EmSqlDialects.TryFor(db) is null
         ? column == nameof(ta_PushDevice.cPushDeviceInstallId)
            ? db.ta_PushDevices.Where(x => x.cPushDeviceInstallId == value)
            : db.ta_PushDevices.Where(x => x.cPushDeviceAddressHash == value)
         : db.ta_PushDevices.LockRows(EmRowLock.Range, (column, value));

   private static bool TryUlid(string? value, out string normalized) {
      normalized = "";
      value = (value ?? "").Trim();
      if (value.Length != 26 || !Ulid.TryParse(value, out var parsed)) return false;
      normalized = parsed.ToString();
      return string.Equals(normalized, value, StringComparison.OrdinalIgnoreCase);
   }

   private static string Clean(string? value) => new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();

   private static string Cut(string value, int length) => value.Length <= length ? value : value[..length];
}
