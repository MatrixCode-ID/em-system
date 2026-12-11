# User Manager: user list, roles, devices and sessions

User Manager (`Navigations/UserManager.xaml`, WPF) has three tabs: **Users**, **Robots** (see
[Robots](engine-robots.md)) and **Sessions** (every signed-in session, see [Sessions tab](#sessions-tab)). It lists
the user accounts; its editor
(`Navigations/UserEditor.xaml`) has the tabs **Profile**, **Roles**, **Activity** (the account's audit history,
see [Log engine](engine-log.md)) and **Devices**. This guide covers the list, the Roles tab and the Devices tab.
Roles themselves (their names and the claims they carry) are managed in Role Manager.

The screen is also the reference layout for WPF manager screens: toolbar, filter strip, list card, pager
and filter sheet follow the rules in `CLAUDE.md` ("Standar kerapian UI WPF").

## User list

Searching, filtering, sorting and paging all happen on the server in one call,
`PostGetMeta_UserListPage(UserListQuery)` on `ICredentialServices`, so they apply across every page, not only
the rows on screen. The answer (`UserListPage`) carries the page of users in the usual user shape, the roles
each of them holds in effect now, and the number of users matching across all pages. Any signed-in user may
call it (`RequireUserId`), like the other user and role reads. On the client,
`User.GetUserListPageAsync(app, query)` wraps the call and fills `User.RoleNames`.

Every change of search, filter or sort reads the list again from page 1. A change made while a read is
running is not lost: the list is read once more when the current read ends. The loading veil covers only the
rows, so the search box keeps its focus while typing.

### Search

The box in the toolbar matches the account, the full name or the email (the default communication value),
as a contains match. The list follows 350 ms after typing stops; the cross in the box empties it at once.

### Status

Two controls edit the same condition:

- the segments beside the list (**All**, **Active**, **Pending**, **Suspended**, **Inactive**) pick one state
  or none;
- the **STATUS** chips in the filter sheet may pick several.

One picked state lights its segment. Several picked states leave every segment off and show a
`Status: ...` chip instead. With no state picked, every state except **Deleted** is listed.

### Filter sheet

The **Filter** button opens a side sheet with:

- **STATUS** - see above;
- **ROLE** - the active roles on the server, by name. A user matches when it holds at least one picked role
  *in effect now*: the role is active and today falls inside the assignment's Start/Expiry period. This is
  the same rule the server uses to grant permissions, and the same rule as the role chips in the list;
- **Administrators only** - accounts with administrator privileges;
- **Include deleted accounts** - adds deleted accounts to whatever states are picked.

The sheet edits a draft filled from the conditions in force when it opens. **Apply** puts the draft in force;
**Reset** empties it and keeps the sheet open; the close button, a click on the scrim or `Escape` close it
without changing anything.

Conditions in force that the segments cannot show appear as chips above the list, one per condition, each
with its own remove button; **Clear all** removes them all (the search stays). The badge on the Filter button
counts the chips.

### Sorting

Clicking a column header sorts on it: ascending, then descending, then back to the default order (by user
id). Another column always starts ascending. The arrow beside the caption shows the direction; an unsorted
column shows a faint hint under the pointer. Sortable columns: account, full name, email, address, zip and
status. Roles and note have no single value to order by. Ties are ordered by user id so a row never appears
on two pages.

### Role badges

The roles column shows, in order:

- an accented `ADMIN` chip for accounts with administrator privileges;
- the names of the roles in effect now, as neutral chips;
- a `+N` chip for the roles that did not fit.

At most two chips are shown by name, `ADMIN` included, so an administrator shows one role by name. Hovering
the cell lists every role. The column takes a share of the leftover width: when it is narrow the chips wrap
to a second line one by one and a long role name ends in an ellipsis, so rows keep one height and the
action buttons stay in view.

Role names are read with the list; a role changed in the editor shows in the list after the next read. The
`ADMIN` chip follows the account's flag directly.

### Width

The columns fit a window from about 1280 px wide. Narrower than that, the last columns (note and the row
actions) are cut off, as before this change; the account, name and email columns are capped and end in an
ellipsis with the full value in a tooltip.

## Roles tab

The tab shows one card for every role on the server, sorted by name. Each card has:

- the role name, its description and the number of permissions it carries;
- a switch that gives the role to the open account;
- **Start** and **Expiry** dates, both optional, enabled only while the switch is on;
- chips: `INACTIVE` for a disabled role, `SCHEDULED` when the assignment starts later, `EXPIRED` when it
  has already ended.

A disabled role can still be given, but it grants nothing until it is active again: the server only counts
active roles when it reads a user's permissions.

The refresh button in the top right corner reloads the roles and the account's assignments; it asks first
when role changes would be lost.

The search box under the header narrows the cards to the roles whose name or description contains the
typed text, ignoring case, and shows how many roles match. Search only hides cards: a hidden card keeps
its switch and dates. The search text stays when another account is
opened or the roles are reloaded.

### Saving

For a stored user a role change is stored as soon as it is made; there is no separate Save for roles:

- switching a card, or moving one of its dates, sends that card's change straight away (removed:
  `PostTa_UserRole_DeleteBatch`, new: `PostTa_UserRole_NewBatch`, period changed: `PostTa_UserRole_Update`);
- the card shows a spinner and is locked while its change is on its way, so the stored state is exactly
  what was sent;
- a card whose expiry falls before its start shows *Expiry is before start.* and is not sent until the
  period is fixed; it stays marked with the accent dot meanwhile.

When a send fails, the error is shown and the card stays marked. Switching it again, or pressing
**Save Changes**, sends it once more; Save sends every card still marked after writing the user row.
Every call tolerates being repeated.

A new user has no id until its row is stored, so its cards are not sent on their own: they can be
switched and dated as usual, stay marked, and **Save Changes** creates the user and then sends its
assignments. From then on the cards save themselves.

### Dates

The pickers choose a day. A start is stored at 00:00 of that day and an expiry at 23:59:59, in local time
like the other `datetime` columns. An empty date means no limit. A stored period whose time is not one of
those two keeps its exact value as long as its day is not changed, so opening and saving a user changes
nothing. A rescheduled assignment keeps its original creation stamp.

### System accounts

The debugger account and the built-in administrator hold every permission and have no user row a role could
point to. When the editor opens one of them, the cards are shown locked with a note saying so.

### Permissions

Changing roles needs an administrator on the server (`RequireAdmin`); a refusal is shown like any other
save error. Rules are read when a user signs in, so a change takes effect at the account's next sign in.

## Devices tab

![User Editor, Devices tab](images/user-editor-devices.png)

The tab follows **Activity** and lists the installations of an app the open account signs in with: one row per
installation, joining its active sessions with its push notification registration. It is shown for stored users
other than the built-in system accounts, to holders of **User Manager Access** (`Administrative Tools`), to
administrators, and to the SYSTEM DEBUGGER with the debug bypass. Under Switch User it follows the rights of the
active account. The list is loaded when the tab is first opened; the refresh button reloads it.

Each row shows:

- the platform icon, the device or machine name, the operating system, the application and its version;
- the last IP address the server saw and when the installation was last active (the latest sign in, token renewal
  or push registration);
- a push chip: **PUSH** (a push token is registered; the tooltip shows its last 8 characters), **NO PUSH** (Android
  without a token: notification permission denied, or not signed in again since push notifications were turned on)
  or **PUSH NOT SUPPORTED** (Windows desktop);
- a session chip: the number of active sessions (the tooltip lists when each was signed in, renewed and expires), or
  **NO SESSION** for a device that is signed out but still holds a push token.

Sessions that expired or were signed out are not listed. A session opened before clients sent device details is its
own *Unknown device* row. Without push notifications on the server the tab lists sessions only.

The device details come from the `X-Em-Client` header that WPF and MAUI clients send; the server records them with
the session at sign in and at every token renewal, together with the IP address it saw (see
[Session device information](engine-push-notifications.md#session-device-information-x-em-client)). They are for
display only.

### Remove device

**Remove device** opens a confirmation naming the device, its sessions and its push token tail. Confirming revokes
every active session of that installation, so it has to sign in again, and deletes its push token, in one
transaction. The server writes the audit entry `System.Auth` `device.removed` without tokens or hashes. When the
installation has nothing left to remove (for example it signed out meanwhile), the tab reloads.

The tab uses `ICredentialServices.GetMeta_UserDevices` and `PostMeta_UserDeviceRevoke`. Both check User Manager
Access on the server; for a debug token request only the SYSTEM DEBUGGER account itself bypasses the check, while a
debug token acting as another account (Switch User) follows that account's rights. A built-in system account has no
device list (400).

## Sessions tab

The **Sessions** tab of User Manager (`Navigations/UserSessionManager.xaml`, view model `UserSessionsVm`) lists every
active session of a stored user across all accounts, so an administrator can see who is signed in and end a session.
One row per session: user (full name and account), device (name, operating system, application and version), IP
address, **Signed in**, **Last active** and **Expires**, newest activity first. The search box filters the loaded
list by account, name, device or IP address; the chip shows the number of sessions and users. The list loads with
the rest of User Manager and again with the refresh button.

- **Last active** is when the session was last opened or renewed. A client in use renews its session every few
  minutes (the access token lives 15 minutes), so this is close to the last time the session was used.
- Expired and signed-out sessions are not listed. Sessions of the built-in system accounts (administrator,
  debugger) are not listed or deleted here.
- The caller's own session is marked **THIS SESSION** and cannot be deleted here; it ends with Sign Out.

### Delete session

**Delete session** (toolbar, the trash button on the row, or the row's context menu) deletes one session after a
confirmation. **Delete all sessions of user** (toolbar or context menu) deletes every active session of the selected
row's user, except the caller's own. A deleted session is revoked: it cannot be renewed, and the access token that
belongs to it is refused at its next request, because the server checks the session on every request. The device
therefore has to sign in again right away, not when its token expires. Push registrations are not touched; to stop
the notifications of a device as well, use **Remove device** on the [Devices tab](#devices-tab).

The server writes one audit entry `System.Auth` `session.deleted` per user, listing the deleted session ids and
device names, without tokens or hashes.

The tab uses `ICredentialServices.GetMeta_UserSessions` and `PostGetMeta_UserSessionDelete` (`UserSessionDelete`:
`SessionIds`, or `UserId` for every session of a user; at most 500 sessions per request; returns how many were
deleted). Both check User Manager Access on the server with the same rules as the Devices tab. Errors: 400 when
nothing is named, the caller's own session is named or a built-in system account is named; 404 when none of the
sessions is still active.

## Account menu: Change Password and Current User Profile

The account menu (the avatar button at the top right, in both the multi-tab and the single-page layout) acts on
the signed-in account itself.

### Change Password

**Change Password** opens a dialog with three boxes: the current password, the new password and its repetition.
The rules of the application's password policy are listed under them and light up as they are met. **Change
Password** is available once all three boxes are filled in, the repetition matches, the new password differs
from the current one and meets every required rule. A refusal by the server, such as a wrong current password,
is shown in the dialog and the dialog stays open.

**Forgot password?** is shown but not available yet: there is no password recovery. Its tooltip says to ask an
administrator for a reset.

The server ends every session of an account whose password changes. After a successful change the client
therefore ends its own session and shows the login screen with the sentence "Your password has been changed.
Sign in again with the new password." A debug connection has no session; it shows a confirmation and carries
on.

| Signed-in account | Change Password |
| --- | --- |
| Ordinary user or administrator user | Available; uses `PostMeta_ChangeMyPassword` |
| Built-in administrator | Available; uses `PostMeta_ChangeAdminPassword` |
| Debugger account | Not available: it has no password |

Host code can show the same dialog with `await app.ShowChangePasswordDialogAsync(owner)`.

### Current User Profile

Clicking the name at the top of the account menu opens the signed-in account in the user editor, in a tab titled
**Current User Profile**. The navigation is `EmApp.CurrentUserProfileNavigationName` (`user.profile`); it needs
no claim, because everybody may look at their own account. Open it from code with
`await app.OpenCurrentUserProfileAsync()`, which reads the record again from the server and passes it as
`UserEditorNavigationPayload.CreateProfile(user)`.

The debugger account and the built-in administrator have no user record, so for them the name is not
clickable.

On this screen an account that is **not** an administrator does not get the Account state and Administrator
sections, cannot use Suspend, and sees its role cards locked. What an account may do is never decided by the
account itself. An administrator, and the debugger while debug bypass applies, keep the full editor.

### Current password in the user editor

In the Security section, **Set password** asks for a **Current password** first when the open record is the
signed-in account itself and that account is not an administrator. This applies however the editor was opened:
from the user list or as Current User Profile. The change then goes through `PostMeta_ChangeMyPassword`, which
checks the current password on the server. An administrator sets any password, its own included, without it.
Setting the signed-in account's own password ends the session, as described above.

## Maintainer notes

- Render harness (light/dark, changed, period error, new user, system account, busy, loading, error, narrow):
  `dotnet run --project ..\.artefacts\em-system\scripts\user-roles-render`.
- Live smoke against a local `Em.Api` with the development debug key:
  `dotnet run --project ..\.artefacts\em-system\scripts\user-roles-smoke`; remove its rows afterwards with
  `cleanup.sql` in the same folder (see its header).
- Devices tab: view model and XAML load checks in `UserDevicesTests` (`tests/Em.Ui.Wpf.Core.Tests`), server rules in
  `UserDeviceIntegrationTests` (`tests/Em.Api.Core.IntegrationTests/Push`).
- Sessions tab: view model checks in `UserSessionsTests` (`tests/Em.Ui.Wpf.Core.Tests`), server rules in
  `UserSessionIntegrationTests` (`tests/Em.Api.Core.IntegrationTests/Push`).
- Unit tests of the list view model (query sent, status sync, sheet draft, chips, sort cycle, search, role
  badges) and a XAML load check: `UserManagerTests` in `tests/Em.Ui.Wpf.Core.Tests`.
- Render harness for the list (light/dark: list, sorted + searched + status segment, chips, open sheet,
  empty, loading, 1280 and 1100 wide):
  `dotnet run --project ..\.artefacts\em-system\scripts\user-manager-render`.
