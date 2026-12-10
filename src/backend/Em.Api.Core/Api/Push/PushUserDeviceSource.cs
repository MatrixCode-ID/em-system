using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>Hands the push registrations of a user to the User Editor's device list, and removes them with a device.</summary>
internal sealed class PushUserDeviceSource : IUserDeviceSource
{
   public async Task<UserPushDevice[]> ListAsync(ApiCoreContext db, string userId, CancellationToken ct) {
      var rows = await db.ta_PushDevices.AsNoTracking()
         .Where(x => x.cUserId == userId)
         .Select(x => new { x.cPushDeviceId, x.cPushDeviceInstallId, x.cPushDevicePlatform, x.cPushDeviceAppId, x.cPushDeviceName, x.cPushDeviceAddress, x.cPushDeviceLastSeen })
         .ToArrayAsync(ct);
      // The tail is cut here, so the address itself never leaves this method.
      return [.. rows.Select(x => new UserPushDevice(x.cPushDeviceId, x.cPushDeviceInstallId, x.cPushDevicePlatform, x.cPushDeviceAppId,
         x.cPushDeviceName, PushDevices.Tail(x.cPushDeviceAddress), x.cPushDeviceLastSeen))];
   }

   public Task<int> RemoveAsync(ApiCoreContext db, string userId, string installId, CancellationToken ct) =>
      PushDevices.UnregisterAsync(db, userId, installId, null, ct);
}
