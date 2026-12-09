using System.Text.RegularExpressions;
using Em.Api.Core.ImageStorage;
using Em.Api.Core.Models;
using Em.Api.Core.ObjectStorage;
using Em.Api.Shared;
using ImageMagick;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Em.Api.Core.IntegrationTests;

/// <summary>
/// Image Storage on top of <see cref="ObjectStoreFixture"/>: the real <c>tables/130-image.sql</c> and views, one
/// bucket of its own, and helpers that run the variant queue and the public endpoint without a web server.
/// </summary>
internal sealed class ImageStoreFixture : IAsyncDisposable
{
   private readonly List<ImageStorageDbContext> _contexts = [];
   private readonly bool _mySql;

   private ImageStoreFixture(ObjectStoreFixture objects, string bucket, bool mySql, ImageProfileDeclaration[] declared) {
      Objects = objects;
      _mySql = mySql;
      Runtime = new ImageStorageRuntime {
         Options = new ImageStorageOptions { BucketName = bucket }, DeclaredProfiles = [.. declared], ApplicationName = "Sample App"
      };
   }

   public ObjectStoreFixture Objects { get; }
   public ImageStorageRuntime Runtime { get; }
   public bool ServiceEnabled { get; set; } = true;

   public static async Task<ImageStoreFixture> CreateAsync(SqlServerDatabase database, CancellationToken ct, params ImageProfileDeclaration[] declared) {
      var objects = await ObjectStoreFixture.CreateAsync(database, ct);
      await using (var connection = new SqlConnection(objects.ConnectionString)) {
         await connection.OpenAsync(ct);
         var sql = Path.Combine(RepoRoot(), "doc", "sqlscript", "mssql");
         var tables = await File.ReadAllTextAsync(Path.Combine(sql, "tables", "130-image.sql"), ct);
         await ExecuteBatchesAsync(connection, tables, ct);
         // Running the script twice checks that it is idempotent.
         await ExecuteBatchesAsync(connection, tables, ct);
         foreach (var view in new[] { "vi_Image", "vi_ImageVariant" })
            await ExecuteBatchesAsync(connection, await File.ReadAllTextAsync(Path.Combine(sql, "views", view + ".sql"), ct), ct);
      }
      return new ImageStoreFixture(objects, await objects.AddBucketAsync(ct), false, declared);
   }

   /// <summary>The same fixture on a MySQL database that already holds the engine schema.</summary>
   public static async Task<ImageStoreFixture> CreateOnMySqlAsync(string connectionString, CancellationToken ct, params ImageProfileDeclaration[] declared) {
      var objects = await ObjectStoreFixture.CreateOnMySqlAsync(connectionString, ct);
      return new ImageStoreFixture(objects, await objects.AddBucketAsync(ct), true, declared);
   }

   private static string RepoRoot() {
      for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
         if (File.Exists(Path.Combine(dir.FullName, "doc", "sqlscript", "mssql", "tables", "130-image.sql"))) return dir.FullName;
      throw new InvalidOperationException("Repository root with doc/sqlscript was not found.");
   }

   private static async Task ExecuteBatchesAsync(SqlConnection connection, string script, CancellationToken ct) {
      foreach (var batch in Regex.Split(script, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)) {
         if (string.IsNullOrWhiteSpace(batch)) continue;
         await using var command = new SqlCommand(batch, connection);
         await command.ExecuteNonQueryAsync(ct);
      }
   }

   public ImageStorageDbContext NewDb() {
      var options = new DbContextOptionsBuilder<ImageStorageDbContext>();
      if (_mySql) options.UseEmProvider(DatabaseProvider.MySql, Objects.ConnectionString);
      else options.UseSqlServer(Objects.ConnectionString);
      var db = new ImageStorageDbContext(options.Options);
      lock (_contexts) _contexts.Add(db);
      return db;
   }

   public ImageStore NewStore() => new(NewDb(), Runtime, Objects.NewStore());

