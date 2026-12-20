# MuGenAI-CEF v2.1.0 — 2026-12-18

Separate Windows Taskbar buttons and dynamic badge-ring profile icons.

### Added
- **Separate Taskbar Buttons & Dynamic Profile Ring Icons (`TaskbarIdentityService`, `ProfileIconGenerator`, `TaskbarIdentityHelper`)** — Assigns a distinct Windows `AppUserModelID` (`AKZTeam.MuGenAI-CEF.Profile.<id>` / `AKZTeam.MuGenAI-CEF.Split.<left>.<right>`) and relaunch metadata (`--profile` / `--split`) to each open account window so profiles never stack under the Launcher (`AKZTeam.MuGenAI-CEF.Launcher`) on the Windows Taskbar and can be pinned individually. Each workspace dynamically renders the original **Muse** or 4-color **Gemini** logo inside a thin circular badge-colored ring on a transparent background (or a dual-colored split circular ring for Split Workspace), exports crisp multi-DPI `.ico` assets (`taskbar.ico` / `data/icons/split-<hash>.ico`), and updates live when edited, while the Launcher retains the main app icon.
