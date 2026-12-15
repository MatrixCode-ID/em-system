using Em.Ui.Core.Release.Format;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Em.Ui.Wpf.Core.Release;

/// <summary>Content-based, incremental product launcher builds.</summary>
public static class LauncherBuild {

   /// <summary>Reads a remote manifest's launcher metadata, if any.</summary>
   public static ReleaseLauncherMetadata? Remote(byte[]? bytes) => bytes is null ? null : ReleaseManifestSerializer.Deserialize(bytes).Launcher;

   /// <summary>
   /// Chooses a launcher version from the target's recorded version and input hash. It belongs to the launcher alone:
   /// it changes only with the launcher inputs, never with the application version or its release note.
   /// </summary>
   public static string SelectVersion(ReleaseLauncher settings, string hash, ReleaseLauncherMetadata? remote) {
      if (!Regex.IsMatch(settings.BaseVersion, @"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$")) throw new InvalidDataException("Launcher version must be MAJOR.MINOR.PATCH.");
      if (settings.Channel is not ("prealpha" or "alpha" or "beta" or "rc" or "release")) throw new InvalidDataException("Invalid launcher version channel.");
      if (remote?.InputHash == hash) return remote.Version;
      if (settings.Channel == "release") {
         if (remote?.Version == settings.BaseVersion ||
             (Version.TryParse(remote?.Version, out var previous) && Version.TryParse(settings.BaseVersion, out var requested) && requested <= previous))
            throw new InvalidDataException("This launcher release version has already been used or precedes the published release. Increase MAJOR.MINOR.PATCH.");
         return settings.BaseVersion;
      }
      var prefix = settings.BaseVersion + "-" + settings.Channel + ".";
      var next = remote is not null && remote.Version.StartsWith(prefix, StringComparison.Ordinal) &&
         int.TryParse(remote.Version[prefix.Length..], out var n) ? checked(n + 1) : 1;
      return prefix + next;
   }

   /// <summary>Hashes source bytes and product inputs; timestamps and git commits are excluded.</summary>
   public static string InputHash(string source, ReleaseProfile profile, string defaultSource) {
      using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
      void Add(string name, byte[] bytes) {
         var key = Encoding.UTF8.GetBytes(name); hash.AppendData(BitConverter.GetBytes(key.Length)); hash.AppendData(key);
         hash.AppendData(BitConverter.GetBytes(bytes.LongLength)); hash.AppendData(bytes);
      }
      var paths = Directory.EnumerateFiles(Path.Combine(source, "src"), "*", SearchOption.AllDirectories)
         .Concat(new[] { "build.rs", "Cargo.toml", "Cargo.lock", "launcher.manifest", "build-dist.ps1", "rust-toolchain.toml", ".cargo/config.toml" }.Select(p => Path.Combine(source, p)))
         .OrderBy(p => Path.GetRelativePath(source, p).Replace('\\', '/'), StringComparer.Ordinal);
      foreach (var path in paths) Add(Path.GetRelativePath(source, path).Replace('\\', '/'), File.ReadAllBytes(path));
      Add("product", ProductInputs(profile, defaultSource));
      return Convert.ToHexStringLower(hash.GetHashAndReset());
   }

   private static byte[] ProductInputs(ReleaseProfile profile, string defaultSource) => JsonSerializer.SerializeToUtf8Bytes(new {
      // Only what is embedded in the launcher: the application version must not make it look changed.
      profile.Product.AppId, profile.Product.AppName, profile.Product.Publisher, profile.Product.AppExe, profile.Product.IconBase64, profile.Product.LogoBase64,
      profile.Launcher.FileName, profile.Launcher.BaseVersion, profile.Launcher.Channel,
      profile.Launcher.UpdateBehavior, defaultSource, PublicKey = ReleasePemKey.Public(profile.PrivateKeyPem)
   });
   private static string ProductHash(ReleaseProfile profile, string defaultSource) => Convert.ToHexStringLower(SHA256.HashData(ProductInputs(profile, defaultSource)));

   /// <summary>Gets the default product-specific output folder.</summary>
   public static string DefaultOutput(string appId) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Em", "ReleaseManager", "Launchers", appId);

