# MuGenAI-CEF v2.0.2 — 2026-12-18

CDP smooth animations, drag-to-reorder Launcher cards & cleaner icons.

### Added
- **Force Smooth Animations Override (`CefBrowserHost`, `AppSettings`, `AboutWindow`)** — Added an instant **Force smooth animations (override Windows Off)** toggle in **About → CEF Performance** (enabled by default, mutually exclusive with **Reduced motion**) that applies CDP `Emulation.setEmulatedMedia` (`prefers-reduced-motion: no-preference`) across browser creation and main-frame loads so Gemini/Muse thinking and streaming animations stay smooth even when Windows *Animation effects* is turned Off.
- **Drag-to-Reorder Account Cards (`LauncherWindow`, `ProfileStore`, `AppShellCoordinator`)** — Account cards in the Launcher can now be dragged and dropped vertically with the mouse cursor (with a 6-dot drag grip, live cursor-following lift, blue drop-insertion indicator, edge auto-scroll, and `Esc` cancel); the updated order persists atomically in `data/profiles.json` and syncs across all filters (`All` / `Muse` / `Gemini`), Split selectors, and the System Tray menu.

### Changed
- **Cleaner Borderless Launcher Service Icons (`LauncherWindow.axaml`)** — Removed the rounded square border and background tile around the **Muse** and **Gemini** icons on Launcher account cards and enlarged the icons from `18px` to `28px` for clearer visual recognition.
