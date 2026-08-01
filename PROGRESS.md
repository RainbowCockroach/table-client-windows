# Progress — table-client-windows

Plan of record for implementation sessions. Working rules are in `CLAUDE.md`:
one checkpoint at a time → tests green → update this file → `git add -A` →
**stop for review. Never commit, never push.**

Prerequisite: a working `table-server` (local dev build is enough).

| # | Checkpoint | Proves | Status |
|---|---|---|---|
| C1 | `Table.Core`: API client + hashing + queue, xUnit conformance-scenario tests against a local server (incl. fault-path tests via `X-Test-Drop-After`) | conformance + fault tests green | not started |
| C2 | Console smoke client over `Table.Core` (upload/download/ack from the command line; doubles as the desktop CLI) | manual: full roundtrip from the terminal | not started |
| C3 | WinUI 3 shell: main window, settings, drag-and-drop, transfers end-to-end | manual: drag file → appears on another device | not started |
| C4 | Tray icon, toasts, SendTo integration, single-instance | manual release pass (DESIGN.md §8) | not started |
| C5 | Release CI (deferred): self-contained single-file publish zipped and attached to `v*` tag releases | — | not started |

Status values: `not started` → `in progress` → `staged for review` → `done` (user committed).

## Log

*(append one dated line per session)*

- **2026-08-01 — .NET 10 retarget + solution scaffold (no checkpoint closed).** Spec first: `DESIGN.md` §0 now pins **.NET 10 + Windows App SDK 2.x** instead of .NET 8, and records the target frameworks (`net10.0` for `Table.Core`/tests, `net10.0-windows10.0.26100.0` for `Table.App`), the portable-RID requirement, and that Visual Studio is optional (templates ship via `dotnet new install Microsoft.WindowsAppSDK.WinUI.CSharp.Templates`). Reason: .NET 8 and 9 both reach end of support on 10 Nov 2026, .NET 10 is LTS to Nov 2028, and Microsoft's WinUI 3 quick start now lists the .NET 10 SDK as the prerequisite. `CLAUDE.md` reading order updated to match; the root `DESIGN.md` names stacks without framework versions for any client, so it was left alone. Scaffold: `Table.sln` (classic `.sln` format — the .NET 10 SDK defaults to `.slnx`), `src/Table.Core`, `tests/Table.Core.Tests` with a project reference, `.gitignore`. Build and `dotnet test` green on `net10.0` (the xunit template's sample test only). `src/Table.App` generated from the official `dotnet new winui` template and added to the solution with a reference to `Table.Core`; the template's own output matches the spec — `net10.0-windows10.0.26100.0`, `Microsoft.WindowsAppSDK` 2.3.1, portable `win-<arch>` RID. Full solution builds clean. **C1 and C3 are both still `not started`** — `Table.App` is otherwise untouched template output, no protocol or UI code exists yet.
- **2026-08-01 — design revisions (user asked for engineering judgement over the draft).** Four changes to `DESIGN.md`, each with its reasoning recorded in the doc. (1) §3 **drops SQLite**: the queue is in memory and durable state is a per-transfer sidecar JSON in `tmp/`, recovered by directory scan — with a 10-minute server TTL a surviving queue row usually points at an already-deleted file, and resume offsets have to come from the partial file and `HEAD` regardless. (2) §5 **`CredRead`/`CredWrite` instead of `PasswordVault`** — the draft named them as one store; they aren't. Outside an AppContainer the WinRT vault is shared with every desktop app on the machine, and it drags WinRT into the path the console client uses. (3) §6 **trimming off** (`PublishTrimmed=False` in `Table.App.csproj`, overriding the template's Release default) — XAML resolves types by name; ReadyToRun kept. (4) §6 records that the shipped artifact is **unpackaged** and that this does not cost toasts, since `AppNotificationManager.Register()` works without package identity; the template's MSIX tooling stays as the `dotnet run` dev path and the choice is revisited at C4 if tray/SendTo actually need identity. Kept as-is: WinUI 3 on .NET 10, `Table.Core` UI-free, the console smoke client, the inactivity watchdog, and the whole test strategy. Debug and Release builds green, `dotnet test` green.
