# Document controls and engine

Em ships a data grid, a spreadsheet editor, a word-processing editor, value editors, a print preview and writers for
PDF, XLSX, DOCX and CSV. The code comes from the MatrixGrid project, which stays the master: Em holds a translated copy
made by a sync script, plus a few files of its own (see [Sync](#sync)).

## Layers {#layers}

| Layer | Project / package | Contents |
| --- | --- | --- |
| Renderer-neutral | `Em.Libs` / `EmSys.Libs` (`net10.0`) | Grid query, data providers, export, menus model, editor settings, document model, layout, fonts, PDF/XLSX/DOCX/CSV writers, `SheetSession`, `WriteSession` and their file formats, the HTML editor engine (`Em.Controls.Html`), chart and Gantt snapshots (`Em.Controls.Chart`, `Em.Controls.Gant`) |
| WPF | `Em.Ui.Wpf.Controls` / `EmSys.Ui.Wpf.Controls` (`net10.0-windows`) | `MatrixGrid`, `MatrixSheet`, `MatrixWriter`, `HtmlEditor`, `MatrixChart`, `MatrixGant`, value editors, menus, print preview, themes, `UseDocuments()` |

A server needs only `EmSys.Libs`: `SheetSession` and `WriteSession` are the API for building formatted documents
(styles, tables, headers and footers, fields), so they live in the neutral layer. `Em.Libs` references no UI
framework; `tests/Em.Libs.Tests/DocumentsBoundaryTests.cs` checks it. `Em.Ui.Wpf.Controls` references no commercial
control library; `tests/Em.Ui.Wpf.Controls.Tests/DocumentsBoundaryTests.cs` checks it.

The engine was written as one assembly, so `Em.Libs` grants `InternalsVisibleTo` to `Em.Ui.Wpf.Controls` and to the
two test projects (`src/shared/Em.Libs/Properties/DocumentsAccess.cs`).

### Namespace map

| MatrixGrid | Em folder | Em namespace |
| --- | --- | --- |
| `Core` | `Em.Libs/Controls/Grid` | `Em.Controls.Grid` |
| `Data` (without the sample `GeneratedOrderProvider`) | `Em.Libs/Controls/Grid/Data` | `Em.Controls.Grid.Data` |
| `Query`, `Export`, `Menus` | `Em.Libs/Controls/Grid/...` | `Em.Controls.Grid.Query`, `Em.Controls.Grid.Export`, `Em.Controls.Grid.Menus` |
| `Editors` (settings) | `Em.Libs/Editors` | `Em.Editors` |
| `Editing` | `Em.Libs/Editing` | `Em.Editing` |
| `Documents/Model`, `Layout`, `Fonts`, `Packaging`, `Formats`, `Assets` | `Em.Libs/Documents/...` | `Em.Documents.*` |
| `Documents/PdfEngine` | `Em.Libs/Documents/Pdf` | `Em.Documents.Pdf` |
| `Documents/CellsEngine` (XLSX and CSV writers) | `Em.Libs/Documents/Xlsx` | `Em.Documents.Xlsx` |
| `Documents/WriterEngine` | `Em.Libs/Documents/Docx` | `Em.Documents.Docx` |
| `Sheet/Core` | `Em.Libs/Controls/Sheet/Cells` | `Em.Controls.Sheet.Cells` |
| `Sheet/*` | `Em.Libs/Controls/Sheet/*` | `Em.Controls.Sheet.*` |
| `Write/*` | `Em.Libs/Controls/Write/*` | `Em.Controls.Write.*` (types keep their `Write*` names) |
| `Html/*` | `Em.Libs/Controls/Html/*` | `Em.Controls.Html.*` (`Model`, `Parsing`, `Css`, `Layout`, `Editing`, `IO`) |
| `Wpf/Grid`, `Editors`, `Editing`, `Menus`, `Printing`, `Sheet`, `Themes` | `Em.Ui.Wpf.Controls/...` (same folder names) | `Em.Ui.Wpf.Controls` (one namespace) |
| `Wpf/Write` | `Em.Ui.Wpf.Controls/Writer` | `Em.Ui.Wpf.Controls` |
| `Wpf/Html` | `Em.Ui.Wpf.Controls/Html` | `Em.Ui.Wpf.Controls` |
| `Chart` | `Em.Libs/Controls/Chart` | `Em.Controls.Chart` |
| `Gant` | `Em.Libs/Controls/Gant` | `Em.Controls.Gant` |
| `Wpf/Chart`, `Wpf/Gant` | `Em.Ui.Wpf.Controls/Chart`, `/Gant` | `Em.Ui.Wpf.Controls` |

Control names: MatrixGrid's `GridControl` is `MatrixGrid` here and `MatrixWrite` is `MatrixWriter`; `MatrixSheet`
keeps its name, and so do `MatrixChart` and `MatrixGant` (MatrixGrid spells the Gantt types `Gant*`; Em keeps that
spelling). Other type names are unchanged. Resource keys such as `MatrixGrid.Brush.Primary` and `Material.*` are
not renamed.

Namespace history (user decisions of 2026-11-14): the grid model was first `Em.Grid`, which hid the WPF and MAUI
`Grid` type for code inside the `Em` namespace; it became `Em.Controls`, then `Em.Controls.Grid` once the sheet and
write engines moved under `Em.Controls` too (`Em.Controls.Sheet.*`, `Em.Controls.Write.*`), because the grid
`CellAddress` at the root of `Em.Controls` hid the sheet `CellAddress`. The WPF project, first `Em.Ui.Wpf.Controls`
with one namespace per control group, became `Em.Ui.Wpf.Controls` with every WPF type in the single namespace
`Em.Ui.Wpf.Controls`, which it shares with the controls of `Em.Ui.Wpf.Core` (no type names overlap). `Em.Controls`,
`Em.Editors`, `Em.Editing` and `Em.Documents` are root namespaces: code inside the `Em` namespace resolves a simple name
equal to one of them to that namespace before any `using` directive at the top of the file.

## Server: building files {#server}

A spreadsheet with `SheetSession` and `SheetFiles` (namespaces `Em.Controls.Sheet.Commands`, `Em.Controls.Sheet.Cells`,
`Em.Controls.Sheet.IO`):

```csharp
var session = new SheetSession();
session.SetCell(new CellAddress(0, 0), "Customer");
session.SetCell(new CellAddress(0, 1), "Total");
session.SetCell(new CellAddress(1, 0), "Northwind");
session.SetCell(new CellAddress(1, 1), "1250.5");
session.SetCell(new CellAddress(2, 1), "=SUM(B2:B2)");
session.Format(new CellRange(new(0, 0), new(0, 1)), style => style with { Bold = true });
session.Format(new CellRange(new(1, 1), new(2, 1)), style => style with { NumberFormat = "#,##0.00" });

using var file = File.Create("report.xlsx");
SheetFiles.SaveXlsx(session.Workbook, file);
```

A letter with `WriteSession` and `WriteFiles` (namespaces `Em.Controls.Write.Editing`, `Em.Controls.Write.Model`,
`Em.Controls.Write.IO`):

```csharp
var session = new WriteSession(WriteDocument.Create("Quarterly summary\nSales grew in every region."));
var title = session.Paragraphs().First();
session.Select(new WriteSelection(title, title));
session.ApplyStyle("Title", WriteStyleKind.Paragraph);

var last = session.Paragraphs().Last();
var end = last with { Offset = session.GetParagraph(last)!.Length };
session.Select(new WriteSelection(end, end));
session.InsertTable(rows: 2, columns: 3);   // inserted after the current body paragraph

using (var docx = File.Create("summary.docx"))
   WriteFiles.SaveDocx(session.Document, docx);
await using (var pdf = File.Create("summary.pdf"))
   await WriteFiles.SavePdfAsync(session.Document, pdf);
```

A grid-shaped report from any `IGridDataProvider` with `GridDocument` (namespaces `Em.Controls.Grid`, `Em.Controls.Grid.Data`,
`Em.Controls.Grid.Export`, `Em.Controls.Grid.Query`):

```csharp
var columns = ImmutableArray.Create(
   new GridColumn("Customer", "Customer", GridValueKind.Text),
   new GridColumn("Total", "Total", GridValueKind.Number));
var provider = new InMemoryGridDataProvider(rows);   // or your own provider over a database query
var snapshot = new GridExportSnapshot(columns, GridQuery.Empty, []);
var document = GridDocument.Create(provider, snapshot, new GridExportOptions { Title = "Customers" });

var writer = GridDocument.CreateFormats().Get("xlsx");   // "pdf", "docx" or "csv"
await using var output = File.Create("customers.xlsx");
await writer.WriteAsync(document, output);
```

Rows are streamed from the provider while the file is written, so large views need not fit in memory.

### Merging and stamping PDF files {#pdf-merge-stamp}

`PdfDocument` and `PdfMerger` (namespace `Em.Documents.Pdf`) work on existing PDF files in memory. This appends an
attachment to a printout and marks each attached page in its top-right corner:

```csharp
var document = PdfDocument.Open(printoutBytes);
var attachment = PdfDocument.Open(attachmentBytes);

int first = document.PageCount, count = attachment.PageCount;
document.AppendPages(attachment);
document.StampText(Enumerable.Range(first, count),
   i => $"Attachment L2 · 01231226 · page {i - first + 1}/{count}");

byte[] result = document.ToArray();
```

`StampText(int pageIndex, string text, PdfTextStamp? options = null)` stamps a single page. `PdfTextStamp` sets
`Anchor` (four corners, top or bottom centre), `HorizontalOffset`, `VerticalOffset`, `FontSize` (all in points) and
`Color`. The defaults are top right, 14 pt from the right edge, 7 pt from the top, 7 pt text in dark grey. Positions
follow the page as displayed: crop box, rotation and user unit. The page's own content streams are not changed; the
stamp is a new stream after them.

The text is one line in standard Helvetica with WinAnsiEncoding (ASCII, Latin-1 and characters such as `·`, `•`, `–`
and `€`), not embedded. A character outside that set, or a line break, throws `ArgumentException` before any page
changes; `PdfTextStamp.CanDraw` checks a text first and `PdfTextStamp.MeasureWidth` returns its width. Text is not
wrapped or shrunk, a stamp cannot be removed later, and encrypted PDF files cannot be opened.
## WPF: controls {#wpf}

Reference `EmSys.Ui.Wpf.Controls` and call `builder.UseDocuments()` in the host setup (see [Theme](#theme)).

### XAML namespaces {#xaml-namespaces}

| URI | Prefix | CLR namespace (assembly `Em.Ui.Wpf.Controls`) |
| --- | --- | --- |
| `https://MatrixCode/wpf/controls` | `emc` | `Em.Ui.Wpf.Controls` |

One URI covers every WPF control of the assembly (`src/shared/Em.Ui.Wpf.Controls/Properties/XmlnsDefinitions.cs`). The
URI is case-sensitive. It replaced the five URIs (`/grid`, `/editors`, `/sheet`, `/writer`, `/printing`) of the first
layout on 2026-11-14.

**Engine types from `Em.Libs` are not in the URI.** The plan also mapped the grid model and editor settings namespaces
with `XmlnsDefinition(..., AssemblyName = "Em.Libs")`. Verified on 2026-11-13: the XAML markup compiler rejects such a
type (MC3074, "The tag 'GridColumn' does not exist in XML namespace") and the runtime XAML reader does too, and
`Em.Libs` cannot declare the attribute itself because it lives in a WPF assembly. Name those types with a
`clr-namespace` prefix:

```xml
xmlns:grid="clr-namespace:Em.Controls.Grid;assembly=Em.Libs"
xmlns:query="clr-namespace:Em.Controls.Grid.Query;assembly=Em.Libs"
xmlns:menus="clr-namespace:Em.Controls.Grid.Menus;assembly=Em.Libs"
xmlns:settings="clr-namespace:Em.Editors;assembly=Em.Libs"
```

`tests/Em.Ui.Wpf.Controls.Tests/XamlNamespaceSample.xaml` is compiled with the URI and checks this.

### MatrixGrid

```xml
<Window xmlns:emc="https://MatrixCode/wpf/controls" xmlns:grid="clr-namespace:Em.Controls.Grid;assembly=Em.Libs">
  <emc:MatrixGrid ItemsSource="{Binding Orders}" AutoGenerateColumns="False" ShowGroupPanel="True">
    <emc:MatrixGrid.Columns>
      <grid:GridColumn Key="Customer" Header="Customer" Kind="Text" Width="180" />
      <grid:GridColumn Key="Units" Header="Units" Kind="Number" />
    </emc:MatrixGrid.Columns>
  </emc:MatrixGrid>
</Window>
```

- `ItemsSource` takes in-memory objects; public properties become columns when `AutoGenerateColumns` is true.
- `Provider` takes an `IGridDataProvider` that filters, sorts, groups and pages the data itself (for large or remote
  data). Implement `IDistinctValueCountsProvider` for filter value counts and `IStreamingGridDataProvider` for fast
  exports.
- `Query` (two-way) holds sorting, filters, search, groups and summaries. `CaptureLayout()` / `RestoreLayout()` save
  and restore the layout as JSON.
- `ShowPrintPreview()`, `ExportViewAsync()`, `ExportCommand` and `PrintPreviewCommand` print and export the current
  view; `ExportFormats` holds the writers.
- `MenuDefinitions`, `MenuOpening` and `MenuOpeningCommand` customize the context menus.

#### Selection, row commands and conditional cells

```xml
<emc:MatrixGrid x:Name="DocumentGrid" ItemsSource="{Binding Documents}" SelectedItem="{Binding SelectedDocument}"
                SelectionMode="Single" RowDoubleClickCommand="{Binding Commands[OpenCommand]}" />
```

```csharp
// Menu entries are plain records, not dependency objects, so their commands are set from code.
DocumentGrid.MenuDefinitions.Add(new GridMenuDefinition {
   Region = MenuRegion.RowCell, Mode = GridMenuMode.Replace,
   Items = { new GridCommandItem { Label = "Open", Icon = "Edit", Command = Vm.Commands[nameof(Vm.OpenCommand)] } }
});
```

- `SelectedItem` (two-way) is the focused selected row: the source object for `ItemsSource`, or the `GridRow` for a
  `Provider`. A value set before the rows load is applied when they arrive. `SelectedItems` takes a list (for example an
  `ObservableCollection<object>`) that the grid keeps equal to the selected rows; changes the host makes to it select the
  rows. `SelectionMode` is `Single`, `Multiple` (default) or `Cell`. `GetRowItem(RowKey)` and `GetRowKey(object)` map
  between rows and objects.
- `SelectionMode="Cell"` selects cells instead of rows: click one cell, drag or Shift+click/Shift+arrow for a block from
  the anchor, Ctrl+click/Ctrl+drag to add a block or remove cells already selected, Ctrl+Space to toggle the focused
  cell, Ctrl+A for every cell. `SelectedItems` holds the rows that contain a selected cell, so row commands such as
  Delete act on those rows; `SelectedItem` stays the focused row. `GetSelectedCells()`, `IsCellSelected`,
  `SelectCells`, `UnselectCell(s)`, `SelectAll`, `UnselectAll`, `BeginSelection`/`EndSelection` and the
  `SelectionChanged` event serve code. Ctrl+C copies the selected cells as tab-separated text (Ctrl+Shift+C with
  headers).
- `GridCommandItem` runs a host `ICommand` from a context menu. The command parameter is the object of the row under the
  pointer (or `CommandParameter` when set), and `CanExecute` enables the item. A right-click outside the selection selects
  that row (in cell mode, that cell) first; inside the selection it keeps it.
  `MenuOpeningEventArgs.RowItem` carries the same object. Menu entries are records outside the visual tree, so their
  `Command` is assigned in code (or through `x:Static`/resources), not with `{Binding}`.
- `GridCommandItem` and `GridMenuSubmenu` accept any WPF `ImageSource` through `IconSource`. A XAML definition can use a
  pack URI such as `IconSource="/MyApp;component/Icons/Inspect.png"` or `{StaticResource InspectDrawing}` for a drawing.
  The image fits uniformly in a 20 × 20 DIP slot and dims with the caption when the item is disabled. Set `IconFactory`
  in code to create an image with the menu's `MatrixGrid.Brush.OnSurfaceVariant` brush on each opening. If the factory
  returns null or throws, the menu tries `IconSource` and then the built-in `Icon` key.

  ```csharp
  var inspect = new GridCommandItem
  {
      Label = "Inspect",
      Command = inspectCommand,
      Icon = "Search",
      IconFactory = brush => new DrawingImage(new GeometryDrawing(
          null, new Pen(brush, 1.5), new EllipseGeometry(new Point(10, 10), 7, 7)))
  };
  ```

- `RowDoubleClickCommand` runs with the row object when a double-click does not open an in-place editor. Enter keeps its
  editing role; add a `KeyBinding` on the grid when Enter should run a command on a read-only grid.
- `CellPresentations` entries (`GridCellPresentation`) take functions of `GridCellInfo` for `Background`,
  `Foreground`, `Opacity`, `ToolTip` and `DisplayText`. `GridCellInfo.Item` is the row object. `DisplayText` replaces
  only the shown text: sorting, filtering and summaries keep the value; copy, best fit, finder highlighting and exports
  use the text. `GetDisplayText(RowKey, columnKey)` reads it.
- `GridColumn.ShowInColumnChooser = false` keeps a column out of the column chooser; its visibility then comes from the
  definition, also after `RestoreLayout`. `SearchWhenHidden = true` lets the finder search a hidden column.
  `SummaryFormat` formats the column's summaries (other than Count). `NumericSettings.AllowDecimals = false` accepts
  whole numbers only.
- With `ItemsSource`, a column key that contains a dot (`Customer.Name`) reads that property path of the row object (null on the way gives an empty cell) and an in-place edit writes the last property. Nested `INotifyPropertyChanged` objects are not observed.
- `CellValueChanged` fires after an in-place edit was saved to the row object (or provider), before the view refreshes; `GridCellValueChangedEventArgs` carries the cell address, the column, the row object and the committed value. Use it to recalculate dependent values or command states.
- `BeginningEdit` fires before an in-place editor opens; set `Cancel` to keep one row's cell read-only (for example a
  value that does not apply to that row) while the column stays editable.
- `ExportToFileAsync(path, formatId, options)` exports the view to a file without any dialog (`formatId` is `xlsx`,
  `pdf`, `docx` or `csv`), writing through a temporary file next to the target.
- `GridColumn.TextFormat = GridTextFormat.Html` (namespace `Em.Controls.Grid`) shows a string column as rendered,
  read-only HTML with the `HtmlEditor` engine, for columns that store `HtmlEditor` output (for example a special
  condition or confidential note). Rows grow to their tallest HTML cell, as DevExpress rows do, up to
  `MatrixGrid.RowMaxHeight` (unlimited by default, never below 36 DIP); a clipped cell shows the whole fragment in its
  tooltip. Old values without tags are shown as plain text with their line breaks. With `ItemsSource`, sorting,
  filtering, grouping, the finder, copy, `GetDisplayText` and exports use the plain text; a custom provider receives
  the raw HTML and sorts or filters with `Em.Controls.Html.IO.GridHtmlText.ToPlainText`. HTML cells never open an
  in-place editor; edit them with `HtmlEditor` in a form or dialog. `Overflow = GridCellOverflow.Clip` keeps the
  standard row height instead: a clipped cell shows a more button (⋯) that opens the whole content in a popup, and
  the tooltip shows it too.
- Plain text cells show one line with an ellipsis. `GridColumn.TextWrapping = true` wraps a text column at its width,
  keeps line breaks and grows rows the same way (also honouring `Overflow` and `RowMaxHeight`).

  ```csharp
  grid.Columns.Add(new GridColumn("cConditionRemark", "Special Condition", GridValueKind.Text)
  {
      Width = 260, TextFormat = GridTextFormat.Html
  });
  ```
- Drag-and-drop payloads that the grid does not own pass through its header and group panel, so a drop handler set on
  the grid (or an attached drop behaviour) receives them over the whole control.

### MatrixSheet and MatrixWriter

```xml
<emc:MatrixSheet xmlns:emc="https://MatrixCode/wpf/controls" ToolbarStyle="Ribbon" Source="{Binding WorkbookPath}" />
<emc:MatrixWriter xmlns:emc="https://MatrixCode/wpf/controls" Mode="Viewer" Source="{Binding DocumentPath}" />
```

Both derive from `EditorControl`: `Mode` (`Full` or `Viewer`), `ToolbarStyle` (`Compact` or `Ribbon`),
`ShowToolbar`, `AllowOpen`, `Source` (a file opened in the background), `ExecuteCommand(id)` and the `DocumentChanged`
event. `Session` gives the underlying `SheetSession` or `WriteSession`; `LoadWorkbook` and `LoadDocument` show a
workbook or document built in code.

`OpenAsync(stream, fileName)` opens content that is not a local file, such as a download, through the same path as
`Source`: the extension of `fileName` picks the format, the stream is read in the background behind the waiter and is
not closed, and `OpenError`, `OpenWarnings` and `OpenCompleted` report the result. `OpenExtensions` lists what an editor
opens; the static `MatrixSheet.SupportedExtensions`/`CanOpen` (`.xlsx`, `.csv`) and
`MatrixWriter.SupportedExtensions`/`CanOpen` (`.docx`, `.rtf`) tell a host which editor fits a file before creating one.

### RTF content {#rtf}

A host that stores rich text as RTF (for example a text column written by an older RTF editor) binds it to
`MatrixWriter.RtfText`:

```xml
<emc:MatrixWriter RtfText="{Binding Content}" Mode="{Binding EditorMode}" ToolbarStyle="Compact" AllowOpen="False" />
```

A new value loads the document and clears the undo history and `HasChanges`; null or empty text loads an empty
document. Edits are written back after 300 ms without changes and when the editor loses keyboard focus; call
`FlushRtfText()` before saving the bound value. `RtfWarnings` lists content that was skipped. `Mode = Viewer` makes the
content read-only. On a server, `WriteFiles.ReadRtf`/`OpenRtf` and `WriteRtf`/`SaveRtf` (namespace
`Em.Controls.Write.IO`) convert between RTF and `WriteDocument`. RTF keeps direct formatting only: style sheets become
direct formatting, lists are single-level, and footnotes, comments, objects, shapes, WMF/EMF pictures and nested tables
are skipped.

### Editing a stored document {#save-to-stream}

`SaveAsync(stream, fileName)` is the counterpart of `OpenAsync`, for a host that uses `MatrixSheet` or `MatrixWriter`
as the editor of a document it keeps itself, such as a file in object storage. The extension of `fileName` picks the
format from `SaveExtensions` (`MatrixSheet.SaveFormats`: `.xlsx`, `.csv` for the active sheet, `.pdf`;
`MatrixWriter.SaveFormats`: `.docx`, `.rtf`, `.pdf`). An open in-place cell edit is committed first, commands are held behind
the waiter while the document is written, and the stream is flushed but not closed and need not seek. Invalid arguments
throw at once; write errors are thrown from the returned task.

`HasChanges` (read-only, bindable) turns true when the document changes in full mode and false after a load, an open or
a save to the native format (`.xlsx` or `.docx`); exports leave it unchanged. `SaveRequested` is raised when the user
runs Save or Export; set `Handled` to suppress the built-in save dialog and save through the host instead. Upload calls
read their content from a stream, so the host writes into a buffer and uploads it:

```csharp
editor.SaveRequested += async (_, args) =>
{
    if (args.IsExport)
        return; // keep the built-in Export dialog for PDF and CSV
    args.Handled = true;
    using var buffer = new MemoryStream();
    await editor.SaveAsync(buffer, fileName);
    buffer.Position = 0;
    await UploadAsync(buffer); // the host's own storage action
};
```

### Lookup editor {#lookup-editor}

`LookupEditor` picks one option from a searchable popup. The popup always has a Name column (`EditorOption.Label`);
the search fields of the options are extra columns.

- `FieldHeaders` names the extra columns. An empty list shows the Name column only. When it is not set, one Details
  column appears only if an option has `SearchFields` or the options come from `LookupSettings.AsyncSource`, whose
  fields are not known in advance. It is init-only, so an editor with its own headers is created in code.
- `AutoWidth` (default true) makes the popup at least as wide as the editor and fits each column to the listed choices,
  up to 420 DIP per column. The last column takes the spare space, and the popup only grows while it is open. False keeps
  the fixed widths: 160 DIP for Name and 120 DIP for each extra column.

### HTML editor {#html-editor}

`HtmlEditor` is a multiline WYSIWYG editor for an HTML fragment, for HTML fields of reports (DevExpress XtraReport, Crystal
Reports and other engines), e-mail bodies and rich notes. It has a compact toolbar only, never runs script and needs no
browser.

```xml
<Window xmlns:emc="https://MatrixCode/wpf/controls"
        xmlns:html="clr-namespace:Em.Controls.Html.Editing;assembly=Em.Libs">
  <emc:HtmlEditor HtmlSource="{Binding SpecialCondition}" Css="{Binding ReportCss}"
                  Tools="History, BlockStyle, Font, TextStyle, Color, Alignment, Indent, List, Table, Field"
                  Fields="{Binding ReportFields}" />
</Window>
```

- `HtmlSource` (two-way by default) is the clean fragment that is stored. Edits are pushed after 300 ms without changes
  and at once when the editor loses keyboard focus; `Flush()` pushes from any thread. A new value from the binding
  reloads the content and clears `HasChanges`; `AcceptChanges()` clears it as well.
- `Css` styles only what the editor shows and is never written into `HtmlSource`. The cascade is the base CSS of the
  active theme (`LightBaseCss` or `DarkBaseCss`), then `Css`, then inline `style`. The theme follows the control palette
  (`GridTheme.Mode`, or the Em theme through `UseDocuments()`); in the dark theme, content colours below 4.5:1 are
  lightened in the view only. `PaperView` previews the content on white paper with the light base CSS.
- Content does not use the UI font: its default comes from the base CSS (Segoe UI 10pt). Set the base CSS to the font
  of the report field so the editor matches the printed output.
- `Tools` (`HtmlEditorTools` flags) hides tool groups; a hidden tool is disabled too, so its shortcuts do nothing and
  pasted content of that kind is dropped or flattened. `ShowToolbar`, `IsReadOnly` (Copy, Find, Source view and Paper
  view stay), `ViewMode` (`Design` or `Source`), `FontFamilies`, `FontSizes`, `IndentStep` (CSS pixels) and
  `MaxImageBytes` complete the configuration.
- `ToolbarSize` (`HtmlToolbarSize`) fits the toolbar to the field: `Standard` (48-DIP bar, 32-DIP buttons, drop-downs for
  style, font and size), `Compact24` (28-DIP bar, 24-DIP buttons, 16-DIP icons) and `Compact16` (20-DIP bar, 16-DIP
  buttons, 12-DIP icons, for mouse use). The compact sizes replace the drop-downs with Style and Font menu buttons whose
  tooltips show the current values. `Auto` picks `Compact16` below 120 DIPs of editor height and `Compact24` below 200,
  and returns to a larger size only 30 DIPs above those limits.
- Keyboard: Enter starts a paragraph and Shift+Enter inserts a line break. In a table, Enter adds a row below the current
  row (Shift+Enter breaks the line inside the cell), Enter in an empty last row removes it and continues below the table,
  and Tab/Shift+Tab move between cells (Tab in the last cell adds a row). Enter in an empty last paragraph of a quote
  leaves the quote. When a table or quote is the first or last element, Up/Left at its start, Down/Right at its end, or a
  click above or below it starts a new paragraph there (`HtmlSession.LeaveBlock`).
- `Fields` takes `HtmlField` items (name, caption, optional group). A chip is stored as
  `<span data-field="Name">Caption</span>`; chips with names outside the list show as invalid. `HtmlField` and
  `HtmlEditorTools` live in `Em.Libs`, so XAML names `HtmlField` with a `clr-namespace` prefix (see
  [XAML namespaces](#xaml-namespaces)); flag values of `Tools` are plain text.
- Pictures are always embedded as data URIs; only PNG, JPEG and GIF files are accepted, checked by signature.
- `Session` (`Em.Controls.Html.Editing.HtmlSession`) is the renderer-neutral session behind the control.

A host sets the base CSS, fonts and tools once per application with an implicit `Style`, so every editor matches the
host's reports:

```xml
<Application.Resources>
  <Style TargetType="emc:HtmlEditor">
    <Setter Property="LightBaseCss" Value="body { font-family: Arial; font-size: 9pt; color: #1b1b1f } p { margin: 0 0 6px }" />
    <Setter Property="DarkBaseCss" Value="body { font-family: Arial; font-size: 9pt; color: #e3e2e6 } p { margin: 0 0 6px }" />
    <Setter Property="IndentStep" Value="24" />
  </Style>
</Application.Resources>
```

`MaxSourceLength` caps `HtmlSource` in characters, markup included (set it to the column size, e.g. `2000` for
`nvarchar(2000)`): edits that would exceed it are not applied and the editor beeps, while deleting, undo and longer
stored values keep working.

The editor follows the palette of its window: under `UseDocuments()` it switches to the dark base CSS with the Em theme
and, when `LightBaseCss`/`DarkBaseCss` keep their defaults, uses the theme colours. Neither the base CSS nor `Css` is
ever written into `HtmlSource`.

`HtmlBaseCss.Create(colors, font)` builds a base sheet from palette roles when a host wants the built-in rules with its
own font. One editor may still override a setter locally.

On a server, `EmSys.Libs` alone prepares stored fragments for a renderer (namespace `Em.Controls.Html.IO`):

```csharp
var css = LoadReportCss();
var forReport = HtmlCssInliner.Inline(HtmlFieldTokens.Convert(html, name => $"[{name}]"), css, HtmlInlineProfile.Report);
var (body, pictures) = HtmlImages.ExtractEmbedded(HtmlCssInliner.Inline(html, css, HtmlInlineProfile.Email));
var plain = HtmlPlainText.ToPlainText(html);
```

`HtmlSanitizer.Sanitize` cleans HTML from any source to the subset, and `HtmlFieldTokens.Resolve` replaces field chips
with HTML-encoded values.

Localization and scale: `TextResolver` (`Func<string, string?>`) localizes every text the editor shows. It receives a key
of `HtmlEditorText.Defaults` (for example `Command.Bold`, `Toolbar.Options`, `Find.Found`, `Message.NothingToUndo`) and
returns the host's text, or null for the English default; texts with placeholders use `{0}` format items. Without a
resolver the editor is unchanged. `PopupScale` scales the menus, submenus, pop-ups and dialogs the editor opens, which do
not inherit the transform of the host window; a host with a UI zoom sets the same factor.

```csharp
editor.TextResolver = key => Languages.TryGet("HtmlEditor." + key); // null keeps English
editor.PopupScale = uiScale;
```

#### Read-only HTML view {#html-view}

`HtmlView` shows a fragment read-only with the same parser, CSS cascade, layout and painter as `HtmlEditor`, so both
look the same. It has no caret, selection, toolbar, undo, timers or focus, so a screen can hold many of them (a report
designer canvas, cards, previews).

- `HtmlSource`, `Css`, `LightBaseCss`, `DarkBaseCss` and `PaperView` work as in the editor; `PaperView` draws the content
  as it prints (light base CSS, no contrast correction) on any theme.
- `Zoom` is the number of control units per CSS pixel: the content is laid out at the control width divided by `Zoom`
  and drawn scaled by it, so a host whose units are not DIPs (millimetres on a report page) shows physical sizes. Any
  further render or layout transform keeps the vector glyphs sharp without a new layout.
- The view clips to its bounds. `ContentHeight` reports the height the whole content needs at the current width, in
  control units, for can-grow behaviour; `HtmlView.MeasureHeight(html, width, css)` measures without a control.

### Document viewer {#viewer}

`UseDocuments()` also registers a built-in read-only document viewer (navigation `em.viewer.document`), the counterpart
of the PDF viewer for every format MatrixSheet and MatrixWriter open. Like the PDF viewer it belongs to no module and no
claim: it only shows what the caller's loader returns, so the right to the document is checked by the action the loader
calls.

```csharp
if (DocumentViewers.CanView(fileName))
    await NavigationEntry.ViewDocument($"Attachment:{documentId}:{fileName}",
        token => Service.DownloadAttachment(documentId, token), fileName);
```

`ViewDocument` (on `NavigationEntry`, or `EmApp` for the main stack) sends a PDF to `ViewPdf` and a spreadsheet or
document to the document viewer, which shows it in `MatrixSheet` or `MatrixWriter` with `Mode = Viewer` and
`AllowOpen = false`. The viewer reloads through its loader, reports skipped content as warnings, and Save as writes the
original bytes unchanged. `DocumentViewers.KindOf` and `SupportedExtensions` tell which viewer fits a file; anything
else (`DocumentViewKind.None`) should still be offered as a download. The title is the entry key: include the document
identifier so two attachments with the same name open in their own tabs.

### MatrixChart and MatrixGant {#chart-gant}

Both controls take immutable snapshots from `Em.Libs` and draw them; the host replaces the snapshot to change the data.

```xml
<Grid xmlns:emc="https://MatrixCode/wpf/controls">
  <Grid.RowDefinitions>
    <RowDefinition />
    <RowDefinition />
  </Grid.RowDefinitions>
  <emc:MatrixChart Data="{Binding Chart}" Viewport="{Binding Viewport}" SelectedPoint="{Binding SelectedPoint}" />
  <emc:MatrixGant Grid.Row="1" Project="{Binding Project}" DayWidth="{Binding DayWidth, Mode=TwoWay}"
                  SelectedTaskId="{Binding SelectedTaskId}" DateEditCommand="{Binding EditDates}" />
</Grid>
```

- **Chart** (`Em.Controls.Chart`): build `ChartData` from a `ChartAxisKind` (numeric, category or UTC time) and
  `ChartSeries` of `ChartPoint`s; a null value leaves a gap. `Line`, `Area`, `Column` and `Scatter` series share one
  plot; `IsRotated` draws horizontal bars and `ShowCrosshair` the hover crosshair. Wheel zooms, middle drag pans, a left
  click selects a point; `ZoomAt`, `SelectAt`, `ResetViewport` and `TryGetProjection` serve the host. Bind a nullable
  `ChartViewport` to keep the view and clear it when the data changes to another domain.
- **Stacked columns and value labels**: give `Column` series the same `StackGroup` (an `init` property) to stack them per
  argument in series order; positive and negative values stack on separate sides, in both orientations, and each group
  takes one side-by-side column position. Extent, dense sampling, hit testing and selection follow the stacks.
  `ShowValueLabels` with an optional numeric `ValueLabelFormat` (e.g. `N0`) labels a series: above markers, beyond or
  inside unstacked columns, centred inside stacked segments when they fit. `MatrixChart.ShowStackTotals` and
  `StackTotalFormat` add the net total of each stack. Overlapping labels and labels on very dense series are skipped.
- **Crosshair label** (`ShowCrosshairLabel`, on by default): hovering the plot snaps to the nearest visible argument with
  a value and shows a themed label beside the pointer, like the DevExpress crosshair: the argument as header, then one
  row per series with a value there (series color swatch, `Title : value` in `ValueLabelFormat` or `G10`, current
  culture). Series without a value at that argument are omitted; with `ShowStackTotals` a `Total` row per stack group
  is added. The crosshair argument line snaps to the same argument and marker points there get a highlight ring. Set
  `ShowCrosshairLabel="False"` to turn it off. `ChartData.FindCrosshair` and `MatrixChart.GetCrosshairAt` return the same
  content (`ChartCrosshair`) for other renderers and tests. The label is opened by the control itself, so a host
  `ToolTip` on the chart is not needed and should not be set.

```csharp
var series = departments.Select(dept => new ChartSeries(dept.Code, dept.Name, ChartSeriesKind.Column, dept.Points)
    { StackGroup = "load" }).ToList();
series.Add(new ChartSeries("total", "Total per day", ChartSeriesKind.Line, totals)
    { ShowValueLabels = true, ValueLabelFormat = "N0" });
chart.Data = new ChartData(ChartAxisKind.Category, series);
```
- **Gant** (`Em.Controls.Gant`): build `GantProject` from `GantTask`s (unique id, optional `ParentId` for the tree,
  `DateOnly` start and exclusive finish, progress 0..1) and optional `GantLink`s. Summary rows span their leaf tasks.
  Dragging a leaf bar or its finish edge, or Ctrl(+Shift)+Left/Right, raises `DateEditCommand` with a validated
  `GantDateEdit`; apply it with `Project.TryApply(edit, out var next)` and assign `next`. `SetExpanded`,
  `BringTaskIntoView` and `RequestDates` serve the host.
- **Gant outline columns, today line and totals**: `Columns` takes a list of `GantColumn` (header, preferred width,
  `Func<GantRow, string?>` text, `GantColumnAlignment`) shown after the name column; `GantColumn.Start`, `Finish`
  (inclusive last day, `GantColumn.InclusiveFinish`), `Duration` and `Progress` cover common cases. `NameHeader` and
  `NameColumnWidth` (default "Task", 260) set the name column. The outline grows with its columns but leaves the timeline
  at least 30% of the body; the name column shrinks first, then trailing columns are clipped. `OutlineWidth` and
  `RowViewportHeight` report the current geometry, e.g. to fit `DayWidth` to the schedule. `TodayDate` (a host-supplied
  `DateOnly?`) draws a dashed "Today" line. `ShowTotalSummary` adds a footer row where each column's `Summary` function
  receives `GantProject.LeafRows` (all leaves, collapsed or not); `TotalSummaryCaption` labels it.

```csharp
gant.Columns =
[
    new GantColumn("Qty", 64, row => Quantity(row.Task.Id), GantColumnAlignment.Right)
    {
        Summary = rows => rows.Sum(row => Quantity(row.Task.Id)).ToString("N0")
    },
    GantColumn.Start(format: "dd MMM yy"),
    GantColumn.Finish("Due", "dd MMM yy")
];
gant.TodayDate = DateOnly.FromDateTime(DateTime.Today);
gant.ShowTotalSummary = true;
```
- **Export**: `ChartGantDocuments.ChartPoints`, `GantTasks` and `GantDependencies` (`Em.Controls.Grid.Export`) return
  table documents for the CSV and other tabular writers, with every point and every task regardless of view. When any
  chart series is stacked, the chart table ends with a `StackGroup` column.

The full API and limits are in MatrixGrid's `docs/chart-gant/PublicAPI.md` and `KnownLimitations.md` (not copied here).
The controls draw with the same `MatrixGrid.Brush.*` palette, so `UseDocuments()` themes them too.

### Print preview

`PrintPreviewWindow` takes a function that builds a `Document` for a page setup, plus the export formats. The grid and
both editors open it themselves; open it directly for documents built with `GridDocument` or your own blocks.

## Theme {#theme}

The controls draw with `MatrixGrid.Brush.*` resources. On their own they use the built-in Light palette (or Dark
through `GridTheme.Mode`). `builder.UseDocuments()` registers `DocumentsThemeApplier`, which sets
`GridTheme.UseHostPalette` and writes every palette brush into the application resources each time the Em theme is
applied, so switching the Em theme switches the controls, their popups, menus and dialogs.

| Palette role | Source |
| --- | --- |
| `Primary`, `OnPrimary`, `PrimaryContainer`, `OnPrimaryContainer` | Em `Primary`, `OnPrimary`, `PrimaryContainer`, `OnPrimaryContainer` |
| `SecondaryContainer`, `OnSecondaryContainer` | Em `SecondaryContainer`, `OnSecondaryContainer` |
| `Success`, `Error`, `ErrorContainer`, `Scrim` | Em `Success`, `Error`, `ErrorContainer`, `Scrim` |
| `Surface`, `SurfaceContainerLow`, `SurfaceContainer`, `SurfaceContainerHigh` | Em tokens of the same name |
| `OnSurface`, `OnSurfaceVariant`, `Outline`, `OutlineVariant` | Em tokens of the same name |
| `StateHover` | Em `OnSurface` at 8% opacity |
| `StateSelected` | Em `Primary` at 12% (Light) or 16% (Dark) opacity |
| `StateDisabled` | Em `OnSurface` at 38% opacity |
| `TertiaryContainer`, `OnTertiaryContainer`, `SurfaceContainerLowest`, `SurfaceContainerHighest`, `InverseSurface`, `InverseOnSurface` | Built-in Light or Dark palette, chosen by `ThemeBase.Variant` (Em has no such tokens) |

Without `UseDocuments()` the controls keep their built-in palette, which is also how they behave outside an Em host.

## Renderers {#renderers}

Only WPF is implemented. The neutral layer (queries, documents, layout as drawing commands, sessions, writers) has no UI
dependency, so another renderer gets its own project, for example `Em.Ui.Avalonia.Controls`, with the same control
class names, without changing `Em.Libs`. MAUI has no document controls yet; a MAUI app can still use the neutral layer.

## Sync {#sync}

MatrixGrid is developed in the sibling checkout `..\MatrixGrid` and stays the master. Features and fixes are made
there, then copied:

1. Commit the change in MatrixGrid (its public members need English XML comments; CS1591 is an error there).
2. Run `scripts\sync-matrixgrid.cmd` or the RunBay action **Sync MatrixGrid**. `-Source <path>` points to another
   checkout and `-WhatIf` only reports.
3. Build and test (`Build Documents`, `Test Documents`), then commit with the MatrixGrid commit in the message.
   `scripts/sync-matrixgrid/last-sync.json` records the source commit and time.

`scripts/sync-matrixgrid/map.json` drives the copy: folder maps (code, tests, `licenses/`), full-name namespace maps,
the two control renames (also applied to file names), string rewrites (pack URIs, `InternalsVisibleTo`, the old xmlns
URI), exclusions (demo, benchmarks, the FlaUI desktop smoke tests, MatrixGrid's own architecture tests and xmlns file, project
files) and the files Em owns. The script copies only files tracked by Git in MatrixGrid, converts the tests from xUnit
v2 to v3, and deletes a copied file whose source is gone, but only inside mapped folders and never an owned file.

**Do not edit synced files in Em.** They are overwritten by the next sync. Fix the map or the script when a translation
is wrong, or fix the source in MatrixGrid and sync again. Files Em owns:

- `src/shared/Em.Libs/Em.Libs.csproj`, `src/shared/Em.Libs/Properties/DocumentsAccess.cs`
- `src/shared/Em.Ui.Wpf.Controls/Em.Ui.Wpf.Controls.csproj`, `README.md`, `DocumentsExtensions.cs`,
  `DocumentsThemeApplier.cs`, `Properties/XmlnsDefinitions.cs`
- `tests/Em.Libs.Tests/DocumentsBoundaryTests.cs`, `tests/Em.Ui.Wpf.Controls.Tests/Em.Ui.Wpf.Controls.Tests.csproj`,
  `DocumentsBoundaryTests.cs`, `DocumentsThemeApplierTests.cs`, `XamlNamespaceSample.xaml(.cs)`
- `THIRD-PARTY-NOTICES.md`

The sample `GeneratedOrderProvider` becomes the test fixture `tests/Em.Libs.Tests/Controls/Grid/Fixtures/`, which the WPF tests
link. Third-party licenses are in `THIRD-PARTY-NOTICES.md` and `licenses/`, packed with both packages.

## Limitations {#limitations}

The controls inherit MatrixGrid's known limitations; see `docs/KnownLimitations.md`, `docs/SheetEngine.md` and
`docs/WriteEngine.md` in the MatrixGrid repository (not copied here). In Em in particular:

- The bundled Noto Sans font (about 570 KB) is embedded in `Em.Libs`, so every consumer of `EmSys.Libs`, including MAUI
  apps, carries it. `Em.Ui.Wpf.Controls` embeds a second copy as a WPF resource for on-screen text.
- No GUI or visual check of the controls inside an Em host has been run yet, including `HtmlEditor`, `MatrixChart`
  and `MatrixGant`.
- `MatrixChart` has one plot and a numeric value axis (no secondary or logarithmic axes, 100% or line/area stacking,
  label connectors or data editing; stacking applies to columns and bars only);
  `MatrixGant` uses a calendar-day ruler without work calendars, constraints, critical path or link editing. Neither
  has image export or a printable layout yet.
- `MatrixGant` outline columns are fixed-width read-only text: no resizing, sorting, filtering, in-cell editing or
  templates, and no horizontal scroll in the outline (columns beyond the width limit are clipped). The total summary is
  one footer row over all leaf rows, without group summaries, and the today line does not refresh itself.
- `Em.Controls` and the other new root namespaces hide same-named types for code inside the `Em` namespace (see
  [Layers](#layers)).
