# Plan: OAuth authorization server dan modul SPA

- **Tanggal:** 2026-12-09
- **Pelaksana:** Claude Code
- **Status:** belum dieksekusi. Eksekusi menunggu perintah pengguna **dan** selesainya plan MCP Server (lihat Prasyarat).
- **Branch:** `oauth-server`, dibuat dari `work-bench`.
- **Plan pasangan:** produk pemakai engine punya plan host sendiri di repo produknya, yang menyalakan fitur
  ini, memasang skema di database pengembangannya, dan menyediakan host uji untuk tahap 11.

Semua keputusan di bawah sudah final (hasil interview pengguna 2026-12-09). Selama eksekusi jangan bertanya
lagi; bila muncul hal yang tidak tercakup, ambil pilihan yang paling konsisten dengan plan ini dan catat di
laporan eksekusi. Dua titik berhenti yang memang disengaja: persetujuan mockup (langkah 0) dan pencocokan
tahap 7 dengan server MCP.

## Tujuan

Engine menjadi *authorization server* OAuth 2.1 untuk server MCP, dengan halaman login dan izin yang dibuka
di browser. Halaman itu adalah aplikasi pertama modul SPA (`/spa/oauth`) dan sekaligus aplikasi contohnya.
Client yang harus bisa tersambung: Claude Code, Codex, claude.ai (termasuk Claude Desktop lewat custom
connector) dan ChatGPT.

## Prasyarat dan batas

- **Server MCP dibangun lebih dulu** lewat plannya sendiri (identitas robot, satu titik pemeriksaan identitas).
  Plan ini dieksekusi setelah plan itu di-merge ke `work-bench`. Sebelum mulai, cocokkan tahap 7 dengan
  server MCP yang jadi dan perbarui bagian tahap 7 di berkas ini; perbedaan dicatat di laporan.
- Di luar plan: OpenID Connect, faktor kedua, forgot password (`/spa/account`), resource selain server MCP,
  layar izin di MAUI, terjemahan halaman, pemasangan lebih dari satu instance per database, cara routed
  modul SPA (hanya disiapkan bentuk registrasinya), JWKS.
- Tanpa library OAuth pihak ketiga. OpenIddict sudah dipertimbangkan dan ditolak.
- Gerbang `/api` dan login WPF/MAUI tidak diubah.

## Aturan pengerjaan

- Langkah pertama eksekusi: catat di `CLAUDE.md` pengecualian "commit pekerjaan OAuth di branch `oauth-server`"
  (keputusan pengguna 2026-12-09), lalu buat branch. Semua commit masuk ke branch itu. Tidak ada push.
  Merge ke `work-bench` setelah tahap 11 dan atas perintah pengguna.
- **Kode dulu.** Tahap 1 sampai 8 adalah tahap kode. Tiap tahap ditutup dengan build tanpa error (tiga
  solution lewat RunBay, output verbose) lalu satu commit. Tidak ada tes, harness, atau review di antara
  tahap kode. Tahap 9 sampai 11 baru dijalankan setelah tahap 8 selesai.
- Bila pekerjaan berhenti di tengah, kondisi terakhir harus tetap bisa di-build; laporkan tahap yang sudah
  dan belum.
- Ikuti aturan repo: komentar, XML doc, teks UI dan panduan berbahasa Inggris; XML doc untuk semua member
  public/protected; skema dual MSSQL dan MySQL dengan nama berkas dan objek yang sama; SQL khusus database
  lewat dialect; nilai `ta_Meta` wajib punya default; dialog memakai `EmWindow`; action GET hanya parameter
  sederhana; tidak menyebut nama produk, alamat server, atau secret.
