# Plan: MatrixDropDown (dropdown dengan pencarian)

Status: **selesai dieksekusi 2026-12-16**; mockup disetujui pengguna pada hari yang sama. Uji GUI dan perangkat Android tertunda (bagian 7).
Dibuat: 2026-12-16.
Repo: `em-system`, branch `work-bench`.
Asal: [ide dropdown pilihan dengan pencarian](../../doc/ideas/dropdown-pilihan-dengan-pencarian.md) (2026-12-04) dan
catatan ide "Control DropDown dengan filter" (2026-12-09) di repo produk.

Plan dieksekusi tanpa bertanya lagi. Hal yang tidak tercakup mengikuti pilihan yang paling konsisten dengan bagian 2
dan dicatat di laporan eksekusi.

## 1. Tujuan

Control bersama untuk memilih satu item dari daftar sederhana yang sudah dimuat (font, tema, unit, bahasa, dan
sejenisnya). Bentuknya ComboBox biasa dengan kotak cari di atas daftar. Dibuat untuk WPF dan MAUI.

`LookupEditor` tetap dipakai untuk data berkolom, paging, dan pencarian ke server.

## 2. Keputusan final

### Keputusan pengguna

| # | Hal | Keputusan |
| --- | --- | --- |
| 1 | Lokasi | Langsung di em-system, bukan MatrixGrid. |
| 2 | Cakupan | Control saja. `ComposerFontPicker` tidak diganti dan tidak ada layar yang dimigrasikan. |
| 3 | Bentuk | Dropdown sederhana tanpa tabel kolom, judul kolom, paging, atau tombol Select. |
| 4 | Tampilan item | Bisa memakai template, misalnya judul dan subjudul. |
| 5 | Grup | Item bisa dikelompokkan; grup bisa dibuka dan ditutup di dalam popup. |
| 6 | Nilai bebas | Didukung: pengguna boleh memakai teks di luar daftar. |
| 7 | Hapus pilihan | Tombol × opsional. |
| 8 | Platform | WPF dan MAUI. |
| 9 | Commit | Commit lokal di `work-bench` setelah build dan tes lulus, tanpa push. |
| 19 | Kesetaraan ComboBox (2026-12-16) | Control punya fitur ComboBox biasa: `SelectedItem`, `SelectedValue`, `DisplayValue`, `SelectedIndex`, event pilihan, dan sejenisnya (bagian 3). |
| 20 | Pilihan ganda (2026-12-16) | Item bisa dicentang; pilihannya tersedia di `SelectedItems`. |
| 21 | Buka/tutup semua grup (2026-12-16) | Bila ada grup, dua tombol ikon kecil di bawah kotak cari, rata kanan, dengan tooltip tanpa label. |

### Default yang dipilih agen

| # | Hal | Default |
| --- | --- | --- |
| 10 | Nama | `MatrixDropDown` pada kedua platform (keputusan pengguna 2026-12-16, menggantikan `SearchComboBox`). |
| 11 | Posisi pencarian | Kotak cari di atas popup. Field tertutup selalu menampilkan item terpilih. |
| 12 | Pencocokan | Mengandung teks, tanpa membedakan huruf besar/kecil, spasi tepi diabaikan. Bisa diganti lewat `Filter`. |
| 13 | Sumber data | `ItemsSource` di memori. Tidak ada sumber async. |
| 14 | Grup saat mencari | Grup yang punya hasil dibuka sementara; grup tanpa hasil disembunyikan. Setelah teks cari kosong, keadaan buka/tutup pengguna kembali. |
| 15 | Grup saat dibuka | Semua grup terbuka. Keadaannya bertahan selama control hidup dan tidak disimpan. |
| 16 | Nilai bebas | Mati secara bawaan (`AllowCustomValue=false`). |
| 17 | Tombol × | Mati secara bawaan (`ShowClearButton=false`). |
| 18 | Skala | Ukuran Material Design bawaan engine, tanpa skala densitas. |
| 22 | Cara mengaktifkan centang | `AllowMultiple`, mati secara bawaan. Centang langsung berlaku; tidak ada tombol OK atau Done. |
| 23 | Teks field saat banyak pilihan | Teks tampilan digabung dengan `, ` menurut urutan `ItemsSource`, dipotong dengan elipsis. Di WPF teks lengkap ada di tooltip bila terpotong. |
| 24 | Nilai bebas saat banyak pilihan | Tidak digabung: `AllowCustomValue` diabaikan bila `AllowMultiple` aktif. |
| 25 | Centang pada baris grup | Tidak ada; baris grup hanya membuka dan menutup grup. |

