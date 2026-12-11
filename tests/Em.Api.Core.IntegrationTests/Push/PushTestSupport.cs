using System.Collections.Concurrent;
using System.Data.Common;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Em.Api.Core.Log.Audit;
using Em.Api.Core.Models;
using Em.Api.Core.Push;
using Em.Shared;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.IntegrationTests.Push;

/// <summary>Records the text of every command EF Core sends, so a test can prove which tables were touched.</summary>
internal sealed class CommandRecorder : DbCommandInterceptor
{
   private readonly ConcurrentQueue<string> _texts = new();

   public IReadOnlyCollection<string> Texts => _texts;

   public void Clear() => _texts.Clear();

   private void Record(DbCommand command) => _texts.Enqueue(command.CommandText);

   public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result) {
      Record(command);
      return result;
   }

   public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
      InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default) {
      Record(command);
      return ValueTask.FromResult(result);
   }

   public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result) {
      Record(command);
      return result;
   }

   public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
      InterceptionResult<int> result, CancellationToken cancellationToken = default) {
      Record(command);
      return ValueTask.FromResult(result);
   }

   public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result) {
      Record(command);
      return result;
   }

   public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData,
      InterceptionResult<object> result, CancellationToken cancellationToken = default) {
      Record(command);
      return ValueTask.FromResult(result);
   }
}

/// <summary>An accessor with a plain property, so a test sets the current request without an async-local flow.</summary>
internal sealed class TestHttpContextAccessor : IHttpContextAccessor
{
   public HttpContext? HttpContext { get; set; }
}

/// <summary>
/// A temporary database on the local SQL Server built from the real install scripts: the core tables always, the push
/// tables and view only when asked.
/// </summary>
internal sealed class PushTestDb
{
   private PushTestDb(string connection) => Connection = connection;

   public string Connection { get; }

   public CommandRecorder Commands { get; } = new();

   public static async Task<PushTestDb> CreateAsync(SqlServerDatabase database, bool withPush, CancellationToken ct) {
      var db = new PushTestDb(await database.CreateExtraDatabaseAsync(ct));
      var sql = Path.Combine(RepoRoot(), "doc", "sqlscript", "mssql");
      await using var connection = new SqlConnection(db.Connection);
      await connection.OpenAsync(ct);
      await ExecuteAsync(connection, Path.Combine(sql, "sets", "000-ulid.sql"), ct);
      await ExecuteAsync(connection, Path.Combine(sql, "tables", "010-core.sql"), ct);
      if (withPush) {
         await ExecuteAsync(connection, Path.Combine(sql, "tables", "140-push.sql"), ct);
         // Running the script twice checks that it is idempotent.
         await ExecuteAsync(connection, Path.Combine(sql, "tables", "140-push.sql"), ct);
         await ExecuteAsync(connection, Path.Combine(sql, "views", "vi_PushDevice.sql"), ct);
      }
      return db;
   }

   public DbContextOptions<ApiCoreContext> Options =>
      new DbContextOptionsBuilder<ApiCoreContext>().UseSqlServer(Connection).AddInterceptors(Commands).Options;

   public ApiCoreContext Context() => new(Options);

   public IDbContextFactory<ApiCoreContext> Factory => new ContextFactory(this);

   public async Task<string> AddUserAsync(string account, UserState state = UserState.Active, bool admin = false) {
      var now = DateTime.UtcNow;
      var id = Ulid.NewUlid().ToString();
      await using var db = Context();
      db.ta_Contacts.Add(new ta_Contact { cContactId = id, cContactFullName = "Name of " + account, cContactType = ContactType.Male, datestamp = now, ustamp = now });
      db.ta_Users.Add(new ta_User { cUserId = id, cContactId = id, cUserAccount = account, cUserState = state, cUserIsAdmin = admin, datestamp = now, ustamp = now });
      await db.SaveChangesAsync();
      return id;
   }

   public async Task<string> AddDeviceAsync(string userId, string address, string? installId = null, string name = "Phone", DateTime? lastSeen = null) {
      var now = DateTime.UtcNow;
      var id = Ulid.NewUlid().ToString();
      await using var db = Context();
      db.ta_PushDevices.Add(new ta_PushDevice {
         cPushDeviceId = id, cUserId = userId, cPushDeviceInstallId = installId ?? Ulid.NewUlid().ToString(), cPushDeviceAddress = address,
         cPushDeviceAddressHash = PushDevices.Hash(address), cPushDevicePlatform = "android", cPushDeviceAppId = "app.test", cPushDeviceName = name,
         cPushDeviceLastSeen = lastSeen ?? now, ustamp = now, datestamp = now
      });
      await db.SaveChangesAsync();
      return id;
   }