- Harness dan fixture di `..\.artefacts\em-system\scripts\`, skrip pelaksananya sebagai action RunBay.
  Uji GUI hanya atas konfirmasi pengguna.
- Tidak menambah release note NuGet versi baru.

## Rancangan

### Modul SPA

- Alamat `/spa/<nama-app>/`, publik, tanpa gerbang login engine. Blazor static SSR saja. `Em.Api.Core`
  memakai `Microsoft.NET.Sdk.Razor`.
- **Cara entry:** satu komponen akar per aplikasi dirender untuk semua alamat di bawah prefiksnya; sisa path
  menjadi parameter; form ditangani handler aplikasi dengan pemeriksaan antiforgery eksplisit. Bentuk
  registrasi disusun supaya cara routed bisa ditambahkan nanti tanpa mengubah aplikasi yang ada; kode cara
  routed tidak ditulis.
- Registrasi per aplikasi saat builder (nama, komponen akar, assembly aset, handler). Aplikasi milik engine
  didaftarkan oleh fitur pemiliknya, bukan oleh host.
- Aset aplikasi berupa embedded resource, dilayani di bawah prefiks dengan `ETag`, `Last-Modified` dan 304.
  Bundel CSS isolation ditanam lewat target build. Script framework Blazor dilayani engine di bawah prefiks
  aplikasi dari paket aset framework.
- `/spa` dan `/.well-known` ditambahkan ke prefiks yang dicadangkan `AddPublicEndpoint`.
- **Gerbang nonaktif:** aplikasi nonaktif menjawab 404 untuk seluruh prefiksnya, berlaku tanpa restart.
  Status di `ta_Meta`, satu dokumen berisi daftar nama aplikasi nonaktif; key kosong berarti semua aktif.
- **SPA Manager (WPF):** daftar aplikasi dari registrasi (nama, alamat dengan tombol copy, status). Claim
  `SPA Manager Access` untuk membuka; mengubah status hanya admin. Perubahan status dicatat di audit
  (`System.`). Konfirmasi menonaktifkan `oauth` menyebut bahwa seluruh OAuth server mati dan token yang
  beredar ditolak.
- Acuan pembuktian: harness `..\.artefacts\em-system\scripts\spa-smoke\` (34 pemeriksaan lulus).

### Menyalakan

- `builder.AddOAuthServer(o => ...)`, mati secara bawaan. Tanpa panggilan itu tidak ada endpoint, halaman,
  claim, maupun tab. Panggilan itu mendaftarkan aplikasi SPA `oauth`.
- Setelan: masa berlaku access token (bawaan 15 menit, maksimum 60 menit), masa menganggur refresh token
  (bawaan 30 hari), batas mutlak izin (bawaan 90 hari, maksimum 365 hari), branding (lihat Branding).
- Startup menolak jalan bila tabel OAuth belum ada.
- Fitur lain mendaftarkan resource lewat builder (alamat relatif terhadap public address, daftar scope).

### Public address dan issuer

- Disimpan di `ta_Meta`; default kosong. Selama kosong, semua endpoint OAuth menjawab 404 dan startup tidak
  gagal.
- Hanya diatur dari tab OAuth di User Manager, oleh admin. Isian terisi otomatis dari alamat active server
  connection client bila belum pernah disimpan.
- Server menerima HTTPS, atau HTTP ke loopback. Issuer adalah alamat itu tanpa path. Semua alamat yang
  ditulis server memakai nilai ini, bukan header request.
- Mengganti alamat meminta konfirmasi (client harus menyambung ulang) dan dicatat di audit.

### Alamat

| Alamat | Isi |
| --- | --- |
| `/spa/oauth/` | Halaman: login, izin, hasil/error, kelola izin, client belum disetujui, keluar |
| `/spa/oauth/authorize` | Pintu masuk alur |
| `/spa/oauth/token` | Tukar kode, refresh |
| `/spa/oauth/register` | Pendaftaran client dinamis |
| `/spa/oauth/revoke` | Pencabutan token |
| `/.well-known/oauth-authorization-server` | Metadata (RFC 8414), dilayani engine, mati bersama aplikasi `oauth` |

Endpoint protokol tidak memakai cookie sesi maupun antiforgery; aplikasi membedakannya dari halaman
berdasarkan path. Metadata mengiklankan `code_challenge_methods_supported: ["S256"]`,
`client_id_metadata_document_supported: true`, `registration_endpoint`, `revocation_endpoint`,
`authorization_response_iss_parameter_supported: true`, `grant_types_supported` (authorization code dan
refresh token), `response_types_supported: ["code"]`, `scopes_supported`, dan cara autentikasi token endpoint
(`none`, `client_secret_post`, `client_secret_basic`).

### Profil protokol

- Hanya authorization code dengan PKCE `S256`, ditambah refresh token. `plain` ditolak. Tanpa implicit,
  password, client credentials, device code.
- Kode otorisasi: sekali pakai, paling lama 60 detik, terikat ke client, redirect URI, resource dan code
  challenge. Kode yang dipakai dua kali mencabut izin yang terbit darinya.
- Refresh token diganti setiap dipakai. Refresh token lama yang dipakai lagi mencabut izin itu.
- Jawaban authorize, termasuk error, menyertakan `iss`.
- Redirect URI dicocokkan persis, kecuali port pada alamat loopback.
- Parameter `resource`: harus resource terdaftar. Tanpa `resource`: dipakai resource terdaftar bila tepat
  satu, ditolak bila lebih. Resource pada permintaan token harus sama dengan saat authorize.
- Pencabutan (RFC 7009) untuk refresh token; mencabutnya mencabut izinnya.

### Token

- Access token: JWT bertanda tangan kunci RSA server yang sama dengan token sesi, header `typ` berbeda dari
  token sesi, berisi `iss`, `aud` (alamat resource), `client_id`, `scope`, `sub` (id user), id izin, `exp`,
  `jti`. Tidak punya baris di tabel sesi login, sehingga gerbang `/api` menolaknya tanpa diubah.
- Refresh token: nilai acak, hanya hash yang disimpan, di tabel OAuth.
- Setiap token berlaku untuk tepat satu resource.
- Layanan validasi untuk resource server (dipakai server MCP): tanda tangan, masa berlaku, issuer, audience,
  izin aktif, client tidak diblokir, user aktif, aplikasi `oauth` aktif. Diperiksa pada setiap request.
- Menonaktifkan user, menghapus user, atau mengganti password mencabut semua izin dan sesi browser OAuth
  user itu, lewat satu fungsi engine yang juga mencabut sesi login.

### Client

- **CIMD:** `client_id` berupa URL HTTPS dengan path. Dokumen diambil hanya lewat HTTPS ke alamat publik
  (alamat privat, link-local dan loopback ditolak, diperiksa setelah resolusi DNS), tanpa mengikuti redirect,
  maksimum 5 KB, batas waktu 5 detik, cache paling lama 24 jam. `client_id` harus sama persis dengan URL
  dokumen; wajib ada `client_id`, `client_name`, `redirect_uris`.
- **DCR (RFC 7591):** endpoint terbuka, dibatasi per alamat IP, menerima `application_type`. Pendaftaran yang
  tidak pernah menghasilkan izin dihapus otomatis setelah 7 hari oleh pekerjaan latar.
- **Admin:** didaftarkan dari tab OAuth, boleh diberi client secret (hanya hash yang disimpan; nilai asli
  tampil sekali).
- CIMD dan DCR hanya menghasilkan public client. Bila tahap 11 membuktikan salah satu client wajib menuntut
  secret lewat DCR, catat sebagai temuan dan jangan mengubah keputusan ini tanpa pengguna.
- **Status:** aktif, menunggu, diblokir. Client CIMD/DCR langsung aktif bila semua redirect URI-nya lolos
  aturan di bawah; bila tidak, menunggu persetujuan admin dan user melihat halaman "client belum disetujui".
  Memblokir client langsung mematikan semua izin dan tokennya.
- **Redirect URI:** loopback (`http://127.0.0.1`, `http://[::1]`, `http://localhost`, port bebas, path persis)
  selalu boleh. HTTPS hanya bila host-nya ada di daftar host tepercaya. Skema lain dan HTTP bukan loopback
  ditolak.
