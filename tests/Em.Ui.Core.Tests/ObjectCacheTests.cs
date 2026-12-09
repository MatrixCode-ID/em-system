using System.IO;
using System.Text;
using Em.Ui.Core.Shared;

namespace Em.Ui.Core.Tests;

public sealed class ObjectCacheTests : IDisposable
{
   private readonly string _root = Path.Combine(Path.GetTempPath(), "em-object-cache-tests", Guid.NewGuid().ToString("N"));

   public void Dispose() {
      if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
   }

   private static Func<CancellationToken, Task<Stream>> Source(string text, Action? onCall = null) => _ => {
      onCall?.Invoke();
      return Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(text)));
   };

   private static async Task<string> ReadAsync(Stream stream) {
      await using (stream) {
         using var reader = new StreamReader(stream);
         return await reader.ReadToEndAsync();
      }
   }

   [Fact]
   public async Task SecondLoadIsServedFromDisk() {
      var cache = new ObjectCache(_root);
      var calls = 0;
      Assert.Equal("first", await ReadAsync(await cache.OpenAsync("http://server", "01JABCDEF", Source("first", () => calls++))));
      Assert.Equal("first", await ReadAsync(await cache.OpenAsync("http://server", "01JABCDEF", Source("second", () => calls++))));
      Assert.Equal(1, calls);
      Assert.Single(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
   }

   [Fact]
   public async Task ScopesAndKeysDoNotShareFiles() {
      var cache = new ObjectCache(_root);
      Assert.Equal("a", await ReadAsync(await cache.OpenAsync("http://one:5132", "key", Source("a"))));
      Assert.Equal("b", await ReadAsync(await cache.OpenAsync("http://two:5132", "key", Source("b"))));
      Assert.Equal("c", await ReadAsync(await cache.OpenAsync("http://one:5132", "guid/EM:1", Source("c"))));
      Assert.Equal(3, Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Length);
   }

   [Fact]
   public async Task FailedDownloadLeavesNothingBehind() {
      var cache = new ObjectCache(_root);
      await Assert.ThrowsAsync<InvalidOperationException>(() =>
         cache.OpenAsync("http://server", "broken", _ => Task.FromException<Stream>(new InvalidOperationException("server down"))));
      Assert.Equal(0, cache.SizeBytes());
      Assert.Equal("ok", await ReadAsync(await cache.OpenAsync("http://server", "broken", Source("ok"))));
   }

   [Fact]
   public async Task LeastRecentlyUsedFileIsRemovedOverTheLimit() {
      var cache = new ObjectCache(_root, limitBytes: 10);
      await ReadAsync(await cache.OpenAsync("s", "old", Source("12345")));
      await ReadAsync(await cache.OpenAsync("s", "kept", Source("12345")));
      foreach (var file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
         File.SetLastAccessTimeUtc(file, DateTime.UtcNow.AddHours(-1));
      await ReadAsync(await cache.OpenAsync("s", "kept", Source("unused")));
      await ReadAsync(await cache.OpenAsync("s", "new", Source("12345")));

      Assert.Equal(10, cache.SizeBytes());
      var calls = 0;
      Assert.Equal("12345", await ReadAsync(await cache.OpenAsync("s", "kept", Source("x", () => calls++))));
      Assert.Equal("again", await ReadAsync(await cache.OpenAsync("s", "old", Source("again", () => calls++))));
      Assert.Equal(1, calls);
   }

   [Fact]
   public async Task ContentLargerThanTheLimitIsReturnedButNotKept() {
      var cache = new ObjectCache(_root, limitBytes: 4);
      Assert.Equal("too large", await ReadAsync(await cache.OpenAsync("s", "big", Source("too large"))));
      Assert.Empty(Directory.GetFiles(_root, "*", SearchOption.AllDirectories));
   }

   [Fact]
   public async Task ClearRemovesEveryFile() {
      var cache = new ObjectCache(_root);
      await ReadAsync(await cache.OpenAsync("s", "a", Source("abc")));
      cache.Clear();
      Assert.Equal(0, cache.SizeBytes());
   }

   [Fact]
   public void SameFolderGivesSameInstance() =>
      Assert.Same(ObjectCache.At(_root), ObjectCache.At(_root + Path.DirectorySeparatorChar));

   [Theory]
   [InlineData("https://obm.example.com:5132", "https___obm.example.com_5132")]
   [InlineData("  ..  ", "_")]
   [InlineData("Osha.Obm", "Osha.Obm")]
   public void FolderSegmentIsAValidFolderName(string value, string expected) =>
      Assert.Equal(expected, ObjectCache.FolderSegment(value));

   [Fact]
   public void RootMustBeAbsolute() =>
      Assert.Throws<ArgumentException>(() => new ObjectCache("relative\\folder"));
}
