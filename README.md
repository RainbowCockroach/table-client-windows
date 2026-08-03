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

`Table.Core` implements the protocol: API client, streaming SHA-256, settings and
credential storage, and the transfer queue with resume, verify-then-ack, and crash
recovery, covered by the conformance and fault-path suites (C1). `Table.Cli` is the
console client over it (C2). `Table.App` is the WinUI 3 shell: file list, transfer
queue, drag-and-drop, settings (C3), plus the tray icon, notifications, and
single-instance launch (C4). Both ship in one signed MSIX, which puts **Table**
in the Start Menu, `table` on PATH (C5), and **Table** in Explorer's *Share*
(C7). See `PROGRESS.md`.

## The desktop app

`Table.App` is a two-screen WinUI 3 window over the same `Table.Core` queue the
CLI uses. The main screen lists what is on the table — name, size, expiry
countdown, and live progress for files that are still uploading, which are
downloadable immediately (conformance rule 15) — beside the transfer queue with
per-item progress and a retry for anything that ran out of attempts. Files go up
by dropping them anywhere on the window or through *Put files on the table*;
they come down one at a time or with *Take everything*, and land in Downloads
only after the copy is verified and acked.

Settings holds the host URL, the API key (Windows Credential Manager), the plain
`http://` override, a Downloads location override, and whether the close button
keeps the app in the tray; *Test connection* uses the values on screen rather than
the saved ones, so a wrong key is caught before it is stored. The list polls every
5 seconds while the window is visible and stops when it is not.

Files also go up from outside the app: select them in Explorer, press *Share*,
and pick **Table** — the installed package registers as a share target for any
file type, so the same works from any app that shares files. Nothing is asked and
nothing pops up; the share sheet closes and the notification says when the file
is on the table.

Only one copy runs. A second launch — a share, or starting the app
again — hands its file arguments to the running instance and exits: with files it
uploads them without stealing focus, without them it brings the window back. The
tray icon opens the window on a click and its menu holds recent transfers, a
*put clipboard files on the table* action, and *Exit*, which asks first if
transfers are still running.

Transfers announce themselves when they finish. The installed package gets real
Windows notifications through `AppNotificationManager`: a finished download names
where it landed, shows itself if it is an image, and carries *Show in folder* and
*Open*; a failure that can still be resumed carries *Retry*. The arguments travel
with the notification, so a click days later out of the notification centre still
acts on the file it named, starting the app if it is not running. An unpackaged run
falls back to the tray icon's own balloon, which has no arguments and so reveals the
most recent download instead. See `DESIGN.md` §4.

## The console client

`Table.Cli` builds `table.exe` — the smoke-test harness and the desktop CLI.

```powershell
dotnet run --project src/Table.Cli -- help

table config set --host files.example.com   # settings.json under %USERPROFILE%\.table
table config key                            # API key -> Windows Credential Manager
table config test

table push report.pdf *.png                 # upload (wildcards expanded by the CLI)
table ls                                    # id, name, size, state, expiry
table pull report.pdf                       # by name, id, or unambiguous id prefix
table pull --all
table rm 9f3c1b2a
table resume                                # finish what an interrupted run left behind
```

Downloads land in the real Downloads folder unless `config set --downloads <dir>`
says otherwise, and only after the copy is verified and acked. `TABLE_URL` and
`TABLE_API_KEY` override the stored configuration, which is what the conformance
tests use; a plain `http://` host additionally needs `config set --allow-http`
(conformance rule 13). Interrupting a transfer with Ctrl-C is safe: the partial
bytes and their sidecar stay in `%USERPROFILE%\.table\tmp`, and `table resume`
picks them up with `HEAD`/`Range` rather than restarting. A state directory left
in the old `%LOCALAPPDATA%\table` location is moved across on first run.

## Prerequisites

- **.NET 10 SDK** or later (`dotnet --list-sdks`); `winget install Microsoft.DotNet.SDK.10`
- Windows 10 version 1809 (build 17763) or later
- A reachable `table-server` for the integration tests — a local dev build is enough

Only for `Table.App`:

- Developer Mode enabled (`ms-settings:developers`) — `dotnet run` registers a
  debug package identity — plus the **Windows App Runtime** installed
  machine-wide. The shipped MSIX declares that runtime as a package dependency,
  so only the .NET 10 desktop runtime has to be present on a machine that merely
  installs the package.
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

A signed MSIX carrying both the app and the CLI. One-time: make a self-signed
certificate whose subject matches `Publisher` in `src/Table.App/Package.appxmanifest`
(`CN=Table Dev`), and trust it on every machine that installs the package.

```powershell
$cert = New-SelfSignedCertificate -Type Custom -Subject 'CN=Table Dev' `
  -KeyUsage DigitalSignature -CertStoreLocation Cert:\CurrentUser\My `
  -NotAfter (Get-Date).AddYears(5) `
  -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
Export-PfxCertificate -Cert $cert -FilePath signing\Table.Dev.pfx `
  -Password (Read-Host -AsSecureString)
Export-Certificate -Cert $cert -FilePath signing\Table.Dev.cer

# elevated, once per machine that installs the package
Import-Certificate -FilePath signing\Table.Dev.cer -CertStoreLocation Cert:\LocalMachine\TrustedPeople
```

Then build and install (`signing\` is gitignored — the `.pfx` never goes in the repo):

```powershell
dotnet publish src/Table.App -c Release -p:Platform=x64 -p:PublishProfile=win-x64 `
  -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=true `
  -p:PackageCertificateKeyFile=(Resolve-Path signing\Table.Dev.pfx).Path `
  -p:PackageCertificatePassword=<password>

Add-AppxPackage src\Table.App\AppPackages\Table.App_1.0.0.0_x64_Test\Table.App_1.0.0.0_x64.msix
```

That puts **Table** in the Start Menu, `table` on PATH (an app execution alias),
and **Table** in Explorer's *Share*. The package needs the .NET 10 desktop runtime on the target machine; the
Windows App Runtime comes in as a declared package dependency.

For a machine with no desktop session — or no installed package, and so no alias
— the CLI still publishes standalone with nothing to install:

```powershell
dotnet publish src/Table.Cli -r win-x64 --self-contained
```

See `DESIGN.md` §6.
