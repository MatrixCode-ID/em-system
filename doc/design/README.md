# Em design library

Layout and mockup designs for the Em engine, made with FigCraft (`.figcraft`). Every engine design lives
in this folder; screens of engine-owned modules sit at the top level as `<Subject>.figcraft`.

| File | Contents |
| --- | --- |
| `_BASELINE/em-wpf.figcraft` | **Em WPF Baseline**: assets (page `00 Assets`), `Em Palette` variables (Light/Dark), Main Window, Login, Context Menu, Buttons & Toolbar |
| `BusinessModuleManager.figcraft` | **Business Module Manager**: drawer navigation, Tenants, Departments, Positions (with Copy from tenant), Employees, Employee Editor (with Attachments), Attendance (page `30 Attendance`), Products (page `40 Products`) |
| `PushNotificationManager.figcraft` | **Push Notification Manager** (page `10`): key status, service switch, device list, send to a device, a user or all devices, broadcast confirmation, not-configured state. **User Editor · Devices** tab (page `20`) with the Remove device confirmation |
| `MatrixDropDown.figcraft` | **Matrix Drop Down** control: WPF closed and open states (page `10`), MAUI field and options panel (page `20`), Light/Dark |

## Baseline

The baseline is product neutral: Em branding only (`doc/assets/logo/Logo.png`, title "Em System",
"© 2026 Matrix Code"). A new design starts as a copy of the baseline, gets its own document name
(`file.rename`) and drops the baseline pages it does not need, keeping `00 Assets`.

- Screens use **instances** of the components in `00 Assets`. A new asset is first created there as a
  component (`Icon/<Name>`, `Tree/<Name>`, `Button/<Name>`, ...), with its source in the description.
- Colours are bound to the `Em Palette` collection. Dark frames are duplicates of the Light frame with
  the collection mode set to Dark.
- Icons: Font Awesome 7 Free Solid, 20×20 components, glyph colour bound to a palette variable.
- WPF screens are drawn on a Full HD canvas (1920×1080).

## Working with FigCraft

Design work goes through the FigCraft control channel so it is visible in the app: start FigCraft with
`figcraft --control 7979 <file>` (the RunBay action **Open FigCraft design (control 7979)** of this repo
does this; `EM_DESIGN_FILE` picks another file) and attach MCP with `figcraft-cli mcp --attach 7979`.
Port 7979 is a local TCP control channel, not an HTTP endpoint, and other local design tools may use the
same port: check which app owns it before attaching.

Before committing a design file, make sure it carries no unused images or version history from another
product (the file is a zip; `images/` and `versions/` entries are kept until removed).

## Business Module Manager (2026-11-05)

- Navigation between BMM pages uses a **left drawer with a TreeView**, replacing the tab strip of the
  current screen. The tree items are filled **manually** by BMM, not generated from the menu.
- Two node kinds: **Folder** (`Tree/Folder`, a group card with icon tile, title with child count, subtitle
  and expand/collapse chevron) and **App** (`Tree/App`, an indented card with icon tile, title and
  subtitle). App nodes have **no arrow, pin or overflow (three-dot) button**.
- Icon colours: glyph `secondary` on a `secondaryContainer` tile. The selected App node uses
  `primaryContainer` with an `onPrimary` glyph on a `primary` tile.
- Current tree: **Organization** → Tenants, Departments, Positions; **People** → Employees.
- Page `10 Business Module Manager`: Tenants, Departments, Employees and Positions, Light/Dark. Toolbar order:
  tenant selector and Refresh on the left, page tools in the middle, the primary New action on the right.
  The Departments/Employees tenant combo shows the tenant name with its code as a subtitle.
- **Positions** (2026-11-05): the position list a tenant offers (e.g. CEO, Engineer), without level or rank.
  Left: positions with active employee count, code and INACTIVE chip; right: Code, Name and Note. Toolbar:
  tenant, Refresh, **Copy from tenant**, Save, Deactivate, New position. The **Copy from tenant** dialog
  (Light/Dark frames) picks a source tenant and checks the positions to copy; codes that already exist in
  the target are marked EXISTS and cannot be checked. Discussion: [tenant-position idea](../ideas/tenant-position.md).