- **Host tepercaya:** dokumen di `ta_Meta`; default `claude.ai`, `claude.com`, `chatgpt.com`. Admin menambah
  dan menghapus.

### Scope, izin dan login

- Tahap 7 mendaftarkan resource server MCP dengan scope `mcp.read` dan `mcp.write` (`mcp.write` hanya berlaku
  bersama `mcp.read`).
- **Halaman izin selalu ditampilkan**, tanpa "jangan tanya lagi". Isinya: nama client, host tujuan redirect
  (peringatan tambahan bila loopback), resource tujuan, daftar scope dengan baris tulis yang bisa dimatikan
  (baris baca tidak), peringatan bila user ber-saklar admin, tombol setuju dan tolak. Scope yang diberikan
  dikembalikan ke client.
- Menyetujui lagi untuk client dan resource yang sama mengganti izin lama (izin lama dicabut).
- Izin berakhir pada batas mutlak; refresh token berakhir pada batas menganggur.
- **Login:** akun Em dengan password, memakai logika sign-in engine. Akun sistem (admin bawaan, debugger)
  ditolak dengan pesan yang sama seperti password salah; debug token tidak diterima. User nyata ber-saklar
  admin boleh. Alur disusun sebagai urutan langkah (password, lalu izin) agar langkah verifikasi bisa
  disisipkan kelak.
