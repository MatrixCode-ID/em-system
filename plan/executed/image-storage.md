# Plan — Image Storage

Status: **dieksekusi 2026-12-09** — laporan di bagian 9. Semua keputusan final (pengguna, 2026-12-09).
Dibuat: 2026-12-09.
Repo: `em-system` (engine). Branch kerja: `work-bench`.

Plan ini ditulis supaya bisa dieksekusi tanpa bertanya lagi. Bila muncul hal yang tidak tercakup,
ambil pilihan yang paling konsisten dengan keputusan di bagian 2 dan catat di laporan eksekusi.

---

## 1. Tujuan

Image Storage adalah fitur engine untuk menyimpan gambar beserta turunannya. Satu **image**
punya satu **original** (berkas yang diunggah, disimpan apa adanya) dan beberapa **variant**
(turunan dengan ukuran/format lain). Contoh: original TIFF resolusi tinggi, variant `web` JPEG
resolusi sedang, variant `icon` PNG kecil.

Yang dibangun:

- Backend di `Em.Api.Core`, dinyalakan host dengan `builder.AddImageStorage()`, memakai **satu
  managed bucket** milik fitur ini.
- Pemrosesan variant di latar belakang dengan Magick.NET.
- Public link per berkas: `GET /image-store/<folder>/.../<file-name>`, dengan penjelajah folder
  di `/image-store/`.
- Layar WPF **Image Storage Manager** (Tools, hanya admin) dan **Image Editor**.
- Perlengkapan untuk modul pemakai: service di dalam proses, picker gambar WPF, control penampil
  WPF dan MAUI, editor yang bisa dibuka modul.
- Skema dual MSSQL + MySQL, tes, guide `doc/engine/engine-image-storage.md`, release note NuGet.

## 2. Keputusan final

| # | Hal | Keputusan |
| --- | --- | --- |
| 1 | Bucket | `AddImageStorage()` mendeklarasikan satu managed bucket `image-storage`, owner `Image Storage`, access `Private`, `KeepVersions = 0`, tanpa `MaxObjectBytes`/kuota bawaan. |
| 2 | Library | **Magick.NET** (Apache-2.0), paket `Magick.NET-Q8-AnyCPU`, versi stabil terbaru saat eksekusi, di-pin. Tipe Magick.NET tidak boleh bocor ke kontrak publik. |
| 3 | Istilah | **Variant** di kode dan UI. "Version" tetap milik object storage. |
| 4 | Definisi variant | Tiga cara: manual di editor, **profile** buatan admin di manager, profile yang dideklarasikan modul di kode. |
| 5 | Profile dari kode | Menjadi **nilai awal**: dibuat saat startup bila nama itu belum ada; sesudahnya admin boleh mengubah dan perubahan admin tidak ditimpa (pola managed bucket). |
| 6 | Profile diubah | Semua variant yang berasal dari profile itu **otomatis dibuat ulang** di latar belakang. |
| 7 | Waktu pembuatan | **Latar belakang.** Unggah selesai lebih dulu; variant berstatus Pending → Ready/Failed. |
| 8 | Data | **Tabel sendiri**, skema dual MSSQL + MySQL. |
| 9 | Manager | Navigasi Tools **Image Storage Manager** dan action manajemennya hanya untuk admin (`Request.RequireAdmin()`); tidak ada claim manager. Admin bisa mengubah semua gambar. |
| 10 | Pemakai lain | Lewat **modul pemakai** yang memanggil service Image Storage di dalam proses dan mengatur hak dengan claim miliknya sendiri. |
| 11 | Pemilik | **Teks bebas** (label, 1–100 karakter) yang diisi saat unggah. Tanpa pendaftaran dan tanpa pembatasan akses menurut pemilik di engine. |
| 12 | Pengelompokan | Per pemilik + **tag**. Di dalam satu pemilik admin menyusun **folder** (pohon). Folder hanya alat pengelolaan di manager: bukan identitas, tidak memengaruhi key penyimpanan maupun public link. |
| 13 | Operasi | Resize, ganti format, **crop**, **rotate/flip**, **strip metadata**. Tanpa watermark. |
| 14 | Crop profile | Memakai **titik fokus per gambar** (default tengah, digeser di editor). |
| 15 | Format keluaran | **JPEG, PNG, WebP.** |
| 16 | Format masukan | Daftar putih raster: TIFF, JPEG, PNG, WebP, BMP, GIF, HEIC/HEIF, PSD; ditambah **SVG**. Format lain ditolak 415. Jenis ditentukan dari isi berkas, bukan ekstensi. |
| 17 | SVG | Disimpan **apa adanya**. Bila isinya mencurigakan (elemen `script`, atribut `on*`, `foreignObject`, rujukan `href`/`url()` ke luar dokumen) unggahan tetap diterima tetapi gambar diberi **warning** yang tampil di manager, editor dan hasil unggah. Variant dibuat dengan merasterkan SVG. |
| 18 | Batas | **Tanpa batas bawaan** ukuran berkas dan dimensi; hanya policy bucket. Pemrosesan dijaga dengan antrean satu per satu dan resource limit Magick.NET yang bisa diatur (bagian 4.4). |
| 19 | Original | **Tidak bisa diganti.** Gambar baru = hapus lalu buat baru (id baru). |
| 20 | Hapus | **Soft delete + purge.** Gambar terhapus hilang dari daftar dan public link; admin memulihkan atau menghapus permanen. Engine tidak memeriksa rujukan modul. |
| 21 | Public link | Di-setup **per berkas** (original atau satu variant): **folder publik** + **nama file** yang diisi saat setup, mis. `lukisan/afandi/gambar1.jpeg` → `/image-store/lukisan/afandi/gambar1.jpeg`. Path unik global. Boleh diganti atau dicabut; URL lama langsung 404. Berkas tanpa public link privat. Aturan di 4.6. |
| 27 | Penjelajah | `/image-store/` dan setiap folder publik di bawahnya menampilkan halaman **penjelajah folder dan gambar**, hanya berisi berkas yang punya public link. Folder publik berasal dari path link, **terpisah** dari folder pengelolaan di manager (keputusan 12). |
| 28 | CDN dan mesin pencari | Semua berkas di bawah `/image-store` bisa dibuka di browser, ditarik CDN pihak ketiga dengan server ini sebagai origin, dan **diindeks mesin pencari**; nama file dipilih pengguna agar bermakna untuk pencarian. |
| 22 | UI | **Langsung UI asli**, tanpa mockup. Ukuran bawaan Material Design engine, tanpa skala densitas. |
| 23 | Untuk modul pemakai | Picker gambar WPF, control penampil WPF, Image Editor yang bisa dibuka modul (non-admin, hak dari modul), client + control penampil MAUI (tanpa manager/editor). |
| 24 | Cakupan | Engine lengkap + guide. Modul pemakai milik produk dikerjakan terpisah, di repo produk. |
| 25 | Commit | Baseline dulu, lalu **commit lokal per langkah** di `work-bench`. **Tanpa push.** |
| 26 | Database | Skema dipasang ke database tes lokal dan ke **target development** yang tercatat di `..\.artefacts\em-system\config\db-migration-targets.md`. Target produksi tidak disentuh. |

