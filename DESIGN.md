# table-client-windows — design

Native Windows client: **C# / .NET 8 + WinUI 3** (Windows App SDK). If WinUI 3 tooling ever becomes a blocker, the fallback is WPF with the exact same solution shape — only the `Table.App` project changes.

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
    Table.App/             # WinUI 3 app (packaged or unpackaged)
  tests/
    Table.Core.Tests/      # xUnit, run against a local table-server
```

`Table.Core` is UI-free and unit-testable; `Table.App` is a thin shell over it.

## 2. Networking

Plain `HttpClient` (one shared instance, `SocketsHttpHandler`). Windows is the easiest platform for this protocol — file streams seek natively, and there are no background-execution constraints:

- **Upload**: open a `FileStream`, `Seek` to the resume offset, wrap in `StreamContent`, send as `PATCH` with the `Upload-Offset` header. Resume-after-failure is just `HEAD` for the offset, seek, send again — no temp slices needed.
- **Download**: `HttpCompletionOption.ResponseHeadersRead`, then copy the body to a temp file in ~1 MiB buffers while feeding an `IncrementalHash` — hash is ready the moment the stream ends. Resume with a `Range` header, appending to the partial temp file (hash restarts over the whole partial file on resume; cheap relative to transfer time).
- Timeouts: no overall `HttpClient.Timeout` on transfer calls (a 4 GB file must not race a stopwatch); instead a per-read/write inactivity watchdog (~60 s without progress → fail retryable).

## 3. Transfer queue

- Persistent queue in SQLite (`Microsoft.Data.Sqlite`) under `%LOCALAPPDATA%\table\queue.db`.
- Workers built on `System.Threading.Channels`: a bounded channel per direction, 2 upload + 2 download workers. Exponential backoff on retryable failures.
- States: `queued → running → verifying → done | failed(retryable) | failed(permanent)`.
- Download completion order (conformance rule): temp file in `%LOCALAPPDATA%\table\tmp\` fully written + `FileStream.Flush(flushToDisk: true)` → verify length + SHA-256 → **ack** → `File.Move` into the user's Downloads folder (collision-safe rename: `name (2).ext`). Move failure never loses data — the verified temp file remains and the move is retried.

## 4. Windows integrations

- **Drag-and-drop** onto the main window (and onto the queue list specifically) enqueues uploads; multi-file drops supported.
- **System tray icon** (H.NotifyIcon.WinUI): click opens the window; context menu shows recent transfers and a "paste file" action. The window close button minimizes to tray (setting-controlled), so the app is always one drop away.
- **Toast notifications** (`AppNotificationManager`) on transfer completion/failure; clicking a completed-download toast opens Explorer with the file selected.
- **File picker** (`FileOpenPicker`, multi-select) as the non-drag path.
- Optional **"Send to table"** Explorer context-menu entry (registry `SendTo` shortcut invoking the app with file arguments; single-instance redirect passes the paths to the running app).

## 5. Screens

Same two-screen shape as the other clients:

1. **Main** — server file list (poll ~5 s while the window is visible; entries show name, size, expiry countdown, and upload progress for `uploading` files, downloadable immediately per the live-relay design) + transfer queue with per-item progress. "Download all" action.
2. **Settings** — host URL, API key, "test connection", tray/close behavior, Downloads location override. API key stored in **Windows Credential Manager** (`PasswordVault`); everything else in a JSON settings file under `%LOCALAPPDATA%\table\`.

## 6. Distribution

Self-contained single-file publish (`dotnet publish -r win-x64 --self-contained`) — no .NET install required on the target machine; ship as a zip or a simple Inno Setup installer. MSIX/Store packaging is deliberately skipped for a personal tool. Single-instance enforcement via `AppInstance` redirection (also what makes the SendTo integration work).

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
4. Tray icon, toasts, SendTo integration, single-instance.
