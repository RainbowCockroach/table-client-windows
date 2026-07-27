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
