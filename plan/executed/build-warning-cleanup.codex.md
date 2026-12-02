# Bersihkan warning compiler engine dan cegah regresi XML doc

Tanggal: 2026-10-26, direvisi 2026-12-03 untuk eksekusi Codex
Status: dieksekusi 2026-12-03
Laporan: [build-warning-cleanup.md](../../doc/report/build-warning-cleanup.md)
Pelaksana: Codex

## Latar

Build library engine dari host pemakai pada 26 Oktober 2026 menghasilkan ±409 warning compiler unik,
seluruhnya dari engine (`Em.Ui.Core`, `Em.Ui.Wpf.Core`):

| Kode | Jumlah | Contoh |
| --- | --- | --- |
| CS1591 | ±403 | member public tanpa XML doc, mis. `ReleaseSettingsDialogVm.SaveCommand()`, `ReleaseManagerVm.CopyInstallLinkCommand()` |
| CS1573 | 4 | parameter `profile` tanpa `<param>` di `ReleaseSync.SyncAsync` dan `ReleaseVerifier.VerifyAsync` |
| CS0108 | 2 (satu member, dua tahap build WPF) | `ReleaseSettingsDialogVm.IsBusy` menyembunyikan `NotifyPropertyBase.IsBusy` |

Angka di atas **sudah lama**. Sejak itu engine banyak berubah (MatrixGrid/`Em.Ui.Wpf.Controls`, MySQL,
BMM, approval). Angka acuan eksekusi adalah hasil baseline langkah 1, bukan tabel ini.

Aturan `CLAUDE.md` mewajibkan XML comment bahasa Inggris untuk member public/protected library paket
(`GenerateDocumentationFile`, CS1591 tidak di-`NoWarn`), tetapi build belum menegakkannya.

## Keputusan final (pengguna 2026-10-26, dilengkapi 2026-12-03)

| # | Topik | Keputusan |
| --- | --- | --- |
| K1 | Cakupan | **Semua solution em-system**: `src/backend/Em.Api.slnx`, `src/frontend/Em.Ui.Wpf.slnx`, dan `src/frontend/Em.Ui.Maui.slnx` bila workload `maui-android` terpasang. Bersihkan semua warning **compiler C#** (`CS*`) pada project di `src/` (library, host, `Em.Api.Core.Analyzers`, module contoh `src/modules/Em.Test`). Project di `tests/` ikut bila warningnya muncul di build solution yang sama. Warning NuGet/SDK/analyzer pihak ketiga yang tidak bisa diperbaiki dari kode dicatat di laporan, tidak di-`NoWarn` tanpa alasan tertulis. |
| K2 | CS0108 `IsBusy` | Tambahkan keyword **`new`** pada `ReleaseSettingsDialogVm.IsBusy` (`public new bool IsBusy => Busy \|\| Android.Busy;`) bila masih ada. Perilaku dan binding tidak berubah. Kasus CS0108 lain: pakai `new` bila penyembunyian disengaja dan perilakunya tetap; bila tidak jelas, tetap `new` dan catat di laporan. |
| K3 | Cegah regresi | Setelah bersih, **CS1591 dan CS1573 menjadi error** pada keenam library paket yang memakai `GenerateDocumentationFile`: `Em.Libs`, `Em.Api.Core`, `Em.Ui.Core`, `Em.Ui.Wpf.Core`, `Em.Ui.Wpf.Controls`, `Em.Ui.Maui.Core`. Tulis `<WarningsAsErrors>$(WarningsAsErrors);CS1591;CS1573</WarningsAsErrors>` **di `.csproj` masing-masing**, di `PropertyGroup` yang sama dengan `GenerateDocumentationFile` (properti itu diset di `.csproj`, jadi kondisi di `Directory.Build.props` tidak akan melihatnya). Tambahkan satu kalimat di `doc/engine/build.md` bagian `## XML documentation {#xml-docs}` bahwa build library paket gagal bila member public/protected tidak punya XML doc atau `<param>`. |
| K4 | Commit | **Commit per langkah** di branch `work-bench`, pesan commit bahasa Inggris, **tanpa push**. Periksa branch aktif sebelum commit; bila bukan `work-bench`, jangan commit dan laporkan. Tidak ada release note NuGet baru (perubahan hanya dokumentasi, `new` dan setting build). |
| K5 | Kode hasil sync MatrixGrid | **Jangan menyunting** berkas hasil sync (folder `Controls`, `Editors`, `Editing`, `Documents` di `Em.Libs`, folder control di `Em.Ui.Wpf.Controls`, tes hasil salinan, `licenses/`; lihat `scripts/sync-matrixgrid/map.json`). MatrixGrid sudah menjadikan CS1591 error, jadi berkas ini seharusnya bersih. Bila tetap ada warning di berkas hasil sync: biarkan, catat file/kode/jumlahnya di laporan sebagai pekerjaan di repo MatrixGrid, dan **jangan pasang K3 pada project itu** bila warning tersebut CS1591/CS1573 (catat di laporan). Project lain tetap mendapat K3. |
| K6 | Verbosity RunBay | Semua build/test lewat RunBay memakai output **verbose** (`-v:n`, `--verbosity normal`); jangan `-v:q`, jangan redirect output hanya ke berkas, jangan filter yang membuang progres. Ringkasan warning dibuat **setelah** build dari salinan log (`Tee-Object`), output build tetap tampil penuh di console. Cetak baris penanda `Write-Output "=== ..."` sebelum tiap langkah. Script diakhiri `exit $LASTEXITCODE` (atau kode gagal gabungan). |
| K7 | Laporan | Bila langkah ditolak policy, ikuti aturan "Tindakan terblokir policy" di `CLAUDE.md`. Bila pekerjaan berhenti di tengah (mis. kuota), pastikan kondisi terakhir tetap bisa di-build, commit langkah yang sudah selesai, dan catat langkah yang belum di laporan. |