## 3. Aturan eksekusi

- Periksa branch aktif sebelum commit; bila bukan `work-bench`, jangan commit dan laporkan.
- Urutan: **tulis seluruh kode langkah A–H lebih dulu** (per langkah cukup build bila murah), baru
  langkah I (tes, review, perbaikan). Jangan menyelipkan tes/analisa di antara langkah kode.
- Build dan tes lewat RunBay dengan output verbose. Harness sementara di
  `..\.artefacts\em-system\scripts\image-storage-smoke\`, tidak di repo.
- Uji visual/GUI **tidak dijalankan**; catat sebagai verifikasi tertunda.
- Komentar, XML doc, teks UI, pesan error dan guide berbahasa Inggris. Member public/protected
  wajib ber-XML doc (CS1591 error). Repo publik: tanpa nama produk, server atau database privat.
- Skema wajib dual; SQL yang tidak bisa dihasilkan EF Core lewat `IEmSqlDialect`, bukan sintaks
  satu database.
- Semua setelan di `ta_Meta` punya nilai default di kode; startup tidak boleh gagal karena key
  belum ada.

## 4. Rancangan

### 4.1 Skema (`doc/sqlscript/{mssql,mysql}/tables/130-image.sql`)

Penamaan mengikuti `doc/convention/dahlia-convention.md` (kolom standar, FK, `json_object`).
Nama kolom final ditentukan saat eksekusi; isinya:

| Tabel | Isi |
| --- | --- |
| `ta_ImageFolder` | Pemilik (teks), induk (nullable, FK ke diri sendiri), nama, urutan. Nama unik per induk + pemilik. |
| `ta_Image` | Nama tampilan, pemilik (teks, diindeks), folder (nullable), teks alt/keterangan (nullable), titik fokus X/Y (0–1, default 0,5), profile (nullable), info original (nama berkas, MIME, format, lebar, tinggi, byte), warning (nullable), state. |
| `ta_ImageVariant` | Image, nama variant (unik per image; huruf kecil, angka, `-`; 1–50 karakter; `original` dicadangkan), sumber (Manual/Profile), spesifikasi (JSON, 4.3), state (Pending/Processing/Ready/Failed/Outdated), pesan error, hasil (MIME, lebar, tinggi, byte), jumlah percobaan. |
| `ta_ImageProfile` | Nama (unik), keterangan, penanda dideklarasikan kode, state. |
| `ta_ImageProfileVariant` | Profile, nama variant, spesifikasi (JSON). |
| `ta_ImageTag` | Nama tag (unik, tidak peka huruf besar). |
| `ta_ImageTagLink` | Image ↔ tag. |
| `ta_ImageLink` | Public link: image, variant (nullable = original), folder publik (teks, boleh kosong = akar), nama file, path lengkap (unik), state. Satu berkas paling banyak satu link. Indeks pada folder publik untuk penjelajah. |

- Enum `*State` mengikuti konvensi: nilai negatif = terhapus/tidak dipakai, 0 ke atas = aktif.
  Soft delete gambar = state negatif.
- View satu berkas per objek di `views/`: `vi_Image` (dengan jumlah variant, jumlah variant
  bermasalah, nama folder, nama profile) dan `vi_ImageVariant`. Dual MSSQL + MySQL.
- FK hanya ke berkas bernomor lebih kecil atau berkas yang sama. Skrip idempotent.
- Startup `AddImageStorage()` memeriksa skema dan gagal dengan pesan jelas bila tabel belum ada
  (pola object storage).

### 4.2 Penyimpanan berkas

- Bucket `image-storage`. Key: `<imageId>/original` dan `<imageId>/v/<variantId>`.
- Variant yang dibuat ulang menimpa key yang sama; `KeepVersions = 0` membuat versi lama dibuang
  retensi. Menghapus variant = purge semua versi key itu.
- Purge gambar: purge semua versi original dan semua variant, lalu hapus record. Soft delete tidak
  menyentuh berkas.
- Tanpa `IObjectStore` (host tidak memanggil `AddObjectStorage()`): service menjawab 503
  `Object storage is not turned on for this server.` (pola `ContactAttachmentServices`).

### 4.3 Spesifikasi variant

Record netral di `Em.Libs` (`ImageVariantSpec`), disimpan sebagai JSON:

- `Format`: `Jpeg` | `Png` | `WebP`. `Quality` 1–100 (JPEG/WebP; default 85).
- `Width`, `Height` (nullable, piksel) dan `Fit`: `Inside` (muat di dalam kotak, rasio asli,
  tidak memperbesar), `Cover` (isi kotak lalu potong di sekitar titik fokus), `Exact`.
- `Crop` (nullable): persegi dalam koordinat relatif 0–1 terhadap original setelah orientasi
  dibetulkan; dipakai variant manual. Bila ada, diterapkan sebelum resize.
- `Rotate`: 0/90/180/270. `FlipHorizontal`, `FlipVertical`.
- `StripMetadata` (default `true`).
- Urutan olah: auto-orient EXIF → crop → rotate/flip → resize → strip → encode.
- Validasi di satu tempat (`ImageVariantSpec.Validate`), dipakai kontrak, profile kode dan service.

### 4.4 Backend (`src/backend/Em.Api.Core/Api/ImageStorage/`)

- `EmAppBuilder.ImageStorage.cs`: `AddImageStorage(Action<ImageStorageOptions>? configure = null)`
  mendaftarkan service, hosted service, endpoint publik, dan managed bucket; memanggilnya dua kali
  melempar `InvalidOperationException`. `AddImageProfile(name, description, p => p.Variant(...))`
  boleh dipanggil sebelum atau sesudahnya; tanpa `AddImageStorage()` deklarasi diabaikan.
- `IImageStore` (scoped, untuk kode server/modul pemakai): simpan original (stream, nama, pemilik,
  profile?, folder?, tag?) → info gambar; baca info; buka original/variant (stream); tambah, ubah,
  buat ulang, hapus variant; ubah nama/pemilik/folder/tag/titik fokus/teks alt; pasang, ubah, cabut public link; soft delete,
  restore, purge; daftar/cari berparameter sederhana dengan paging. Tidak memeriksa hak: pemanggil
  yang mengotorisasi.
- `ImageStorageServices : IImageStorageServices` (modul `Administrative Tools`): action manajemen
  untuk manager/editor admin. Setiap action memanggil `Request.RequireAdmin()`. Nama action
  mengikuti konvensi (`GetVi_...`, `GetMeta_Image...`, `PostGetMeta_Image...`, `PostMeta_Image...`);
  **GET hanya berparameter sederhana**, objek/array lewat POST. Unggah lewat POST stream.
- `ImageInspector`: mendeteksi format dari isi (magic bytes; SVG dari XML root), menolak di luar
  daftar putih dengan 415, membaca dimensi tanpa mendekode seluruh piksel (`MagickImageInfo`),
  dan menghasilkan warning SVG (keputusan 17) dengan pemindaian XML yang mematikan DTD dan
  resolver eksternal.
- `ImageProcessor`: satu-satunya tempat yang menyentuh Magick.NET. Membaca original dari stream
  `IObjectStore`, menerapkan spesifikasi, menulis ke stream sementara, lalu `PutAsync`. Untuk
  berkas multi-frame/multi-layer (GIF, TIFF, PSD) hanya frame/komposit pertama yang dipakai.
- `ImageVariantWorker` (`BackgroundService`): mengambil variant `Pending` tertua, **satu per
  satu**; menandai `Processing`, memproses, menulis hasil → `Ready`, atau `Failed` dengan pesan
  (maksimal 3 percobaan). Saat startup variant `Processing` dikembalikan ke `Pending`. Dibangunkan
  lewat sinyal di memori saat ada pekerjaan baru, dengan polling cadangan 30 detik (bukan polling
  rapat). Mengandaikan satu instance API per database, sama dengan object storage.
- `ImageProfileProvisioner`: saat startup membuat profile dari kode yang belum ada (keputusan 5).
- Mengubah profile (tambah/ubah/hapus variant profile) dalam satu transaksi menandai variant
  turunan `Pending` (atau menghapusnya bila variant profile dihapus) dan membangunkan worker.
- Setelan di `ta_Meta` (dokumen JSON `Em.ImageStorage.Settings`, revision + transaksi), semua
  punya default di kode: batas memori Magick (default 1024 MB), batas area/disk Magick, jumlah
  percobaan (3), `max-age` (default 3600 detik) dan `s-maxage` (default 86400 detik) public link, Public base
  URL (default kosong). Diubah admin dari manager,
  berlaku tanpa restart.
- Audit: grup `System.ImageStorage` (`image.created`, `image.deleted`, `image.restored`,
  `image.purged`, `image.link.changed`, `profile.changed`) lewat `IAuditWriter`.

### 4.5 Kontrak (`src/shared/Em.Libs`)

- Model `ta_Image*`/`vi_Image*`, `IImageStorageServices`, DTO (`ImageInfo`, `ImageVariantInfo`,
  `ImageVariantSpec`, `ImageProfileInfo`, enum format/fit/state), registrasi `DbSet`.
- `IImageClient` (netral, di `Em.Ui.Core`): operasi yang dibutuhkan picker, penampil dan editor
  (daftar/cari, info, unduh original/variant, unggah, kelola variant, ubah atribut, hapus).
  Engine menyediakan `AdminImageClient` yang memanggil `IImageStorageServices`. **Modul pemakai
  membuat implementasinya sendiri** di atas action modulnya (yang di server meneruskan ke
  `IImageStore` setelah memeriksa claim modul). Operasi yang tidak didukung implementasi
  dilaporkan lewat properti kemampuan (`CanUpload`, `CanEditVariants`, `CanDelete`, ...) sehingga
  UI menyembunyikan aksinya.
- Unduhan untuk tampilan menerima parameter `asPng`: server men-transcode ke PNG, dipakai client
  yang tidak bisa mendekode WebP/TIFF/PSD/SVG.

### 4.6 Public link (`ImageStorageEndpoint`)

- `GET`/`HEAD /image-store/<folder publik>/<nama file>`, tanpa identitas, di luar dispatcher
  action (pola `/store`). Satu public link menunjuk **satu berkas**: original atau satu variant.
  Contoh: variant `web` diberi link `lukisan/afandi/gambar1.jpeg`, variant `icon` diberi
  `lukisan/afandi/gambar1-icon.png`.
- **Setup public link** (editor, manager, `IImageStore`, `IImageClient`) mengisi dua hal:
  - **Folder publik**: nol atau lebih segmen dipisah `/` (kosong = akar `/image-store/`).
  - **Nama file**: wajib diisi, beserta ekstensinya. Nama ini yang dilihat browser, CDN dan
    mesin pencari, jadi dipilih pengguna; UI mengusulkan `<nama-gambar>-<variant>.<ext>` dalam
    bentuk slug dan pengguna boleh mengubahnya.
- Aturan: tiap segmen dan nama file 1–100 karakter dari huruf kecil, angka, `-`, `_`, `.`; tidak
  diawali/diakhiri `.`; bukan `.`/`..`; path lengkap maksimal 400 karakter dan unik global;
  masukan huruf besar dinormalkan ke huruf kecil. Ekstensi nama file **wajib cocok** dengan
  format berkas (`.jpg`/`.jpeg`, `.png`, `.webp`, `.tif`/`.tiff`, `.svg`, …); tidak cocok → 400.
  Sebuah path tidak boleh sekaligus menjadi file dan folder (mis. `a/b` sebagai file sementara
  `a/b/c.png` ada) → 409. Nama `sitemap.xml` dan `robots.txt` di akar dicadangkan.
- **Penjelajah**: `GET` ke `/image-store/` atau ke folder publik (`/image-store/lukisan/`,
  dengan redirect 301 dari bentuk tanpa `/` akhir) yang menerima `text/html` menjawab halaman
  HTML berisi sub-folder dan berkas di folder itu (thumbnail kecil dari variant terkecil yang
  berlink bila ada, nama file, dimensi, ukuran, tanggal), breadcrumb ke atas, dan paging.
  Folder publik **diturunkan dari path link** (pengelompokan per prefix di database), tidak
  disimpan sebagai tabel, dan terpisah dari folder pengelolaan di manager. Folder tanpa berkas
  berlink tidak ada (404). Halaman memakai skin bawaan engine dengan pola `UseCdnSkin<T>`:
  tambah `UseImageStoreSkin<T>` agar host bisa mengganti tampilannya; skin bawaan netral.
- Jalur ini **bukan action** dan tidak berada di bawah `/api`: middleware sendiri dengan konstanta
  `ImageStorageEndpoint.PublicRequestPath = "/image-store"`, tanpa timeout action dan rate limit.
  `/image-store` ditambahkan ke daftar prefix yang dicadangkan di `EmAppBuilder.Extensibility.cs`
  (sehingga `AddPublicEndpoint` modul tidak bisa memakainya) dan ke pemetaan fitur di
  `EmApp.FeatureServices.cs`.
- 404 polos untuk: link tidak ada, gambar soft-deleted, variant tidak ada atau belum `Ready`,
  metode lain, fitur mati.
- Range, `ETag` (dari id + versi object, bukan hash internal), `If-None-Match`, `Last-Modified`,
  `Cache-Control: public, max-age=<setelan>`, `X-Content-Type-Options: nosniff`, dan
  `Content-Security-Policy` sandbox (penting untuk SVG).
- Path dicocokkan apa adanya (huruf kecil) dan didekode satu kali.

**Bisa diindeks mesin pencari (keputusan pengguna 2026-12-09).**

- Berkas dan halaman penjelajah **tidak** diberi `X-Robots-Tag: noindex`. Halaman penjelajah
  memakai tautan `<a href>` dan `<img src alt>` biasa (tanpa JavaScript untuk navigasi), dengan
  `alt` dari teks alt gambar (kosong → nama tampilan gambar), sehingga crawler bisa mengikuti.
- `/image-store/sitemap.xml`: image sitemap berisi semua berkas berlink (URL memakai Public base
  URL bila diisi), dibagi per 1000 entri dengan sitemap index bila perlu. Di-cache di memori dan
  dibuat ulang saat link berubah.
- `/image-store/robots.txt` tidak disajikan (robots.txt hanya berlaku di akar host); guide
  menjelaskan baris `Sitemap:` yang perlu ditambahkan host bila ingin.
- Setelan `Em.ImageStorage.Settings`: **Allow search indexing** (default `true`). Bila `false`,
  semua jawaban `/image-store` membawa `X-Robots-Tag: noindex` dan sitemap menjawab 404.

**Bisa dibuka di browser dan di-cache CDN (keputusan pengguna 2026-12-09).** Semua gambar di
bawah `/image-store` harus bisa dibuka langsung di browser dan ditarik CDN pihak ketiga dengan
server ini sebagai origin (contoh pengguna: Azure CDN / Azure Front Door). Syaratnya:

- Respons tampil **inline** (`Content-Disposition: inline; filename="<nama file link>"`),
  `Content-Type` sesuai format, `Content-Length` selalu ada.
- Tanpa identitas, tanpa cookie (`Set-Cookie` tidak pernah dikirim), tanpa `Vary` selain
  `Accept-Encoding`, dan jawaban tidak bergantung pada header `Host`, sehingga CDN boleh memakai
  host header origin apa pun.
- `Cache-Control: public, max-age=<setelan>, s-maxage=<setelan CDN>`; `ETag` kuat dan
  `Last-Modified` agar CDN bisa revalidasi (304). **Byte-range wajib benar** (206,
  `Accept-Ranges: bytes`, `Content-Range`), karena CDN mengambil berkas besar per potongan.
- 404 dikirim dengan `Cache-Control: no-store`, supaya variant yang baru `Ready` atau link yang
  baru dibuat tidak tertahan cache negatif CDN.
- Query string diabaikan saat mencari gambar, sehingga `?v=<angka>` bisa dipakai untuk memaksa
  CDN mengambil ulang. URL yang dihasilkan engine (tombol copy, `IImageClient`) otomatis memakai
  `?v=<versi object>` yang berubah setiap variant dibuat ulang.
- Gambar tidak dikompresi ulang oleh server; hanya SVG yang boleh gzip/brotli.
- Setelan baru di `Em.ImageStorage.Settings`: **Public base URL** (default kosong = alamat API).
  Bila diisi alamat CDN (mis. `https://images.example.net`), semua URL publik yang ditampilkan
  dan dikembalikan engine memakai alamat itu, dengan path `/image-store/...` yang sama.
  `s-maxage` default 86400 detik, `max-age` default 3600 detik.
