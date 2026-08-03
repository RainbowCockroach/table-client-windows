# table-client-windows — design

Native Windows client: **C# / .NET 10 + WinUI 3** (Windows App SDK 2.x). If WinUI 3 tooling ever becomes a blocker, the fallback is WPF with the exact same solution shape — only the `Table.App` project changes.

.NET 10 is the current LTS (supported to November 2028) and the version Microsoft's own WinUI 3 quick start now requires; .NET 8 and 9 both go out of support on 10 November 2026. Target frameworks: `net10.0` for `Table.Core` and the tests, `net10.0-windows10.0.26100.0` for `Table.App`. Use portable RIDs (`win-x64`, `win-arm64`) — the legacy `win10-*` values have been invalid since .NET 8's portable RID graph and silently block retargeting.

Visual Studio is optional. The WinUI templates come from NuGet (`dotnet new install Microsoft.WindowsAppSDK.WinUI.CSharp.Templates`) and the CLI builds, runs, and publishes the app; `Microsoft.Windows.SDK.BuildTools.WinApp` gives `dotnet run` a debug package identity, so no manual deployment step. If an IDE is wanted it's Visual Studio 2026 with the *WinUI application development* workload. Windows App SDK ≥ 2.1.3 (or ≥ 1.8 on the 1.x line) — earlier versions carry a XAML-compiler bug.

The wire protocol, lifecycle rules, and integrity guarantees live in the root `DESIGN.md` of the `table` project; this document covers only what is specific to the Windows client. Every transfer path here must satisfy the **client conformance checklist** in the root doc.

---

## 1. Solution structure

```
table-client-windows/
  Table.sln
  src/
    Table.Core/            # class library — all logic, no UI
      Api/                 # TableClient: typed wrapper over the HTTP API
      Transfer/            # queue, upload/download workers, resume logic
      Crypto/              # streaming SHA-256 (IncrementalHash)
      Settings/            # host URL + API key persistence
    Table.Cli/             # console client — `table.exe`, build-order step 2
    Table.App/             # WinUI 3 app; also the MSIX packaging project
      Package.appxmanifest # both applications: the app, and the CLI behind its alias
  tests/
    Table.Core.Tests/      # xUnit, run against a local table-server
```

`Table.Core` is UI-free and unit-testable; `Table.App` and `Table.Cli` are both thin
shells over it. The console client ships as a real command rather than a scratch
harness — it is the only client on machines without a desktop session, and it is the
manual test path for everything the xUnit suite cannot automate (§8).

`Table.App` doubles as the packaging project: it holds `Package.appxmanifest` and
publishes `Table.Cli` into its own package payload, so one MSIX carries both clients
(§6 for why there is no separate packaging project).

## 2. Networking

Plain `HttpClient` (one shared instance, `SocketsHttpHandler`). Windows is the easiest platform for this protocol — file streams seek natively, and there are no background-execution constraints:

- **Upload**: open a `FileStream`, `Seek` to the resume offset, wrap in `StreamContent`, send as `PATCH` with the `Upload-Offset` header. Resume-after-failure is just `HEAD` for the offset, seek, send again — no temp slices needed.
- **Download**: `HttpCompletionOption.ResponseHeadersRead`, then copy the body to a temp file in ~1 MiB buffers while feeding an `IncrementalHash` — hash is ready the moment the stream ends. Resume with a `Range` header, appending to the partial temp file (hash restarts over the whole partial file on resume; cheap relative to transfer time).
- Timeouts: no overall `HttpClient.Timeout` on transfer calls (a 4 GB file must not race a stopwatch); instead a per-read/write inactivity watchdog (~60 s without progress → fail retryable).

## 3. Transfer queue

