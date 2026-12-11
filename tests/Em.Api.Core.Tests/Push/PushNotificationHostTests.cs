using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Api.Shared;
using Em.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.Tests.Push;

/// <summary><see cref="IPushNotification"/> over fakes: overloads, defaults, full queue, unknown devices and the broadcast slot.</summary>
public sealed class PushNotificationHostTests
{
   private static CancellationToken Ct => TestContext.Current.CancellationToken;

   /// <summary>Devices the test registers by hand; counts its lookups.</summary>
   private sealed class FakeDirectory : IPushDeviceDirectory
   {
      public Dictionary<string, string> Owners { get; } = new(StringComparer.Ordinal);
      public int Lookups { get; private set; }

      public PushDeviceOwner? Find(string deviceId) {
         Lookups++;
         return Owners.TryGetValue(deviceId, out var user) ? new PushDeviceOwner(deviceId, user) : null;
      }

      public Task<PushDeviceOwner?> FindAsync(string deviceId, CancellationToken ct) => Task.FromResult(Find(deviceId));

      public (int Users, int Devices) Count() => (Owners.Values.Distinct().Count(), Owners.Count);

      public Task<(int Users, int Devices)> CountAsync(CancellationToken ct) => Task.FromResult(Count());
   }

   /// <summary>The notifier with its real queue, sender and broadcaster.</summary>
   private sealed class Setup
   {
      public Setup(int capacity = 100, string? applicationName = "My App") {
         Options = new PushServerOptions { QueueCapacity = capacity };
         Queue = new PushQueue(Options);
         Runtime = new PushRuntime(Options, NullLogger<PushRuntime>.Instance);
         Broadcaster = new PushBroadcaster(Queue, Runtime, Directory);
         Notifier = new PushNotifier(new PushNotificationSender(Queue, Runtime, NullLogger<PushNotificationSender>.Instance), Directory, Broadcaster,
            applicationName);
      }

      public PushServerOptions Options { get; }
      public PushQueue Queue { get; }
      public PushRuntime Runtime { get; }
      public FakeDirectory Directory { get; } = new();
      public PushBroadcaster Broadcaster { get; }
      public IPushNotification Notifier { get; }
      public PushQueueEntry[] Waiting => Queue.Snapshot().Waiting;

      /// <summary>The manager's dispatcher; only its broadcast path is used, which needs nothing else.</summary>
      public PushDispatcher ManagerDispatcher() => new(null!, null!, Broadcaster, null!, null!, Runtime);
   }

   [Fact]
   public void UserOverloadsFillTheDefaultTitleAndSourceAndKeepTheCallersObject() {
      var s = new Setup();
      Assert.True(s.Notifier.SendMessage("U1", "Plain"));
      Assert.True(s.Notifier.SendMessage("U2", "Own title", "With title"));
      Assert.True(s.Notifier.SendMessage("U3", " ", "Blank title"));
      var note = new PushNotification { Body = "Open it", Navigation = "orders.editor", NavigationArgument = "42", Tag = "order-42" };
      note.Data["k"] = "v";
      Assert.True(s.Notifier.SendMessage("U4", note));
      Assert.True(s.Notifier.SendMessage("U5", new PushNotification { Title = "T", Body = "B", Source = " Orders " }));

      var w = s.Waiting;
      Assert.Equal(["U1", "U2", "U3", "U4", "U5"], w.Select(e => e.UserId));
      Assert.All(w, e => Assert.Equal(PushTargetKind.User, e.TargetKind));
      Assert.Equal(["My App", "Own title", "My App", "My App", "T"], w.Select(e => e.Title));
      Assert.Equal(["Plain", "With title", "Blank title", "Open it", "B"], w.Select(e => e.Body));
      Assert.Equal(["Host", "Host", "Host", "Host", "Orders"], w.Select(e => e.Source));
      Assert.Equal("orders.editor 42", w[3].HistoryNavigation());
      Assert.Equal("order-42", w[3].Tag);
      Assert.Equal("v", w[3].Data["k"]);
      // The caller's object is not changed by the defaults.
      Assert.Equal("", note.Title);
      Assert.Null(note.Source);
   }