- Page `20 Employee Editor`: the dedicated editor navigation, main data panel | splitter | sub detail tabs
  with independent default selection, Light/Dark, one state per tab. **Position** is a combo of the
  tenant's active positions (no free text):
  - **Communications**: entry list (kind, value, DEFAULT/INACTIVE chips) and the selected entry's Kind and Value.
  - **Addresses**: entry list (label, location with ZIP below, DEFAULT chip), Add address, and the
    selected address's Label, ZIP and multi-line Address. Save needs an active default address with a location.
  - **Contact** (2026-11-05): a saved employee keeps its tenant and contact; there is no Search contact
    button. The field is **Contact full name**, editable, with the linked user below it as read-only
    text (the user name is changed in User Manager, not here). **New employee**
    (Light/Dark) is the only state with **Search contact**, to pick an existing person or create a contact
    before the first save.
  - **Head of department**: a checkbox below Department that shows the current head; saving it checked makes
    this employee the head of the selected department (replacing the current head), unchecked clears it.
  - **Attachments** (third sub detail tab, own Light/Dark frames): the attachment list (kind, name, type ·
    size · upload date), Add attachment, and the selected attachment's Kind, File and Note with Open,
    Replace file and Remove. Attachments, with their kind, name and note, belong to the contact and are
    shared across tenants and accounts, like communications and addresses. Discussion: [contact-attachments idea](../ideas/contact-attachments.md).
  - **Note**: the employee's own multi-line note (per tenant, not the contact's), after Department.
- Sample data is fictitious. This is a design for review, not an implementation decision.
- Implemented 2026-11-07: the drawer, Positions with Copy from tenant, and the Employee Editor fields and tabs. The
  Communications and Addresses tabs keep the picker layout of the previous editor instead of the entry lists drawn
  here. New employee keeps the Existing/New contact choice above the full name field.

## Attendance in Business Module Manager (2026-11-06)

**Update 2026-11-07:** the four setup screens (Scheduling settings, Schedule templates, Attendance codes, Public
holidays) are now real BMM pages; assignments, roster and log stay with the host. The frames below are a known gap:
they have not been updated with the corrections the real UI follows. The drawer folder has four pages, not seven.
Schedule templates gain the Code field and a break per weekday, lose the Effective result panel and the Enable text,
and derive days off from 0 hours. Scheduling settings lose `New position` and `Deactivate`, gain Period days on the
tenant level, can add and remove rotation steps, and offer Built-in as the tenant mode.

Page `30 Attendance` of `BusinessModuleManager.figcraft`: seven screens, Light and Dark, in a new drawer folder
**Attendance (7)** (Organization and People are collapsed in these frames). The BMM scope rule (setup only)
is **not** widened: assignments, roster and attendance log are workflows, so the engine provides the
interfaces and the UI is built in the host application. These layouts stay here temporarily, until they move
to the host's design. Decisions and open questions are in the
[attendance idea](../ideas/tenant-attendance-schedule.md).

- **Scheduling settings**: tenant and department tree with the effective enable and default schedule; editor
  with combo boxes for Enable (Inherit, Enabled, Disabled) and the default schedule (one template, or
  Rotation). A **Rotation** section holds the ordered steps (a template per step, Step 1-3), **Weeks per step**
  (spin edit, 2 weeks in the sample) and **Day 1 (cycle start)**; the cycle repeats from Day 1. A rotation is
  set per level (tenant, department, sub-department) and inherited like the other settings.
- **Schedule templates**: list and editor with start time, break, days off and hours per weekday (a short last
  day is one row). Hours per weekday are spin edits; 0 h is a day off. Templates have no day 1: the cycle
  start belongs to the rotation in Scheduling settings.
- **Attendance codes**: per-tenant code list (code, name, category) in the Positions pattern, with Copy from tenant.
- **Public holidays**: one global calendar (year selector instead of the tenant combo); fixed and dated entries,
  a collective-leave marker, and a warning when the next year has no dated entries.