- **Sesi browser:** 8 jam sejak login, tidak diperpanjang, tanpa "ingat saya". Cookie `Path=/spa/oauth/`,
  `HttpOnly`, `Secure`, `SameSite=Lax`, berisi nilai acak yang hanya disimpan hash-nya. Keluar menghapusnya.
- **Perlindungan login:** 10 percobaan per alamat IP per menit (429). Setelah 5 kegagalan berturut-turut per
  akun, ditahan 1 menit; tiap 5 kegagalan berikutnya menggandakan jeda sampai 15 menit; berhasil mengembalikan
  ke nol; tanpa kunci permanen. Hitungan disimpan di memori proses (satu instance). Pesan gagal selalu sama.
- **Pembatasan laju lain:** endpoint token 60 permintaan per alamat IP per menit; pendaftaran client 10 per
  alamat IP per jam. Keduanya konstanta bernama di satu tempat.
- **Kelola izin sendiri:** setelah login, user melihat izinnya yang masih berlaku (nama client, host tujuan
  redirect, resource, scope, waktu disetujui, waktu berakhir) dengan cabut per baris dan "cabut semua".
- Halaman dikirim dengan `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY` dan Content Security Policy
  (lihat Branding).

### Penyimpanan

Skrip `doc/sqlscript/mssql/tables/130-oauth.sql` dan padanannya di `doc/sqlscript/mysql/tables/`, mengikuti
Dahlia Convention (kunci ULID `char(26)`, kolom standar, FK hanya ke berkas yang sama atau `010-core.sql`).
View satu berkas per objek di `views/`. Skrip idempotent, tanpa seed.

| Tabel | Isi |
| --- | --- |
| `ta_OAuthClient` | Identitas client (id publik unik), nama, cara terdaftar (CIMD/DCR/admin), redirect URI, jenis aplikasi, hash secret, status, terakhir dipakai; rincian lain di `json_object` |
| `ta_OAuthGrant` | Izin user per client: `cUserId`, client, resource, scope, waktu disetujui, batas mutlak, status, alasan dicabut |
| `ta_OAuthCode` | Kode otorisasi: hash kode, client, user, redirect URI, resource, scope, code challenge, kedaluwarsa, waktu dipakai, izin yang terbit |
| `ta_OAuthToken` | Refresh token: hash, izin, kedaluwarsa menganggur, status, token pengganti |
| `ta_OAuthSession` | Sesi browser: hash, `cUserId`, kedaluwarsa, status |

View: `vi_OAuthClient` (tanpa hash secret, dengan jumlah izin aktif) dan `vi_OAuthGrant` (dengan nama user dan
nama client). Pekerjaan latar membersihkan kode, token, sesi dan pendaftaran DCR yang kedaluwarsa. Key
`ta_Meta` beserta default-nya (public address, host tepercaya, aplikasi SPA nonaktif) ditulis di panduan.

### Layar WPF

- **User Manager, tab baru OAuth** di kanan tab Robots, tampil bila server mengiklankan OAuth. Berisi
  Public address (dengan pemberitahuan bila berbeda dari koneksi aktif, dan peringatan bila kosong) dan
  pemilih tiga daftar: **Clients** (nama, cara terdaftar, redirect URI, status, terakhir dipakai, jumlah yang
  menunggu; aksi setujui, tolak, blokir, buka blokir, daftarkan client), **Grants** (user, client, resource,
  scope, disetujui, berakhir; saring per user dan client; aksi cabut), **Trusted hosts** (tambah, hapus).
- **User Editor, tab baru OAuth:** izin user yang sedang dibuka, dengan tombol cabut. Akun sistem tanpa tab ini.
- Layout mengikuti tab Robots dan User Editor yang ada; tanpa mockup. MAUI tidak mendapat layar.
- **Hak:** kedua tab butuh `User Manager Access` dan `OAuth Manager Access`; server memeriksa keduanya.
  Pemegang claim boleh melihat, mencabut izin, memblokir client. Hanya admin: menyetujui dan menolak client,
  membuka blokir, mendaftarkan client, mengubah host tepercaya, menyimpan Public address.
- Kontrak layanan di `Em.Libs`, proxy di `Em.Ui.Core`, mengikuti konvensi nama action.

