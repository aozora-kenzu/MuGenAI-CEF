# MuGenAI-CEF v2.1.1 — 2026-12-19

Per-window background notifications and dynamic badge-ring toast icons.

### Added
- **Dynamic Profile-Matched Windows Toast Logos (`ProfileIconGenerator`, `WindowsToastService`, `TaskbarIdentityHelper`)** — Each Windows Toast notification now displays the triggering account's original **Muse** or 4-color **Gemini** logo inside its thin circular badge-colored ring (`128×128` transparent PNG exported to `data/icons/toast-<service>-<hex>.png`), with automatic cache-busting filenames whenever an account's badge color is edited.

### Fixed
- **Per-Window Multi-Account Notification Detection (`SoundNotificationService`, `TaskbarIdentityHelper`, `WorkspaceWindow`, `AppShellCoordinator`)** — Replaced process-wide `Environment.ProcessId` foreground checks with per-window top-level `HWND` checks (`GetForegroundWindow` + `GA_ROOT` / `GA_ROOTOWNER`) and cross-window focus synchronization across all `WorkspaceWindow` and `LauncherWindow` instances. Switching from a busy **Gemini** window to another **MuGenAI-CEF** window (such as **Muse** or the **Launcher**) now reliably activates background monitoring and triggers sound + Windows Toast alerts when the background account finishes.
- **Per-Profile Sound Alert Cooldown (`SoundNotificationService`)** — Scoped notification sound cooldown (`2.5s`) per `(profileId, kind)` with a short `400ms` playback guard so distinct accounts finishing close together each play their own audio alert.
