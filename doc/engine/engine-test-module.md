# Em.Test test module

`Em.Test` is a sample module that doubles as a test tool. It uses almost every engine feature, so those
features can be exercised from the UI without writing a business module. It is also a complete reference
for authors of new modules: contracts, server service, client service, UI model, screens, claims and
approval.

## Projects

`src/modules/Em.Test/`

| Project | Contents |
| --- | --- |
| `Em.Test.Models` | Entities, DTOs, enums and the `ITestServices` contract (module name `test`, claim list) |
| `Em.Test.Api` | `TestServices` (server), its own data context, sample PDF, hub source, Data and System approval definitions, `AddTestModule` |
| `Em.Test.Models.Ui` | UI model `TestItem` (change tracking, undo, new rows) |
| `Em.Test.Wpf` | `TestService` (client), test screens, a module-owned System approval editor, `AddTestModule` |

It is wired into `Em.Api` (`builder.AddTestModule()`, object storage optionally enables approval attachments) and
into `Em.Ui.Wpf`. To remove it from a real application, delete the two `AddTestModule` lines and their
`ProjectReference` entries.

### Enabling and disabling

The module is **off by default**. `Em.Api` installs it only when the API configuration switches it on:

```jsonc
// emapi-config.json
"modules": { "test": true }
```

The environment variable `EM_MODULE_TEST=true|false` overrides the file, so a container can switch it from
Compose (`environment:` or the `.env` file) or with `docker run -e EM_MODULE_TEST=true`. The general rule is
`EM_MODULE_<NAME>` for `modules.<name>`; a host reads a switch with `EmApiConfig.IsModuleEnabled("name")`.

`Em.Ui.Wpf` always registers the client side. Its menu follows the server: once the client has loaded the
server's claim catalog, a navigation whose module (or required claim) the server does not declare is hidden
and refused for everyone, administrators and debug mode included. With the module off on the server, the
**Em Test** menu therefore disappears; no client setting is needed.

## Running

1. Run `doc/sqlscript/mssql/tables/900-emtest.sql`, then `views/vi_TestItem.sql` and
   `views/vi_TestDoc.sql` on the core database (safe to run again). The scripts create the test tables and
   views. The module has no document-type seed dependency.
2. Switch the module on (`"modules": { "test": true }` or `EM_MODULE_TEST=true`, see above).
3. Start `Em.Api` and `Em.Ui.Wpf`, sign in, and open the **Em Test** menu. Every screen requires the claim
   `test:Run Tests` (administrators and debug mode pass).

| Screen | Navigation | Covers |
| --- | --- | --- |
| Em Test Console | `test.home` | Probes, self-test and launcher |
| Test Items | `test.items` | Lists, paging, UiModel, data approval |
| Test Documents | `test.docs` | System approval and module-owned printable PDF |
| Test Tasks & CDN | `test.tasks` | Business tasks and CDN files |
| Test UI Lab | `test.ui` | PDF viewer, navigation, dialogs, controls |
| Test Item Editor | `test.items.editor` | Editor with payload (opened from Test Items) |
| Test Child | `test.ui.child` | Navigation lifecycle probe (opened from Test UI Lab) |

## Claims

| Claim | Used for |
| --- | --- |
| `Run Tests` | Opening the screens and calling actions without their own claim |
| `Edit Items` | Adding and changing items and documents (including batch) |
| `Delete Items` | Deleting items and documents |
| `Run Probes` | Probe actions narrower than module access |
| `Use Test Images` | The image sample: listing, uploading, showing and deleting the module's images |
| `Approve Item Change` | Approving proposed item changes; holders save directly |
| `Prepared By`, `QA Check`, `Approved By A`, `Approved By B`, `View EmTestDoc` | Steps and reader of the document flow (registered automatically) |

To test claim gates, create one non-admin user and one role, grant the claims one at a time in Role
Manager, and run the self-test. The expected results adapt to the current user (an expected 403 counts as
a pass).

## Features and where to test them