### Branding

- Diatur per aplikasi lewat `AddOAuthServer`; tidak ada setelan branding bersama di modul SPA.
- Dua tingkat, keduanya opsional: **nilai branding** (nama produk, logo, warna aksen) dan **kerangka halaman**
  (satu komponen Razor dari host yang membungkus isi; menerima judul dan jenis halaman).
- Seluruh isi halaman dirender engine dan tidak bisa diganti host. Panduan menyatakan kerangka tidak boleh
  menyembunyikannya.
- Aset kerangka host ditanam di assembly host dan dilayani di bawah `/spa/oauth/` pada sub-path khusus.
  CSP hanya mengizinkan gaya, gambar dan font dari prefiks sendiri, script hanya milik engine.
- **Bawaan:** branding Em System, dua tema mengikuti `prefers-color-scheme`, tanpa tombol ganti tema. Semua
  teks berbahasa Inggris.

### Audit dan log

- Audit engine grup `System.`: login OAuth berhasil dan gagal (cara login "oauth"), izin diberikan, izin
  dicabut (oleh user, admin, sistem, atau karena pemakaian ulang token), client didaftarkan, disetujui,
  ditolak, diblokir, dibuka; host tepercaya diubah; Public address diubah.
- Kegagalan protokol (PKCE salah, redirect tidak cocok, kode dipakai ulang) masuk log telemetry dengan id
  client, tanpa nilai rahasia.

## Tahap

### 0. Mockup halaman (titik berhenti)

Mockup FigCraft high fidelity di `doc/design/` untuk halaman `/spa/oauth`: login, izin (dengan dan tanpa
peringatan loopback/administrator), hasil dan error, kelola izin, client belum disetujui; tema terang dan
gelap, branding Em System. Baca `doc/design/CLAUDE.md` lebih dulu. **Tunggu persetujuan pengguna** sebelum
tahap 2. Tahap 1 boleh dikerjakan sambil menunggu.

### 1. Modul SPA

SDK Razor di `Em.Api.Core`; registrasi aplikasi; cabang pipeline `/spa` dengan urutan middleware tetap
dijaga engine; aset tertanam dan script framework; gerbang nonaktif; prefiks dicadangkan; layanan dan layar
SPA Manager dengan claim dan audit; kemampuan nilai branding dan kerangka halaman sebagai bagian registrasi
aplikasi milik engine. Commit.

### 2. Aplikasi `/spa/oauth`: login

`AddOAuthServer`; komponen akar dan halaman login, keluar, error, sesuai mockup; sesi browser; perlindungan
login; header keamanan; tampilan bawaan. Skrip tabel `ta_OAuthSession` masuk di tahap 3, jadi tahap ini
menulis modelnya dan tahap 3 melengkapi skema. Commit.

### 3. Penyimpanan dan endpoint protokol

Skrip tabel dan view MSSQL dan MySQL; entity dan registrasi DbSet; pemeriksaan skema saat startup; Public
address di `ta_Meta`; registrasi resource; endpoint authorize, token, revoke; metadata `/.well-known`;
penerbitan dan layanan validasi token; pekerjaan latar pembersih; fungsi pencabutan saat user dinonaktifkan,
dihapus, atau ganti password. Commit.

### 4. Pendaftaran client

CIMD dengan pengaman pengambilan dokumen dan cache; endpoint DCR dan pembersihannya; pendaftaran admin dan
client secret; status client; aturan redirect; host tepercaya; pembatasan laju token dan pendaftaran. Commit.

### 5. Halaman izin dan kelola izin

Halaman izin, hasil, client belum disetujui, kelola izin sendiri; penggantian izin lama; sambungan authorize
ke login dan izin. Commit.

### 6. Tab OAuth di WPF

Kontrak dan layanan manajemen, proxy client, tab OAuth di User Manager dan User Editor, Public address,
pemeriksaan hak di server. Module uji mendaftarkan satu resource contoh bila diperlukan untuk memperlihatkan
alur. Commit.

### 7. Sambungan ke server MCP