   /// <summary>Runs the variant queue until nothing is waiting; returns what each run did.</summary>
   public async Task<List<ImageVariantRun>> RunWorkerAsync(CancellationToken ct) {
      var runs = new List<ImageVariantRun>();
      var skip = new HashSet<string>(StringComparer.Ordinal);
      while (runs.Count < 100) {
         var run = await ImageVariantQueue.RunNextAsync(NewDb(), Runtime, Objects.NewStore(), skip, NullLogger.Instance, ct);
         if (run is ImageVariantRun.Idle or ImageVariantRun.Unavailable) break;
         runs.Add(run);
      }
      return runs;
   }

   /// <summary>A picture whose left half is red and right half blue.</summary>
   public static MemoryStream Picture(MagickFormat format = MagickFormat.Tiff, uint width = 200, uint height = 100) {
      using var image = new MagickImage(MagickColors.Red, width, height);
      using var right = new MagickImage(MagickColors.Blue, width / 2, height);
      image.Composite(right, (int)(width / 2), 0, CompositeOperator.Over);
      var stream = new MemoryStream();
      image.Write(stream, format);
      stream.Position = 0;
      return stream;
   }

   public async Task<ImageInfo> UploadAsync(CancellationToken ct, string name = "sunset.tif", string owner = "Sample App", string? profile = null,
      string[]? tags = null, string? folderId = null) {
      await using var content = Picture();
      return await NewStore().CreateAsync(new ImageUploadRequest { FileName = name, Owner = owner, Profile = profile, Tags = tags, FolderId = folderId }, content, ct);
   }

   /// <summary>Keys the bucket still holds for an image, deleted ones excluded.</summary>
   public async Task<string[]> ObjectKeysAsync(string imageId, CancellationToken ct) =>
      (await Objects.NewStore().ListAsync(Runtime.Bucket, imageId + "/", ct: ct)).Objects.Select(x => x.Key).Order(StringComparer.Ordinal).ToArray();

   /// <summary>Answer of the public endpoint for one request.</summary>
   public sealed record Response(int Status, IHeaderDictionary Headers, byte[] Body)
   {
      public string Text => System.Text.Encoding.UTF8.GetString(Body);
      public string Header(string name) => Headers[name].ToString();
   }

   public async Task<Response> RequestAsync(string target, CancellationToken ct, string method = "GET", params (string Name, string Value)[] headers) {
      var registry = new FeatureServiceRegistry();
      registry.Add("ObjectStorage", new FeatureServiceSwitch("ObjectStorage", () => Task.FromResult(ServiceEnabled), _ => Task.CompletedTask));
      var services = new ServiceCollection();
      services.AddLogging();
      services.AddSingleton(registry);
      services.AddSingleton(Runtime);
      services.AddSingleton(NewDb());
      services.AddSingleton<IObjectStore>(Objects.NewStore());
      services.AddSingleton<IEmImageStoreSkin, DefaultImageStoreSkin>();
      await using var provider = services.BuildServiceProvider();

      var query = target.IndexOf('?');
      var ctx = new DefaultHttpContext { RequestServices = provider, RequestAborted = ct };
      ctx.Request.Method = method;
      ctx.Request.Scheme = "https";
      ctx.Request.Host = new HostString("files.example.test");
      ctx.Request.Path = query < 0 ? target : target[..query];
      ctx.Request.QueryString = query < 0 ? QueryString.Empty : new QueryString(target[query..]);
      foreach (var (name, value) in headers) ctx.Request.Headers[name] = value;
      var body = new MemoryStream();
      ctx.Response.Body = body;
      await ImageStorageEndpoint.HandleAsync(ctx);
      return new Response(ctx.Response.StatusCode, ctx.Response.Headers, body.ToArray());
   }

   public async ValueTask DisposeAsync() {
      foreach (var db in _contexts) await db.DisposeAsync();
      await Objects.DisposeAsync();
   }
}
