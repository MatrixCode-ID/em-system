# Pembersihan warning build engine

Tanggal 3 Desember 2026. Build ulang solution API dan WPF menurunkan warning compiler C# unik dari
**218 menjadi 0**. Baseline diambil dari `d7c9603` pada branch `work-bench` dengan working tree bersih.
Commit itu sudah berisi revisi plan sebelum baseline.

## Baseline dan build verifikasi

| Kode | Sebelum | Sesudah | Perbaikan |
| --- | ---: | ---: | --- |
| CS1591 | 212 | 0 | Melengkapi XML doc bahasa Inggris untuk anggota publik yang terdeteksi, termasuk kontrak update Android, konfigurasi rilis, dan handler serta kondisi aktif command WPF. Override `ToString()` mewarisi dokumentasi. |
| CS1573 | 2 | 0 | Mendokumentasikan parameter `profile` pada `ReleaseSync.SyncAsync` untuk pemeriksaan release note dan metadata manifest, serta pada `ReleaseVerifier.VerifyAsync` untuk pencocokan ID aplikasi Android dan nama APK. |
| CS0108 | 1 | 0 | Menambahkan `new` pada `ReleaseSettingsDialogVm.IsBusy` untuk menyatakan bahwa properti gabungan `Busy \|\| Android.Busy` sengaja menyembunyikan properti base. Binding dan perilaku tetap sama. |
| CS8604 | 3 | 0 | Menyatakan penerusan argumen nullable yang disengaja pada satu argumen departemen dan dua argumen filter pencarian. Serialisasi GET tetap melewati nilai null dan mempertahankan ordinal argumen berikutnya. |
| **Total** | **218** | **0** | |

| Project | Sebelum | Sesudah |
| --- | --- | ---: |
| `Em.Ui.Core` | 24 (23 CS1591, 1 CS8604) | 0 |
| `Em.Ui.Wpf.Core` | 192 (189 CS1591, 2 CS1573, 1 CS0108) | 0 |
| `Em.Test.Wpf` | 2 (CS8604) | 0 |
| Project lain dalam solution API dan WPF, termasuk tes | 0 | 0 |
| Project khusus MAUI | Tidak dibangun | Tidak dibangun |

RunBay `build-warnings` membangun ulang dengan `--no-incremental --disable-build-servers -v:n` dan menyalin
output penuh dengan `Tee-Object`. Ringkasan membuang duplikat warning compiler per lokasi dan kode serta
menormalkan nama project sementara WPF. Log disimpan di `../.artefacts/em-system/scripts/build-warnings/out/`.

## Warning analyzer yang tersisa

Tercatat 91 warning unik dari analyzer xUnit, dengan jumlah yang sama sebelum dan sesudah.
`xUnit1051` menyarankan penggunaan token pembatalan tes. `xUnit2029` menyarankan `Assert.DoesNotContain` untuk memeriksa bahwa
nilai tidak ada di koleksi. `xUnit2031` menyarankan overload asersi `Assert.Single` yang menerima predikat.
Ketiganya berada di luar cakupan warning compiler C# (K1). Tidak ada suppress baru atau warning
NuGet maupun SDK pada kedua build.

| Project | xUnit1051 sebelum → sesudah | xUnit2029 sebelum → sesudah | xUnit2031 sebelum → sesudah |
| --- | ---: | ---: | ---: |
| `Em.Api.Core.Tests` | 2 → 2 | 0 → 0 | 0 → 0 |
| `Em.Libs.Tests` | 51 → 51 | 0 → 0 | 1 → 1 |
| `Em.Ui.Core.Tests` | 14 → 14 | 0 → 0 | 1 → 1 |
| `Em.Ui.Wpf.Controls.Tests` | 7 → 7 | 0 → 0 | 0 → 0 |
| `Em.Ui.Wpf.Core.Tests` | 14 → 14 | 1 → 1 | 0 → 0 |
| **Total** | **88 → 88** | **1 → 1** | **2 → 2** |

Tidak ada warning compiler pada berkas hasil sync MatrixGrid. Sebanyak 59 dari warning analyzer
di atas berasal dari tes hasil sync dan menjadi pekerjaan di repo MatrixGrid. Daftar berikut
menunjukkan lokasi relatif terhadap root repo. Seluruh jumlah sama pada baseline dan verifikasi.

| Berkas hasil sync | Kode | Jumlah |
| --- | --- | ---: |
| `tests/Em.Libs.Tests/Controls/Grid/Data/EnterpriseQueryTests.cs` | xUnit1051 | 4 |
| `tests/Em.Libs.Tests/Controls/Grid/Data/GeneratedProviderTests.cs` | xUnit1051 | 6 |
| `tests/Em.Libs.Tests/Controls/Grid/Data/InMemoryProviderTests.cs` | xUnit1051 | 5 |
| `tests/Em.Libs.Tests/Controls/Html/HtmlSessionTests.cs` | xUnit2031 | 1 |
| `tests/Em.Libs.Tests/Controls/Sheet/SheetFileTests.cs` | xUnit1051 | 5 |
| `tests/Em.Libs.Tests/Controls/Sheet/SheetUpstreamTests.cs` | xUnit1051 | 1 |
| `tests/Em.Libs.Tests/Controls/Write/WriteFileTests.cs` | xUnit1051 | 4 |
| `tests/Em.Libs.Tests/Controls/Write/WriteLayoutTests.cs` | xUnit1051 | 3 |
| `tests/Em.Libs.Tests/Controls/Write/WriteRtfTests.cs` | xUnit1051 | 11 |
| `tests/Em.Libs.Tests/Documents/DocumentWritersTests.cs` | xUnit1051 | 6 |
| `tests/Em.Libs.Tests/Documents/GridExportTests.cs` | xUnit1051 | 2 |
| `tests/Em.Libs.Tests/Documents/PdfDocumentTests.cs` | xUnit1051 | 3 |
| `tests/Em.Libs.Tests/Editors/EditorSettingsTests.cs` | xUnit1051 | 1 |
| `tests/Em.Ui.Wpf.Controls.Tests/Wpf/EditorStreamOpenTests.cs` | xUnit1051 | 2 |
| `tests/Em.Ui.Wpf.Controls.Tests/Wpf/EditorStreamSaveTests.cs` | xUnit1051 | 3 |
| `tests/Em.Ui.Wpf.Controls.Tests/Wpf/GridColumnChooserExportTests.cs` | xUnit1051 | 1 |
| `tests/Em.Ui.Wpf.Controls.Tests/Wpf/TextEditorTests.cs` | xUnit1051 | 1 |

