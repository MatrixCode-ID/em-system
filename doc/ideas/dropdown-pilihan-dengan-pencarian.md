# Dropdown pilihan dengan pencarian (bukan untuk data)

- Tanggal: 2026-12-04
- Status: jadi plan, sudah dieksekusi (2026-12-16): [matrix-drop-down](../../plan/executed/matrix-drop-down.md)

## Latar

`LookupEditor` cocok untuk data: popup berkolom (Name/Details), paging, tombol
Select. Untuk pilihan sederhana seperti font, pengguna meminta dropdown biasa
yang punya kotak pencarian dan daftar polos. Sementara ini `ImageComposer` memakai
control internal `ComposerFontPicker` (`Em.Ui.Wpf.Controls/ImageComposer/`), yang
khusus string nama font.

## Gagasan

Control bersama di `Em.Ui.Wpf.Controls`, mis. `SearchComboBox`, untuk memilih satu
item dari daftar UI (font, tema, ikon, unit, bahasa), bukan record database.

- Field tertutup seperti ComboBox Material (`fieldComboToggleStyle`), menampilkan
  item terpilih memakai template yang sama atau `SelectionBoxItemTemplate` sendiri.
- Popup: kotak cari di atas, daftar virtual di bawah, tanpa kolom, paging atau tombol.
- `ItemsSource`, `SelectedItem` (two-way), `SelectedValue`/`SelectedValuePath`,
  `ItemTemplate`, `DisplayMemberPath`/`SearchMemberPath` untuk teks yang dicari.
- Filter bawaan: mengandung teks, abaikan huruf besar/kecil; bisa diganti
  `Filter` (predicate) atau `StartsWith`. Pencarian di memori; tidak ada sumber async.
- Keyboard: ketik langsung saat terbuka, Down ke daftar, Enter memilih (item
  pertama bila dari kotak cari), Esc menutup tanpa mengubah pilihan.
- Mengikuti aturan list engine: teks tampilan eksplisit, identitas pilihan tetap
  objek/value, tema terang/gelap termasuk disabled.

## Keputusan yang sudah jelas

- Bukan pengganti `LookupEditor`/`ComboEditor` untuk data dan editor grid.
- `ComposerFontPicker` dipakai sementara sampai control bersama ada, lalu diganti.

- 2026-12-16 (pengguna): dibuat langsung di em-system untuk WPF dan MAUI; mendukung grup yang bisa dibuka/ditutup,
  nilai di luar daftar, dan tombol hapus pilihan. Cakupannya control saja, `ComposerFontPicker` belum diganti.
- 2026-12-16 (pengguna): nama control `MatrixDropDown`; setara ComboBox biasa, ditambah pilihan ganda dengan centang
  (`SelectedItems`) dan tombol Collapse all/Expand all. Guide: `doc/engine/engine-matrix-drop-down.md`.

## Pertanyaan terbuka (terjawab 2026-12-16, lihat keputusan di atas)

- Nama control dan lokasinya: `Em.Ui.Wpf.Controls` (engine WPF) atau ikut
  MatrixGrid (master control dokumen, disinkron)?
- Perlu grup/header item (mis. font terbaru di atas)?
- Perlu mode editable (nilai di luar daftar) atau selalu dari daftar?
- Padanan MAUI dibutuhkan atau WPF saja?
