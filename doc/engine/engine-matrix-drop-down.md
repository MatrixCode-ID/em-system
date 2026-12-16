# Matrix Drop Down

`MatrixDropDown` is a drop-down with a search box over a plain list, for choosing one or several entries of a list that
is already in memory: fonts, units, languages, themes. It exists for WPF (package `EmSys.Ui.Wpf.Controls`) and MAUI
(package `EmSys.Ui.Maui.Core`) with the same property names. Both run on `MatrixDropDownList` in `EmSys.Ui.Core`.

The closed field always shows the selection. Opening it shows the search box, the rows and, when the list has groups,
the buttons Collapse all and Expand all.

## Which control to use

| Need | Control |
| --- | --- |
| A short or medium list in memory, with search, groups, a template, check boxes or free text | `MatrixDropDown` |
| Records with columns, paging or a search on the server | [`LookupEditor`](engine-documents.md) |
| An editor inside a `MatrixGrid` cell | `ComboEditor` or `LookupEditor` |

## Activation

There is nothing to register: no builder call, claim, setting or database object.

- WPF: reference `EmSys.Ui.Wpf.Controls` and declare `xmlns:emc="https://MatrixCode/wpf/controls"`.
- MAUI: declare `xmlns:controls="clr-namespace:Em.Ui.Maui.Controls;assembly=Em.Ui.Maui.Core"`.

## Single selection

WPF:

```xml
<emc:MatrixDropDown ItemsSource="{Binding Units}"
                    DisplayMemberPath="Name" SelectedValuePath="Code" SearchMemberPath="Code,Name"
                    GroupMemberPath="Category" SelectedValue="{Binding UnitCode}"
                    Placeholder="Select a unit" ShowClearButton="True"
                    AutomationProperties.Name="Unit" />
```

MAUI adds `Label`, `Help` and `Error`, as in `MaterialField`:

```xml
<controls:MatrixDropDown Label="Unit" Help="Used on new documents" Error="{Binding UnitError}"
                         ItemsSource="{Binding Units}" DisplayMemberPath="Name" SelectedValuePath="Code"
                         SelectedValue="{Binding UnitCode}" />
```

Set `DisplayMemberPath` for objects, also together with an `ItemTemplate`: the closed field, the search and screen
readers need the text. Without it an object has no text; its type name is never shown.

## Several selected items

`AllowMultiple` gives every item a check box. A check applies at once and the popup stays open; there is no OK button.

```xml
<emc:MatrixDropDown ItemsSource="{Binding Languages}" DisplayMemberPath="Name" AllowMultiple="True"
                    SelectedItems="{Binding SelectedLanguages, Mode=OneWay}" />
```

```csharp
public ObservableCollection<Language> SelectedLanguages { get; } = [];
```

- A list that can be changed is updated in place and never replaced. Changes the view model makes are followed when the
  list is an `ObservableCollection`.
- `SelectedItems` and `SelectedValues` bind two-way by default. **WPF throws for a two-way binding to a property without
  a setter**, so write `Mode=OneWay` for a get-only collection as above; the list is still filled.
- With a settable `IList` property a two-way binding may start with `null`; the control then supplies an
  `ObservableCollection<object>`. An array or another list of fixed size is replaced by such a collection as well, which
  cannot be assigned to a property of type `Language[]`.
- Bind either `SelectedItems` or `SelectedValues` as the source of the selection. When both are set, the one set last
  decides.

## Properties

