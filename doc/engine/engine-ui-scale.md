# UI scale (WPF)

A user-controlled display zoom for WPF hosts. The user picks a percentage from a chip in the status bar, or
presses Ctrl+= / Ctrl+- / Ctrl+0, and every window of the application is magnified or reduced as one picture:
the main window (tabs, menus, screens, status bar, the hand-made title row), the login screen, `EmWindow`
dialogs, detached windows and plain `Window`s.

The UI scale is **not a density**. The shared Material styles (`Styles/MaterialDesign.xaml`) keep their own
sizes; nothing in a style changes. A module or host that wants a compact density sets that up in its own
resources; the UI scale then zooms the result.

MAUI is not covered: Android already follows the system font scale and the MAUI shell has no status bar.

## Turning it on

The feature is opt-in. A host that never calls `UseUiScale` behaves exactly as before.

```csharp
var emApp = EmApp.BuildApp(args, builder => {
   builder.ApplicationName = "My Product";
   builder.UseUiScale();                                   // default steps
   // builder.UseUiScale(o => o.Steps = [80, 90, 100, 125, 150]);
});
```

Call it from the host, not a module. A second call replaces the first.

### Options (`UiScaleOptions`)

| Member | Default | Rule |
| --- | --- | --- |
| `Steps` | 70, 80, 90, 100, 110, 120, 130, 150 | Each value 50-200, no duplicates, must contain 100. Sorted ascending at build time. |

A wrong list throws `InvalidOperationException` from `EmApp.BuildApp`, before any window appears.

## What the user sees

- **Status bar chip**: a small `100%` text in the engine's system slots, directly left of the version
  (`v1.3.0-alpha.1` / `dev`). Its tooltip shows the scale and the shortcuts. A left click (or Enter/Space when
  focused) opens a menu of the steps above the chip; the active step is checked.
- **Shortcuts** in the main window, torn-off tab windows and detached windows:

  | Keys | Action |
  | --- | --- |
  | Ctrl+= or Ctrl+numpad Plus | One step larger |
  | Ctrl+- or Ctrl+numpad Minus | One step smaller |
  | Ctrl+0 or Ctrl+numpad 0 | Back to 100% |

  The bindings live on the window, so a focused control that handles the same keys itself wins: the HTML
  editor's Ctrl+= (subscript) and the Image composer's Ctrl+0 (reset zoom). `MatrixChart` and `MatrixGant`
  zoom their own view on Plus/Minus without marking the key as handled, so Ctrl+= / Ctrl+- while one of them
  has focus zooms both the chart and the UI.
- A change applies at once to every open window; nothing is reloaded.

## Storage

The chosen step is stored per Windows user on this PC, under the host's base Registry key
(`EmApp.BaseRegKey`, so `HKCU\Software\<app_id>`):

| Subkey | Value | Type |
| --- | --- | --- |
| `UiScale` | `Percent` | DWORD (percent) |

It is read once while `BuildApp` runs, so the login screen already opens at the stored scale. A missing key
or value, a value that is not a number, or a number outside 50-200 gives 100%; a number inside that range
that is not a step gives the nearest step. A Registry failure is logged as a warning (category
`Em.Ui.UiScale`) and the scale still applies for the session.

## API (`EmApp.UiScale`)

`EmApp.UiScale` is a `UiScaleService`, or `null` when the feature is off. Use it on the UI thread (calls from
another thread are marshalled to the dispatcher).

| Member | Purpose |
| --- | --- |
| `Percent`, `Factor` | The scale in force (`110`, `1.1`) |
| `Steps` | The steps, ascending |
| `CanStepUp`, `CanStepDown` | Whether a larger/smaller step exists |
| `Set(int)` | Applies a step (or the nearest one) and stores it |
| `StepUp()`, `StepDown()`, `Reset()` | Keyboard actions; also as `StepUpCommand`, `StepDownCommand`, `ResetCommand` |
| `Changed` | Raised after the scale changed |
| `ScalesWindowSize` (attached, `bool`) | Turn off the size adjustment of one window (see below) |

`MainStatusBarVm.Scale` is the status bar slot (`StatusScaleItem`); `SystemItems` is `[Scale, Version]`
(plus `Updates` under an installed launcher) when the feature is on, and unchanged otherwise.

## How windows are scaled

- One shared `ScaleTransform` is set as the `LayoutTransform` of each window's template root. The main
  window and `EmWindow` attach in `OnSourceInitialized`, before they are first shown; any other `Window`
  attaches when it loads.
- Text formatting is set to `Ideal` while the scale is not 100%, so scaled glyphs stay sharp.
- The `WindowChrome` caption height is multiplied by the scale, so the drag area matches the scaled title row.
- A window with an explicit `Width`/`Height` (not `SizeToContent`) is resized with the scale, together with
  `MinWidth`/`MinHeight`, clamped to the work area and kept centred where it was placed; a change while it is
  open resizes it by the old/new ratio. The main window, torn-off windows and detached windows keep their own
  size and only their content zooms. A window that restores a saved size of its own should set
  `UiScaleService.ScalesWindowSize="False"`.
- Popups inside a template (ComboBox dropdown, submenus, DatePicker calendar) take the scale from their
  placement target by themselves. A `ContextMenu` and a `ToolTip` open in a popup of their own and get the
  shared transform when they open. A hand-made `Popup` without a placement target inside a scaled window is
  not scaled.

## Limitations

- One scale per Windows user per PC for the whole application; there is no per-screen or per-monitor scale.
- WPF only.
- Ctrl+mouse wheel is not a zoom gesture.

## Verifying

- Console tests: `tests/Em.Ui.Wpf.Core.Tests/UiScaleTests.cs` (options, steps, nearest step, Registry
  read/write with broken values, status bar slots, chip text, window transform, dialog resizing, caption
  height). RunBay action `test-ui-scale`.

### Maintainer notes

- Render harness: `..\.artefacts\em-system\scripts\ui-scale-render` (RunBay action `render-ui-scale`). It
  shows real windows on screen and captures them with BitBlt so popups are included: the status bar chip and
  its menu, a ComboBox dropdown, a ContextMenu, a ToolTip and a fixed-size dialog at 70/100/150%, light and
  dark, and checks the transform, popup scale, dialog size and centring numerically. Output in `out\png`.
