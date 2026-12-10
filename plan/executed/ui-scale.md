# Plan: UI scale WPF di engine (status bar, 70–150%)

Tanggal: 2026-12-10. Status: **dieksekusi 2026-12-10** (laporan di §6).
Eksekutor: Claude Code. Repo: `em-system`. Plan produk pemakai pertama ditautkan dari plan host-nya; plan ini
generik dan tidak menyebut produk.

## 1. Tujuan

Pengguna desktop WPF bisa memperbesar/memperkecil seluruh UI aplikasi (window utama, tab, menu, status bar,
dialog, window lepas) dengan langkah persen, lewat chip di status bar tepat di kiri slot versi dan shortcut keyboard.
Ini **zoom tampilan oleh pengguna**, bukan densitas Material Design: style bersama engine tetap memakai ukuran
bawaannya (aturan "UI engine tidak mengganti skala Material Design" tetap berlaku).

## 2. Keputusan final (dijawab pengguna 2026-12-10)

| # | Hal | Keputusan |
| --- | --- | --- |
| E1 | Lokasi | Fitur di engine (`Em.Ui.Wpf.Core`) agar semua window, termasuk layar engine dan login, ikut terskala. Izin eksplisit pengguna untuk perubahan engine ini. |
| E2 | Aktivasi | **Opt-in** lewat builder: `builder.UseUiScale(...)`. Host yang tidak memanggil tidak berubah sama sekali. |
| E3 | Langkah | Bawaan **70, 80, 90, 100, 110, 120, 130, 150**; host boleh memberi daftar sendiri. 100 wajib ada. |
| E4 | Cakupan | **Seluruh window + dialog**: isi window utama (tab strip, menu, layar, status bar, title bar buatan sendiri) dan setiap window lain dalam aplikasi (`EmWindow`, `DetachedWindow`, window biasa). |
| E5 | Penyimpanan | Per user Windows per PC: Registry `EmApp.BaseRegKey\UiScale`, value `Percent` (DWORD). Dipakai sejak aplikasi dibuka, termasuk layar login. |
| E6 | Kontrol | Slot engine baru di status bar, **di kiri slot versi**: teks kecil `100%`; klik membuka menu langkah dengan tanda terpilih. Shortcut **Ctrl+=** / **Ctrl+Plus numpad** naik satu langkah, **Ctrl+-** turun, **Ctrl+0** kembali 100%. |
| E7 | Platform | **WPF saja.** MAUI tidak mendapat fitur ini (memakai font scaling sistem, tidak punya status bar); dicatat sebagai pengecualian sengaja dari aturan cermin WPF/MAUI. |
| E8 | Commit | Satu commit lokal di `work-bench` setelah build dan tes lulus, **hanya bila branch aktif `work-bench`**; tanpa push. Pesan commit bahasa Inggris (repo publik). |
| E9 | Verifikasi | Build + unit test console + render PNG (izin uji visual sudah diberikan pengguna untuk pekerjaan ini). |

## 3. Rancangan

### 3.1 API

- `UiScaleOptions` (namespace `Em.Ui.Wpf.Shared`): `IList<int> Steps` (bawaan E3). Validasi saat `BuildApp`:
  setiap nilai 50–200, unik, mengandung 100; diurutkan naik. Nilai salah → `InvalidOperationException` dengan pesan jelas.
- `EmAppBuilder.UseUiScale(Action<UiScaleOptions>? configure = null)`; dipanggil dua kali → konfigurasi terakhir
  dipakai (sama seperti opsi builder lain; cek pola yang ada).
- `EmApp.UiScale` (`UiScaleService?`, `null` bila tidak diaktifkan): `int Percent`, `IReadOnlyList<int> Steps`,
  `bool CanStepUp/CanStepDown`, `void Set(int percent)`, `StepUp()`, `StepDown()`, `Reset()`, event `Changed`.
  `Set` dengan nilai di luar daftar → pilih langkah terdekat. Semua anggota dipanggil di UI thread; akses dari thread
  lain di-marshal lewat dispatcher sesuai aturan UI thread.
- XML doc bahasa Inggris untuk semua member public (CS1591 error).

### 3.2 Penyimpanan

- Baca sekali saat build app sebelum window pertama tampil; tulis setiap kali berubah.
- Key/value hilang, bukan angka, atau di luar daftar → 100 (atau langkah terdekat untuk angka valid di luar daftar),
  tanpa error. Gagal tulis Registry → dicatat ke log klien, skala tetap berlaku untuk sesi ini.
- Selalu lewat `EmApp.BaseRegKey` (aturan Registry engine). Uji memakai `BaseRegistryKeyFactory` terisolasi.

### 3.3 Penerapan ke window

- Satu `ScaleTransform` bersama (tidak di-freeze) milik `UiScaleService`; perubahan skala cukup mengubah
  `ScaleX/ScaleY`, semua window ikut tanpa memuat ulang.