| Property | Default | Meaning |
| --- | --- | --- |
| `ItemsSource` | | The choices. Collection changes are followed, also from another thread. `null` entries are skipped. |
| `DisplayMemberPath` | | Property with the display text, or a dotted path such as `Owner.Name` |
| `SearchMemberPath` | display text | Properties that are searched, separated by commas |
| `Filter` | contains, ignoring case | `Func<object, string, bool>` that replaces the matching; receives the item and the trimmed text |
| `GroupMemberPath` | | Property with the group name; empty shows no groups |
| `SelectedValuePath` | the item | Property used for `SelectedValue` and `SelectedValues` |
| `SelectedItem`, `SelectedValue`, `SelectedIndex` | `null`, `null`, -1 | The selection, two-way. `SelectedIndex` is the position in `ItemsSource`, not in the search result. |
| `AllowMultiple` | `false` | Check boxes and several selected items |
| `SelectedItems`, `SelectedValues` | | The live lists of the selection, see above |
| `DisplayValue` | | Read-only text of the closed field; several texts are separated by commas in the order of `ItemsSource` |
| `AllowCustomValue`, `CustomValue` | `false`, `null` | Free text, see below |
| `ItemTemplate` | | Draws an item in the list; its data context is the item |
| `SelectedItemTemplate` | | Draws the selected item in the closed field; single selection only |
| `ShowClearButton` | `false` | Shows × while something is selected |
| `Placeholder`, `SearchPlaceholder` | empty, `Search` | Hints of the field and the search box |
| `IsReadOnly` | `false` | Shows the value; the popup does not open and × is hidden |
| `IsDropDownOpen` | `false` | Opens or closes the popup, two-way |
| `MaxDropDownHeight` | 280 | Largest height of the list. WPF only; the MAUI panel follows the screen. |
| `Label`, `Help`, `Error` | empty | MAUI only |

`SelectionChanged` is raised once per change, after all properties have their new value, with `OldValue`, `NewValue`,
`AddedItems` and `RemovedItems`. `DropDownOpened` and `DropDownClosed` follow the popup. `ClearSelection()` removes the
selection and the custom value.

## Behaviour

- **The selection is never dropped by itself.** An item or value that is not in `ItemsSource` stays selected, with
  `SelectedIndex` -1, and is matched again when the choices change. A value set before the choices arrive is therefore
  kept, and a reload with new objects finds the selection again by `SelectedValuePath`. Call `ClearSelection()` when a
  removed choice must also leave the selection.
- With several selected items, `SelectedItem`, `SelectedValue` and `SelectedIndex` point at the first one in the order of
  `ItemsSource`. Setting one of them replaces the whole selection.
- Groups and items keep the order of `ItemsSource`; sort the source when the list must be sorted. Items without a group
  name come first, without a header.
- A search opens every group with results for the moment and hides the others. Clearing the search text brings back the
  groups as the user left them. That state lives as long as the control.
- Closing the popup without a choice changes nothing. Checks already made are kept.

### Custom values

With `AllowCustomValue`, text that no item has exactly is offered as the first row, `Use "<text>"`. The comparison is
case-sensitive. `CustomValue` and `SelectedItem` are never set together: using one clears the other. Custom values are
not available with `AllowMultiple`.

Enter in the search box chooses the item with exactly the typed text, otherwise the first row, which is `Use "<text>"`
when custom values are allowed.

## Keyboard (WPF)

| Key | Action |
| --- | --- |
| F4, Alt+Down, Enter, Space | Open the popup |
| Typing on the closed field | Open the popup with the text in the search box |
| Down | From the search box into the list |
| Up on the first row, or typing in the list | Back to the search box |
| Enter | Choose the row, or the default row from the search box |
| Space | Check or uncheck an item, open or close a group |
| Left, Right on a group | Close or open it; Left on an item goes to its group |
| Esc, F4, Alt+Up | Close |
| Tab | Moves between the search box, the group buttons and the list |

UI Automation reports a combo box with its text and its expanded state. Rows report Checked, Selected, Expanded or
Collapsed as item status.

## MAUI panel

A tap opens a panel from the bottom edge: title, search box, group buttons, list and a close button. In the engine's
shell it is the overlay `ShellOverlay.Choices`, so Back, a tap on the dimmed area, navigation and a change of account
close it before anything else. On a page outside the shell the panel gets a modal page of its own. Touch targets are at
least 48 units, font scaling stays on and reduced motion is respected.

## Limits

- The whole list is in memory and there is no asynchronous source. Rows are virtualized, but every keystroke goes
  through all items.
- Adding many items one by one to a bound `ObservableCollection` refreshes the list each time; assign a filled collection
  when loading.
- A group cannot be checked as a whole, and the state of the groups is not stored.

## Maintainer notes

- Design: `doc/design/MatrixDropDown.figcraft`, described in `doc/design/README.md`.
- The WPF files are listed as `owned` in `scripts/sync-matrixgrid/map.json`; they do not come from MatrixGrid.
- Tests: `tests/Em.Ui.Core.Tests/MatrixDropDownListTests.cs` (search, groups, selection) and
  `tests/Em.Ui.Wpf.Controls.Tests/MatrixDropDownTests.cs` (bindings and layout without a window).