- **Schedule assignments**: a **Department** combo next to Tenant (an assignment belongs to one department, so
  the grid lists only its employees), header (number, start date, period, end date, DRAFT chip), employee x
  date grid, a warning about overlap with a processed assignment, Generate next period (builds the next
  period from the rotation), Save draft, Process.
- **Roster**: a **Department** combo (All departments or one), employee x date grid for one period (OFC, S1-S3,
  SEC, HOL, OFF, no schedule) and a warning about dates without a schedule.
- **Attendance log**: tap list with an UNMAPPED chip, a tap editor, Remap identity, Cancel tap and Add manual tap.
- New assets in `00 Assets`: `Chip/Status`, `Chip/Primary`, `Chip/Warning`, `Field/Text`, `Field/Combo`
  (label above a box with a drop-down chevron), `Field/Spin` (label above a box with spin buttons).
- Review input (2026-11-06) behind the rotation, department scope and spin edits: shifts rotate on a regular
  cycle (two weeks per step) and schedules are assigned per department. Decided in the same review: employees
  of one department rotate together (no groups or teams inside a department for now), and a manual Roster
  override wins over a re-processed assignment. Per-department permissions are required, so the host screens
  scope assignments and the roster to the departments a user may manage; the form of that scope is still open
  (see the [attendance idea](../ideas/tenant-attendance-schedule.md)).
- Device integration (attendance machines) is **not** part of this design; integrations have their own place.
- Sample data is fictitious.

## Products in Business Module Manager (2026-11-12)

**Status: approved on 2026-11-12.** Page `40 Products` of `BusinessModuleManager.figcraft`: the generic
product setup per tenant, in six screens with Light and Dark frames (Light at y = 0, Dark 1180 px below). The drawer
gets a fourth folder **Products (3)** with **Units**, **Product types** and **Products**; Organization, People and Attendance (4)
are collapsed in these frames. BMM stays a setup tool: it shows and edits every product field except the extra data
(`json_object`), which belongs to the host application's own product screens. Recipes are a later stage and are not
drawn. Sample data is fictitious (tenant "Footwear Co").

- **Product types** (`PRD · Product types`): the Positions pattern. Left: product types with product count, code and
  kind, INACTIVE chip. Right: Code, Name, **Kind** (a combo of the fixed engine list), State (read only; Deactivate /
  Activate on the toolbar) and Note. The kind belongs to the product type; products follow the kind of their type.
  Toolbar: tenant, Refresh, Save, Deactivate, New product type.
- **Products** (`PRD · Products`): the Departments pattern (tree card left, editor right). The tree card has a
  product type filter and a code/name search box; each node shows name, code and child count, with the INACTIVE chip.
  Children load when a node is opened. The sample tree is model → sole → upper → size (the sizes are the leaves,
  SKUs), plus one-level products (a service and a financial item). The editor shows the parent path as a breadcrumb,
  then Product type, Unit, Parent (read only; changed with Move…), State (read only), Code (entered by hand, unique
  per tenant), Name and Note. Toolbar: tenant, Refresh, Add child, Add children…, Copy children from…, Move…, Save,
  Deactivate and the primary **New root product**.
- **Context menu** (`PRD · Products · Context menu`): right-click on a node opens `Menu/ProductNode` (Add child,
  Add children…, Copy children from…, Move…, Deactivate).
- **Add children** (`PRD · Products · Add children`): dialog for a batch of children of one parent. One child per
  line (code, name); a preview lists each child with a checkbox and marks codes that already exist in the tenant as
  EXISTS (not selectable). New children take the parent's product type and unit and are saved as active.
- **Copy children from** (`PRD · Products · Copy children from`): copies the direct children of another node, one
  level only (no grandchildren), into the selected node. The user picks the source product and a code prefix that
  replaces the source prefix in every copied code; each child can be unchecked, and codes that already exist are
  marked EXISTS. Copying recipes with the children is decided but belongs to the recipe stage, so it is not drawn.
