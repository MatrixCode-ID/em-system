# Object cache (WPF)

`ObjectCache` keeps downloaded content on the user's disk, so content that has already been loaded once is not
downloaded from the server again. It is meant for content whose id never points at different bytes later: an
object storage ULID, or a content id together with a pinned version.

The cache lives in `Em.Ui.Wpf.Core` (`Em.Ui.Wpf.Shared.ObjectCache`). MAUI has no counterpart yet.

## Where files are kept

```
%LOCALAPPDATA%\<app_id>\.cache\<server>\<sha256 of key>
```

- `<app_id>` is the host's `EmAppId`; hosts without one use `ApplicationName`.
- `<server>` is the active connection's host with characters that are not allowed in a file name replaced by `_`,
  so two servers never share a file for the same key.
- The file name is the SHA-256 of the key, so any key text (slashes, colons, long ids) is safe.
- Files are stored **as they are, unencrypted**. Anyone who can read the user's local data folder can read them.

## Size limit

The whole `.cache` folder of an application is limited to 1 GiB (`ObjectCache.DefaultLimitBytes`). After a file is
stored, the files used least recently are removed until the total is within the limit. A file read from the cache
counts as used. A download larger than the limit is handed to the caller but not kept. Half-written files left by a
crash are removed after one day.

## Using it from a module

Wrap the existing download call. The key must identify immutable content:

```csharp
await using var stream = await App.OpenCachedAsync(objectId,
   _ => service.GetMeta_Xxx_Download(id), ct);
```

For content addressed by a content id and a version, build the key from both, e.g. `$"{contentId:N}/{version}"`.
Never cache content loaded by a "latest version" or a document key whose content can change; the cache never asks
the server whether its copy is still current.

- Without an active connection, or with an empty key, `OpenCachedAsync` downloads without caching.
- When the cache folder cannot be read or written, the content is downloaded without caching; loading never fails
  because of the cache.
- A failed or cancelled download leaves no file behind.
- A cache hit does not call the server, so the server does not check the caller's claims again for that load.
  Keep any metadata call (file name, MIME type) that already guards the screen.

## API

| Member | What it does |
| --- | --- |
| `EmApp.OpenCachedAsync(key, download, ct)` | Opens content for the active server through the application's cache. |
| `ObjectCache.For(app)` | The cache shared by every caller of one application. |
| `new ObjectCache(root, limitBytes)` | A cache in another folder, e.g. for tests. |
| `OpenAsync(scope, key, download, ct)` | Opens content of one scope, downloading it once on a miss. |
| `SizeBytes()` | Total size of the cached files. |
| `Clear()` | Removes every cached file. |

Concurrent loads of the same key may both download; the first stored copy wins and both callers get identical
bytes. The cache assumes one process per user writes to it at a time, which the launcher's single-instance check
already ensures for desktop hosts.

## Maintainer notes

Console tests: `tests/Em.Ui.Wpf.Core.Tests/ObjectCacheTests.cs`.