- The queue lives in memory; durable state is the filesystem. Each pending transfer gets a sidecar JSON beside its temp file in `%USERPROFILE%\.table\tmp\` — file id, name, declared size, expected SHA-256, and for uploads the source path. Recovery after a crash or a restart is a directory scan; resume offsets come from the partial file and the server's `HEAD`, never from a local bookkeeping row.

  Not `%LOCALAPPDATA%`, which is where this state started and where a Windows app would normally put it. A packaged (MSIX) app has its `AppData` writes redirected to `…\Packages\<family>\LocalCache` — full trust does not opt out of that — so the moment `Table.App` ships packaged while `Table.Cli` runs unpackaged on the same machine, the two clients see different state directories and silently stop sharing settings and resumable transfers. Redirection covers `AppData` and not the rest of the profile, so a directory beside it is identical under both deployment models. `%USERPROFILE%\.table\` also matches what the CLI half of this pair looks like on every other platform.

  No SQLite. The server's default TTL is 10 minutes, so a queue row that survives a restart usually points at a file the server has already deleted; a schema, a migration story, and a dependency buy nothing a directory scan doesn't. The two sources of truth that matter — bytes on disk and the server's committed offset — are the ones the conformance rules already force us to trust.
- Workers built on `System.Threading.Channels`: a bounded channel per direction, 2 upload + 2 download workers. Exponential backoff on retryable failures.
- States: `queued → running → verifying → done | failed(retryable) | failed(permanent)`.
- Download completion order (conformance rule): temp file in `%USERPROFILE%\.table\tmp\` fully written + `FileStream.Flush(flushToDisk: true)` → verify length + SHA-256 → **ack** → `File.Move` into the user's Downloads folder (collision-safe rename: `name (2).ext`). Move failure never loses data — the verified temp file remains and the move is retried.

## 4. Windows integrations

- **Drag-and-drop** onto the main window (and onto the queue list specifically) enqueues uploads; multi-file drops supported.
- **System tray icon** (H.NotifyIcon.WinUI): click opens the window; context menu shows recent transfers and a "paste file" action. The window close button minimizes to tray (setting-controlled), so the app is always one drop away.

  The menu is the **native** popup (`ContextMenuMode.PopupMenu`), not the XAML second window. H.NotifyIcon 2.4.1 keeps its window-subclass callback in one static field, and the second-window mode overwrites that field for every new context-menu window it creates — one per `ContextFlyout` assignment, which is how that mode wants menu items updated. The orphaned callbacks are then collected while still installed, and the next message to an older window fails the process (`0x80131623`). The native menu creates no window and installs no subclass; it also reads the flyout's items when the menu is shown, so items are updated in place. Its items therefore have to carry a `Command` — the popup menu never raises `Click`.
- **Notifications** on transfer completion/failure through `AppNotificationManager`, which the packaged build registers successfully (§6). A completed download carries the published path as a per-notification argument and offers *Show in folder* and *Open*; an image drop shows itself through `appLogoOverride` (skipped over 3 MB, the platform's ceiling for a local image — over it the notification does not render at all). A failure that is still retryable offers *Retry*, whose argument is the transfer id and whose handler is the same `TransferQueue.RetryAsync` the window's button calls, so it resumes rather than restarts. There is no progress notification: the queue reports progress per chunk, the window and the tray already show it, and a notification per running transfer is noise the completion notifications are not.

  **The manifest has to declare a COM activator** (`windows.comServer` with `Arguments="----AppNotificationActivated:"`). Without it `Register()` throws `0x80004005` — *"No COM servers are registered for this app"* — and the app falls silently back to the tray balloon, which is what an early C6 build did.

  A click reaches the app in one of two shapes, and both are handled. When the notification platform launches a process for it, that process redirects to the single instance (§6) and the activation arrives as the WinRT `ToastNotificationActivatedEventArgs` — a raw `key=value;…` string, values percent-encoded, which is what stops a file name holding `;` or `=` from splitting a pair. The Windows App SDK's own `AppNotificationActivatedEventArgs` arrives pre-parsed. A cold launch does not raise `NotificationInvoked`; its activation comes through `GetActivatedEventArgs` and is acted on after the queue has recovered, so a *Retry* clicked days later still finds its transfer.

  The tray icon's own balloon (`Shell_NotifyIcon` with `NIIF_INFO`) remains the fallback wherever registration fails, which is the unpackaged run; it carries no arguments, so its click reveals the most recent completed download rather than the one the notification named.
- **File picker** (`FileOpenPicker`, multi-select) as the non-drag path.
- **Share target** (`windows.shareTarget`, `SupportsAnyFileType` over `StorageItems`): Explorer's *Share* — and any app's — lists **Table**, and picking it puts the shared files on the table. The share UI stays up between `ReportStarted()` and `ReportCompleted()`, so the operation is completed as soon as the paths are read rather than when the uploads finish; the transfer reports itself by notification, the same as a drop. A share arriving while the app runs is redirected into the single instance (§6) and does not raise the window; a share that launches the app is handled after the queue has recovered, like any other launch activation.

  This replaced the SendTo shortcut, which MSIX breaks: `%APPDATA%\Microsoft\Windows\SendTo` is redirected for a packaged app, so the shortcut lands where Explorer never looks, and the same redirection means a packaged build cannot delete a shortcut an earlier unpackaged one left behind — a leftover `table.lnk` has to go by hand. Share target needs no COM server, unlike the `desktop4:FileExplorerContextMenus` alternative, and a shared item with no filesystem path is ignored because the queue uploads from source paths.

## 5. Screens

Same two-screen shape as the other clients:

1. **Main** — server file list (poll ~5 s while the window is visible; entries show name, size, expiry countdown, and upload progress for `uploading` files, downloadable immediately per the live-relay design) + transfer queue with per-item progress. "Download all" action.
2. **Settings** — host URL, API key, "test connection", tray/close behavior, Downloads location override. API key stored in **Windows Credential Manager** through `CredRead`/`CredWrite`; everything else in a JSON settings file under `%USERPROFILE%\.table\` (§3 for why not `%LOCALAPPDATA%`). The credential store needs no such care — `CredRead`/`CredWrite` is per-user and outside the package-relative filesystem, so packaged and unpackaged processes read the same `table:api-key` entry.

Not WinRT's `PasswordVault`, which the earlier draft named as if it were the same store. It isn't: from a process outside an AppContainer the vault is shared, so every other desktop app on the machine can read what we put there, and it pulls a WinRT dependency into the path the console client uses. `CredRead`/`CredWrite` is the plain Win32 credential store, per-user, and works identically from `Table.Core`, the console client, and the WinUI app.

## 6. Distribution

The shipped artifact is a **signed MSIX**, built framework-dependent
(`dotnet publish src/Table.App -c Release -p:Platform=x64 -p:PublishProfile=win-x64
-p:GenerateAppxPackageOnBuild=true` with the signing properties; README has the whole
command). Framework-dependent is the point rather than a cost: the package declares
`Microsoft.WindowsAppRuntime.2` as a dependency, so the Windows App SDK arrives resolved —
including the *Singleton* package that app notifications need and that a self-contained
app cannot carry. Under the earlier self-contained, unpackaged build `AppNotificationManager.Register()`
threw `0x8007007E` while `IsSupported()` returned `true`, so the documented guard did not
even save the process; packaged — and once the manifest declares the notification COM
activator (§4) — it registers and the app shows real notifications.

The package also buys the Start Menu entry, clean uninstall, and manifest-declared shell
integration. It costs a machine-wide .NET 10 desktop runtime on the target machine, since
an MSIX can declare the Windows App SDK dependency but not the .NET one.

**One package, both clients.** `table.exe` ships inside the same MSIX under `cli\` with a
`uap5:AppExecutionAlias`, so `table` resolves on PATH after install with no separate step.
Single-project MSIX packages one project's output, so `Table.App.csproj` publishes
`Table.Cli` into its own payload and the manifest carries a second `<Application>` entry
(`EntryPoint="Windows.FullTrustApplication"`, `AppListEntry="none"`) pointing at it. A
Windows Application Packaging Project (`.wapproj`) would be the textbook shape, but it is a
Visual Studio project type that `dotnet build` cannot build, and this repo builds from the
CLI (§0). The alias is a per-user reparse point under `%LOCALAPPDATA%\Microsoft\WindowsApps`,
so a packaged `table` and a standalone `table.exe` on PATH can shadow each other; both read
`%USERPROFILE%\.table` and the same `table:api-key`, so which one wins is cosmetic (§3).

The standalone self-contained `table.exe` keeps shipping alongside the package: §1 wants the
CLI usable on machines with no desktop session, and an `AppExecutionAlias` exists only once
the package is installed.

Signing is a self-signed certificate for personal use (`New-SelfSignedCertificate`, exported
`.pfx`, installed to Trusted People on the machines that run it). The manifest's `Publisher`
must equal the certificate subject exactly or install fails with a signature error.

Trimming stays **off**, overriding the WinUI template's Release default: XAML resolves types
by name at runtime, so a trimmed build breaks in ways that appear only in Release, and a
personal tool has no size problem worth that risk. ReadyToRun stays on.

Single-instance enforcement via `AppInstance` redirection, which is more supported packaged
than not.

## 7. Windows-specific edge cases

| Situation | Handling |
|---|---|
| Sleep/hibernate mid-transfer | Sockets die; workers see a retryable failure and resume via `HEAD`/`Range` on wake. |
| Network switch (Wi-Fi → Ethernet, VPN up/down) | Same path: retryable failure → backoff → resume. |
| Source file locked/moved during upload | Retryable read failure; if the file is gone on retry, mark permanent with a clear message. |
| App closed to tray during transfers | Workers keep running; toast on completion. Real exit with active transfers prompts once. |
| Downloads folder redirected (OneDrive) | Resolve the real Downloads path via `SHGetKnownFolderPath`; the post-ack move is local so OneDrive sync can't corrupt the verify-then-ack ordering. |

## 8. Testing

Automation lives where the correctness risk lives — `Table.Core` — and nowhere else.

- **Conformance integration tests** (the core suite): xUnit tests in `tests/Table.Core.Tests` that re-run the server's conformance scenarios through the real client code against a local `table-server` (`TABLE_URL`/`TABLE_API_KEY` from the environment; tests skip with a clear message when no server is up). Roundtrip, upload resume, Range resume, hash-mismatch handling, ack semantics including 404-means-success — the same list as `table-server/conformance/scenarios/`.
- **Fault-path tests**: run the dev server with `TABLE_TEST_FAULTS=1` and use `X-Test-Drop-After` to cut the connection at an exact byte in both directions. Asserts `HEAD`-offset upload resume (seek + re-send) and `Range` download resume, never a restart.
- **Unit tests** for the pure logic: rebuilding the SHA-256 digest from a partial temp file, queue state transitions, the inactivity watchdog (with a fake clock), collision-safe `name (2).ext` renaming.
- The **console smoke client** (build-order step 2) doubles as the manual test harness for anything interactive.
- **No UI automation** (no WinAppDriver). Drag-and-drop, tray behavior, and toasts are verified manually per release.

## 9. Build order

1. `Table.Core`: API client + hashing + queue, xUnit tests against a local `table-server`.
2. Console smoke client over `Table.Core` (upload/download/ack from the command line) — proves conformance before any UI exists, and doubles as the desktop CLI.
3. WinUI 3 shell: main window, settings, drag-and-drop.
4. Tray icon, notifications, shell integration (share target), single-instance.
