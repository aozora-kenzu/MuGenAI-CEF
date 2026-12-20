# MuGenAI-CEF v2.1.2 — 2026-12-21

Safer CEF shutdown, atomic concurrent downloads & desktop compliance fixes.

### Fixed
- **Safe CEF Shutdown on Browser Close Timeout (`CefRuntimeBootstrap`, `CefBrowserHost`, `WorkspaceWindow`, `AppShellCoordinator`)** — Tracked active CEF browser instances atomically, closed all auth popups in parallel before closing the main browser without early-returning on popup timeout, propagated `Task<bool>` close results through `WorkspaceWindow.CloseBrowsersForShutdownAsync()`, and skipped `CefRuntime.Shutdown()` with a warning log when any CEF browser fails to close before timeout.
- **Atomic Concurrent Download Path Reservation (`DownloadFileHelper`, `CefBrowserHost`)** — Added thread-safe in-flight target path reservation (`ReserveUniqueTargetPath` / `ReleaseReservedTargetPath`) and `.crdownload` collision checks so overlapping downloads with the same filename never receive duplicate target paths or overwrite each other, with automatic release on completion, cancellation, error, or browser disposal and new concurrency unit tests.

### Changed
- **Desktop Standards Compliance & UI Polish (`app.manifest`, `LauncherWindow`, `WorkspaceWindow`, `AboutWindow`, `README.md`, `scripts/`)** — Declared explicit `level="asInvoker"` UAC execution level in `app.manifest`, normalized all `.bat`/`.ps1` scripts to ASCII-only CRLF, added a Maximize/Restore chrome button and header double-click toggle to `LauncherWindow`, removed redundant tooltips on text-labeled buttons, aligned `README.md` with the `Supported Capabilities` section, logged the dynamic assembly version on startup, and added release changelog snapshots (`v2.0.2`, `v2.1.0`, `v2.1.1`, `v2.1.2`).