   /// <summary>Explains why Prepare cannot obtain a launcher without attempting a build.</summary>
   public static string? BlockedReason(string source, string output, ReleaseProfile profile, string? defaultSource = null) {
      if (profile.PrivateKeyPem.Length == 0) return "Create or import the product signing PEM in Settings.";
      try { profile.Product.Validate(); ValidateSettings(profile.Launcher, profile.Product.AppExe); }
      catch (Exception ex) { return ex.Message; }
      var exe = Path.Combine(output, profile.Launcher.FileName);
      if (!File.Exists(Path.Combine(source, "Cargo.toml")))
         return CacheMatches(exe, profile.Launcher.InputHash, ProductHash(profile, defaultSource ?? ReleaseTarget.ReleaseAddress(profile.CdnAddress, profile.ReleaseFolder) ?? "")) ? null : "Choose the local launcher source folder in Settings; this product needs a launcher build.";
      try {
         var hash = InputHash(source, profile, defaultSource ?? ReleaseTarget.ReleaseAddress(profile.CdnAddress, profile.ReleaseFolder) ?? "");
         if (CacheMatches(exe, hash)) return null;
         var cargo = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Any(p => File.Exists(Path.Combine(p, "cargo.exe"))) ||
            File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo", "bin", "cargo.exe"));
         if (!cargo) return "Launcher inputs changed; install Rust (cargo) before Prepare.";
         var vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
         if (!File.Exists(vswhere)) return "Launcher inputs changed; install Visual Studio x64 C++ tools before Prepare.";
         using var probe = Process.Start(new ProcessStartInfo(vswhere, "-latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath") {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true });
         if (string.IsNullOrWhiteSpace(probe?.StandardOutput.ReadToEnd())) return "Launcher inputs changed; install Visual Studio x64 C++ tools before Prepare.";
      }
      catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception) { return ex.Message; }
      return null;
   }

   private static bool CacheMatches(string exe, string hash, string? productHash = null) =>
      ReadStamp(exe) is { } stamp && stamp.InputHash == hash && (productHash is null || stamp.ProductHash == productHash) && IsUnchanged(exe, stamp);

   private static BuildStamp? ReadStamp(string exe) {
      try { return File.Exists(exe) ? JsonSerializer.Deserialize<BuildStamp>(File.ReadAllText(Path.ChangeExtension(exe, ".build.json"))) : null; }
      catch (Exception ex) when (ex is IOException or JsonException) { return null; }
   }

   private static bool IsUnchanged(string exe, BuildStamp stamp) => stamp.ExeHash == Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(exe)));

   /// <summary>Validates product launcher filename and update behavior.</summary>
   public static void ValidateSettings(ReleaseLauncher settings, string? applicationExe = null) {
      if (ReleaseManifestSerializer.CheckPath(settings.FileName) is not null || settings.FileName.Contains('/') ||
          settings.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !settings.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
         throw new InvalidDataException("Launcher name must be a single .exe filename.");
      if (string.Equals(settings.FileName, applicationExe, StringComparison.OrdinalIgnoreCase))
         throw new InvalidDataException("Launcher executable and application executable must have different names.");
      if (settings.UpdateBehavior is not ("automatic" or "ask")) throw new InvalidDataException("Update behavior must be automatic or ask.");
   }

   /// <summary>Builds only if necessary, writes a marker and copies the launcher into the publish output.</summary>
   public static async Task PrepareAsync(string source, string output, ReleaseProfile profile, string defaultSource,
      ReleaseLauncherMetadata? remote, IProgress<string> log, CancellationToken token) {
      await BuildAsync(source, output, profile, defaultSource, remote, log, token, force: false);
      File.Copy(Path.Combine(output, profile.Launcher.FileName), Path.Combine(profile.PublishFolder, profile.Launcher.FileName), true);
   }

   /// <summary>The launcher source folder of this PC, or the one carried by the profile when this PC has none.</summary>
   public static string SourceFolder(string? machineFolder, ReleaseProfile? profile) =>
      string.IsNullOrWhiteSpace(machineFolder) ? profile?.Launcher.SourceFolder ?? "" : machineFolder;

   /// <summary>
   /// Copies the last built launcher into the publish output without building, keeping its version. Returns why it
   /// cannot be used, or <c>null</c> when it was copied. A launcher of another product, signing key or release
   /// address is refused, because clients installed with it could never update.
   /// </summary>
   public static string? Reuse(string output, ReleaseProfile profile, string defaultSource) {
      var exe = Path.Combine(output, profile.Launcher.FileName);
      if (ReadStamp(exe) is not { } stamp) return $"No built launcher was found in {output}.";
      if (!IsUnchanged(exe, stamp)) return $"{exe} changed after it was built.";
      if (stamp.IdentityHash is null) return $"{exe} was built by an earlier Release Manager that did not record its identity.";
      if (stamp.IdentityHash != IdentityHash(profile, defaultSource)) return $"{exe} was built for another product identity, signing key or release address.";
      File.Copy(exe, Path.Combine(profile.PublishFolder, profile.Launcher.FileName), true);
      profile.Launcher.InputHash = stamp.InputHash; profile.Launcher.Version = stamp.Version; profile.Launcher.Reused = true;
      return null;
   }

   /// <summary>Why the publish output cannot be released for lack of a launcher, or <c>null</c> when it holds one.</summary>
   public static string? MissingReason(ReleaseProfile profile, LocalSnapshot local) =>
      profile.Launcher.InputHash.Length > 0 && local.Files.Any(f => string.Equals(f.Path, profile.Launcher.FileName, StringComparison.OrdinalIgnoreCase)) ? null
         : $"The publish folder has no launcher ({profile.Launcher.FileName}), so this release cannot be pushed. Turn on Build launcher and Prepare again, or run Build launcher from the profile menu.";

   /// <summary>Stops Sync when the launcher is missing or the one at the target makes the prepared version invalid.</summary>
   public static void RequireForSync(ReleaseProfile profile, LocalSnapshot local, ReleaseLauncherMetadata? remote) {
      if (MissingReason(profile, local) is { } missing) throw new InvalidDataException(missing);
      if (remote is null) return;
      if (!profile.Launcher.Reused) {
         if (SelectVersion(profile.Launcher, profile.Launcher.InputHash, remote) != profile.Launcher.Version)
            throw new ReleaseConflictException("The target launcher version changed. Prepare again before Sync.");
         return;
      }
      if (remote.InputHash == profile.Launcher.InputHash) return;
      if (!Publish.ContainerVersion.TryParseFull(remote.Version, out var published) || !Publish.ContainerVersion.TryParseFull(profile.Launcher.Version, out var reused) ||
          published.CompareTo(reused) >= 0)
         throw new ReleaseConflictException($"The target already has launcher {remote.Version}; the reused launcher {profile.Launcher.Version} would replace it. Turn on Build launcher and Prepare again.");
   }

   private static string IdentityHash(ReleaseProfile profile, string defaultSource) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new {
      profile.Product.AppId, profile.Product.AppExe, profile.Launcher.FileName, defaultSource, PublicKey = ReleasePemKey.Public(profile.PrivateKeyPem)
   })));

   /// <summary>
   /// Builds the launcher into <paramref name="output"/> when its inputs changed, or always with
   /// <paramref name="force"/>, then records the input hash and version on the profile.
   /// </summary>
   public static async Task BuildAsync(string source, string output, ReleaseProfile profile, string defaultSource,
      ReleaseLauncherMetadata? remote, IProgress<string> log, CancellationToken token, bool force) {
      profile.Product.Validate(); ValidateSettings(profile.Launcher, profile.Product.AppExe);
      Directory.CreateDirectory(output);
      var exe = Path.Combine(output, profile.Launcher.FileName);
      var hasSource = File.Exists(Path.Combine(source, "Cargo.toml"));
      if (force && !hasSource) throw new InvalidDataException("Building the launcher needs its local source folder (Cargo.toml) in Settings.");
      var hash = hasSource ? InputHash(source, profile, defaultSource) : profile.Launcher.InputHash;
      if (hash.Length == 0) throw new InvalidDataException("A local launcher source folder is required for the first build.");
      var productHash = ProductHash(profile, defaultSource);
      var cached = CacheMatches(exe, hash, productHash) ? ReadStamp(exe) : null;
      // Without a target to count from, an unchanged launcher keeps the version it was built with.
      var version = remote is null && cached is not null ? cached.Version : SelectVersion(profile.Launcher, hash, remote);
      if (force || cached is null || cached.IdentityHash is null || cached.Version != version) {
         if (!hasSource) throw new InvalidDataException("The launcher inputs changed; select its local source folder and install Rust/MSVC.");
         var buildFolder = Path.Combine(output, ".build"); Directory.CreateDirectory(buildFolder);
         var icon = Path.Combine(buildFolder, "product.ico"); File.WriteAllBytes(icon, Convert.FromBase64String(profile.Product.IconBase64));
         var logo = Path.Combine(buildFolder, "product.png");
         if (profile.Product.LogoBase64.Length > 0) File.WriteAllBytes(logo, Convert.FromBase64String(profile.Product.LogoBase64));
         var engine = await EngineVersion(source, token);
         string Toml(string text) => JsonSerializer.Serialize(text);
         var product = new Dictionary<string, string> { ["app_name"] = profile.Product.AppName, ["publisher"] = profile.Product.Publisher,
            ["app_exe"] = profile.Product.AppExe, ["app_id"] = profile.Product.AppId, ["icon"] = icon.Replace('\\', '/'),
            ["logo"] = profile.Product.LogoBase64.Length > 0 ? logo.Replace('\\', '/') : "", ["public_key"] = ReleasePemKey.Public(profile.PrivateKeyPem),
            ["launcher_exe"] = profile.Launcher.FileName, ["launcher_version"] = version, ["engine_version"] = engine,
            ["default_source"] = defaultSource, ["update_behavior"] = profile.Launcher.UpdateBehavior };
         var productFile = Path.Combine(buildFolder, "product.toml");
         await File.WriteAllLinesAsync(productFile, product.Select(kv => kv.Key + " = " + Toml(kv.Value)), token);
         var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
         foreach (var arg in new[] { "-NoProfile", "-File", Path.Combine(source, "build-dist.ps1"), "-ProductFile", productFile,
            "-OutputDirectory", output, "-ExeName", profile.Launcher.FileName, "-TargetDirectory", Path.Combine(output, ".target", profile.Product.AppId) }) start.ArgumentList.Add(arg);
         using var process = Process.Start(start) ?? throw new IOException("Cannot start the launcher build. Install PowerShell 7, Rust and Visual Studio x64 tools.");
         var stdout = Pump(process.StandardOutput); var stderr = Pump(process.StandardError);
         try { await process.WaitForExitAsync(token); await Task.WhenAll(stdout, stderr); }
         catch (OperationCanceledException) { process.Kill(true); throw; }
         if (process.ExitCode != 0) throw new IOException("Launcher build failed. Install Rust/MSVC or fix the source. See the activity log.");
         var stamp = new BuildStamp(version, hash, engine, DateTimeOffset.UtcNow, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(exe))), productHash, IdentityHash(profile, defaultSource));
         await File.WriteAllTextAsync(Path.ChangeExtension(exe, ".build.json"), JsonSerializer.Serialize(stamp), token);
         async Task Pump(StreamReader reader) { while (await reader.ReadLineAsync(token) is { } line) log.Report(line); }
      }
      profile.Launcher.InputHash = hash; profile.Launcher.Version = version; profile.Launcher.Reused = false;
   }

   private static async Task<string> EngineVersion(string source, CancellationToken token) {
      try {
         var start = new ProcessStartInfo("git") { WorkingDirectory = source, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
         foreach (var arg in new[] { "describe", "--tags", "--always", "--dirty" }) start.ArgumentList.Add(arg);
         using var p = Process.Start(start)!; var result = p.StandardOutput.ReadToEndAsync(token); await p.WaitForExitAsync(token);
         return p.ExitCode == 0 ? (await result).Trim() : "unknown";
      }
      catch (System.ComponentModel.Win32Exception) { return "unknown"; }
   }
   private sealed record BuildStamp(string Version, string InputHash, string EngineVersion, DateTimeOffset BuiltAtUtc, string ExeHash, string ProductHash, string? IdentityHash = null);
}