   [Fact]
   public async Task SeveralUsersQueueOneMessagePerDistinctUserInEveryShape() {
      var s = new Setup();
      Assert.True(s.Notifier.SendMessage(["A", " A ", "B", "", " "], "One"));
      Assert.True(s.Notifier.SendMessage(["C"], "Title", "Two"));
      Assert.True(s.Notifier.SendMessage(["D", "E"], new PushNotification { Body = "Three" }));
      await s.Notifier.SendMessageAsync(["F"], "Four", Ct);
      await s.Notifier.SendMessageAsync(["G"], "T", "Five", Ct);
      await s.Notifier.SendMessageAsync(["H"], new PushNotification { Body = "Six" }, Ct);
      Assert.True(s.Notifier.SendMessage([], "Nobody"));

      Assert.Equal(["A", "B", "C", "D", "E", "F", "G", "H"], s.Waiting.Select(e => e.UserId));
      Assert.Throws<ArgumentNullException>(() => s.Notifier.SendMessage((string[])null!, "x"));
   }

   [Theory]
   [InlineData(null, PushNotifier.FallbackTitle)]
   [InlineData("   ", PushNotifier.FallbackTitle)]
   [InlineData("  Orders App  ", "Orders App")]
   public void DefaultTitleComesFromTheApplicationName(string? name, string title) =>
      Assert.Equal(title, new Setup(applicationName: name).Notifier.DefaultTitle);

   [Fact]
   public void ALongApplicationNameIsCutToTheTitleLimit() =>
      Assert.Equal(PushNotification.MaxTitleLength, new Setup(applicationName: new string('x', 400)).Notifier.DefaultTitle.Length);

   [Fact]
   public async Task FullQueueReturnsFalseOrThrowsForUsersDevicesAndBroadcasts() {
      var s = new Setup(capacity: 1);
      s.Directory.Owners["D1"] = "U1";
      Assert.True(s.Notifier.SendMessage("U1", "Fills the queue"));

      Assert.False(s.Notifier.SendMessage("U1", "Dropped"));
      Assert.False(s.Notifier.SendMessage(["U1", "U2"], "Dropped"));
      Assert.False(s.Notifier.SendDeviceMessage("D1", "Dropped"));
      Assert.False(s.Notifier.Broadcast("Dropped"));
      await Assert.ThrowsAsync<InvalidOperationException>(() => s.Notifier.SendMessageAsync("U1", "Dropped", Ct));
      await Assert.ThrowsAsync<InvalidOperationException>(() => s.Notifier.SendMessageAsync(["U1"], "Dropped", Ct));
      await Assert.ThrowsAsync<InvalidOperationException>(() => s.Notifier.SendDeviceMessageAsync("D1", "Dropped", Ct));
      await Assert.ThrowsAsync<InvalidOperationException>(() => s.Notifier.BroadcastAsync("Dropped", Ct));

      Assert.Single(s.Waiting);
      var status = new PushStatusInfo();
      s.Runtime.Fill(status);
      Assert.Equal(1, status.Enqueued);
      Assert.Equal(9, status.Dropped);
      // A broadcast dropped for a full queue frees the slot for the next one.
      Assert.True(s.Queue.TryReserveBroadcast("next"));
   }

