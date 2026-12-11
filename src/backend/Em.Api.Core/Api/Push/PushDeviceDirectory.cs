using Em.Api.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace Em.Api.Core.Push;

/// <summary>A registered device and the user it belongs to.</summary>
internal sealed record PushDeviceOwner(string DeviceId, string UserId);

/// <summary>The registered devices as host sends and broadcasts need them: one device by id and the totals.</summary>
internal interface IPushDeviceDirectory
{
   /// <summary>The device with <paramref name="deviceId"/>, or <c>null</c> when it is not registered.</summary>
   PushDeviceOwner? Find(string deviceId);

   /// <summary>The device with <paramref name="deviceId"/>, or <c>null</c> when it is not registered.</summary>
   Task<PushDeviceOwner?> FindAsync(string deviceId, CancellationToken ct);

   /// <summary>Users with at least one device, and every device.</summary>
   (int Users, int Devices) Count();

   /// <summary>Users with at least one device, and every device.</summary>
   Task<(int Users, int Devices)> CountAsync(CancellationToken ct);
}

/// <summary><see cref="IPushDeviceDirectory"/> over the device table.</summary>
internal sealed class PushDeviceDirectory(IDbContextFactory<ApiCoreContext> factory) : IPushDeviceDirectory
{
   public PushDeviceOwner? Find(string deviceId) {
      using var db = factory.CreateDbContext();
      return db.ta_PushDevices.Where(x => x.cPushDeviceId == deviceId).Select(x => new PushDeviceOwner(x.cPushDeviceId, x.cUserId)).SingleOrDefault();
   }

   public async Task<PushDeviceOwner?> FindAsync(string deviceId, CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      return await db.ta_PushDevices.Where(x => x.cPushDeviceId == deviceId).Select(x => new PushDeviceOwner(x.cPushDeviceId, x.cUserId)).SingleOrDefaultAsync(ct);
   }

   public (int Users, int Devices) Count() {
      using var db = factory.CreateDbContext();
      return (db.ta_PushDevices.Select(x => x.cUserId).Distinct().Count(), db.ta_PushDevices.Count());
   }

   public async Task<(int Users, int Devices)> CountAsync(CancellationToken ct) {
      await using var db = await factory.CreateDbContextAsync(ct);
      var devices = await db.ta_PushDevices.CountAsync(ct);
      var users = await db.ta_PushDevices.Select(x => x.cUserId).Distinct().CountAsync(ct);
      return (users, devices);
   }
}
