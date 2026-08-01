# table-client-windows

The Windows half of **table**, an ephemeral personal file drop: push a file from
one device, pull it on another, and it disappears — after its TTL or immediately
after a verified download, whichever comes first.

C# / .NET 10, WinUI 3 on the Windows App SDK. All protocol logic lives in
`Table.Core`, a UI-free class library, so the conformance suite exercises the
same code the app does.

- Windows-specific design: [`DESIGN.md`](DESIGN.md)
- Protocol, lifecycle, and the client conformance checklist:
  [`../DESIGN.md`](../DESIGN.md)
- Wire contract: [`../table-server/openapi.yaml`](../table-server/openapi.yaml)
- Plan of record: [`PROGRESS.md`](PROGRESS.md)

## Status

`Table.Core` implements the protocol: API client, streaming SHA-256, and the
transfer queue with resume, verify-then-ack, and crash recovery, covered by the
conformance and fault-path suites (C1). `Table.App` is still untouched
`dotnet new winui` output; the console smoke client (C2) is next. See
`PROGRESS.md`.

## Prerequisites

- **.NET 10 SDK** or later (`dotnet --list-sdks`); `winget install Microsoft.DotNet.SDK.10`
- Windows 10 version 1809 (build 17763) or later
- A reachable `table-server` for the integration tests — a local dev build is enough

Only for `Table.App`:

- Developer Mode enabled (`ms-settings:developers`) — `dotnet run` registers a
  debug package identity
- WinUI templates, if regenerating the project:
  `dotnet new install Microsoft.WindowsAppSDK.WinUI.CSharp.Templates`
- Visual Studio is optional. If used, it's VS 2026 with the *WinUI application
  development* workload.

## Build and test

```powershell
dotnet build Table.sln
dotnet test Table.sln
dotnet run --project src/Table.App
```

The conformance tests read `TABLE_URL` and `TABLE_API_KEY` from the environment
and skip with a clear message when no server is reachable. Fault-path tests
additionally need `TABLE_TEST_FAULTS=1` — both on the server, which only honors
`X-Test-Drop-After` when it is set, and here, which is how the tests know the
header will do anything:

```powershell
$env:TABLE_URL = 'http://localhost:8098'
$env:TABLE_API_KEY = '<the server key>'
$env:TABLE_TEST_FAULTS = '1'
dotnet test Table.sln
```

Run that dev server on Linux (a WSL distribution is enough). The live-relay
scenario finalizes an upload while a download is still streaming it, and the
server's finalize is a `rename()` of a file it still holds open for the reader —
POSIX allows that, Windows refuses it with a sharing violation. Every other
scenario passes against a Windows-hosted server.

## Distribution

Self-contained single-file publish — no .NET install required on the target
machine:

```powershell
dotnet publish src/Table.App -r win-x64 --self-contained
```

See `DESIGN.md` §6.