## Aturan penulisan XML doc

- Bahasa Inggris, mengikuti perilaku kode sebenarnya; jangan mengulang nama member saja.
- Handler command MVVM dan pasangannya cukup satu kalimat `<summary>`:
  - `XxxCommand()` → apa yang dilakukan command itu bagi pengguna (mis. "Saves the profile and closes the dialog.").
  - `XxxCommandAllowed()` → kapan command boleh dijalankan (mis. "Returns true when no operation is running and a key is selected.").
- Properti bindable: arti nilainya bagi tampilan/VM, bukan "Gets or sets X" kosong.
- Member override/implementasi interface yang dokumentasinya sudah ada di base/interface: pakai `/// <inheritdoc />`.
- `<param>` untuk setiap parameter bila member sudah punya `<param>` lain (CS1573).
- Jangan mengubah signature, visibilitas, atau perilaku untuk menghindari warning (mis. menjadikan member `internal`),
  kecuali member itu jelas tidak dipakai di luar assembly **dan** tidak dibinding XAML; kasus seperti itu dicatat di
  laporan, bukan diubah.
- Komentar lama berbahasa Indonesia pada member yang disentuh diterjemahkan sekalian (aturan `CLAUDE.md`).
- Jangan menulis nama produk/modul bisnis, server, database atau path mesin di komentar (repo publik).

## Action RunBay

App RunBay: `em-system` (working directory root repo). Action yang sudah ada dan dipakai ulang:

- `build-wpf-solution` — build `Em.Ui.Wpf.slnx` (`-v:n`).
- `build-maui-solution` — build `Em.Ui.Maui.slnx` (butuh workload `maui-android`).
- `test-engine-solutions` — build + `dotnet test` `Em.Api.slnx` dan `Em.Ui.Wpf.slnx`.

Action baru yang dibuat di langkah 1 (cek `get_app` dulu agar tidak duplikat; perbarui bila sudah ada):