## Hasil RunBay

| Pemeriksaan | Action | Run ID | Hasil |
| --- | --- | --- | --- |
| Baseline API dan WPF | `build-warnings` | `20261203-055648-build-warnings-0249` | Build lulus, 218 warning compiler unik. |
| Build ulang API dan WPF | `build-warnings` | `20261203-060141-build-warnings-0f95` | Build lulus, 0 warning compiler. |
| Tes API dan WPF | `test-engine-solutions` | `20261203-060310-test-engine-solutions-d5f3` | API 647 lulus dan 39 skip. WPF 545 lulus. 0 gagal. |
| Regresi XML doc | `verify-xml-doc-errors` | `20261203-060410-verify-xml-doc-errors-ed7c` | Build `Em.Ui.Core` sengaja gagal dengan exit 1 dan satu error CS1591. Action lulus setelah mengembalikan berkas dan memeriksa diff. |
| Build setelah pemulihan XML doc | `build-wpf-solution` | `20261203-060424-build-wpf-solution-30d5` | Build lulus, 0 warning compiler. |

Sebanyak 35 kasus integrasi MySQL dan 4 kasus PostgreSQL di-skip karena konfigurasi tes masing-masing
tidak tersedia. Tes WPF mengecualikan sementara 28 metode yang membuka jendela atau merender bitmap
dengan filter `--filter-not-method`. Tes lain dalam ketiga project tes WPF tetap berjalan. Konfigurasi
action `test-engine-solutions` dikembalikan ke script asal setelah menjalankan suite terfilter.
Tidak diperlukan tes ulang pada commit baseline karena tes yang dijalankan lulus.
Lihat [opsi filter xUnit untuk Microsoft Testing Platform](https://xunit.net/docs/getting-started/v3/microsoft-testing-platform).

Uji regresi menghapus satu komentar pada `ReleaseAndroidMetadata.FileName` untuk sementara. Build
melaporkan `error CS1591`, lalu action memulihkan berkas byte demi byte. Untuk CS1573, konfigurasi
error diperiksa di keenam project dan turut dipakai untuk build API/WPF. Uji negatif menargetkan CS1591
sesuai plan.

## Keputusan dan batas verifikasi

- **K1.** API dan WPF beserta project host, modul contoh, analyzer, dan project tes masuk baseline dan build akhir.
  `dotnet workload list` pada SDK aktif tidak menampilkan `maui-android`. Build MAUI termasuk action
  `build-maui-solution` dilewati. Workload tidak dipasang.
- **K2.** Satu kasus penyembunyian `IsBusy` ditandai dengan `new`. Tidak ada kasus CS0108 lain atau anggota
  yang perlu diubah menjadi `internal`.
- **K3.** `WarningsAsErrors` untuk CS1591 dan CS1573 ditambahkan di keenam project paket pada
  `PropertyGroup` yang memuat `GenerateDocumentationFile`. Aturan dicatat di [panduan build](../engine/build.md#xml-docs)
  dan `CLAUDE.md`. Penerapannya pada project MAUI belum terverifikasi lewat build.
- **K4.** Commit bahasa Inggris dibuat di `work-bench` per langkah yang menghasilkan perubahan.
  Langkah 2 tidak menghasilkan perubahan karena API sudah bersih dari CS*. Langkah 5 dilewati karena
  workload. Langkah 3 adalah `30a644c`, langkah 4 adalah `b625a59`, dan langkah 6 adalah `112bc4f`.
  Tidak ada push, tag, atau release note NuGet.
- **K5.** Perubahan diperiksa terhadap `scripts/sync-matrixgrid/map.json`. Seluruh berkas hasil sync
  dipertahankan dan tidak ada pengecualian K3.
- **K6.** Seluruh build dan tes dijalankan di app RunBay `em-system` dengan output normal yang tampil penuh.
  Action `build-warnings` dan `verify-xml-doc-errors` ditambahkan. Tiga action build dan tes yang sudah
  ada diperiksa. Dua dipakai, dan satu menunggu workload MAUI.
- **K7.** Tidak ada tindakan terblokir policy. Cakupan verifikasi yang tertunda adalah build MAUI,
  tes integrasi provider opsional yang di-skip, serta uji GUI dan visual yang dikecualikan.

Plan dipindahkan ke [plan/executed/build-warning-cleanup.codex.md](../../plan/executed/build-warning-cleanup.codex.md).