- `EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, ...)` dipasang saat fitur aktif:
  `LayoutTransform` dipasang pada elemen root visual window (anak pertama template), bukan pada `Window` itu sendiri.
  Berlaku untuk `TabbedMainWindow`, `EmWindow`, `DetachedWindow`, dan window lain di aplikasi.
- Window selain window utama yang berukuran tetap (`SizeToContent=Manual` dengan `Width/Height` eksplisit):
  `Width`, `Height`, `MinWidth`, `MinHeight` dikalikan skala sebelum tampil (saat `SourceInitialized`), supaya isi
  tidak terpotong dan `CenterOwner` tetap benar. Window `SizeToContent` tidak disentuh. Saat skala berubah ketika
  dialog terbuka, ukurannya disesuaikan dengan rasio skala lama→baru.
- Window utama: ukuran window tidak diubah; isi menyesuaikan.
- Popup (ComboBox dropdown, ContextMenu, menu, ToolTip): diperiksa di render. Bila popup tidak ikut terskala,
  pasang `LayoutTransform` yang sama pada child popup lewat class handler `Popup.Opened` (keputusan cadangan, tidak
  perlu bertanya lagi).
- Teks: periksa ketajaman di 70% dan 150%; bila kabur, set `TextOptions.TextFormattingMode="Ideal"` pada root yang
  diskala saat skala ≠ 100.

### 3.4 Status bar

- `StatusScaleItem` (folder `Windows/`, pola `StatusVersionItem`): `Text` (`"110%"`), `ToolTip`
  (`"UI scale 110%\nCtrl+= / Ctrl+- / Ctrl+0"`), daftar pilihan (`Percent`, `IsSelected`, command), command pilih langkah.
- `MainStatusBarVm.SystemItems` menjadi `[Scale, Version]` atau `[Scale, Version, Updates]` saat fitur aktif; tanpa
  fitur tetap seperti sekarang. Perbarui XML doc `SystemItems`.
- DataTemplate di `Themes/Generic.xaml` di samping template versi: gaya teks dan tinggi sama dengan slot versi; klik kiri
  membuka menu dengan `cascadeContextMenuStyle`/`cascadeMenuItemStyle` dan tanda centang pada langkah aktif. Warna
  mengikuti tema pada semua kondisi (hover, fokus keyboard, disabled), aksesibilitas `AutomationProperties.Name`.

### 3.5 Shortcut

- `KeyBinding` di `TabbedMainWindow` dan `DetachedWindow` saat fitur aktif: `Ctrl+OemPlus`, `Ctrl+Add` (naik),
  `Ctrl+OemMinus`, `Ctrl+Subtract` (turun), `Ctrl+D0`, `Ctrl+NumPad0` (reset). Kontrol yang sudah menangani tombol yang
  sama (mis. grid/editor) tetap menang karena binding di level window. Periksa shortcut `MatrixGrid`/`MatrixSheet`/
  `MatrixWriter` yang memakai kombinasi sama dan catat di guide bila ada.

## 4. Langkah eksekusi

1. Baca `CLAUDE.md` em-system terbaru dan `CLAUDE.md` subfolder pada jalur yang disentuh. Pastikan branch `work-bench`.
2. Tulis kode §3 (opsi, service, penyimpanan, penerapan window, slot status bar, template, shortcut).
3. Unit test `tests/Em.Ui.Wpf.Core.Tests/UiScaleTests.cs`: validasi opsi, langkah naik/turun/batas/reset, langkah
   terdekat, baca/tulis Registry terisolasi termasuk nilai rusak, `SystemItems` dengan/tanpa fitur, teks slot,
   `LayoutTransform` terpasang pada window STA yang dimuat tanpa render, penyesuaian ukuran dialog tetap.
4. Build dan tes lewat RunBay (app em-system; buat action `test-ui-scale` bila belum ada) dengan output verbose.
5. Render (izin E9): harness `../.artefacts/em-system/scripts/ui-scale-render/`, action RunBay `render-ui-scale`:
   status bar dengan chip dan menu terbuka, satu dialog berukuran tetap, satu ComboBox dropdown dan ContextMenu terbuka,
   pada 70/100/150%, tema terang dan gelap. Output di `out/`.
6. Review diff, perbaiki temuan, ulangi build/tes.
7. Guide baru `doc/engine/engine-ui-scale.md` (bahasa Inggris): tujuan, `UseUiScale`, opsi, penyimpanan, shortcut,
   cakupan window, batasan (MAUI tidak didukung, satu skala per user Windows per PC), cara uji. Tautkan dari
   `doc/engine/README.md`.
8. Tambah keputusan di `CLAUDE.md` em-system (bagian baru, keputusan pengguna 2026-12-10): UI scale WPF opt-in,
   langkah bawaan, WPF saja, bukan densitas.