## 3. Kontrak

Nama property sama di WPF (`DependencyProperty`) dan MAUI (`BindableProperty`).

| Property | Tipe | Arti |
| --- | --- | --- |
| `ItemsSource` | `IEnumerable?` | Daftar item. Perubahan `INotifyCollectionChanged` diikuti. |
| `SelectedItem` | `object?`, dua arah | Objek item terpilih. |
| `SelectedValue`, `SelectedValuePath` | `object?` dua arah, `string?` | Pilihan menurut property item. |
| `AllowMultiple` | `bool` | Menampilkan kotak centang dan membolehkan lebih dari satu pilihan. |
| `SelectedItems` | `IList?`, dua arah | Semua item tercentang. Perubahan `INotifyCollectionChanged` diikuti. |
| `SelectedValues` | `IList?`, dua arah | Nilai semua item tercentang menurut `SelectedValuePath`. |
| `SelectedIndex` | `int`, dua arah | Posisi pilihan di `ItemsSource` (bukan di hasil cari); `-1` bila tidak ada. |
| `DisplayMemberPath` | `string?` | Teks tampilan bila tidak ada `ItemTemplate`. |
| `DisplayValue` | `string?`, baca saja | Teks yang sedang tampil: teks item terpilih (digabung bila banyak), atau `CustomValue` bila nilai bebas dipakai. |
| `SearchMemberPath` | `string?` | Teks yang dicari; beberapa property dipisah koma. Kosong berarti memakai `DisplayMemberPath`. |
| `Filter` | `Func<object, string, bool>?` | Mengganti pencocokan bawaan. |
| `ItemTemplate` | `DataTemplate?` | Tampilan item di daftar. |
| `SelectedItemTemplate` | `DataTemplate?` | Tampilan pada field tertutup; kosong berarti teks tampilan. |
| `GroupMemberPath` | `string?` | Property nama grup. Kosong berarti tanpa grup. |
| `AllowCustomValue`, `CustomValue` | `bool`, `string?` dua arah | Nilai bebas dan isinya. |
| `ShowClearButton` | `bool` | Menampilkan × bila ada pilihan. |
| `Placeholder`, `SearchPlaceholder` | `string` | Teks petunjuk field dan kotak cari. |
| `IsDropDownOpen` | `bool`, dua arah | Keadaan popup. |
| `IsReadOnly` | `bool` | Nilai tampil dan bisa difokuskan, tetapi popup tidak terbuka dan × tidak tampil. |
| `MaxDropDownHeight` | `double` | Tinggi daftar maksimal, bawaan 280. WPF saja; panel MAUI mengikuti tinggi layar. |

| Event | Arti |
| --- | --- |
| `SelectionChanged` | Pilihan atau nilai bebas berubah; membawa nilai lama dan baru, serta item yang ditambah dan dilepas. Satu kali per perubahan. |
| `DropDownOpened`, `DropDownClosed` | Popup atau panel dibuka dan ditutup. |

Aturan perilaku:

- `SelectedItem` dan `CustomValue` tidak pernah terisi bersamaan. Memilih item mengosongkan `CustomValue`; memakai nilai
  bebas mengosongkan `SelectedItem` dan `SelectedValue`.
- Saat nilai bebas aktif dan teks cari tidak sama persis dengan teks tampilan item mana pun, baris pertama daftar
  adalah `Use "<teks>"`. Teks yang sama persis memilih item tersebut.
- `SelectedItem`, `SelectedValue`, `SelectedIndex`, dan `DisplayValue` selalu selaras; mengubah salah satu (selain
  `DisplayValue`) memperbarui yang lain. Memakai nilai bebas membuat `SelectedIndex` menjadi `-1`.
- `SelectedValue` yang belum ditemukan dipertahankan dan dicocokkan lagi setelah `ItemsSource` terisi.
- Item tanpa nama grup tampil sebelum grup pertama, tanpa baris grup. Urutan grup dan item mengikuti `ItemsSource`.
- Dengan `AllowMultiple`, memilih item mencentang atau melepasnya dan popup tetap terbuka. `SelectedItem`,
  `SelectedValue`, dan `SelectedIndex` menunjuk item tercentang pertama menurut urutan `ItemsSource`; mengisinya dari
  kode mengganti seluruh pilihan dengan item itu. Tanpa `AllowMultiple`, `SelectedItems` berisi nol atau satu item.