- Halaman penjelajah dan sitemap dikirim dengan `Cache-Control: public, max-age=300`, sehingga
  CDN tidak menahan daftar lama terlalu lama.
- Mengganti/mencabut public link dan soft delete berlaku langsung di origin; salinan yang sudah
  ada di CDN bertahan sampai `s-maxage` habis atau di-purge di sisi CDN. Engine **tidak**
  memanggil API purge CDN (di luar cakupan); guide menjelaskan hal ini dan cara menyiapkan
  origin di CDN (origin path, caching query string, dukungan range).
- Berkas tanpa public link tidak pernah muncul di penjelajah, sitemap, maupun bisa diambil dari
  `/image-store`.

### 4.7 WPF (`src/shared/Em.Ui.Wpf.Core`)

Semua layar: view model turunan `MvvmModelBase` di `.xaml.cs` control-nya, command lewat
`RegisterCommand`, style dari `Styles/MaterialDesign.xaml`, toolbar mengikuti `UserManager`,
dialog `EmWindow` dengan `Owner`, grid `MatrixGrid`, input angka `NumericBox`/`NumericInput`,
tree/list memakai `surfaceTreeViewStyle`/`surfaceListBoxStyle`, tanpa kilatan putih saat busy.

- **Image Storage Manager** (`EmApp.ImageStorageNavigationName = "admin.imagestorage"`, Tools,
  hanya tampil untuk admin dan debug bypass; card home dengan tombol refresh):
  Layar memakai `EmTabStrip` dengan empat tab: **Images**, **Public links**, **Profiles**,
  **Settings** (pola tab Object Storage Manager). Tab Images disusun **menurut aplikasi**;
  public link dikelola di tab tersendiri karena susunannya lintas aplikasi (keputusan pengguna
  2026-12-09).
  - Tab **Images** (menurut aplikasi). Label UI untuk pemilik adalah **Application**: satu nilai
    Application = **satu koleksi gambar yang dikelola sebuah aplikasi/modul pemakai** (mis. modul
    produk mengisi `Product` untuk semua gambar yang ia simpan). Admin melihat dan mengelola
    koleksi itu per aplikasi; folder di bawahnya menyusun isi satu koleksi.
    - Kiri: pohon **Application → Folder**; simpul `All images`, `Unfiled` per aplikasi, dan
      `Deleted`. Folder: New, Rename (`F2`), Delete (hanya kosong), pindah lewat drag-drop.
    - Tengah: daftar gambar (thumbnail, nama, aplikasi, dimensi, ukuran, jumlah variant, status,
      ikon link publik, ikon warning) dengan paging server, pencarian nama dan filter tag.
    - Toolbar: Upload (multi-berkas + drag-drop; memilih aplikasi, folder, profile, tag), Open,
      Move to folder, Tags, Delete; di `Deleted`: Restore, Delete permanently.
  - Tab **Public links** (lintas aplikasi), untuk melihat, mengubah dan menghapus link:
    - Kiri: pohon **folder publik** yang diturunkan dari path link (akar `/image-store`, lalu
      `lukisan`, `lukisan/afandi`, …) ditambah simpul **All public links**.
    - Tengah: memilih folder menampilkan link langsung di folder itu; **All public links**
      menampilkan semua link. Grid `MatrixGrid` dengan paging server dan pencarian: thumbnail,
      path lengkap, nama file, gambar, variant (`original` atau nama variant), aplikasi, format,
      ukuran, status berkas (mis. variant belum `Ready`), tanggal dibuat.
    - Aksi pada link (toolbar, klik kanan, double-click = Edit): **Edit link** (dialog Public
      link yang sama dengan editor: ubah folder dan nama file), **Remove link** (konfirmasi;
      mencabut link saja, gambar dan variant tetap), Copy URL, Open in browser, Open image
      (membuka Image Editor). Multi-pilih untuk Remove link.
    - Aksi pada folder publik: **Rename folder** dan **Move folder** (mengubah prefix semua link
      di bawahnya dalam satu transaksi; ditolak 409 bila ada path yang bentrok) dan **Remove
      links in folder** (mencabut semua link di bawahnya, dengan konfirmasi yang menyebut
      jumlahnya). Konfirmasi rename/move/remove mengingatkan bahwa URL lama langsung 404 dan
      salinan di CDN bertahan sampai cache habis.
    - Backend: action daftar link per folder publik (sub-folder + link, paging), daftar semua
      link (pencarian, paging), ubah link, cabut link (satu/banyak), ganti prefix folder;
      semuanya `RequireAdmin()`, GET berparameter sederhana, sisanya POST. Operasi yang sama
      tersedia di `IImageStore`. Audit `image.link.changed` mencatat path lama dan baru.
  - Tab **Profiles**: daftar profile dan editor variant profile (chip `DECLARED` untuk profile
    dari kode). Menyimpan perubahan menampilkan berapa variant yang akan dibuat ulang.
  - Tab **Settings**: setelan 4.4 dengan help ToolTip per field.