- id `build-warnings`, nama **"Build all solutions (warnings)"**, `when_running` = `reject`.
  Script PowerShell (isi langsung di action, bukan berkas `.ps1` di repo/artefak):
  - `$ErrorActionPreference = 'Stop'`, `$env:MSBUILDDISABLENODEREUSE = '1'`, `$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'`.
  - Folder log di `..\.artefacts\em-system\scripts\build-warnings\out\` (buat bila belum ada); jangan menulis ke repo.
  - Untuk tiap solution (`src/backend/Em.Api.slnx`, `src/frontend/Em.Ui.Wpf.slnx`, dan `src/frontend/Em.Ui.Maui.slnx`
    hanya bila `dotnet workload list` memuat `maui-android`; bila tidak, cetak bahwa MAUI dilewati):
    `Write-Output "=== Building <sln> ..."` lalu
    `& dotnet build <sln> --no-incremental --disable-build-servers -v:n 2>&1 | Tee-Object -FilePath <log>`;
    simpan `$LASTEXITCODE` tiap build.
  - Setelah semua build: parse log dengan regex `warning (CS\d{4}):` untuk mengambil path file, kode dan project
    (`[...csproj]` di akhir baris). Normalisasi nama project dengan menghapus akhiran `_<acak>_wpftmp`, lalu hilangkan
    duplikat berdasarkan (file, baris, kolom, kode). Cetak tabel: total per kode, total per project, dan daftar
    lengkap warning unik. Cetak juga jumlah warning non-`CS` (NU*, NETSDK*, MSB*, analyzer) per kode.
  - Exit code: gagal bila salah satu build gagal; selain itu 0 (warning tidak menggagalkan action).
  - `--no-incremental` wajib agar warning tidak hilang karena project dianggap up-to-date.

## Langkah

Ikuti urutan "kode dulu, verifikasi di akhir": langkah 2–5 menulis kode per project; build penuh hanya di
langkah 1 dan 7. Build per project di antaranya boleh bila murah (lewat RunBay atau action yang ada), untuk
memastikan kondisi tetap bisa di-build sebelum commit.

1. **Baseline.** Baca `CLAUDE.md` em-system versi terbaru dan `CLAUDE.md` subfolder pada jalur yang disentuh.
   Pastikan branch `work-bench` dan working tree bersih (bila tidak bersih, jangan ikut meng-commit perubahan
   orang lain; catat di laporan). Buat action `build-warnings`, jalankan (`wait=true`, `timeout_seconds` cukup
   besar, mis. 1800), dan catat angka awal per kode dan project beserta run id di laporan.
2. **`Em.Libs` dan `Em.Api.Core`** beserta project lain di `Em.Api.slnx` (`Em.Api`, `Em.Api.Core.Analyzers`,
   module `Em.Test` sisi API, tes backend): bereskan semua warning compiler (K5 untuk berkas hasil sync). Commit.
3. **`Em.Ui.Core`**: bereskan. Commit.
4. **`Em.Ui.Wpf.Core`** (termasuk K2 dan CS1573 `profile` bila masih ada), **`Em.Ui.Wpf.Controls`** (bagian
   `owned` saja, K5), lalu project WPF lain di `Em.Ui.Wpf.slnx`. Commit.
5. **`Em.Ui.Maui.Core`** dan project MAUI lain bila workload tersedia; bila tidak tersedia, lewati, catat di
   laporan, dan jangan memasang workload. Commit bila ada perubahan.
6. **Kunci regresi (K3)**: tambahkan `WarningsAsErrors` di keenam `.csproj` (kecuali yang dikecualikan K5) dan
   kalimat di `doc/engine/build.md#xml-docs`. Commit.
7. **Verifikasi** lewat RunBay:
   - action `build-warnings`: target **0 warning compiler `CS*`** pada project `src/` (kecuali yang tercatat
     menurut K5); sisa warning non-compiler dicatat beserta alasannya.
   - action `test-engine-solutions`: tes tetap lulus seperti sebelum perubahan. Integration test boleh skip bila
     SQL Server lokal tidak terjangkau, sesuai perilaku bawaannya. Bila hasil berbeda dari baseline, jalankan
     action yang sama pada commit sebelum langkah 2 hanya bila perlu untuk membuktikan kegagalan bukan akibat
     plan ini, dan catat.
   - `build-maui-solution` bila workload tersedia.
   - uji regresi K3: sementara hapus satu XML doc pada member public `Em.Ui.Core` (bukan berkas hasil sync),
     jalankan build project itu lewat RunBay, pastikan gagal dengan **error** CS1591, kembalikan berkasnya
     (`git diff` harus kosong; jangan commit langkah uji ini).
   - Tidak ada uji visual/GUI.
8. **Laporan** di `doc/report/build-warning-cleanup.md` (bahasa Indonesia, tanpa path absolut mesin): angka
   warning sebelum/sesudah per kode dan project, keputusan K1–K7 yang diterapkan, kasus khusus (CS0108 lain,
   member yang dipertimbangkan jadi internal, warning di berkas hasil sync MatrixGrid, warning non-compiler yang
   tersisa), hasil tes dengan run id RunBay, dan yang tidak terverifikasi (mis. MAUI). Pindahkan plan ini ke
   `plan/executed/`. Commit.

## Di luar cakupan

- Mengubah perilaku, API publik, atau nama member (kecuali yang dicatat sebagai temuan).
- Menyunting berkas hasil sync MatrixGrid atau repo `..\MatrixGrid`.
- Warning di repo lain yang memakai engine.
- Push, rilis NuGet, atau tag.

## Kriteria selesai

- Build seluruh solution yang tercakup: 0 warning compiler `CS*` pada project `src/`, kecuali yang tercatat
  sesuai K5.
- CS1591/CS1573 menjadi error pada library paket (kecuali pengecualian K5) dan terbukti menggagalkan build.
- Tes yang ada tetap lulus seperti sebelum perubahan (atau sama-sama skip).
- Commit per langkah di `work-bench`, tanpa push; laporan tersedia dan plan dipindah ke `plan/executed/`.
