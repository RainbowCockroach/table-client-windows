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

Scaffold only. `Table.Core`, its test project, and `Table.App` build clean but
are empty — `Table.App` is untouched `dotnet new winui` output. The first
checkpoint (C1) implements the API client, streaming SHA-256, and the transfer
queue. See `PROGRESS.md`.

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
additionally need the server running with `TABLE_TEST_FAULTS=1`:

```powershell
$env:TABLE_URL = 'http://127.0.0.1:8080'
$env:TABLE_API_KEY = '<the server key>'
dotnet test Table.sln
```

## Distribution

Self-contained single-file publish — no .NET install required on the target
machine:

```powershell
dotnet publish src/Table.App -r win-x64 --self-contained
```

See `DESIGN.md` §6.