- **Image Editor** (`"admin.imagestorage.image"`, `NavigationKind.Editor`, judul tab
  `Image: <nama>`, payload `ImageNavigationPayload.Open(imageId, client?)`; `client` kosong =
  `AdminImageClient`, sehingga modul pemakai bisa membukanya dengan client miliknya untuk user
  non-admin):
  - Kiri: pratinjau original dengan penanda **titik fokus** yang bisa digeser, info original,
    banner warning SVG.
  - Kanan: atribut (nama, teks alt, owner, folder, tag, profile), baris **Original** dengan
    public link-nya, dan daftar **Variants** (nama, sumber, dimensi, format, ukuran, status, error,
    public link).
  - **Public link** per baris (original dan tiap variant): dialog berisi Folder (ComboBox
    editable dengan folder publik yang sudah ada) dan File name (terisi usulan slug + ekstensi),
    pratinjau URL lengkap dengan tombol copy kecil di kanan alamat, serta Remove link. Help
    ToolTip menjelaskan aturan nama dan bahwa nama file dipakai mesin pencari.
  - Aksi variant: Add, Edit, Regenerate, Delete, Download. Editor variant (side sheet): nama,
    format, quality, width/height, fit, rotate, flip, strip metadata, dan **crop interaktif** di
    atas pratinjau (pilihan rasio bebas/1:1/4:3/16:9/3:2). Variant dari profile bisa diubah
    menjadi manual; selama masih bersumber profile hanya bisa Regenerate.
  - Status variant diperbarui dengan refresh berkala selama ada yang Pending/Processing, berhenti
    saat semua selesai atau tab ditutup.
