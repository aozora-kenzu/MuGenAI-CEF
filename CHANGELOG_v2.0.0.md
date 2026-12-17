# MuGenAI-CEF v2.0.0 — 2026-12-18

Multi-account Launcher with isolated CEF workspaces & free-form Split View.

### Added
- **MuGenAI-CEF Launcher (`LauncherWindow`)** — Dedicated multi-account GitHub Dark dashboard inside the single-file `MuGenAI-CEF.exe` for managing unlimited isolated **Muse** and **Gemini** accounts (`Add Account`, quick-add `+ Muse` / `+ Gemini`, service filter tabs `All` / `Muse` / `Gemini`, live `Running` / `Idle` status badges, last-used timestamps, per-account **Launch/Focus**, **Edit/Rename**, **Clear Session**, and **Delete**).
- **Multi-Account Profile Registry & Auto-Migration (`ProfileStore`, `AccountProfile`, `data/profiles.json`)** — Thread-safe atomic persistence with 8 curated GitHub Dark accent badge colors, per-account zoom persistence, and automatic migration of existing `v1.0.0` `data/profiles/muse` and `data/profiles/gemini` folders (plus legacy zoom settings) without losing active logins.
- **Multi-Window Isolated Workspaces & Free-Form Split View (`WorkspaceWindow`, `AppShellCoordinator`)** — Open multiple independent Muse and Gemini accounts simultaneously in separate windows sharing a single low-RAM CEF runtime (`CefRequestContext` per profile), or pair any two distinct accounts side by side in **Split Workspace** (e.g., `Muse + Gemini`, `Gemini Work + Gemini Personal`, or `Muse A + Muse B`). Closing a workspace immediately releases its CEF browser resources.
- **Profile Editor Modal (`ProfileEditorWindow`)** — Custom frameless GitHub Dark modal for creating new Muse/Gemini profiles or editing an account's display name and badge color while keeping its underlying profile directory stable.
- **Startup & CLI/IPC Multi-Account Routing (`LaunchArgumentParser`, `SingleInstanceService`)** — Added `Open last workspace on startup` setting (available in both the Launcher footer and About modal) plus CLI and single-instance Named Pipe IPC flags: `--launcher`, `--profile <id>`, and `--split <id1>,<id2>`.

### Changed
- **Profile-Aware System Tray & Windows Toast Notifications (`TrayIconService`, `WindowsToastService`)** — System tray menu now updates dynamically with every configured account and its live running state; Windows toast alerts include the exact account label (e.g., `Gemini · Work finished`), enforce WinRT-safe tag lengths, and route clicks directly to the triggering profile window.
- **Refreshed Documentation & Screenshots** — Updated `scripts/capture-screenshots.ps1` for v2.0.0 CLI flags and added `docs/screenshots/launcher.png` alongside refreshed workspace screenshots.

### Security
- Enforced strict single-level profile folder validation (`PortablePaths.TryResolveProfileDirectory` & `ProfileStore`) rejecting path traversal (`..`, slashes, rooted paths), reserved Windows device names, and internal `_shared` directory overrides, with automatic backup and recovery if `data/profiles.json` is corrupted.
- Blocked deletion of currently running profiles or the last remaining profile to prevent locking or corrupting active CEF cache folders.