- **Units** (`PRD · Units`, added 2026-11-12 on request): the global unit-of-measure list, in the Positions
  pattern without a tenant selector (units are shared by every tenant, like the public holiday calendar). Left:
  units with the number of products that use them and code · symbol. Right: Code (read only after save, it is
  the key products and document lines refer to), Description and Symbol. Toolbar: Refresh, Save, New unit. The
  drawer folder becomes **Products (3)** with Units first. Decided 2026-11-12: units **stay global** (one list
  for every tenant) and **cannot be deactivated** (no state, no Deactivate). Unit conversion per product stays
  out of this stage.
- New asset in `00 Assets`: `Menu/ProductNode` (built from `Menu/Context`).
- Read-only values (State, Parent, the dialog's parent) use a filled box (`surfaceContainerHigh`, no outline), so
  they are not mistaken for editable fields.

Approved implementation corrections (the frames retain their original layout):

- Parent is permanently read-only. Omit Move from the toolbar and node menu.
- The Kind picker offers the six user-defined kinds. A type with products keeps its kind. The system type's
  identity and state are locked and its name can be edited.
- Units has Delete for unused units.
- The Copy children preview supports editing each destination code. The type filter is single-select.

Original review notes:

- The kind list shown on the help text (Goods, Manufacture Base, Product Component, Non-stock, Service, Financial)
  is still being settled; the system-only generic transaction kind is not drawn.
- Move… has no dialog yet (pick a new parent in the same tenant; no cycles).
- Whether the tree should show a marker for leaves, and whether the product type filter is single or multi-select.
- The Copy children code prefix rule is a proposal; codes stay manual and unique per tenant.

## Push Notification Manager and the Devices tab (2026-12-11)

**Status: waiting for review.** `PushNotificationManager.figcraft` holds the screens of the push notification
plan (`plan/executed/push-notification-server.md`, sections 4.7 and 4.8). The real UI is implemented 1:1
from these frames once they are approved. Sizes are the engine's default Material Design sizes (no density
scale). Light frames are at y = 0 and Dark frames 1180 px below. Sample data is fictitious.

- **Page `10 Push Notification Manager`**, opened from Tools:
  - Toolbar: Refresh (with the last refresh time), Upload key, Remove key, then the **Push service** switch.
    The switch applies at once; a line under the toolbar says so.
  - **Status** card with a small refresh button: CONFIGURED / NOT CONFIGURED and SERVICE ON chips; project
    id, client email, private key id and last change (who, when); five counters since startup (enqueued,
    sent, failed, skipped, dropped); the last broadcast (time, by whom, devices and users, sent, tokens
    removed, failed, a DONE or RUNNING chip); the last error. The key itself is never shown.
  - **Send a message** card: a three-way target (**Selected device**, **User**, **All devices**), the
    recipient as a read-only box, Title, a multi-line Body and **Send**. Title and body only; a tap opens the
    app. The result of a device or user send appears under the card.
  - The right card has two tabs, **Devices** and **Queue**, each with its count.
  - **Devices** tab: the device list (MatrixGrid) with search, columns Account, Name, Device, Platform, App id,
    Token (last 8 characters), Last seen and Registered, a delete action on the selected row, and paging. The
    footer notes the 60-day clean-up.
  - **Queue** tab (frames `PNM · Queue`, added 2026-12-11): In queue (depth against capacity), Sending now
    (the running job with a progress bar) and Worker (running or skipping). Below, **History**: From/To,
    status and search filters, **Clear history**, the message list (queued at, source, target, title, devices,
    status) with queued and sending items first, paging, and the selected message's detail (title, body, source,
    target, times, tap target) with the result of
    every device and its FCM error code. History is stored for 30 days with the title and the body.
  - **Clear history** frame: the confirmation names the number of messages; queued messages are not affected
    and the clear is written to the audit log.
  - **Send to all devices** frame: the confirmation dialog names the number of devices and users, previews
    the message and sends with **Send to N devices**; the messages are queued in the background.
  - **Not configured** frame (Light only): the Status card explains how to get a service account key and
    offers Upload key; Remove key and Send are disabled, and the counters show the skipped messages.