   [Fact]
   public async Task DeviceMessagesGoToTheOwnerOfAKnownDeviceAndUnknownDevicesAreRefused() {
      var s = new Setup();
      s.Directory.Owners["D1"] = "U1";
      Assert.True(s.Notifier.SendDeviceMessage(" D1 ", "One"));
      Assert.True(s.Notifier.SendDeviceMessage("D1", "Title", "Two"));
      await s.Notifier.SendDeviceMessageAsync("D1", new PushNotification { Body = "Three", Navigation = "nav" }, Ct);

      var w = s.Waiting;
      Assert.Equal(3, w.Length);
      Assert.All(w, e => {
         Assert.Equal(PushTargetKind.Device, e.TargetKind);
         Assert.Equal("D1", e.DeviceId);
         Assert.Equal("U1", e.UserId);
         Assert.Equal("Host", e.Source);
      });
      Assert.Equal(["My App", "Title", "My App"], w.Select(e => e.Title));
      Assert.Equal("nav", w[2].Navigation);

      Assert.Throws<KeyNotFoundException>(() => s.Notifier.SendDeviceMessage("NOPE", "x"));
      await Assert.ThrowsAsync<KeyNotFoundException>(() => s.Notifier.SendDeviceMessageAsync("NOPE", "x", Ct));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendDeviceMessage(" ", "x"));
      Assert.Equal(3, s.Waiting.Length);
   }

   [Fact]
   public void InvalidMessagesAreRefusedBeforeAnyLookupOrQueuing() {
      var s = new Setup();
      s.Directory.Owners["D1"] = "U1";
      var reserved = new PushNotification { Body = "B" };
      reserved.Data["em.nav"] = "x";
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage("U1", ""));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage("U1", (string)null!));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage(" ", "x"));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage("U1", reserved));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage("U1", new PushNotification { Body = new string('x', 5000) }));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendMessage("U1", new string('t', 300), "x"));
      Assert.Throws<ArgumentNullException>(() => s.Notifier.SendMessage("U1", (PushNotification)null!));
      Assert.Throws<ArgumentException>(() => s.Notifier.SendDeviceMessage("D1", reserved));
      Assert.Throws<ArgumentException>(() => s.Notifier.Broadcast(reserved));
      Assert.Empty(s.Waiting);
      Assert.Equal(0, s.Directory.Lookups);
   }

   [Fact]
   public async Task BroadcastFromHostCodeAndFromTheManagerShareOneSlot() {
      var s = new Setup();
      s.Directory.Owners["D1"] = "U1";
      s.Directory.Owners["D2"] = "U1";
      s.Directory.Owners["D3"] = "U2";

      // Started by the manager: host code is refused.
      var manager = await s.ManagerDispatcher().QueueBroadcastAsync(new PushNotification { Title = "Everyone", Body = "From the manager" }, "boss", Ct);
      Assert.Equal(3, manager.Devices);
      Assert.False(s.Notifier.Broadcast("Second"));
      var busy = await Assert.ThrowsAsync<InvalidOperationException>(() => s.Notifier.BroadcastAsync("Title", "Second", Ct));
      Assert.Equal(PushBroadcaster.BusyMessage, busy.Message);
      s.Queue.ReleaseBroadcast(manager.MessageId);

      // Started by host code: the manager gets 409, other host calls are refused.
      Assert.True(s.Notifier.Broadcast(new PushNotification { Body = "From host code", Navigation = "news", Source = "News" }));
      var hosted = s.Waiting[^1];
      Assert.Equal(PushTargetKind.AllDevices, hosted.TargetKind);
      Assert.Null(hosted.UserId);
      Assert.Equal("news", hosted.Navigation);
      Assert.Equal("News", hosted.StartedBy);
      Assert.Equal("My App", hosted.Title);
      var conflict = await Assert.ThrowsAsync<ActionException>(() =>
         s.ManagerDispatcher().QueueBroadcastAsync(new PushNotification { Title = "T", Body = "B" }, "boss", Ct));
      Assert.Equal(409, conflict.StatusCode);
      Assert.False(s.Notifier.Broadcast("Third"));

      var status = new PushStatusInfo();
      s.Runtime.Fill(status);
      Assert.Equal(hosted.MessageId, status.LastBroadcast!.MessageId);
      Assert.Equal("News", status.LastBroadcast.StartedBy);
      Assert.Equal(2, status.LastBroadcast.Users);
      Assert.Equal(3, status.LastBroadcast.Devices);
      Assert.Equal(2, s.Waiting.Length);
   }

   [Fact]
   public void AddPushNotificationsRegistersTheHostServiceWithTheApplicationNameSetLater() {
      var builder = new EmAppBuilder { Services = new ServiceCollection() };
      builder.AddPushNotifications();
      builder.ApplicationName = "Late App";
      builder.Services.AddLogging();
      builder.Services.AddSingleton<IDbContextFactory<ApiCoreContext>>(new NoDatabase());
      using var provider = builder.Services.BuildServiceProvider();

      var notifier = provider.GetRequiredService<IPushNotification>();
      Assert.Equal("Late App", notifier.DefaultTitle);
      Assert.Same(provider.GetRequiredService<PushNotificationSender>(), provider.GetRequiredService<IPushNotificationSender>());
      Assert.True(notifier.SendMessage("U1", "Hello"));
      Assert.Equal("Late App", Assert.Single(provider.GetRequiredService<PushQueue>().Snapshot().Waiting).Title);
   }

   private sealed class NoDatabase : IDbContextFactory<ApiCoreContext>
   {
      public ApiCoreContext CreateDbContext() => throw new InvalidOperationException("No database in this test.");
   }
}
