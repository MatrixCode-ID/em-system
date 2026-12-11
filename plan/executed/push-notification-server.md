# Plan — Push notification per user (server, MAUI, manager)

Status: **sudah dieksekusi** 11 Desember 2026 — laporan di bagian 9. Semua keputusan final (pengguna, 2026-12-11). Mockup UI
`doc/design/PushNotificationManager.figcraft` dibuat 2026-12-11 dan **disetujui pengguna pada 11 Desember 2026**
("Ya, setujui mockup"); UI asli mengikutinya 1:1 (keputusan 17).
Tambahan cakupan atas permintaan pengguna pada 11 Desember 2026: service host `IPushNotification` (di dalam proses,
tanpa claim) untuk mengirim dari kode host ke user, beberapa user, satu perangkat dan semua perangkat.
Dibuat: 2026-12-11.
Repo: `em-system` (engine). Branch kerja: `work-bench`.

Plan ini ditulis supaya bisa dieksekusi tanpa bertanya lagi. Bila muncul hal yang tidak tercakup,
ambil pilihan yang paling konsisten dengan keputusan di bagian 2 dan catat di laporan eksekusi.

---

## 1. Tujuan

Penerima push notification Firebase Cloud Messaging (FCM) di `Em.Ui.Maui.Core` sudah ada
(`builder.UsePushNotifications`, `EmApp.PushNotifications`; guide
`doc/engine/engine-push-notifications.md`). Yang belum ada adalah sisi server dan pengikatan
perangkat ke user. Plan ini membangun:

- **Penyimpanan token perangkat per user** di server, dual MSSQL + MySQL.
- **Action daftar/lepas token** yang dipanggil aplikasi MAUI secara otomatis mengikuti sesi.
- **Pengirim FCM HTTP v1** dengan FirebaseAdmin, memakai kunci service account yang disimpan
  **terenkripsi di database**, dan layanan di dalam proses `SendToUserAsync` untuk modul backend.
- **Penghapusan token** saat FCM menjawab `UNREGISTERED` (dan `SENDER_ID_MISMATCH`), plus
  pembersihan token yang tidak aktif 60 hari.
- **Push Notification Manager** di WPF (Tools): kunci + status, saklar aktif, daftar perangkat,
  kirim dari manager ke satu perangkat, satu user, atau semua perangkat.
- Sisi MAUI: daftar/lepas token otomatis, `DeleteToken` saat sesi berakhir, dan navigasi dari data
  notifikasi saat di-tap.
- **Info perangkat pada sesi login** (WPF dan MAUI) dan tab **Devices** di editor user (User
  Manager): satu baris per instalasi aplikasi milik user, menggabungkan sesi login aktif dan token
  push, dengan aksi cabut.

**Tahap awal (keputusan pengguna 2026-12-11):** plan ini adalah tahap awal push, sampai Push Notification
Manager WPF, dan mencakup registrasi perangkat dari MAUI serta tab Devices. Plan host pemakai dijalankan
sesudah plan ini selesai.

**Pemicu otomatis (mis. approval) tidak termasuk plan ini.** Engine hanya menyiapkan
infrastruktur; pemicu dan isi teks notifikasinya dibahas terpisah (bagian 8).

## 2. Keputusan final

| # | Hal | Keputusan |
| --- | --- | --- |
| 1 | Banyak perangkat | **Semua perangkat** yang terdaftar untuk user menerima notifikasi. Satu token hanya milik satu user: mendaftarkan token yang sudah tercatat untuk user lain memindahkannya ke user pendaftar. |
| 2 | Pemicu | **Ditunda.** Plan ini tidak menambah pemicu di approval atau fitur engine lain. Modul memanggil `SendToUserAsync` sendiri. |
| 3 | Isi teks notifikasi | **Pertanyaan terbuka**, dibahas bersama pemicu. Engine menerima judul/isi apa adanya dari pemanggil. |
| 4 | Kunci service account | Disimpan **terenkripsi AES-GCM di `ta_Meta`** (pola SMTP), diunggah lewat Push Notification Manager. Tidak dibaca dari berkas atau config host. Kunci tidak pernah dikirim kembali ke client. |
| 5 | Tanpa kunci / kunci tidak valid / saklar mati | API tetap berjalan; daftar/lepas token tetap diterima. **Pengiriman dilewati** dengan satu warning log saat startup dan setiap kali status berubah (bukan per pesan). Jumlah pesan yang dilewati tampil di status manager. |
| 6 | Retensi | Token yang `LastSeen`-nya lewat **60 hari** dihapus pembersihan latar harian. Nilai di option builder, default 60. |
| 7 | Manager WPF | **Kunci + status**, **saklar aktif** (tanpa restart), **daftar perangkat** (hapus satu), **kirim dari manager** ke tiga target: **satu perangkat** (baris terpilih), **satu user** (semua perangkatnya), dan **semua perangkat terdaftar** (keputusan 26). |
| 8 | Alamat perangkat | **Registration token** (sudah dipakai aplikasi dan terbukti). Peringatan usang `Message.Token`/`GetToken` disuppress hanya di satu tempat masing-masing, dengan komentar. Tabel punya kolom jenis alamat (1 = token, 2 = FID dicadangkan) agar FID bisa ditambah tanpa mengubah tabel. |
| 9 | Cara kirim | `SendToUserAsync` memasukkan ke **antrean latar di memori** (`Channel` berbatas) dan langsung kembali. Worker latar mengirim. Isi antrean hilang bila API restart; tanpa tabel outbox. |
| 10 | Kirim lewat HTTP | **Tidak ada** action HTTP kirim bebas. Hanya `SendToUserAsync` di dalam proses dan pengiriman dari manager (claim manager, keputusan 26). |
| 11 | Claim manager | `Administrative Tools:Push Notification Manager Access` (`IPushNotificationServices.ManagerClaim`), pola SMTP Manager. Daftar/lepas token **tanpa claim**: cukup sesi user nyata, dan hanya untuk dirinya sendiri. |
| 12 | Akun sistem | SYSTEM DEBUGGER dan SYSTEM ADMIN bawaan (tanpa baris user) **tidak mendaftarkan token**. MAUI melewatinya; server menolak 400 bila tetap dipanggil. Sesi Simulate Login atas user nyata mendaftar seperti login biasa. |
| 13 | Data tap | Kunci data milik engine berawalan `em.`: `em.nav` (nama navigasi), `em.arg` (parameter teks opsional), `em.user` (id user tujuan), `em.tag` (pengganti notifikasi sebelumnya). Data berisi tujuan, bukan isi rahasia. |
| 14 | Satu instance | Satu instance API per database (sama dengan fitur engine lain). |
| 15 | MySQL | Skrip dual wajib ditulis. Uji jalan di SQL Server; MySQL hanya dites bila pengguna memintanya. |
| 16 | Commit | **Per langkah** di `work-bench`, setelah build langkah itu lulus. Tanpa push. |
| 17 | UI | **Diubah pengguna 2026-12-11: mockup dulu.** UI asli (Push Notification Manager dan tab Devices) diimplementasikan 1:1 dari mockup yang disetujui di `doc/design/PushNotificationManager.figcraft` (page `10 Push Notification Manager` dan `20 User Editor · Devices`, Light/Dark). Ukuran bawaan Material Design engine, tanpa skala densitas. Uji visual/GUI tidak dijalankan. Menggantikan keputusan awal "langsung UI asli tanpa mockup". |
| 18 | Tab Devices | Tab baru **Devices** di editor user (sesudah Activity, hanya untuk user tersimpan) berisi **sesi login aktif dan perangkat push** user itu, **digabung per instalasi**: satu baris = satu HP/PC (keputusan pengguna 2026-12-11). |
| 19 | Info sesi | Setiap sesi login mencatat info klien di `ta_UserSession.json_object` (tanpa ubah tabel): id instalasi, platform, OS, nama perangkat/mesin, app id, versi aplikasi, **alamat IP** yang dilihat server, waktu terakhir. Diperbarui saat sesi dibuat dan setiap rotasi refresh token. |
| 20 | Hak tab | **`User Manager Access`** cukup untuk melihat dan memakai tab; tidak perlu claim Push Notification Manager. |
| 21 | Aksi tab | **Lihat + hapus.** Hapus satu baris = **cabut semua sesi aktif instalasi itu** (perangkat harus login ulang) **dan hapus token push instalasi yang sama**, dengan konfirmasi dan audit. |
| 22 | Daftar di manager | Daftar semua perangkat di Push Notification Manager **tetap ada**; tab Devices adalah tampilan per user. |
| 23 | Id instalasi | Satu id instalasi per instalasi aplikasi (ULID), dibuat klien sekali dan dipakai bersama oleh info sesi dan registrasi push, sehingga keduanya bisa digabung. |
| 24 | Tanpa fitur push | Bila host tidak memanggil `AddPushNotifications()`, tab Devices tetap ada dan hanya menampilkan sesi. |
| 25 | Plan | Info sesi dan tab Devices masuk plan ini (bukan plan terpisah). |
| 26 | Kirim dari manager | Tambahan pengguna 2026-12-11. Target **satu perangkat**, **satu user**, atau **semua perangkat terdaftar**, semuanya dengan **claim manager yang sama** (tanpa claim broadcast terpisah). Satu perangkat/satu user: sinkron, melewati antrean, hasil per perangkat. **Semua perangkat**: dialog konfirmasi menyebut jumlah perangkat, lalu masuk **antrean latar**; manager langsung menerima jumlah yang diantrekan, hasilnya (terkirim, token dihapus, gagal) tampil di kartu Status dan audit. Isi pesan **Title + Body saja**; pilihan navigasi tap ditambahkan saat notifikasi untuk host diimplementasikan. |
| 27 | Tab Queue | Tambahan pengguna 2026-12-11. Kartu kanan manager menjadi tab **Devices \| Queue**. Queue menampilkan isi antrean dibanding kapasitas, pekerjaan yang sedang dikirim (mis. broadcast 212 dari 412), status worker, lalu daftar pesan: yang masih antre/sedang dikirim (dari memori) di atas, disusul riwayat tersimpan. Memilih satu pesan menampilkan detail dan hasil per perangkat. |
| 28 | Riwayat sukses/gagal | Keputusan pengguna 2026-12-11: **disimpan di tabel** `ta_PushMessage` + `ta_PushMessageDevice`, **retensi 30 hari** (`HistoryDays`, default 30) lewat pembersihan harian. Ditulis worker **setelah** pesan selesai diproses, jadi bukan outbox: pesan yang masih antre tetap hilang saat restart (keputusan 9 tetap berlaku). |
| 29 | Clear history | Keputusan pengguna 2026-12-11: riwayat **bisa dikosongkan dari manager** (claim manager), dengan dialog konfirmasi yang menyebut jumlah pesan. Menghapus seluruh riwayat tersimpan beserta hasil per perangkat; antrean dan pesan yang sedang dikirim tidak terpengaruh. Clear dicatat di audit (akun, jumlah). |
| 30 | Isi riwayat | Keputusan pengguna 2026-12-11: **judul dan body disimpan** di riwayat, sehingga detail pesan menampilkan isi lengkap. Riwayat hanya bisa dibaca pemegang claim manager; retensi 30 hari dan Clear history berlaku untuk keduanya. Data notifikasi (`Data`) tidak disimpan, kecuali tujuan tap (`em.nav`/`em.arg`). Sumber pesan dari parameter opsional `PushNotification.Source` (nama modul, untuk tampilan); pesan dari manager bersumber `Manager · <akun>`. |