- **Image Picker** (`ImagePickerDialog : EmWindow`): `ImagePicker.PickAsync(owner window, client,
  options)` → `imageId` terpilih (atau null). Filter owner/folder/tag, pencarian, paging, unggah
  baru bila `CanUpload`.
- **ImageView** (control): properti `ImageId`, `Variant`, `Client` (opsional; kosong =
  `AdminImageClient`), `Stretch`. Cache di memori per (id, variant, versi), placeholder saat
  Pending, ikon gagal saat Failed/tidak ada. Memuat di luar UI thread lalu marshal ke UI thread.

### 4.8 MAUI (`src/shared/Em.Ui.Maui.Core`)

- `AdminImageClient` dan `IImageClient` dipakai dari `Em.Ui.Core`.
- Control `ImageView` dengan properti yang sama (`ImageId`, `Variant`, `Client`), cache dan
  placeholder. Tanpa manager, editor dan picker.

### 4.9 Host contoh dan module uji

- `Em.Api`: `AddImageStorage()` menyala bawaan, dimatikan dengan
  `"modules": { "imageStorage": false }` / `EM_MODULE_IMAGESTORAGE=false`. Dockerfile Alpine
  diperiksa agar native Magick.NET (musl) termuat; tambah paket apk bila perlu.
- `Em.Test`: mendeklarasikan profile `emtest-artwork` (`web` 1600 px JPEG, `icon` 128 px PNG
  cover) dan satu layar kecil yang memakai `IImageClient` buatan modul (contoh modul pemakai
  dengan claim sendiri), `ImagePicker` dan `ImageView`.