   public async Task<string> AddSessionAsync(string userId, string? json, SessionState state = SessionState.Active, DateTime? expiry = null) {
      var now = DateTime.UtcNow;
      var id = Ulid.NewUlid().ToString();
      await using var db = Context();
      db.ta_UserSessions.Add(new ta_UserSession {
         cUserSessionId = id, cUserId = userId, cUserSessionHash = Guid.NewGuid().ToString("N"), cUserSessionState = state,
         cUserSessionExpiry = expiry ?? now.AddDays(30), json_object = json, ustamp = now, datestamp = now
      });
      await db.SaveChangesAsync();
      return id;
   }

   private sealed class ContextFactory(PushTestDb db) : IDbContextFactory<ApiCoreContext>
   {
      public ApiCoreContext CreateDbContext() => db.Context();
   }

   internal static string RepoRoot() {
      var dir = new DirectoryInfo(AppContext.BaseDirectory);
      while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "doc", "sqlscript"))) dir = dir.Parent;
      return dir?.FullName ?? throw new DirectoryNotFoundException("The repository root was not found.");
   }

   private static async Task ExecuteAsync(SqlConnection connection, string path, CancellationToken ct) {
      var script = await File.ReadAllTextAsync(path, ct);
      foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)) {
         if (string.IsNullOrWhiteSpace(batch)) continue;
         await using var command = new SqlCommand(batch, connection) { CommandTimeout = 120 };
         await command.ExecuteNonQueryAsync(ct);
      }
   }
}

/// <summary>Builds an <see cref="EmApp"/> without a web host: only the services a test registers are there.</summary>
internal static class TestEmApp
{
   public static EmApp Create(IServiceProvider services, IHttpContextAccessor? accessor = null) {
      var app = (EmApp)RuntimeHelpers.GetUninitializedObject(typeof(EmApp));
      Set(app, "_rootServiceProvider", services);
      Set(app, "_httpContextAccessor", accessor ?? new TestHttpContextAccessor());
      typeof(EmApp).GetProperty(nameof(EmApp.SessionTokenRetentionHour))!.GetSetMethod(nonPublic: true)!.Invoke(app, [24]);
      return app;
   }

   /// <summary>The core services a session, a user editor and an audit need, with the push device source when given.</summary>
   public static EmApp ForCore(PushTestDb db, IHttpContextAccessor? accessor = null, bool pushDevices = false) {
      var services = new ServiceCollection();
      services.AddTransient(_ => db.Context());
      var audit = new NullAuditWriter();
      services.AddSingleton<IAuditWriter>(audit);
      services.AddSingleton(new AuthAudit(audit));
      services.AddSingleton(new UserAudit(audit));
      if (pushDevices) services.AddSingleton<IUserDeviceSource, PushUserDeviceSource>();
      return Create(services.BuildServiceProvider(), accessor);
   }

   private static void Set(EmApp app, string field, object value) =>
      (typeof(EmApp).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)
         ?? throw new MissingFieldException(nameof(EmApp), field)).SetValue(app, value);
}

/// <summary>A gate whose state the test chooses; counts invalidations.</summary>
internal sealed class FakeGate : IPushGate
{
   public PushWorkerState State { get; set; } = PushWorkerState.Running;
   public PushCredentialMaterial Credential { get; set; } = new(1, "{}", "demo-project");
   public int Invalidations { get; private set; }

   public Task<PushGateState> ReadAsync(CancellationToken ct) =>
      Task.FromResult(new PushGateState(State, State == PushWorkerState.Running ? Credential : null));

   public long InvalidatedRevision { get; private set; }

   public void Invalidate(long revision) { Invalidations++; InvalidatedRevision = revision; }
}

/// <summary>A transport that answers per token from a rule and records every call; never reaches Google.</summary>
internal sealed class FakeTransport : IPushTransport
{
   private readonly ConcurrentDictionary<string, int> _attempts = new();

   public List<(IReadOnlyDictionary<string, string> Data, string[] Tokens)> Calls { get; } = [];

   /// <summary>Answer for a token on its n-th attempt (1-based); sends by default.</summary>
   public Func<string, int, PushTokenResult> Rule { get; set; } = (_, _) => PushTokenResult.Ok;