- Item tercentang tetap tercentang walaupun tersembunyi oleh pencarian atau grup yang ditutup. Nilai di
  `SelectedValues` yang belum ditemukan dipertahankan seperti `SelectedValue`. × melepas semua centang.
- `SelectedItemTemplate` hanya dipakai untuk pilihan tunggal.
- Tombol Collapse all dan Expand all tampil hanya bila daftar yang terlihat punya grup. Collapse all nonaktif bila semua
  grup sudah tertutup, Expand all bila semua sudah terbuka. Saat mencari, keduanya hanya mengubah tampilan hasil cari;
  keadaan grup pengguna tetap kembali setelah teks cari kosong.
- Esc atau klik di luar menutup popup tanpa mengubah pilihan. Centang yang sudah dibuat tidak dibatalkan.
- Teks tampilan selalu berasal dari property eksplisit; nama tipe CLR tidak boleh tampil untuk item objek.

### Mockup UI

High Fidelity Mockup: `doc/design/MatrixDropDown.figcraft`, page `10 MatrixDropDown · WPF` dan `20 MatrixDropDown · MAUI`,
Light/Dark. Status: disetujui pengguna 2026-12-16. UI asli mengikutinya satu banding satu, termasuk ukuran
dan teks; rincian dan batasnya di `doc/design/README.md` bagian Matrix Drop Down. Saat eksekusi, berkas dibaca dengan
`figcraft-cli` headless.

## 4. Pekerjaan

Tulis semua kode langkah 1 sampai 3 lebih dulu; build, tes, dan review sesudahnya.

### Langkah 1: logika bersama

`src/shared/Em.Ui.Core/Ui.Core/MatrixDropDownList.cs`, tanpa WPF/MAUI. Isinya pembacaan property path, pencocokan,
penyusunan baris datar (baris grup, item, nilai bebas), keadaan buka/tutup grup (termasuk semua sekaligus), pilihan tunggal dan ganda, dan pencocokan `SelectedValue`/`SelectedValues`.
Hasilnya satu daftar baris datar agar kedua platform tetap memakai virtualisasi.

### Langkah 2: WPF

- Folder `src/shared/Em.Ui.Wpf.Controls/MatrixDropDown/`, namespace `Em.Ui.Wpf.Controls`, sehingga tersedia sebagai
  `emc:MatrixDropDown`. Daftarkan berkasnya sebagai `owned` di `scripts/sync-matrixgrid/map.json`.
- Field memakai `fieldComboToggleStyle`, popup `fieldPopupBorderStyle`, kotak cari `searchFieldStyle` dan
  `searchBoxStyle`, daftar `surfaceListBoxStyle`. Rujukan bentuknya `ImageComposer/ComposerFontPicker.xaml`.
- Lebar popup minimal selebar field dan melebar mengikuti isi sampai 480 DIP. Tinggi daftar maksimal 280 DIP.
- Daftar virtual (`Recycling`). Baris grup menampilkan panah, nama, dan jumlah item, dan tidak bisa dipilih.
- Keyboard: F4 atau Alt+Down membuka; mengetik pada field membuka popup dan mengisi kotak cari; Down pindah ke daftar;
  Enter memilih, atau item pertama dari kotak cari; Left/Right menutup/membuka grup; Esc menutup. × serta tombol
  Collapse all/Expand all bisa dicapai dengan Tab. Pada pilihan ganda, Space atau Enter mencentang atau melepas item.
- Kotak centang memakai `checkBoxStyle`, tombol grup `flatIconButtonStyle` 24x24 dengan ikon `CollapseAll`/`ExpandAll`
  yang sudah ada. Tooltip mengikuti tema.
- UI Automation: nama dan nilai field, keadaan buka/tutup control dan grup.
- Warna tetap sesuai tema pada keadaan disabled, dan popup mengikuti UI scale.

### Langkah 3: MAUI

- `src/shared/Em.Ui.Maui.Core/Controls/MatrixDropDown.cs`, dengan label permanen, help, dan error seperti
  `MaterialField`.