## 5. Langkah

Setiap langkah ditutup build yang relevan dan satu commit lokal di `work-bench`.

| Langkah | Isi |
| --- | --- |
| 0 | Commit baseline bila ada perubahan lokal. Daftarkan/cek action RunBay build dan tes. |
| A | Skema 4.1 untuk MSSQL dan MySQL (tabel + view). Pasang ke database tes lokal. |
| B | Kontrak `Em.Libs` (4.3, 4.5): model, DTO, enum, `IImageStorageServices`, `DbSet`. |
| C | Backend inti: options, builder, managed bucket, `IImageStore`, `ImageInspector`, cek skema, `ImageStorageServices`, audit. Variant dibuat `Pending` tetapi belum diproses. |
| D | `ImageProcessor` (Magick.NET), `ImageVariantWorker`, profile + provisioner, setelan `ta_Meta`, `THIRD-PARTY-NOTICES.md` dan `licenses/`. |
| E | Public link endpoint 4.6. |
| F | `Em.Ui.Core`: `IImageClient`, `AdminImageClient`, proxy service. WPF: `ImageView`, `ImagePickerDialog`. |
| G | WPF: Image Storage Manager, Profiles, Settings, Image Editor; registrasi navigasi dan card home. |
| H | MAUI `ImageView`; host contoh `Em.Api`; module uji `Em.Test`. |
| I | Tes, review seluruh perubahan, perbaikan (bagian 6). |
| J | Guide `doc/engine/engine-image-storage.md` + tautan di `doc/engine/README.md`; release note semua paket terdampak (bagian 7); pasang skema ke target development (keputusan 26); laporan eksekusi; pindahkan plan ke `plan/executed/`. |

## 6. Verifikasi (langkah I, lewat RunBay)

