# Plan — Push notification per user (server, MAUI, manager)

Status: **sedang dieksekusi**. Semua keputusan final (pengguna, 2026-12-11). Mockup UI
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