- Tap pada field membuka panel pilihan dari bawah di atas layar aktif: judul, kotak cari, `CollectionView` virtual, dan
  tombol tutup. Pakai mekanisme overlay/modal shell yang sudah ada dan `MotionPolicy`.
- Tombol Back Android menutup panel lebih dulu. Panel ditutup saat navigasi, akun, atau host berganti.
- Pilihan ganda memakai `CheckBox` di kiri item; seluruh baris bisa ditap. Tombol Collapse all/Expand all memakai area
  sentuh 48 dengan nama aksesibilitas dan tooltip yang sama dengan WPF.
- Area sentuh minimal 48. Font scaling tetap aktif. Baris grup memberi tahu keadaannya ke pembaca layar.

### Langkah 4: tes

- `tests/Em.Ui.Core.Tests/MatrixDropDownListTests.cs`: pencocokan, beberapa property, `Filter` pengganti, grup
  (urutan, tutup, hasil cari, pemulihan), nilai bebas termasuk teks yang sama persis, `SelectedValue` sebelum data ada,
  perubahan koleksi, pilihan ganda (centang, lepas, urutan teks, item tersembunyi, `SelectedValues`), dan Collapse
  all/Expand all termasuk saat mencari.
- `tests/Em.Ui.Wpf.Controls.Tests/MatrixDropDownTests.cs`, tanpa menampilkan window: XAML termuat, binding dua arah,
  teks tampilan dari objek nyata, `SelectedItem` dan `CustomValue` saling mengosongkan, tombol ×, `SelectedItems` dua arah.
- Build API tidak diperlukan. Jalankan build WPF, build MAUI, dan kedua project tes lewat RunBay app `em-system`.
- Render dan interaksi GUI, serta uji di perangkat Android, menunggu konfirmasi pengguna dan dicatat tertunda.

### Langkah 5: dokumen

- Guide `doc/engine/engine-matrix-drop-down.md` (Inggris) dengan contoh WPF dan MAUI, kapan memakai control ini atau
  `LookupEditor`, dan batasannya. Tautkan dari `doc/engine/README.md`.
- Isi release note aktif yang belum dirilis untuk `EmSys.Ui.Core`, `EmSys.Ui.Wpf.Controls`, dan `EmSys.Ui.Maui.Core`.
- Ubah status catatan ide, tulis laporan di akhir plan ini, lalu pindahkan plan ke `plan/executed/`.

## 5. Di luar cakupan

Mengganti `ComposerFontPicker`, memigrasikan layar, centang satu grup sekaligus, sumber async, menyimpan keadaan grup, serta
perubahan `LookupEditor` dan `ComboEditor`. Tidak ada perubahan database.

## 6. Selesai bila

- Control tersedia di WPF dan MAUI dengan kontrak bagian 3.
- Build WPF dan MAUI tanpa error, dan tes langkah 4 lulus.
- Guide dan release note terisi, plan ditutup, hasil di-commit di `work-bench`.

## 7. Laporan eksekusi (2026-12-16)

Langkah 1 sampai 5 selesai. Baseline di-commit lebih dulu (`2e95cdd`). Tanpa push.

### Hasil build dan tes (RunBay app `em-system`)

| Action | Run | Hasil |
| --- | --- | --- |
| `build-wpf-solution` | `20261216-070410-build-wpf-solution-0c08` | Lulus, 0 error |
| `build-maui-solution` | `20261216-070356-build-maui-solution-39c4` | Lulus, 0 error, 6 warning lama |
| `test-matrix-drop-down` (action baru) | `20261216-070528-test-matrix-drop-down-8d92` | `Em.Ui.Core.Tests` 175/175, `MatrixDropDownTests` 12/12 |
| `test-wpf-controls-no-desktop` | `20261216-070542-test-wpf-controls-no-desktop-a1f9` | 87 dari 88; satu gagal, sudah gagal sebelum plan ini |

Kegagalan itu `DocumentsBoundaryTests.Documents_assembly_references_only_framework_and_engine_assemblies`: assembly kontrol
mereferensikan FontAwesome6, sama dengan run 6 Desember 2026. Tidak diperbaiki di sini. Control baru juga menambah
`UIAutomationProvider` dan `UIAutomationTypes` (bagian dari WPF); keduanya dimasukkan ke daftar framework di tes itu.

### Pilihan di luar plan