- **Page `20 User Editor · Devices`**: the fourth tab of the User Editor, after Activity, for stored users.
  One row per installation: a platform icon (phone, tablet, desktop, or a question mark for sessions from
  before device details were recorded), the device name, OS with app id and version, the last IP and last
  activity, a push status chip on every row (PUSH, NO PUSH, or PUSH NOT SUPPORTED for the Windows desktop
  app), the session-count chip, and **Remove device**. The **Remove device** frame shows the
  confirmation: the device is signed out, its push token is removed, and it can register again at the next
  sign in.
- New assets in `00 Assets`: `Icon/PaperPlane`, `Icon/MobileScreen`, `Icon/TabletScreenButton`,
  `Icon/Desktop`, `Icon/Upload`, `Icon/ChevronLeft`, `Icon/CircleQuestion`, `Chip/Success`, `Chip/Primary`,
  `Chip/Muted`, `Chip/Danger`, `Chip/Warning`, `Button/Filled`, `Button/Danger`, `Button/Send`, `Button/Icon`, `Switch/On`,
  `Switch/Off`, `Field/Text`, `Field/ReadOnly`, `Field/Combo`, `Field/Search`.
- The confirmations for Remove key and for deleting one device in the manager use the standard dialog and
  are not drawn.

## Matrix Drop Down (2026-12-16)

**Status: approved and implemented (2026-12-16).** High-fidelity mockup of the `MatrixDropDown` control, the reference
for the [matrix-drop-down plan](../../plan/executed/matrix-drop-down.md). Compared with the running control on WPF and on an Android emulator, Light and Dark, on 2026-12-16. Sizes, colours and fonts come
from the shared styles of each platform; no density scale is applied. Sample data is fictitious.

- **WPF** (page `10`): the field is `fieldComboStyle` (42 high, 13 px), the popup `fieldPopupBorderStyle`, the search box
  `searchFieldStyle`, rows `listRowStyle` with 12 px side padding. New in this design: group rows 32 high (chevron right =
  collapsed, down = expanded, item count on the right), grouped items indented to the group name, a 24x24 clear button
  left of the chevron, and the accent `Use "<text>"` row. The popup starts at the left edge of the field, is at least as
  wide as the field and grows with its content. Keyboard focus uses the accent outline of the open field.
- **MAUI** (page `20`): the field follows `MaterialField` (label, 56 high outline, help, error). The options panel starts
  15% below the top of the screen with 28 px top corners over a 40% scrim, and ends at the keyboard when it is open.
  Groups use up (expanded) and down (collapsed) chevrons; the selected item uses `secondaryContainer` with a check mark.
- **Group tools:** when the list has groups, Collapse all and Expand all sit right-aligned below the search box as icon
  buttons without labels (WPF 24x24 `flatIconButtonStyle`, MAUI 48x48), each with a tooltip. A button is dimmed when it
  has nothing to do. The tooltip is drawn with theme colours; the engine has no shared tooltip style yet.
- **Checked items:** with multiple selection every item has a check box (WPF `checkBoxStyle`, MAUI the native check box)
  instead of the selection bar or the filled row. The popup stays open, checks apply at once, and the field lists the
  checked items separated by commas with an ellipsis when they do not fit. Group rows have no check box.
- A read-only field shows its value without the chevron and the clear button.
- **Limits:** motion, the pressed state, focus of the clear button and of list rows, right-to-left layout and large font
  scales are not drawn. The "Preferences" screen, the status bar and the keyboard are context, not part of the control.
- **Fonts:** WPF frames use Segoe UI, MAUI frames Open Sans 1.10 (`src/frontend/Em.Ui.Maui/Resources/Fonts/`, the files
  the app ships), icons Font Awesome 7 Free (`src/shared/Em.Ui.Maui.Core/Resources/Fonts/`). FigCraft has its own Open
  Sans 3.003 built in and reports "Saved with Version 1.10"; the layout is the same, so the notice can be dismissed. To
  match the app exactly, load the repository files with `text.loadFont`, also when an icon shows "NO GLYPH".