Cocokkan dulu dengan server MCP yang jadi. Isi yang diputuskan: server MCP mendaftarkan dirinya sebagai
resource dengan `mcp.read` dan `mcp.write`; dokumen Protected Resource Metadata (RFC 9728) di `/.well-known/`
dan jawaban 401 yang menunjuknya serta menyebut kedua scope; titik pemeriksaan identitas menerima token
OAuth di samping token robot, jenis ditentukan dari token; sebuah tool bisa dipanggil hanya bila backend,
saklar global, saklar tool (dan saklar tulis), scope, dan claim user semuanya mengizinkan; daftar tool
disaring dengan aturan yang sama dan tiap panggilan diperiksa ulang; tanpa `mcp.write` tool Write tidak
muncul dan panggilannya dijawab 403 `insufficient_scope`; grant robot tidak berlaku untuk token user; tool
Write dieksekusi langsung sebagai user pemilik token; log aktivitas mencatat nama client dan id izin, audit
data menyertakan penanda client; pilihan identitas "user" di MCP Manager kehilangan label under construction
dan hanya tersedia bila OAuth server menyala; tombol "Copy add MCP" mendapat varian tanpa token; server MCP
memakai Public address; menyalakan identitas "user" tanpa OAuth server ditolak saat startup; aplikasi `oauth`
nonaktif membuat server MCP menolak token OAuth (401), token robot tidak terpengaruh. Commit.

### 8. Audit, panduan, catatan

Entri audit dan log; panduan `doc/engine/engine-spa.md` dan `doc/engine/engine-oauth.md` (tujuan,
mengaktifkan, setelan, key `ta_Meta` dan default, hak akses, skema dan urutan skrip, branding, batasan satu
instance) ditautkan dari `doc/engine/README.md`; pembaruan panduan User Manager dan MCP; pembaruan
`CLAUDE.md`. Commit. Build ketiga solution harus bersih sebelum lanjut.

### 9. Tes otomatis dan harness

- Tes xUnit di `tests/`: setiap penolakan profil protokol (PKCE salah, tanpa PKCE, `plain`, kode kedaluwarsa,
  kode dipakai dua kali dan pencabutannya, redirect tidak cocok, resource tidak terdaftar atau berbeda,
  refresh token lama dipakai lagi, client diblokir atau menunggu, user nonaktif, aplikasi nonaktif, Public
  address kosong); aturan redirect dan host tepercaya; pengaman CIMD (alamat privat, redirect, ukuran, batas
  waktu); DCR dan pembersihannya; perlindungan login; pemeriksaan hak layanan manajemen; token OAuth ditolak
  gerbang `/api`; tes integrasi SQL Server untuk penyimpanan; tes view model dan pemuatan XAML tanpa render.
- Skema MySQL dipasang dan diuji di database uji MySQL.
- Harness console `..\.artefacts\em-system\scripts\oauth-smoke\` berperan sebagai client OAuth terhadap API
  lokal: alur lengkap dengan DCR dan CIMD, refresh, pencabutan, dan tiap penolakan lewat HTTP.
- Perbaiki temuan, commit.

### 10. Review keamanan

Review terpisah atas endpoint authorize dan token, penanganan redirect, pengambilan CIMD, sesi browser dan
antiforgery, dengan daftar periksa dari OAuth 2.1 dan bagian keamanan spesifikasi otorisasi MCP 2026-07-28.
Temuan dan perbaikannya dicatat di laporan; perbaikan di-commit.

### 11. Pengujian dengan client sungguhan

Pada host uji beralamat HTTPS publik dari plan host: Claude Code, Codex, claude.ai dan ChatGPT masing-masing
tersambung, melihat daftar tool sesuai scope, memanggil satu tool Read dan satu tool Write, lalu izinnya
dicabut dan akses berhenti. Catat cara pendaftaran yang dipakai tiap client dan apakah ia menerima public
client. Langkah yang butuh akun dan klik di layanan pihak ketiga dilakukan pengguna; agent menyiapkan
langkahnya dan memeriksa sisi server. Bila host uji atau akun belum tersedia, tahap ini dicatat tertunda dan
merge menunggu.

## Selesai berarti

- Build ketiga solution bersih; tes tahap 9 lulus; temuan tahap 10 tertutup atau dicatat dengan alasannya.
- Keempat client tersambung di tahap 11, atau tahap 11 tercatat tertunda dengan sebabnya.
- Panduan engine ditulis dan cocok dengan kode.
- Laporan eksekusi di `doc/report/oauth-server.md`: tahap yang selesai, keputusan yang diambil di luar plan,
  hasil uji, verifikasi yang tertunda (termasuk uji GUI), dan langkah manual untuk pengguna.
- Berkas ini dipindah ke `plan/executed/`.