- Control tidak pernah melepas pilihan sendiri: item atau nilai yang tidak ada di `ItemsSource` tetap terpilih dengan
  `SelectedIndex` -1 dan dicocokkan lagi, juga menurut nilai setelah data dimuat ulang.
- `SelectedItems` yang bisa diubah diperbarui di tempat; daftar berukuran tetap diganti `ObservableCollection<object>`.
  WPF menolak binding dua arah ke properti tanpa setter, jadi koleksi get-only perlu `Mode=OneWay` (dicatat di guide).
- Enter di kotak cari memilih item dengan teks yang sama persis, lalu baris pertama, termasuk `Use "<teks>"`.
- Teks yang sama persis dibandingkan dengan membedakan huruf besar/kecil.
- MAUI: shell mendapat overlay `ShellOverlay.Choices` dan `MotionPolicy.SetRaisedAsync`; di luar shell panel memakai
  halaman modal. Glyph `AnglesUp`, `AnglesDown`, dan `Plus` ditambahkan.
- WPF: kotak centang memakai `gridCheckBoxStyle` (kotak 18 tanpa teks) dan ikon grup AnglesUp/AnglesDown seperti mockup.
  Tooltip bertema ditulis di control karena engine belum punya style bersama.
- MAUI: saat × tampil, tombol pembuka berhenti sebelum × dan panah membuka panel sendiri, karena Android menaruh tombol
  di atas elemen lain.
- Font: aturan salinan font di `CLAUDE.md` dan catatan lisensi Open Sans serta Font Awesome di `THIRD-PARTY-NOTICES.md`
  (permintaan pengguna selama pembuatan mockup).

### Uji render dan interaksi (2026-12-16, atas permintaan pengguna)

| Action | Run | Hasil |
| --- | --- | --- |
| `render-matrix-drop-down` (action baru) | `20261216-072502-render-matrix-drop-down-3ffa` | 55 pemeriksaan lulus: render terang/gelap, keyboard, fokus, mouse, virtualisasi, UI scale 100% dan 150%, tanpa binding error |
| `install-matrix-drop-down-maui` (action baru) | `20261216-074142-install-matrix-drop-down-maui-cbee` | Aplikasi uji di emulator Android API 36; interaksi dijalankan lewat `adb`, tanpa crash |
| `test-matrix-drop-down` | `20261216-074340-test-matrix-drop-down-d1d9` | Lulus setelah perbaikan |
| `build-wpf-solution`, `build-maui-solution` | `20261216-074357-…-63f3`, `20261216-074408-…-8698` | Lulus, 0 error |

Tampilan WPF dan MAUI cocok dengan mockup di Light dan Dark. Di Android diperiksa: pilihan tunggal dan ganda, grup, cari
dengan keyboard layar, nilai bebas, hasil kosong, template item, 5.000 baris dengan gulir ke pilihan, ×, panah, Back, tap area
gelap, tombol Close, rotasi, pindah layar saat panel terbuka, buka-tutup cepat, read-only, dan error.

Ditemukan dan diperbaiki:

- WPF: klik di luar atau klik kedua pada field tidak selalu menutup popup. Field membuka popup saat mouse masih ditekan,
  sehingga popup tidak memegang mouse; sekarang dibuka saat mouse dilepas.
- WPF: Space pada Collapse all/Expand all menutup popup bila kursor berada di luar popup. Space sekarang dijalankan tanpa
  meminjam mouse.
- WPF: popup bergeser 8 ke kiri dari field.
- MAUI: panel langsung menutup setelah dibuka. Android memasang ulang halaman di belakang overlay dan melaporkannya sebagai
  `Unloaded`; control kini memeriksa apakah ia benar-benar lepas dari layar.
- MAUI: garis bawah bawaan Android di kotak cari, tinggi kotak cari yang berubah saat × muncul, dan keyboard layar yang tetap
  terbuka setelah Done.

Harness: `..\.artefacts\em-system\scripts\matrix-drop-down-render` dan `..\.artefacts\em-system\scripts\matrix-drop-down-maui`.
Harness WPF memakai mouse dan keyboard sungguhan, jadi PC jangan dipakai selama berjalan.

### Belum diverifikasi

- WPF: tampilan field disabled hanya dilihat pada render, dan pembaca layar belum dicoba.
- MAUI: TalkBack, kelancaran animasi di perangkat fisik, dan halaman modal untuk pemakaian di luar shell.