   /// <summary>Runs inside every call, before the answers are made (e.g. to look at the database meanwhile).</summary>
   public Action? During { get; set; }

   public int ThrowTimes { get; set; }

   public int Resets { get; private set; }

   public Task<IReadOnlyList<PushTokenResult>> SendAsync(PushCredentialMaterial credential, PushTransportMessage message, IReadOnlyList<string> tokens,
      CancellationToken ct) {
      lock (Calls) Calls.Add((message.Data, [.. tokens]));
      During?.Invoke();
      if (ThrowTimes > 0) {
         ThrowTimes--;
         throw new HttpRequestException("simulated network failure");
      }
      IReadOnlyList<PushTokenResult> results = [.. tokens.Select(t => Rule(t, _attempts.AddOrUpdate(t, 1, (_, n) => n + 1)))];
      return Task.FromResult(results);
   }

   public void Reset(long currentRevision) => Resets++;
}

/// <summary>Accepts every key without calling Google; counts the calls.</summary>
internal sealed class FakeValidator : IPushKeyValidator
{
   public int Calls { get; private set; }

   public Task ValidateAsync(PushServiceAccount account, string json, CancellationToken ct) {
      Calls++;
      return Task.CompletedTask;
   }
}

/// <summary>The push pieces wired by hand over a test database, with fakes for the gate, the transport and the key check.</summary>
internal sealed class PushHarness
{
   public PushHarness(PushTestDb db, PushServerOptions? options = null, IDbContextFactory<ApiCoreContext>? historyFactory = null) {
      Db = db;
      Options = options ?? new PushServerOptions { RetryCount = 2 };
      Runtime = new PushRuntime(Options, NullLogger<PushRuntime>.Instance);
      Queue = new PushQueue(Options);
      Delivery = new PushDelivery(Transport, db.Factory, Runtime, NullLogger<PushDelivery>.Instance) { RetryDelay = TimeSpan.FromMilliseconds(1) };
      History = new PushHistoryWriter(historyFactory ?? db.Factory, NullLogger<PushHistoryWriter>.Instance);
      Devices = new PushDeviceDirectory(db.Factory);
      Broadcaster = new PushBroadcaster(Queue, Runtime, Devices);
      Dispatcher = new PushDispatcher(db.Factory, Gate, Broadcaster, Delivery, History, Runtime);
      Sender = new PushNotificationSender(Queue, Runtime, NullLogger<PushNotificationSender>.Instance);
      Notifier = new PushNotifier(Sender, Devices, Broadcaster, "Test App");
      Settings = new PushSettingsStore(db.Factory);
      Worker = new PushSendWorker(Queue, Gate, Delivery, History, Runtime, db.Factory, NullLogger<PushSendWorker>.Instance);
      App = TestEmApp.ForCore(db);
   }

   public PushTestDb Db { get; }
   public PushServerOptions Options { get; }
   public PushRuntime Runtime { get; }
   public PushQueue Queue { get; }
   public FakeGate Gate { get; } = new();
   public FakeTransport Transport { get; } = new();
   public FakeValidator Validator { get; } = new();
   public PushDelivery Delivery { get; }
   public PushHistoryWriter History { get; }
   public PushDeviceDirectory Devices { get; }
   public PushBroadcaster Broadcaster { get; }
   public PushDispatcher Dispatcher { get; }
   public PushNotificationSender Sender { get; }
   public IPushNotification Notifier { get; }
   public PushSettingsStore Settings { get; }
   public PushSendWorker Worker { get; }
   public EmApp App { get; }

   public PushNotificationServices Service(ActionRequest request) =>
      new(Db.Factory, Settings, Validator, Gate, Runtime, Queue, Dispatcher) { App = App, Request = request };

   public static ActionRequest Caller(string userId, string? account = null) =>
      new() { cUserId = userId, cUserAccount = account, Source = CallerSource.AccessToken };

   public static ActionRequest Manager(string account = "manager") =>
      new() {
         cUserId = Ulid.NewUlid().ToString(), cUserAccount = account, Source = CallerSource.AccessToken,
         Claims = [new ClaimAction { ModuleName = Defaults.AdministrativeToolsModuleName, Name = IPushNotificationServices.ManagerClaim }]
      };

   public PushStatusInfo Status() {
      var status = new PushStatusInfo();
      Runtime.Fill(status);
      return status;
   }
}