- Build `src/backend/Em.Api.slnx`, `src/frontend/Em.Ui.Wpf.slnx`, `src/frontend/Em.Ui.Maui.slnx`.
- `Em.Libs.Tests`: validasi `ImageVariantSpec`, aturan nama variant, folder publik dan nama file
  link (normalisasi huruf kecil, ekstensi vs format, nama dicadangkan).
- `Em.Api.Core.Tests`: `ImageInspector` (tiap format daftar putih, penolakan 415, ekstensi palsu,
  warning SVG untuk tiap pola, SVG bersih tanpa warning); `ImageProcessor` dengan gambar sintetis
  kecil yang dibuat di tes (TIFF → JPEG/PNG/WebP; fit Inside/Cover/Exact; crop; rotate/flip;
  titik fokus; strip metadata; SVG → PNG); endpoint publik (200 inline, 404 `no-store` untuk tiap kondisi, 206 + `Content-Range`, 304,
  tanpa `Set-Cookie`, query string diabaikan, URL memakai Public base URL dan `?v=`, Range,
  ETag, header keamanan).
- `Em.Api.Core.IntegrationTests` (SQL Server lokal; MySQL bila tersedia, bila tidak dicatat):
  unggah → variant Pending → worker → Ready; profile kode dibuat sekali dan tidak menimpa
  perubahan admin; ubah profile memicu buat ulang; soft delete/restore/purge membersihkan object;
  public link unik, bentrok file/folder 409, ganti dan cabut; penjelajah per folder (hanya
  berkas berlink, paging, 404 folder kosong, redirect `/`), sitemap, setelan noindex; `RequireAdmin` menolak non-admin; worker memulihkan
  `Processing` saat startup; gagal 3 kali → Failed.
- `Em.Ui.Core.Tests` / `Em.Ui.Wpf.Core.Tests`: view model manager dan editor dengan client tiruan,
  load XAML tanpa render, `ImageView` memuat di luar UI thread tanpa exception lintas thread,
  aksi tersembunyi menurut kemampuan client.
- Smoke HTTP (`image-storage-smoke`) terhadap `Em.Api` lokal dengan module uji: unggah TIFF,
  tunggu variant, unduh, public link, hapus, purge.
- Tidak dijalankan dan dicatat tertunda: render/interaksi GUI WPF, MAUI di perangkat, image
  container Alpine yang dijalankan sungguhan (bila build image tidak bisa diverifikasi murah).

## 7. Release note dan dokumen

- Versi: bila release note tertinggi di `doc/ReleaseNote/<PackageId>/` belum punya tag
  `v<versi>`, tambahkan ke berkas itu; bila sudah bertag, buat berkas versi berikutnya
  (`alpha.N+1`) untuk semua paket di `scripts/pack-nuget/packages.txt` dan naikkan `<Version>` di
  `Directory.Build.props`. Bahasa Inggris, format `doc/ReleaseNote/README.md`.
- Isi: fitur baru Image Storage; **Upgrade notes** menyebut `tables/130-image.sql` dan view-nya
  yang wajib dijalankan sebelum host memanggil `AddImageStorage()`, kebutuhan `AddObjectStorage()`,
  dan dependensi native Magick.NET pada `EmSys.Api.Core`.
- Guide: tujuan, cara menyalakan, konsep (image/original/variant/profile/owner/folder/tag/link),
  pemakaian dari modul (`IImageStore`, `IImageClient`, picker, `ImageView`, membuka editor),
  public link, setelan `ta_Meta` beserta default, format, SVG warning, batasan (satu instance,
  tanpa batas bawaan, frame pertama), skema dan upgrade.
- `CLAUDE.md` engine mendapat satu catatan pembaruan singkat yang menunjuk guide.

## 8. Di luar cakupan

- Modul pemakai milik produk, dan pemasangan skema ke database produksi mana pun.
- Watermark, AVIF, penggantian original, kuota per pemilik, CDN/cache eksternal, S3.
- Lebih dari satu instance API per database.
- Uji visual/GUI dan push.

---

## 9. Laporan eksekusi (2026-12-09)

Semua langkah 0–J dikerjakan di `work-bench`, tanpa push. Kode A–H ditulis dulu, baru tes, review dan dokumen.

### Commit

| Commit | Isi |
| --- | --- |
| `051d6fe` | Skema MSSQL + MySQL (langkah A) |
| `ced1a1a` | Kontrak dan entity `Em.Libs` (B) |
| `3f0c1b1` | Backend: store, worker variant, endpoint publik (C, D, E digabung) |
| `2817fbf` | Client `Em.Ui.Core`, `ImageView` WPF, picker (F) |
| `0675f4a` | Image Storage Manager dan Image Editor (G) |
| `03dc591` | `ImageView` MAUI, saklar host, contoh `Em.Test` (H) |
| `c2e7b93` | Tes + perbaikan warning SVG ber-DOCTYPE (I) |
| commit penutup | Guide, release note, laporan ini (J) |

### Hasil verifikasi (RunBay, app `em-system`)