## 3. Aturan eksekusi

- Periksa branch aktif sebelum commit; bila bukan `work-bench`, jangan commit dan laporkan.
- Commit baseline dulu bila ada perubahan lokal yang bukan milik pekerjaan ini (jangan dicampur).
- Urutan: tulis kode langkah A–G lebih dulu (per langkah cukup build bila murah), baru langkah H
  (tes, review, perbaikan). Jangan menyelipkan tes/analisa di antara langkah kode.
- Setiap langkah meninggalkan solution dalam keadaan bisa di-build.
- Build dan tes lewat RunBay (app `em-system`) dengan output verbose. Harness sementara di
  `..\.artefacts\em-system\scripts\push-notification-smoke\`, tidak di repo.
- Komentar, XML doc, teks UI, pesan error dan guide berbahasa Inggris. Member public/protected
  wajib ber-XML doc (CS1591 error). Repo publik: tanpa nama produk, server, database atau project
  Firebase privat. Kunci service account apa pun tidak boleh masuk repo, log, atau laporan.
- Skema dual; SQL yang tidak bisa dihasilkan EF Core lewat `IEmSqlDialect`.
- Setelan `ta_Meta` punya default di kode; startup tidak boleh gagal karena key belum ada.

## 4. Rancangan

### 4.1 Skema (`doc/sqlscript/{mssql,mysql}/tables/140-push.sql`, `views/vi_PushDevice.sql`)

Tabel `ta_PushDevice` (satu baris per instalasi aplikasi yang sedang terikat ke satu user):

| Kolom | Tipe | Keterangan |
| --- | --- | --- |
| `cPushDeviceId` | `char(26)` PK | ULID dari aplikasi. |
| `cUserId` | `char(26)` NOT NULL | FK ke `ta_User`. Tanpa cascade (user hanya soft delete). |
| `cPushDeviceInstallId` | `char(26)` NOT NULL | Id instalasi yang dibuat aplikasi dan disimpan di perangkat. Unik. |
| `cPushDeviceAddressKind` | `int` NOT NULL | 1 = registration token; 2 = FID (dicadangkan). |
| `cPushDeviceAddress` | `varchar(4096)` NOT NULL | Token apa adanya. |
| `cPushDeviceAddressHash` | `char(64)` NOT NULL | SHA-256 hex huruf kecil dari alamat. Unik (index portabel; token terlalu panjang untuk index MySQL utf8mb4). |
| `cPushDevicePlatform` | `varchar(20)` NOT NULL | `android` (nilai lain dicadangkan). |
| `cPushDeviceAppId` | `varchar(100)` NOT NULL | App id host (`EmAppId`), kosong bila tidak ada. |
| `cPushDeviceName` | `varchar(255)` NOT NULL | Model perangkat untuk tampilan manager; boleh kosong. |
| `cPushDeviceLastSeen` | `datetime` NOT NULL | Waktu daftar/perbarui terakhir. |
| `datestamp`, `ustamp` | `datetime` NOT NULL | Standar Dahlia. |

Index: unik `cPushDeviceInstallId`, unik `cPushDeviceAddressHash`, lookup `cUserId`, lookup
`cPushDeviceLastSeen` (untuk retensi).

View `vi_PushDevice`: semua kolom kecuali `cPushDeviceAddress`, plus `cvPushDeviceAddressTail`
(8 karakter terakhir alamat) dan `cvUserAccount`/`cvUserName` dari user. Manager membaca view ini,
sehingga token utuh tidak pernah dikirim ke client.

Skrip idempoten, header sesuai pola `050-smtp.sql`, jalankan setelah `010-core.sql`. Tanpa seed.

**Riwayat (keputusan 28–30)**, di berkas `140-push.sql` yang sama:

`ta_PushMessage` (satu baris per pesan yang selesai diproses):

| Kolom | Tipe | Keterangan |
| --- | --- | --- |
| `cPushMessageId` | `char(26)` PK | ULID. |
| `cPushMessageSource` | `varchar(100)` NOT NULL | Nama modul pemanggil, atau `Manager · <akun>`. Boleh kosong. |
| `cPushMessageTargetKind` | `int` NOT NULL | 1 = perangkat, 2 = user, 3 = semua perangkat. |
| `cPushMessageTarget` | `varchar(255)` NOT NULL | Teks target untuk tampilan (akun, nama perangkat, atau "All devices"). |
| `cUserId` | `char(26)` NULL | User tujuan bila target user/perangkat. FK ke `ta_User` tanpa cascade. |
| `cPushMessageTitle` | `nvarchar(255)` NOT NULL | Judul. |
| `cPushMessageBody` | `nvarchar(max)` (MySQL `text`) NOT NULL | Body apa adanya (keputusan 30). |
| `cPushMessageNavigation` | `varchar(255)` NULL | `em.nav` dan `em.arg` untuk "Tap opens". |
| `cPushMessageState` | `int` NOT NULL | 1 = sent, 2 = partly sent, 3 = failed, 4 = skipped, 5 = sending (broadcast berjalan). |
| `cPushMessageDeviceCount`, `cPushMessageSentCount`, `cPushMessageRemovedCount`, `cPushMessageFailedCount` | `int` NOT NULL | Ringkasan hasil. |
| `cPushMessageQueuedAt`, `cPushMessageFinishedAt` | `datetime` | Masuk antrean; selesai (NULL selama sending). |
| `datestamp`, `ustamp` | `datetime` NOT NULL | Standar Dahlia. |

`ta_PushMessageDevice` (hasil per perangkat): `cPushMessageDeviceId` `char(26)` PK, `cPushMessageId` FK
**cascade delete**, `cPushDeviceId` `char(26)` NULL tanpa FK (baris perangkat bisa sudah dihapus),
`cPushMessageDeviceName` `varchar(255)`, `cPushMessageDeviceTokenTail` `char(8)`, `cPushMessageDeviceResult`
`int` (1 = sent, 2 = token removed, 3 = failed), `cPushMessageDeviceError` `varchar(100)` NULL (kode FCM),
`cPushMessageDeviceAttempts` `int`, `datestamp`, `ustamp`.

Index: `ta_PushMessage` pada `cPushMessageQueuedAt` (urutan, retensi) dan `cUserId`; `ta_PushMessageDevice`
pada `cPushMessageId`.

### 4.2 Setelan dan kunci (`ta_Meta`)

| Key | Isi | Default bila tidak ada |
| --- | --- | --- |
| `Em.Push.Settings` | JSON: `revision` (long), `credential` (amplop AES-GCM base64 dari JSON service account), `projectId`, `clientEmail`, `privateKeyId`, `updatedBy`, `updatedAt`. | Tidak dikonfigurasi, revision 0. |
| `Em.Push.Key` | Kunci AES 32 byte base64, dibuat saat kunci pertama disimpan. | Dibuat saat dibutuhkan. |
| `Em.Push.ServiceEnabled` | Saklar layanan (`AddMetaSwitch`). | `true`. |

- Amplop enkripsi memakai helper yang sama bentuknya dengan `SmtpSecrets` (versi, nonce, tag,
  ciphertext). Bila memungkinkan, angkat helper itu menjadi helper bersama internal alih-alih
  menyalin; jangan mengubah format amplop SMTP yang sudah tersimpan.
- Simpan/hapus kunci memakai `revision` (pemeriksaan optimistic dalam transaksi, kunci baris lewat
  `LockRows`), menolak stale save dengan 409.
- Validasi saat simpan: JSON terbaca, `type` = `service_account`, `project_id`, `client_email`,
  `private_key` ada; kredensial dibuat dan **access token Google diminta sekali** untuk
  membuktikan kunci aktif. Gagal → 400 dengan pesan yang menyebut masalahnya, tanpa menyimpan.

### 4.3 Kontrak (`src/shared/Em.Libs`)

`IPushNotificationServices : IServices`, modul `core.push`:

| Action | Hak | Isi |
| --- | --- | --- |
| `PostMeta_PushDeviceRegister(PushDeviceRegistration)` | sesi user nyata | `InstallId`, `AddressKind`, `Address`, `Platform`, `AppId`, `DeviceName`. Upsert untuk user pemanggil. |
| `PostMeta_PushDeviceUnregister(PushDeviceUnregistration)` | sesi user nyata | `InstallId`, `Address`. Hapus hanya baris milik pemanggil; bukan miliknya → tidak melakukan apa-apa (bukan error). |
| `GetMeta_PushStatus()` | manager | `PushStatusInfo`: configured, `ServiceEnabled`, `projectId`, `clientEmail`, `privateKeyId`, revision, updatedBy/At, hitungan sejak startup (enqueued, sent, failed, skipped, dropped), error terakhir. |
| `PostGetMeta_PushCredentialSave(PushCredentialUpload)` | manager | `Json` (isi berkas), `ExpectedRevision` → `PushStatusInfo`. |
| `PostGetMeta_PushCredentialDelete(long expectedRevision)` | manager | → `PushStatusInfo`. |
| `GetMeta_PushDevices(string? search, int page, int pageSize)` | manager | Paging dari `vi_PushDevice`, cari akun/nama/perangkat. Parameter sederhana (aturan GET). |
| `PostMeta_PushDeviceDelete(string pushDeviceId)` | manager | Hapus satu baris. |
| `PostGetMeta_PushManagerSend(PushManagerSendRequest)` | manager | `Target` (`Device` / `User`), `PushDeviceId` atau `UserId`, `Title`, `Body` → `PushSendReport` per perangkat (sent / unregistered-dihapus / error + kode). Sinkron, melewati antrean (keputusan 26). |
| `PostGetMeta_PushBroadcast(PushBroadcastRequest)` | manager | `Title`, `Body` → `PushBroadcastQueued` (jumlah user dan perangkat yang diantrekan, id broadcast). Masuk antrean latar; ditolak 409 bila broadcast sebelumnya masih berjalan (keputusan 26). |
| `GetMeta_PushQueue()` | manager | `PushQueueInfo`: isi antrean, kapasitas, pekerjaan berjalan (judul, perangkat terkirim/total, gagal), status worker (running / skipping: service off / skipping: no key), dan item yang masih antre/sedang dikirim (keputusan 27). |
| `GetMeta_PushHistory(DateTime? from, DateTime? to, int? state, string? search, int page, int pageSize)` | manager | Paging `ta_PushMessage`, terbaru dulu; cari di akun target, judul, sumber. Parameter sederhana (aturan GET). |
| `GetMeta_PushHistoryMessage(string pushMessageId)` | manager | Satu pesan dengan hasil per perangkat. |
| `PostGetMeta_PushHistoryClear()` | manager | Menghapus seluruh riwayat (keputusan 29) → jumlah pesan yang dihapus. Audit. |

Saklar layanan memakai kontrak `IFeatureServiceServices` yang ada: tambah
`GetMeta_PushServiceState` / `PostMeta_PushServiceState(bool)` dan `AddMetaSwitch` di
`EmApp.FeatureServices.cs`, sehingga `FeatureServiceToggle` WPF bisa dipakai apa adanya.

Model: `ta_PushDevice`, `vi_PushDevice` (pola Dahlia), `DbSet` di `ApiCoreContext`.
Konstanta kunci data: `PushDataKeys` (`Navigation = "em.nav"`, `Argument = "em.arg"`,
`User = "em.user"`, `Tag = "em.tag"`, `Title = "title"`, `Body = "body"`) dipakai server dan MAUI.

### 4.4 Backend (`src/backend/Em.Api.Core/Api/Push/`)

- `builder.AddPushNotifications(o => ...)`; `PushServerOptions`: `InactiveDeviceDays` (60),
  `QueueCapacity` (10 000), `TimeToLive` (24 jam), `RetryCount` (3), `HistoryDays` (30). Mendaftarkan service, claim,
  skema check, worker, saklar. Tanpa panggilan ini tidak ada action `core.push` (client menerima
  404 dan menganggap fitur mati).
- **Cek skema saat startup**: `ta_PushDevice` dan `vi_PushDevice` wajib ada; tidak ada → startup
  gagal dengan pesan yang menyebut skrip (pola fitur engine lain).
- **Registrasi** (satu transaksi, kunci baris pada hash dan install id): hapus baris lain dengan hash
  yang sama atau install id yang sama, lalu insert/update baris pemanggil dengan `LastSeen = now`.
  Tolak akun sistem (400), alamat kosong atau > 4096 (400), jenis alamat selain 1 (400, FID belum
  didukung).
- **`IPushNotificationSender`** (publik, di dalam proses, untuk modul):
  - `bool TrySendToUser(string userId, PushNotification notification)` dan
    `TrySendToUsers(IEnumerable<string> userIds, PushNotification notification)`: validasi lalu
    masuk antrean; `false` bila antrean penuh (dihitung `dropped`, warning log terbatas).
  - Tambahan bentuk `Task SendToUserAsync(...)` yang membungkus hal yang sama, sesuai nama di
    catatan ide; tidak menunggu FCM.
  - `PushNotification`: `Title`, `Body`, `Data` (dictionary), `Navigation`, `NavigationArgument`,
    `Tag`, `Source` (opsional, nama modul untuk riwayat, maks. 100). Validasi: judul/isi tidak kosong, kunci data tidak memakai kunci FCM yang dicadangkan
    (`from`, `message_type`, `collapse_key`, awalan `google.`/`gcm.`) atau awalan `em.`, total
    payload ≤ 4 KB. Pelanggaran → `ArgumentException` di pemanggil.
- **Transport**: `IPushTransport` internal yang membungkus FirebaseAdmin, agar tes memakai transport
  tiruan. Implementasi:
  - Satu `FirebaseApp` bernama per revisi kunci (`em-push-<revision>`), dibuat saat dibutuhkan dan
    di-dispose saat kunci berganti/dihapus. Jangan memakai `FirebaseApp.DefaultInstance`.
  - Pesan **data-only**: `title`, `body`, `em.*` dan data pemanggil; `em.user` selalu diisi id user
    tujuan. `Android.Priority = High`, `TimeToLive` dari option, `CollapseKey` = tag bila ada.
  - Kirim per user dengan `SendEachForMulticastAsync(MulticastMessage { Tokens = ... })`. Bila
    yang dipakai tetap memunculkan peringatan usang, suppress CS0618 hanya di baris itu dengan
    komentar alasan (keputusan 8).
  - Hasil per token: `Unregistered` atau `SenderIdMismatch` → hapus baris token;
    `Unavailable`/`Internal`/`QuotaExceeded` → ulang dengan backoff hingga `RetryCount`;
    lainnya → dicatat sebagai gagal tanpa menghapus.
- **Worker** `PushSendWorker` (BackgroundService) membaca `Channel`; bila saklar mati atau kunci
  belum ada, pesan dihitung `skipped`. Warning status dicatat sekali per perubahan status.
- **Broadcast** (keputusan 26): satu item antrean khusus. Worker membaca perangkat per halaman, dikelompokkan per
  user agar `em.user` tetap berisi penerima sebenarnya, lalu mengirim per user dengan jalur multicast yang sama
  (maksimal 500 token per panggilan). Penghitung broadcast terakhir (waktu, oleh siapa, diantrekan, terkirim,
  token dihapus, gagal, selesai/berjalan) disimpan di memori dan dilaporkan `GetMeta_PushStatus`. Hanya satu
  broadcast berjalan sekaligus. Pesan dari manager tidak membawa `em.nav`/`em.arg` (tap membuka aplikasi).
- **Retensi** `PushDeviceRetention`: sehari sekali (dan sekali saat startup setelah jeda singkat)
  `ExecuteDeleteAsync` baris dengan `LastSeen` < now − `InactiveDeviceDays`.
- **Riwayat** (keputusan 28–30): worker menulis satu baris `ta_PushMessage` dan hasil per perangkat setelah
  pesan selesai (sukses, sebagian, gagal, atau dilewati), satu transaksi per pesan. Broadcast menulis barisnya
  saat mulai (state sending), menambah hasil per batch 500, lalu memperbarui ringkasan saat selesai. Gagal
  menulis riwayat hanya dicatat sebagai warning; pengiriman tidak terpengaruh. Item yang masih antre dan
  pekerjaan berjalan disimpan di memori untuk `GetMeta_PushQueue`. `PushHistoryRetention` sehari sekali
  menghapus pesan dengan `cPushMessageQueuedAt` < now − `HistoryDays` (option, default 30; hasil per perangkat
  ikut terhapus lewat cascade). Clear history menghapus semua baris dalam satu transaksi.
- **Audit** (bila log server aktif): simpan/hapus kunci, ubah saklar, hapus perangkat oleh manager,
  kirim dari manager (target, jumlah perangkat), clear history (jumlah pesan). Tanpa isi kunci dan tanpa token utuh (hanya ekor 8 karakter).
- Paket: `FirebaseAdmin` (Apache-2.0) versi stabil terbaru saat eksekusi (minimal 3.7.1), di-pin di
  `Em.Api.Core.csproj`. Perbarui `THIRD-PARTY-NOTICES.md` bila berkas itu mendaftar dependensi NuGet.

### 4.5 Client bersama (`src/shared/Em.Ui.Core`)

- Proxy `PushNotificationClientService : IPushNotificationServices`, didaftarkan otomatis untuk WPF
  dan MAUI (pola `SmtpClientService`).
- **`PushRegistrationCoordinator`** platform-netral (agar bisa dites di `Em.Ui.Core.Tests`), dengan
  abstraksi kecil untuk penyimpanan lokal, token perangkat dan waktu:
  - `OnSessionStartedAsync(user)`: lewati akun sistem; bila token belum ada minta refresh token;
    bila ada, daftar ke server. Gagal tidak pernah menggagalkan login (dicatat log). Jawaban 404
    menandai fitur mati untuk koneksi ini sampai sesi berikutnya.
  - `OnTokenChangedAsync(token)`: daftar bila sesi aktif; diabaikan tanpa sesi.
  - `OnResumedAsync()`: daftar ulang bila daftar terakhir yang berhasil lebih dari 24 jam lalu
    (menjaga `LastSeen` untuk retensi 60 hari).
  - `OnSessionEndingAsync()` (sesi masih hidup): lepas token di server dengan batas waktu 5 detik,
    kegagalan diabaikan.
  - `OnSessionEndedAsync()`: hapus penanda user lokal dan minta platform menghapus token
    (`DeleteToken`).
  - Menyimpan `em.push.user` (id user yang terdaftar) dan `em.push.registered-at`. Id instalasi
    diambil dari `ClientIdentity` (4.8), bukan dibuat sendiri.

### 4.6 MAUI (`src/shared/Em.Ui.Maui.Core`)

- `PushNotificationCenter`: tambah `DeleteTokenAsync()` (Android: `FirebaseMessaging.Instance.DeleteToken()`,
  lalu hapus `em.push.token`), `InstallId`. Firebase boleh menerbitkan token baru setelahnya;
  `TokenChanged` tanpa sesi diabaikan coordinator, dan token itu didaftarkan saat login berikutnya.
- Kaitan sesi di `EmApp` (hanya bila `PushNotifications` tidak null):
  - Akhir `BeginSessionAsync` yang sukses (login, pulih sesi, Simulate Login user nyata) →
    `OnSessionStartedAsync`, tanpa menunggu (fire-and-forget yang mencatat error).
  - `EndSessionCoreAsync`: sebelum `PostMeta_SignOut` (saat `notifyServer` dan sesi hidup) →
    `OnSessionEndingAsync`; setelah sesi dibersihkan, di semua jalur termasuk sesi kedaluwarsa →
    `OnSessionEndedAsync`. Pada sesi kedaluwarsa server tidak bisa dipanggil; token lama mati oleh
    `DeleteToken` dan servernya terhapus lewat `UNREGISTERED` atau retensi.
  - `TokenChanged` dan kembali ke foreground diteruskan ke coordinator.
  - Switch User belum ada di MAUI. Catat di guide: bila ditambahkan, ia wajib lewat jalur akhir
    sesi yang sama.
- **Penjaga tampilan**: pesan yang `em.user`-nya berbeda dari `em.push.user` yang tersimpan tidak
  ditampilkan (baik foreground maupun latar). Pesan tanpa `em.user` (kirim manual lama) tetap tampil.
- **`em.tag`**: dipakai sebagai tag notifikasi Android, sehingga pesan bertag sama menggantikan yang
  lama.
- **Navigasi saat tap**: `EmApp` berlangganan `Tapped` sejak awal.
  - Tanpa `em.nav` → hanya membuka aplikasi.
  - Ada user aktif dan `em.user` cocok → `NavigateTo(em.nav, em.arg)` bila navigasi terdaftar dan
    `CanOpen`; bila tidak, diabaikan dengan log.
  - Belum ada sesi → tap disimpan; dijalankan setelah sesi berikutnya dimulai, hanya bila user-nya
    cocok; tidak cocok → dibuang.
  - `em.user` berbeda dari user aktif → diabaikan.
  - Navigasi yang menerima `em.arg` menafsirkan teks itu sendiri (seperti parameter `Kind:Name`
    di Approval Manager). Pemetaan ke layar approval tertentu termasuk pekerjaan pemicu nanti.

### 4.7 WPF (`src/shared/Em.Ui.Wpf.Core`)

Navigasi `admin.push` (**Push Notification Manager**), Tools, claim manager, ikon lonceng; satu
layar mengikuti tata letak UserManager/SMTP Manager. Tata letak, teks dan susunan mengikuti mockup
`doc/design/PushNotificationManager.figcraft` page `10 Push Notification Manager` (frame Manager,
Send to all devices, Not configured; keputusan 17):

- Toolbar: Refresh, Upload key (dialog berkas `.json`, isi dikirim sebagai body), Remove key
  (konfirmasi), `FeatureServiceToggle` push.
- Kartu **Status** (dengan tombol refresh kecil): configured/not configured, project id, client
  email, private key id, terakhir diubah oleh/kapan, hitungan sejak startup, error terakhir.
- Kartu kanan bertab **Devices | Queue** (keputusan 27), masing-masing dengan jumlahnya.
- Tab **Devices**: tabel (MatrixGrid, paging + cari): akun, nama, perangkat, platform, app id, ekor token,
  terakhir aktif, didaftarkan; menu/aksi Delete device dengan konfirmasi.
- Tab **Queue** (frame `PNM · Queue`): tiga kartu In queue (isi/kapasitas + bar), Sending now (pekerjaan
  berjalan + bar), Worker (status); bagian **History** dengan filter From/To, status, cari, tombol **Clear
  history** (dialog konfirmasi, frame `PNM · Clear history`), daftar pesan (MatrixGrid: waktu antre, sumber,
  target, judul, jumlah perangkat, status) dengan item antre/sending di atas, paging, dan panel detail pesan
  terpilih (judul, body, sumber, target, waktu antre/selesai, tujuan tap, hasil per perangkat dengan kode error).
- Bagian **Send** (keputusan 26): pilihan target **Selected device** (baris terpilih di tabel), **User** (combo
  editable mencari akun aktif; baris perangkat terpilih mengisi akunnya) dan **All devices**; Title, Body,
  Send. Satu perangkat/user menampilkan hasil per perangkat di bawahnya. All devices membuka dialog konfirmasi
  (`EmWindow`) yang menyebut jumlah perangkat (total daftar tanpa filter), lalu menampilkan jumlah yang
  diantrekan; ringkasan broadcast terakhir tampil di kartu Status. Nonaktif bila belum dikonfigurasi.
- MVVM sesuai aturan (`RegisterCommand`, `...Allowed`), busy/disabled bertema, `EmWindow` untuk
  dialog, help ToolTip pada field yang aturannya tidak jelas.

### 4.8 Info perangkat sesi dan tab Devices (keputusan 18–25)

**Identitas klien** (`Em.Ui.Core`, `ClientIdentity`):

- `InstallId`: ULID yang dibuat sekali per instalasi. WPF menyimpannya di `BaseRegKey` host
  (subkey `Client`, value `InstallId`); MAUI di preferences (`em.install`). Dipakai info sesi dan
  registrasi push.
- `Platform` (`windows`/`android`), `OsVersion`, `DeviceName` (WPF: nama mesin; MAUI: produsen +
  model + nama perangkat bila tersedia), `AppId`, `AppVersion` (`AppVersion.Display`).
- `ApiClient` mengirimnya sebagai header `X-Em-Client` (satu nilai, pasangan `key=value` yang
  di-escape) pada setiap request. Server hanya membacanya saat sesi dibuat (sign in, debug sign in)
  dan saat rotasi refresh token.

**Server** (`Em.Api.Core`):

- Parser header: nilai dipotong (mis. 255 karakter per field), karakter kontrol dibuang, id instalasi
  harus ULID valid (bila tidak, dianggap kosong). Nilai dari klien tidak dipercaya, hanya untuk tampilan.
- `UserSessionStore` dan `SystemSessionStore` menulis `json_object` sesi:
  `{"client": {"installId","platform","os","device","appId","appVersion","ip","seenAt"}}`. `ip` dari
  `RemoteIpAddress` setelah forwarded headers (proxy config engine). Saat rotasi, nilai diperbarui;
  isi `json_object` lain (bila ada) dipertahankan.
- Sesi lama tanpa info tampil sebagai "Unknown device" dengan id instalasi kosong (satu baris per sesi).

**Kontrak** (`ICredentialServices`, claim `User Manager Access`, pola `IRobotServices.RobotClaim`):

- `GetMeta_UserDevices(string cUserId)` → `UserDeviceInfo[]`, satu per id instalasi: nama perangkat,
  platform, OS, app id, versi, IP terakhir, terakhir aktif (maksimum `seenAt` sesi dan `LastSeen` push),
  daftar sesi aktif dan belum kedaluwarsa (id, dibuat, kedaluwarsa, terakhir rotasi; tanpa hash), dan
  info push (id baris, ekor token, terakhir aktif) bila ada. Hanya sesi `Active` yang belum lewat
  `cUserSessionExpiry`.
- `PostMeta_UserDeviceRevoke(UserDeviceRevoke)` (`UserId`, `InstallId`, atau `SessionId` untuk baris
  tanpa id instalasi): cabut semua sesi aktif instalasi itu (state Revoked seperti sign out) dan hapus
  baris `ta_PushDevice` instalasi yang sama, dalam satu transaksi; audit tanpa token/hash.
- Data push digabung lewat provider internal opsional `IUserDeviceSource` yang didaftarkan
  `AddPushNotifications()`; tanpa itu hanya sesi (keputusan 24).
- Akun sistem (tanpa baris user) ditolak 400; tab memang hanya untuk user tersimpan.

**WPF** (`UserEditor.xaml`): tab **Devices** sesudah Activity, tampil bila `IsStored` dan pemakai
memegang User Manager Access. Isi: daftar baris instalasi (ikon platform, nama perangkat, aplikasi +
versi, IP, terakhir aktif, chip status push yang selalu terisi, jumlah sesi aktif). Status push (tambahan
pengguna 2026-12-11): **PUSH** bila token terdaftar; **NO PUSH** untuk Android tanpa token atau perangkat
tanpa info (tooltip: izin notifikasi ditolak atau belum login ulang); **PUSH NOT SUPPORTED** untuk desktop
Windows (tooltip: aplikasi desktop belum menerima push notification). Tanpa status online, karena server
tidak punya heartbeat; yang ditampilkan hanya terakhir aktif), tombol refresh, aksi
**Remove device** (konfirmasi yang menjelaskan: perangkat harus login ulang dan berhenti menerima
notifikasi). Dimuat saat tab pertama kali dibuka, tidak saat editor dibuka. Tata letak tab dan dialog
konfirmasi mengikuti mockup `doc/design/PushNotificationManager.figcraft` page `20 User Editor · Devices`
(keputusan 17).

**MAUI**: tidak ada tab Devices (User Manager tidak ada di MAUI); hanya mengirim `X-Em-Client`.

### 4.10 Host contoh

- `Em.Api`: `builder.AddPushNotifications()` di balik `config.IsModuleEnabled("pushNotifications", true)`
  (`EM_MODULE_PUSHNOTIFICATIONS`), dengan komentar skrip yang dibutuhkan.
- `Em.Ui.Maui` (host contoh): tidak berubah selain mendapat perilaku otomatis bila host memanggil
  `UsePushNotifications`.

## 5. Langkah

| Langkah | Isi |
| --- | --- |
| 0 | Cek branch `work-bench`, commit baseline bila perlu. Cek action RunBay build/tes app `em-system`. |
| A | Skema 4.1 MSSQL + MySQL; pasang MSSQL ke database tes lokal yang dipakai test integrasi. |
| B | Kontrak 4.3 di `Em.Libs`, model, `DbSet`, `PushDataKeys`. Build. |
| C | Backend inti 4.4 tanpa transport nyata: options, builder, cek skema, registrasi, layanan manager, setelan/enkripsi, saklar, audit, retensi. Pengiriman memakai transport kosong yang menghitung `skipped`. Build. |
| D | Transport FirebaseAdmin, worker, `IPushNotificationSender`, kirim dari manager (perangkat, user, broadcast), riwayat dan antrean (keputusan 27–30). Build. |
| E | `Em.Ui.Core`: proxy dan `PushRegistrationCoordinator`. MAUI 4.6. Build WPF + MAUI. |
| F | WPF Push Notification Manager 4.7 termasuk tab Queue dan Clear history; registrasi navigasi. Build. |
| G | Host contoh 4.10. Build ketiga solution. |
| G2 | Info perangkat sesi dan tab Devices 4.8: `ClientIdentity` + header, penulisan `json_object` sesi, `GetMeta_UserDevices`/`PostMeta_UserDeviceRevoke`, provider push, tab WPF. Build ketiga solution. |
| H | Tes, review seluruh perubahan, perbaikan (bagian 6). |
| I | Guide, release note, laporan eksekusi, pindahkan plan ke `plan/executed/` (bagian 7). |

Setiap langkah A–G dan I ditutup build yang relevan dan satu commit lokal di `work-bench`.

## 6. Verifikasi (langkah H, lewat RunBay)

- Build `src/backend/Em.Api.slnx`, `src/frontend/Em.Ui.Wpf.slnx`, `src/frontend/Em.Ui.Maui.slnx`.
- `Em.Libs.Tests`: validasi `PushNotification` (kunci dicadangkan, awalan `em.`, batas 4 KB).
- `Em.Api.Core.Tests` dengan transport tiruan: kirim per user ke semua token; `Unregistered` dan
  `SenderIdMismatch` menghapus baris; retry pada `Unavailable`; dilewati saat saklar mati/tanpa kunci;
  antrean penuh → `false` + `dropped`; enkripsi kunci bolak-balik; validasi kunci (JSON rusak, `type`
  salah, field hilang) tanpa memanggil Google.
- `Em.Api.Core.IntegrationTests` (SQL Server lokal): token milik user lain berpindah; install id sama
  mengganti token; lepas hanya milik sendiri; akun sistem 400; retensi menghapus > 60 hari dan
  menyisakan yang baru; revision kunci menolak stale save; action manager menolak tanpa claim; view
  tidak memuat token utuh.
- `Em.Ui.Core.Tests`: coordinator — login mendaftar, akun sistem dilewati, token berganti tanpa sesi
  diabaikan, resume > 24 jam mendaftar ulang, akhir sesi melepas lalu menghapus token, 404 menandai
  fitur mati, kegagalan tidak melempar ke login.
- Kirim dari manager: target satu perangkat hanya ke token itu; target user ke semua tokennya; broadcast
  mengantrekan semua perangkat, mengelompokkan per user dengan `em.user` yang benar, memecah per 500 token,
  memperbarui penghitung, menolak broadcast kedua selagi berjalan (409), dan menolak tanpa claim manager.
- Riwayat dan antrean: pesan selesai menulis satu baris dengan hasil per perangkat (sent, token removed,
  failed) dan state yang benar (sent/partly/failed/skipped); broadcast berstate sending lalu diperbarui;
  judul dan body tersimpan apa adanya; gagal menulis riwayat tidak menggagalkan pengiriman; retensi menghapus > 30 hari
  beserta hasil perangkatnya; clear history menghapus semua dan mengembalikan jumlahnya, menolak tanpa
  claim manager; `GetMeta_PushQueue` melaporkan isi antrean dan pekerjaan berjalan; filter dan paging
  `GetMeta_PushHistory` (SQL Server).
- `Em.Ui.Wpf.Core.Tests`: view model manager dengan client tiruan (status, upload, hapus, daftar,
  kirim ke tiga target termasuk konfirmasi broadcast, busy), load XAML tanpa render.
- Tab Devices: parser `X-Em-Client` (potong, karakter kontrol, ULID tidak valid); sesi baru dan rotasi
  menulis/memperbarui `json_object` tanpa menghapus isi lain; `GetMeta_UserDevices` menggabungkan sesi
  dan push per instalasi, menyaring sesi kedaluwarsa/dicabut, berjalan tanpa fitur push; revoke mencabut
  semua sesi instalasi dan menghapus tokennya, menolak tanpa User Manager Access; view model tab dengan
  client tiruan dan load XAML tanpa render.
- Smoke HTTP `push-notification-smoke` terhadap `Em.Api` lokal: login user uji, register, lihat di
  daftar manager (admin), kirim ke user dan broadcast tanpa kunci → laporan "not configured", unregister, hapus
  perangkat. Tidak memakai kunci Firebase nyata di em-system.
- Tidak dijalankan dan dicatat tertunda: render/interaksi GUI WPF, MAUI di perangkat/emulator,
  pengiriman ke FCM sungguhan (diuji oleh host pemakai), MySQL (kecuali diminta).

## 7. Release note dan dokumen

- Versi: bila release note tertinggi di `doc/ReleaseNote/<PackageId>/` belum punya tag `v<versi>`,
  tambahkan ke berkas itu; bila sudah bertag, buat berkas versi berikutnya untuk semua paket di
  `scripts/pack-nuget/packages.txt` dan naikkan `<Version>` di `Directory.Build.props`. Bahasa
  Inggris, format `doc/ReleaseNote/README.md`.
- Isi: fitur baru sisi server push notification, manager WPF, registrasi otomatis MAUI dan navigasi
  tap. **Upgrade notes**: jalankan `tables/140-push.sql` lalu `views/vi_PushDevice.sql` sebelum host
  memanggil `AddPushNotifications()`; kunci service account diunggah lewat manager; dependensi
  FirebaseAdmin pada `EmSys.Api.Core`.
- Guide: perluas `doc/engine/engine-push-notifications.md` (judul menjadi umum, bukan hanya MAUI):
  sisi server, skema, setelan `ta_Meta` beserta default, manager, `IPushNotificationSender` dan
  contoh pemakaian dari modul, kunci data `em.*`, alur sesi MAUI, navigasi tap, batasan (antrean
  memori, satu instance, token bukan FID, tanpa pemicu bawaan). Perbarui tautan di
  `doc/engine/README.md` dan kalimat "push notifications ... outside this implementation" di
  `engine-approval.md` agar menyebut bahwa infrastrukturnya ada tetapi pemicu approval belum.
- `doc/engine/engine-user-manager.md`: tab Devices, info klien sesi (termasuk IP), aksi Remove device.
- `CLAUDE.md` engine: satu catatan pembaruan singkat yang menunjuk guide.

## 8. Di luar cakupan dan pertanyaan terbuka

- **Pemicu otomatis** (approval: kandidat signer, hasil akhir ke pengaju, Data Approval, komentar)
  dan **isi teks notifikasi** (nomor dokumen atau teks umum, tampilan di layar kunci): dibahas
  terpisah, jadi plan sendiri.
- FID sebagai alamat, iOS, topic FCM (tidak dipakai, alasan keamanan), outbox persisten, lebih dari
  satu instance API per database, action HTTP kirim bebas.
- Pemasangan skema ke database produk mana pun, uji visual/GUI, dan push.
- **Agen notifikasi desktop** (penerima push di Windows saat aplikasi desktop tertutup, kanal SSE, toast) dan
  **link aplikasi yang bisa dibagikan** (`/open/<tujuan>/<id>`, scheme khusus, App Links Android): masih ide,
  menjadi plan terpisah. Data push di plan ini tetap memakai kunci `em.nav`/`em.arg`.

## 9. Laporan eksekusi (2026-12-11)

Semua langkah 0–I dikerjakan di `work-bench`, tanpa push. Kode A–G2 ditulis dulu, baru tes, review, perbaikan,
smoke, uji GUI dan dokumen. Sesi samping yang sebelumnya mulai mengeksekusi plan ini dihentikan atas permintaan
pengguna; pekerjaan dilanjutkan dan diselesaikan di sesi manager (satu sesi eksekusi).

### Commit

| Commit | Isi |
| --- | --- |
| `64705d4` | Skema MSSQL + MySQL: perangkat dan riwayat pesan (A) |
| `d713ae0` | Kontrak, model dan kunci data (B) |
| `aa6234d` | Backend inti tanpa transport (C) |
| `22980f8` | Header plan: mockup disetujui pengguna |
| `e2e0bbf` | Transport FirebaseAdmin, worker, antrean, riwayat, kirim dari manager (D) |
| `118943d` | Client registrasi: proxy, identitas klien, kaitan sesi MAUI (E) |
| `3cda2d6` | Push Notification Manager WPF (F) |
| `5c01fdc` | Host contoh `Em.Api` (G) |
| `bb31d97` | Info perangkat sesi dan tab Devices (G2) |
| `64a9d3d` | Perbaikan debug bypass aksi perangkat; keputusan tap dipindah ke `PushTapRouter` (H) |
| `e061d89` | Tes push (H) |
| `b67b35b` | Perbaikan temuan review API: mapping app id, hak Switch User, kunci usang, broadcast tersangkut (H) |
| `0f4d3ed` | Perbaikan race registrasi antara sign out dan sign in berikutnya (H) |
| `3c30866` | UI manager diselaraskan dengan mockup setelah uji GUI |
| `86c77d9` | `IPushNotification` untuk kode host (tambahan cakupan) |
| commit penutup | Guide, release note, catatan `CLAUDE.md`, laporan ini, plan dipindah ke `plan/executed/` (I) |

### Hasil verifikasi (RunBay, app `em-system`, folder action *Push Notifications*)

| Pemeriksaan | Hasil | Run |
| --- | --- | --- |
| Pasang skema MSSQL (A), SQL Server lokal saja | lulus | `20261211-053933-install-push-sql-6804` |
| Build backend B, C, D | lulus | `…054212-build-push-backend-dca4`, `…055121-…-5d96`, `…055622-…-babc` |
| Build client C, E, F | lulus (E: run pertama gagal karena ambiguitas `TaskCompletionSource`, diperbaiki) | `…055135-build-push-clients-6c5f`, `…060336-…-e37f` (gagal), `…060415-…-e78d`, `…060501-…-445d`, `…062452-…-adb6` |
| Build G dan G2 | lulus | `…062720-build-push-backend-edea`, `…062738-build-push-clients-5ed0`, `…063458-build-push-backend-0ec7`, `…063812-build-push-clients-5424` |
| `test-push` pertama: `Em.Libs.Tests` 46, `Em.Api.Core.Tests` 35, `Em.Api.Core.IntegrationTests` 35 (SQL Server lokal, 0 skip), `Em.Ui.Core.Tests` 30, `Em.Ui.Wpf.Core.Tests` 49, `Em.Ui.Wpf.Controls.Tests` 16 | lulus, kecuali 1 gagal yang sudah ada (`DocumentsBoundaryTests`) | `20261211-070115-test-push-e7cf` |
| Regresi penuh setelah tes | backend 858 lulus / 0 gagal / 40 skip (MySQL/PostgreSQL); frontend 702 lulus / 1 gagal (`DocumentsBoundaryTests`) | `20261211-070225-test-engine-solutions-a130` |
| Smoke HTTP percobaan 1 | gagal saat startup `Em.Api`: database dev lokal masih berskema core lama (bukan bug push); tidak ada baris yang ditulis | `20261211-071043-smoke-push-104d` |
| Build dan tes setelah perbaikan review | lulus; `test-push`: Libs 46, Api.Core 36, Integration 41, Ui.Core 34, Ui.Wpf.Core 49, Wpf.Controls 16/1 (`DocumentsBoundaryTests`) | `…071938-build-push-backend-cf86`, `…072115-build-push-clients-6a92`, `…072203-test-push-c5c2` |
| Regresi penuh setelah perbaikan review | backend 865/0/40 skip; frontend 705 lulus / 2 gagal (`DocumentsBoundaryTests` dan `ImageLoaderTests`, lihat catatan) | `20261211-072308-…-7752`, `20261211-072415-…-592d` |
| Smoke HTTP ulang di database sementara SQL Server lokal yang dibuat dari `doc/sqlscript/mssql` lalu dihapus | run pertama gagal di pemasangan skema (`vi_TestDoc` butuh `900-emtest`, skrip harness diperbaiki); run kedua **lulus 38/38 cek** | `20261211-072953-smoke-push-3921`, `20261211-073030-smoke-push-9795` |
| Regresi frontend ulang | backend 865/0/40 skip; frontend 706 lulus / 1 gagal (`DocumentsBoundaryTests` saja) | `20261211-073124-test-engine-solutions-b132` |
| Uji GUI render (izin pengguna lewat manager): manager tab Devices/Queue (terisi, kosong, busy, error, belum dikonfigurasi, target user/semua, sempit), dialog Send to all, Clear history, Remove device, tab Devices; Light dan Dark | 44 PNG; iterasi sebelumnya `…073848-b84c`, `…074615-1a12`, `…074823-5c47`, `…075051-a43e`, `…075201-2d8c` | `20261211-075819-render-push-7efe` |
| Uji GUI alur nyata: WPF terhadap `Em.Api` pada database sementara SQL Server lokal (dihapus sesudahnya): user uji mendaftarkan perangkat, manager memuat status dan perangkat, kirim → SKIPPED (tanpa kunci), baris riwayat tampil | 4 PNG, lulus | `20261211-075618-render-push-live-d672` |
| Build dan tes setelah penyelarasan UI | lulus, kecuali `DocumentsBoundaryTests` | `…075653-build-push-clients-e78a`, `…075732-test-push-8a5f` |
| Build dan tes `IPushNotification` | build backend pertama gagal (`using` kurang), lalu lulus; `test-push`: Libs 46, Api.Core 47, Integration 44, Ui.Core 34, Ui.Wpf.Core 49, Wpf.Controls 17/1 (`DocumentsBoundaryTests`) | `…080453-build-push-backend-d1ee` (gagal), `…080505-…-238a`, `…080656-build-push-clients-6d9b`, `20261211-080736-test-push-c5ee` |

PNG uji GUI berada di luar repo: `..\.artefacts\em-system\scripts\push-render\out\png\` (render) dan `out\png-live\`
(alur nyata); ekspor mockup pembanding di `out\mockup\`. Tiga di antaranya (tema terang, data contoh) disalin ke
`doc/engine/images/` untuk guide. Action RunBay yang dibuat: `install-push-sql`, `build-push-backend`,
`build-push-clients`, `test-push`, `smoke-push` (tersembunyi), `render-push` (tersembunyi), `render-push-live`;
konfigurasinya tersimpan di luar repo ini dan belum di-commit di repo pemiliknya.

Yang diperiksa tes: validasi `PushNotification`; parser `X-Em-Client`; transport tiruan (kirim per user, hapus token
`Unregistered`/`SenderIdMismatch`, retry, dilewati saat saklar mati/tanpa kunci, antrean penuh); enkripsi dan
validasi kunci tanpa memanggil Google; integrasi SQL Server (perpindahan token, install id, lepas milik sendiri, akun
sistem 400, retensi, revision kunci, claim manager, view tanpa token utuh, riwayat dan clear history, broadcast per
user dan per 500 token, 409 broadcast kedua, app id > 26 karakter, broadcast berhenti saat kunci dihapus/diganti,
broadcast tersangkut diselesaikan saat startup); host tanpa push dan database tanpa skema push (registrasi service,
sign in dan rotasi menulis `json_object` dengan/tanpa header, daftar/cabut perangkat jalan, tidak ada SQL ke tabel
push; startup diperiksa lewat registrasi service, `Em.Api` tidak dijalankan untuk kasus ini); coordinator MAUI
(termasuk race sign out → sign in); keputusan tap (`PushTapRouter`: tap hanya membawa nama navigasi dan argumen);
view model manager dan tab Devices dengan client tiruan serta load XAML; hak aksi perangkat (User Manager Access,
debug bypass hanya debugger, Switch User mengikuti hak akun aktif); `IPushNotification` (11 unit, 3 integrasi).

### Belum diverifikasi

- Pengiriman ke Firebase Cloud Messaging sungguhan: em-system tidak memakai kunci Firebase nyata; transport hanya
  diuji dengan transport tiruan. `FirebasePushTransport.Map` tidak dites (`FirebaseMessagingException` tidak punya
  konstruktor publik).
- MAUI di perangkat/emulator: hanya build dan tes coordinator platform-netral.
- MySQL runtime: skrip MySQL ditulis, push tidak dijalankan di MySQL.
- Interaksi GUI dengan mouse/keyboard (klik menu, dialog berkas Upload key, drag): uji GUI berupa render offscreen
  dan alur nyata tanpa mouse. `EnsureUsersAsync` view model manager butuh `EmApp` nyata, tidak dites unit.

### Skema terpasang

`tables/140-push.sql` dan `views/vi_PushDevice.sql` hanya dipasang ke SQL Server lokal (database fixture tes dan
database development lokal) serta database sementara smoke/render yang dihapus sesudahnya. Tidak ada target remote
yang disentuh. Host pemakai wajib menjalankan kedua skrip sebelum memanggil `AddPushNotifications()`.

### Temuan konfigurasi

Config API bawaan di folder artefak (`..\.artefacts\em-system\config\emapi-config.json`) menunjuk ke SQL Server
**server produksi**. Config itu tidak pernah dipakai dalam eksekusi ini: semua run `Em.Api`/harness memakai config
sendiri atau `EM_DB_CONNECTION_STRING` yang mengarah ke SQL Server lokal, dengan penjaga yang menolak target lain
(instruksi manager). Disarankan config bawaan itu diarahkan ke database lokal agar menjalankan `Em.Api` tanpa
override tidak menulis ke produksi.

### Keputusan di luar plan (semua disetujui sesi manager)

Backend (C, D):

- Claim manager berada di modul **Administrative Tools** (bukan `core.push`): `Administrative Tools:Push Notification
  Manager Access`. Service didaftarkan `enforceClaims: false`; setiap action manager menyebut claim-nya sendiri.
- Perbaikan bug di luar push: kind audit `service.changed` dan `cdn.limit.changed` belum terdaftar di
  `System.Settings`, sehingga setiap ubah saklar service (dan batas CDN) melempar error setelah tersimpan bila log
  server aktif. Kini didaftarkan (`SystemAudits.cs`).
- `EmSecretBox`: helper AES-GCM bersama; `SmtpSecrets` mendelegasikan ke helper ini, format amplop SMTP tidak berubah.
- Simpan kunci: Google menolak → 400; Google tidak terjangkau/timeout 30 detik → 502, tidak disimpan; berkas > 64 KB
  (65 536 karakter) → 400.
- `SendToUserAsync` melempar `InvalidOperationException` saat antrean penuh; `TrySendToUser` mengembalikan `false`.
- `MulticastMessage.Tokens` usang → CS0618 disuppress hanya di baris itu.
- Registrasi: install id wajib ULID (disimpan huruf besar); user harus ada dan Active, bila tidak 400; nama, platform
  dan app id dipotong; retry 3 kali saat deadlock/unique; unregister tanpa install id dan alamat → 400.
- Riwayat: user tanpa perangkat ditulis **Failed dengan 0 perangkat**; kirim dari manager ke user tanpa perangkat
  memberi catatan *The user has no registered device.*; pesan yang dilewati selalu ditulis Skipped; teks target
  perangkat "akun · nama perangkat". Alasan Failed: tidak ada perangkat terdaftar yang dijangkau; plan hanya
  menyebut state 1–4 tanpa kasus nol perangkat, jadi dicatat sebagai keputusan eksekusi.
- Clear history dan retensi melewati pesan yang sedang dikirim; satu slot broadcast (409); antrean penuh saat
  broadcast → 503; perangkat yang mendaftar di tengah broadcast ikut terkirim.
- Penghitung: Enqueued hanya yang masuk antrean (kirim sinkron manager tidak), Sent/Failed/Removed per perangkat,
  Skipped/Dropped per pesan.
- MAUI tidak mendapat proxy `IFeatureServiceServices` (tidak dibutuhkan).

Client MAUI (E):

1. Tap yang tertunda dijalankan setelah home tampil (`GoHomeAsync` dan `LoginControl.OnSignInSucceeded`), karena
   `NavigateHome` akan menimpanya.
2. "Sesi aktif" untuk push/tap = `coordinator.SessionUserId` (hanya user tersimpan); debugger/admin bawaan = tanpa
   sesi, tap disimpan.
3. Tap dengan `em.nav` tanpa `em.user` dianggap untuk user sesi aktif. **Syarat manager:** guide menyatakan layar
   tujuan selalu memuat datanya lewat API dengan hak user sesi aktif dan tidak memakai isi notifikasi sebagai data;
   dipenuhi di guide dan dites lewat `PushTapRouter` (hanya nama navigasi dan argumen yang diteruskan).
4. `TryRestoreSessionAsync` yang gagal juga memanggil akhir sesi push (penanda dan token dihapus).
5. Akhir sesi push dipanggil di setiap `EndSessionCoreAsync`, termasuk tanpa sesi nyata (menghapus token; aman).
6. Sesi baru dengan user berbeda dari `em.push.user` menghapus penanda lama sebelum mendaftar.
7. Penanda ditulis hanya setelah registrasi berhasil; penjaga epoch.
8. `DeleteToken()` usang → CS0618 disuppress di satu tempat dengan komentar.

WPF (F, G2):

- Push Notification Manager berada di `Em.Ui.Wpf.Controls` (Core tidak boleh mereferensikan MatrixGrid) dan
  didaftarkan `UseDocuments()` (preseden: document viewer); host tanpa `UseDocuments()` tidak punya menu ini.
  Berkas manager didaftarkan `owned` di `scripts/sync-matrixgrid/map.json`. Menu disembunyikan bila server tidak
  mendeklarasikan push. Status dan antrean di-poll tiap 5 detik hanya saat tab Queue terlihat; debounce cari 400 ms,
  ukuran halaman 50; baris live hanya di halaman 1, difilter di client; teks "recorded since" Clear history dari
  baris tertua; daftar target user dari `ICredentialServices.GetVi_Users` (aktif, tanpa admin/debugger, 50 saran);
  judul maks. 255, body maks. 2000 di UI (tooltip menyebut 4 KB); berkas kunci maks. 64 KB.
- Info sesi: `json_object` juga menyimpan `signedInAt` di tingkat atas (waktu login bertahan melewati rotasi);
  `LastRotatedAt` = datestamp baris bila berbeda; rotasi tanpa header mempertahankan data perangkat lama dan hanya
  memperbarui IP dan waktu; IPv6 hasil pemetaan IPv4 dinormalkan.
- Claim User Manager Access diperiksa di badan action (modul `core.credential` berbeda dari modul claim). **Syarat
  manager:** "debug diizinkan" berarti debug token **dan** akun SYSTEM DEBUGGER itu sendiri, bukan sekadar mode
  debug. Awalnya setiap request debug token lolos (termasuk impersonasi); diperbaiki di `64a9d3d` dan dites
  (`DeviceActionsNeedUserManagerAccessAndTheDebugBypassIsOnlyTheDebugger`). Hak akun aktif di bawah Switch User dimuat
  lewat `UserClaimLoader` (`b67b35b`).
- Perangkat push tanpa sesi tampil dengan chip **NO SESSION** dan bisa dihapus; revoke menjawab 404 bila tidak ada
  yang tersisa (VM memuat ulang); revoke memakai `CancellationToken.None`; dialog tidak menyebut token bila tidak
  ada; tab disembunyikan untuk akun sistem; teks OS Windows "Windows 11 (10.0.x)" untuk build ≥ 22000;
  `ApiClient.DefaultClientIdentity` statis diisi host saat `BuildApp`.
- **Syarat manager:** tes integrasi wajib untuk database tanpa skema push dan host tanpa `AddPushNotifications()`
  (startup, sign in dan rotasi menulis `json_object` dengan/tanpa `X-Em-Client`, daftar/cabut perangkat jalan, tidak
  ada query ke tabel push), karena host pemakai belum tentu sudah memasang skema push. Dipenuhi `NoPushHostTests`.

Perbaikan hasil review independen (H): mapping EF `cPushDeviceAppId` `char(26)` (aturan nama `…Id`) diganti
`varchar(100)` sesuai skrip, dengan tes app id 60 karakter; worker membaca ulang gerbang sebelum setiap halaman
broadcast, transport menolak revisi kunci yang lebih lama, `PushGate.Invalidate` tanpa lock sinkron; broadcast yang
terputus menutup barisnya, dan startup menyelesaikan baris yang tertinggal di state sending; semua langkah sesi
coordinator diserialkan (`_registerGate`); `Preferences.Remove` di `finally`. Daftar user di panel Send tanpa paging
dibiarkan (tindak lanjut).

### Beda dari mockup

Disetujui manager pada langkah F, G2 dan uji GUI:

- Tombol hapus per baris diganti tombol **Delete device** di baris tab dan menu konteks (template sel MatrixGrid tidak
  bisa di-hit-test).
- SINCE STARTUP berisi 6 ubin (ditambah Removed), juga tampil tanpa kunci.
- Saklar memakai `FeatureServiceToggle` bersama dengan label "Push service".
- Dialog Send to all hanya menyebut jumlah perangkat (jumlah user belum diketahui sebelum broadcast).
- Angka 60/30 hari ditampilkan sebagai default server.
- Tab Devices di User Editor: Android selalu ikon ponsel (tidak ada info tablet); footer "(60 days by default)";
  dialog Remove device tanpa sorotan baris terpilih.

Diselaraskan saat uji GUI (`3c30866`): latar kartu konten, badge jumlah di tab + pemisah, Delete device dan kotak
cari ke baris tab; chip status sebaris judul; segmen target Send selebar panel, chip hasil + catatan satu baris; tab
Queue tiga panel sama lebar, chip WORKER sebaris, filter riwayat di baris judul HISTORY, kolom status berupa chip,
kartu detail lebih lebar; bug riwayat dimuat dua kali saat dibuka; catatan kirim satu perangkat menyebut nama
perangkat dan ekor token; dialog tanpa tile ikon, judul lebih besar, label pratinjau Title/Body, kotak peringatan
netral, Cancel outlined; teks tab Devices yang mewarisi warna aksen menjadi warna teks jendela; chip PUSH warna info;
pesan error tanpa awalan "Server Error:".

Dibiarkan, dengan alasan:

- Style bersama engine (input filled 42 px vs outlined 36 px, kotak cari pill, chip berbingkai, segmen 26 px): aturan
  engine tidak mengganti ukuran Material Design.
- Tombol toolbar ikon + teks: aturan toolbar engine.
- Ikon sort/filter header MatrixGrid, strip total di footer, sudut scrollbar putih di tema gelap: berkas hasil sync
  MatrixGrid, tidak boleh disunting di em-system.
- DatePicker riwayat kosong: VM tidak memberi tanggal default.
- Chrome dialog `EmWindow`: aturan engine.
- Teks latensi tidak ditampilkan: server tidak punya datanya.
- Tile ikon perangkat warna aksen (mockup teal); render state error memakai chip default.
- Header kolom "Devi…" terpotong di grid antrean (minor).

### Tambahan cakupan: `IPushNotification`

Atas permintaan pengguna (11 Desember 2026), setelah uji GUI dan sebelum langkah I: service host di dalam proses
tanpa claim, didaftarkan `AddPushNotifications()`, dibangun di atas antrean/riwayat yang sama (`PushBroadcaster`
untuk slot broadcast bersama, `IPushDeviceDirectory`). Overload `SendMessage` (user id / `string[]`),
`SendDeviceMessage` dan `Broadcast`, masing-masing pesan saja, judul + pesan, atau `PushNotification`, plus kembaran
`Async`. Sinkron: `false` saat antrean penuh atau broadcast lain berjalan; `Async`: `InvalidOperationException`.
Perangkat tidak dikenal → `KeyNotFoundException`; input tidak valid → `ArgumentException`. Judul default =
`builder.ApplicationName` (dipotong 255) atau `Notification`; sumber default `Host`. Pemilik perangkat dibaca saat
dipanggil; worker hanya mengirim bila perangkat masih milik user yang sama. Kirim host tidak diaudit (kirim manager
diaudit). `IPushNotificationSender` tidak berubah.

### Temuan keamanan pola lama (tindak lanjut terpisah)

`EmApp.HasRequiredClaim` meloloskan setiap request debug token, termasuk saat debug token bertindak sebagai akun
lain (impersonasi), dan beberapa pemeriksaan lain (approval, audit, log, business task) memakai `IsDebugRequest`
polos. Akibatnya debug token yang meniru akun non-admin lolos gerbang claim, termasuk action manager push yang
mengikuti pola engine yang ada. Hanya relevan di lingkungan yang memasang debug key. Kode tidak diubah dalam plan
ini (keputusan manager); aksi perangkat tab Devices sudah memakai aturan yang lebih ketat. Rincian lokasi, dampak dan
pemeriksaan yang terdampak dicatat di catatan ide tindak lanjut terpisah di repo produk pemakai
(`doc/ideas/engine-debug-impersonation-bypass.md`, status diskusi).

### Kegagalan tes yang bukan dari plan ini

- `DocumentsBoundaryTests.Documents_assembly_references_only_framework_and_engine_assemblies` gagal sejak `e523239`
  (referensi FontAwesome6 pada `Em.Ui.Wpf.Controls` dari image composer); sudah gagal juga di regresi image storage.
  Push menambah satu pemakaian FontAwesome6 (ikon menu manager). Tes dibiarkan (keputusan manager).
- `ImageLoaderTests.Load_FetchesAwayFromTheCallingThread_AndCachesPerVersion` flaky: gagal di run `…7752` dan
  `…592d`, lulus di `…070225` (`a130`) dan `…073124` (`b132`); lulus 3/3 terisolasi dan 3/3 per project. Commit push
  tidak menyentuh berkas image. Dugaan: tes membandingkan id thread fetch dengan thread pemanggil, padahal tes async
  xUnit v3 berjalan di thread pool sehingga `Task.Run` bisa mendapat id thread yang sama di bawah beban paralel.
  Belum dibuktikan dengan menjalankan ulang di commit sebelum push.

### Tindak lanjut

- Paging/pencarian server untuk daftar user di panel Send manager.
- Tab Activity User Editor mungkin punya masalah warna aksen yang sama dengan yang diperbaiki di tab Devices.
- Sudut scrollbar MatrixGrid putih di tema gelap (perbaiki di MatrixGrid lalu sync).
- Tanggal default DatePicker filter riwayat.
- Bypass impersonasi debug token (catatan ide terpisah di atas).
- Keputusan `DocumentsBoundaryTests` (izinkan FontAwesome6 atau pindahkan ikon keluar dari Controls).
- Stabilkan `ImageLoaderTests`.
- Pemicu otomatis (approval dan lainnya) dan isi teks notifikasi: plan host pemakai (bagian 8).

### Release note

Versi tertinggi tanpa tag adalah `0.1.0-alpha.22` (tag terakhir `v0.1.0-alpha.21`), jadi entri push ditambahkan ke
berkas alpha.22 keenam paket; `<Version>` di `Directory.Build.props` tidak diubah (sudah `0.1.0-alpha.22`).
Breaking change yang dicatat: `ICredentialServices` dan `IFeatureServiceServices` mendapat member baru (berdampak
hanya pada implementasi di luar engine). Perubahan signature lain (`ISessionStore`, konstruktor `TokenServices`,
`SessionClient`, konstruktor `PushNotificationCenter`) bersifat internal. Perbaikan debug bypass aksi perangkat tidak
dicatat sebagai Fix karena fitur itu belum pernah dirilis; aturannya ditulis sebagai bagian fitur baru.