9. Commit (E8). Pindahkan plan ke `plan/executed/` beserta laporan eksekusi (run id, hasil tes/render, temuan popup
   dan teks, verifikasi tertunda seperti interaksi mouse di aplikasi nyata).

Release note NuGet tidak dibuat dalam plan ini; dibuat saat pengguna merilis paket berikutnya.

## 5. Di luar cakupan

- MAUI, perubahan densitas/ukuran style Material bersama, push, rilis paket.
- Ctrl+scroll mouse sebagai zoom.

## 6. Laporan eksekusi (2026-12-10)

Branch `work-bench`; satu commit lokal (hash dicatat di laporan sesi), tanpa push.

**Kode**
- `Shared/UiScaleOptions.cs` (langkah + validasi), `Shared/UiScaleService.cs` (Percent/Factor/Steps, Set/StepUp/
  StepDown/Reset + command, event `Changed`, Registry `BaseRegKey\UiScale\Percent`, `ScaleTransform` bersama,
  class handler window/ContextMenu/ToolTip, attached property `ScalesWindowSize`), `Windows/StatusScaleItem.cs`
  (slot, opsi menu, helper `StatusMenu.OpensOnClick`).
- `EmAppBuilder.UseUiScale`, `EmApp.UiScale`; dibaca di `BuildApp` setelah log klien, sebelum window pertama.
- `TabbedMainWindow` dan `EmWindow` memasang skala di `OnSourceInitialized` (tanpa kedipan 100%); window lain lewat
  class handler `Loaded`. `TabbedMainWindow`/`DetachedWindow`: shortcut, ukuran window tidak ikut diskala.
- `MainStatusBarVm.SystemItems` = `[Scale, Version(, Updates)]` saat aktif; template chip di `Themes/Generic.xaml`.

**Keputusan selama eksekusi (tanpa bertanya, sesuai plan)**
- Popup: dropdown ComboBox ikut terskala sendiri (transform placement target), tetapi **ContextMenu dan ToolTip
  tidak** (terukur 1.0 di render pertama). Keputusan cadangan §3.3 dipakai, dengan class handler routed event
  `ContextMenu.Opened`/`ToolTip.Opened` (Popup.Opened bukan routed event); transform hanya dipasang bila elemen belum
  tampil pada skala yang benar, jadi tidak ada skala ganda.
- `TextFormattingMode=Ideal` dipasang pada window (bukan root) saat skala ≠ 100.
- Tinggi caption `WindowChrome` ikut dikali skala agar area drag sesuai baris judul yang diskala (tidak disebut plan,
  ditemukan saat merancang).
- `DetachedWindow` diperlakukan seperti window utama (isi saja yang diskala), karena ukurannya dipulihkan/kaskade
  sendiri. Attached property `UiScaleService.ScalesWindowSize` ditambahkan untuk opt-out window lain.
- Shortcut yang bentrok (dicatat di guide): HtmlEditor Ctrl+= dan ImageComposer Ctrl+0 menang (Handled);
  `MatrixChart`/`MatrixGant` memproses +/- tanpa `Handled`, jadi Ctrl+=/Ctrl+- saat chart fokus menzoom chart dan UI.
  Berkas itu hasil sync MatrixGrid, tidak disunting di sini.

**Verifikasi (RunBay app `em-system`)**
- `test-ui-scale` (build `Em.Ui.Wpf.slnx -v:n` + tes): run `20261210-161120-test-ui-scale-a383` dan, setelah perbaikan
  popup, `20261210-161638-test-ui-scale-dc8b`: 23 `UiScaleTests` lulus, seluruh `Em.Ui.Wpf.Core.Tests` 418/418.
  Run `20261210-161606-...-c153` gagal karena DLL terkunci proses build lain (sesi paralel), diulang dan lulus.
- `render-ui-scale` (harness `../.artefacts/em-system/scripts/ui-scale-render`, window nyata + BitBlt): run
  `20261210-161355-render-ui-scale-5508` menemukan 12 FAIL (ContextMenu/ToolTip/menu chip tidak terskala); setelah
  perbaikan run `20261210-161508-render-ui-scale-fa97` semua cek lulus (transform root, teks Ideal, chip, menu
  chip/ComboBox/ContextMenu/ToolTip terskala 0.7/1.0/1.5, dialog 322×182 / 460×260 / 690×390 tetap di tengah owner,
  caption 28/40/60, perubahan langsung 100→150→70). 37 PNG terang/gelap di `out/png`.
- Ketajaman teks: diperiksa visual pada PNG 70% dan 150%; 150% tajam, 70% kecil tetapi tidak kabur.

**Tertunda**
- Interaksi mouse/keyboard di aplikasi nyata (klik chip, shortcut di window utama sungguhan, login screen pada skala
  tersimpan) belum dicoba di host yang berjalan; harness memakai `EmWindow` sebagai pengganti window utama.
- Popup buatan sendiri tanpa placement target di dalam window yang diskala tidak ikut terskala (dicatat di guide).