| Pemeriksaan | Hasil | Run |
| --- | --- | --- |
| Build `Em.Api.slnx` | lulus | `20261209-085823-build-image-backend-50b5` |
| Build `Em.Ui.Wpf.slnx` | lulus | `20261209-085914-build-wpf-solution-3ca5` |
| Build `Em.Ui.Maui.slnx` | lulus, 0 error | `20261209-085809-build-maui-solution-a388` |
| Tes image backend: `ImageNamesTests` 46, `ImageProcessingTests` 36, `ImageStoreTests` + `MySqlImageStoreTests` 17 (SQL Server dan MySQL lokal) | semua lulus | `20261209-090733-test-image-backend-9009` |
| Tes image UI: `ImageLoaderTests` 5, `ImageStorageTests` 9 | semua lulus | `20261209-091024-test-image-ui-cd83` |
| Regresi backend penuh: `Em.Libs.Tests` 282, `Em.Api.Core.Tests` 322, `Em.Api.Core.IntegrationTests` 181 (4 skip) | lulus | `20261209-091511-test-multi-database-regression-8237` |
| Regresi UI penuh: `Em.Ui.Core.Tests` 102, `Em.Ui.Wpf.Core.Tests` 395 lulus; `Em.Ui.Wpf.Controls.Tests` 115 lulus, **1 gagal** | lihat catatan | `20261209-091823-test-ui-full-regression-56f6` |
| Smoke HTTP `image-storage-smoke`, 39 cek (unggah TIFF, variant profile dan manual, unduh, thumbnail, 415, public link beserta header/Range/304, halaman folder, redirect, sitemap, 404 `no-store`, jalur modul, hapus, restore, purge) | semua lulus | `20261209-091439-smoke-image-storage-0b11` |
| Skema ke target development remote | terpasang, 8 tabel + 2 view | `20261209-091639-install-image-sql-dev-…-9658` |

Catatan kegagalan regresi: `DocumentsBoundaryTests.Documents_assembly_references_only_framework_and_engine_assemblies`
menolak referensi FontAwesome pada assembly `Em.Ui.Wpf.Controls`. Proyek itu dan tesnya tidak disentuh plan ini
(tidak ada diff sejak sebelum langkah A); kegagalan sudah ada sebelumnya dan tidak diperbaiki di sini.

### Belum diverifikasi

- Render dan interaksi GUI WPF (Image Storage Manager, Image Editor, picker, `ImageView`, layar Test Images): tidak
  dijalankan sesuai aturan uji visual.
- `ImageView` MAUI di perangkat/emulator: hanya build.
- Image container (Alpine) dengan Magick.NET: tidak di-build; Dockerfile hanya mendapat komentar.
- HEIC: hanya deteksi header yang dites, tanpa berkas HEIC sungguhan.
- `Em.Api` terhadap database lokal yang sudah ada: keduanya belum menjalankan
  `updates/20261021-CtnDeployImageRef.sql` (di luar plan), sehingga smoke memakai database sementara yang dibuat dari
  skrip instalasi lengkap lalu dihapus.

### Skema terpasang

`tables/130-image.sql`, `views/vi_Image.sql`, `views/vi_ImageVariant.sql` pada SQL Server lokal (dua database), MySQL
lokal dan target development remote. Target yang diperlakukan sebagai produksi **tidak** disentuh; host di sana wajib
menjalankan tiga skrip itu sebelum memakai backend baru.

### Keputusan di luar plan

- Nama bucket dapat diatur host: `ImageStorageOptions.BucketName` (bawaan `image-storage`).
- `ImageStorageDbContext` tersendiri; `ImageStorageServices` hanya `RequireAdmin()` lalu meneruskan ke `IImageStore`.
- Claim penanda `Image Storage Manager Access` hanya untuk menampilkan menu di client; tidak memberi hak. Navigasi
  Image Editor tanpa claim, kemampuannya dari `IImageClient`.
- Variant `Outdated` tetap melayani hasil lama sampai hasil baru siap; `Processing` dipulihkan saat startup.
- Kunci object: `<imageId>/original`, `<imageId>/v/<variantId>`, `<imageId>/thumb`.
- Keunikan nama diperiksa di kode; variant profile yang diedit per image menjadi Manual; ganti format variant yang
  punya public link ditolak 409; batch maksimal 500; tag huruf kecil.
- Setelan tambahan `AreaLimitMegapixels` dan `DiskLimitMb`.
- Jalur publik mengikuti saklar service Object Storage; 404 dari gerbang itu juga `Cache-Control: no-store`.
- `licenses/Magick.NET-NOTICE.txt` didaftarkan `owned` di peta sync dan ikut dipaketkan ke `EmSys.Api.Core`.
- `ImageView` mendapat properti tambahan `IsThumbnail`, `Version`, `State`; picker menampilkan tile.
- Daftar di manager memakai ListBox bertema (bukan MatrixGrid); aksi Tags satu dialog teks; Move public folder
  meminta teks path; editor variant berupa panel kanan sempit; crop digambar dengan drag; editor profile tanpa
  pratinjau crop.
- Contoh `Em.Test`: unggah/lihat/hapus saja, claim `Use Test Images`, owner `Em Test`, profile `emtest-artwork`.
- Tes endpoint publik berada di `Em.Api.Core.IntegrationTests` (endpoint butuh database), bukan `Em.Api.Core.Tests`.
- Penolakan non-admin dites di tingkat service (403/401).
- Bug yang ditemukan tes: warning SVG untuk internal subset DOCTYPE tidak pernah muncul karena XML reader melewati
  DTD; ditambah pemindaian teks `HasInternalSubset`.
- Konstruktor publik `ImageStorageManagerVm(IImageStorageServices)` ditambahkan untuk tes.
- Langkah C, D, E satu commit.
- Release note: versi tertinggi tanpa tag adalah `0.1.0-alpha.22`. Berkas `EmSys.Libs` dan `EmSys.Ui.Wpf.Core` ditambah;
  `EmSys.Api.Core`, `EmSys.Ui.Core`, `EmSys.Ui.Maui.Core` dibuat baru; `EmSys.Ui.Wpf.Controls` tidak berubah oleh fitur
  ini. **Akibatnya set release note alpha.22 kini lengkap untuk semua paket: merge ke `main` akan memicu rilis
  `0.1.0-alpha.22`.**