| Engine feature | Screen / button |
| --- | --- |
| GET/POST actions, simple parameter binding, DTO in query, positional body, arrays | Console > Actions |
| Public actions, per-action claims, admin-only, self-or-admin | Console > Session & claims |
| Status failures (400–503) and unexpected exceptions (must be a plain 500) | Console > Actions |
| Action timeout (5 seconds) and no timeout | Console > Actions |
| Upload and download streams with hash/byte comparison | Console > Actions > Streams |
| Self-test: every probe with its expected result | Console > Self-test |
| Table CRUD, views, batch, paging, search with DTO | Test Items |
| UiModel: dirty tracking, undo, reload, new rows; editor with payload; refuse leaving with unsaved changes | Test Item Editor |
| Data approval (propose add/change/delete, save directly with the approve claim) | Test Items, Test Item Editor |
| System approval: levels, parallel steps, DS, four-eyes backups, module input, void and reinstate | Test Documents + Approval Manager |
| System editor: QA input, preview, source navigation, extra toolbar command and hub | Approval Manager, MY TASKS hub |
| Personal/global business tasks, JSON/file results, cancel, failure, 409 conflict, hub | Test Tasks & CDN |
| CDN: upload, list, archive (business task), delete | Test Tasks & CDN > CDN |
| PDF viewer: from server, from disk, load failure, same title twice, from drag and drop | Test UI Lab > PDF viewer |
| Navigation: editor with payload, focus an already open title, missing payload, unknown navigation, manager from editor, title change, lifecycle | Test UI Lab, Test Child |
| Dialogs: message box, text input, password, exception details | Test UI Lab > Dialogs |
| Controls: NumericBox, wait overlay, waiting button | Test UI Lab > Controls |
| Drag and drop: files from Explorer (PDF only), between controls | Test UI Lab > Drag & drop |
| Image Storage through a module: own claim and owner, declared profile `emtest-artwork`, `ImageView` through the module's own `IImageClient` ([guide](engine-image-storage.md)) | Test Images |
| Light/dark theme and branding | Test UI Lab |

## Automated tests

- `python scripts/_py/em-test-http-test.py`: server-side HTTP tests (parameters, failures, timeouts,
  claims, streams, CRUD, business tasks, documents). It needs `EM_PASSWORD` for an account that can sign in;
  details are in the script header.
- The Console **Self-test** runs the client-side equivalent of almost all of them with the signed-in
  session.

## Known limitations

- System accounts (built-in admin, debugger) cannot submit or sign approvals because the engine requires a
  real user. Test approval flows with a regular user.
- No MAUI screens, and no test for a second database connection (`AddExtraDbConn`).

## Approval redesign integration

The new contracts are described in [Approval engine](engine-approval.md). `TestDocDataApproval`
owns the named Data root `EmTestItem`; `TestItemDataApproval` is its child definition. Create through
`PostGetMeta_TestItemSubmitChange` produces one deferred document/item tree. Independent CRUD items
created through table actions have no approval parent and cannot use the tree update route until a
module-owned parent relationship exists. An Update must carry the screen's `Original` item.

`PostGetMeta_TestDocDataChange` also submits explicit Create/Update/Delete/Restore root operations with
created and edited children. The root demonstrates enum-based Soft deletion and an approver-only amount;
the child demonstrates a propagated parent link and Hard deletion. Run the updated `900-emtest.sql`
and recreate `vi_TestItem` after its new nullable parent column is installed.

`TestSystemApproval` names the System flow `EmTestDoc`: Prepared By, QA Check, then Approved By A/B in
parallel. Configure each step in System Approval Editor. Use DS for Prepared By to demonstrate the
requester's immediate first signature. QA Check may use a fixed user or DS; its DS handler reads an
active user ID from the document's `json_object.qaUserId`. Missing DS data fails the request with the
approval and step name. Completion/rejection hooks log their call and update the sample subject status.

`TestSystemApprovalEditor` loads the module's document, validates QA input, saves it before signing,
offers preview/source actions and an extra help command, and stores a new approval link after reinstate.
The link lives in `json_object.approvalRequestId`, outside the engine's request state.

HTTP verification on 2026-10-17 exercised the actual Em.Api host with Em.Test enabled:
deferred Data tree/application, System submit/link, QA persistence, parallel completion,
reinstate/link, rejection handlers and hub aggregation (10 checks passed). Module write
queries opt into tracking because EmDbContext reads are untracked by default. The local
fixture and logs are retained outside the repository under `scripts/approval-smoke/out`
in the engine artifacts directory. Direct mouse interaction remains unverified.

The redesign verification above supersedes the earlier implementation's historical results.
