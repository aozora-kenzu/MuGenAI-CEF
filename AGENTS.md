# MuGenAI-CEF Project Rules

Follow `C:\EnvStackUI\www\apps_build\AGENTS.md` for global desktop-app standards, except for these project-specific requirements:

- This is a standalone project copied from MuGenAI. Do not edit or depend on `..\MuGenAI` at build time or runtime.
- Target .NET 10, Avalonia UI 12, Windows x64, and CEF through the maintained `CefGlue.Next` bindings/runtime. Keep the pinned `cef.runtime.win-x64` version (`158.0.7`) synchronized across `MuGenAI.App.csproj`, `CefRuntimeFileValidator`, and runtime release packaging.
- Keep Muse and Gemini browser profiles, settings, logs, downloads, updates, and the on-demand CEF runtime strictly under `data\` (`data\cef\`, `data\profiles\`, `data\downloads\`, `data\logs\`, `data\updates\`) beside `MuGenAI-CEF.exe`.
- Publish app releases (`v*.*.*`) as a clean single-file portable `MuGenAI-CEF.exe` (+ `.sha256` and `.zip`) without bundled CEF runtime binaries. Distribute the pinned CEF runtime separately via the dedicated `cef-runtime-<version>` GitHub Release tag (`scripts/package-cef-runtime.ps1` and `.github/workflows/release-cef-runtime.yml`), and verify/install it on-demand into `data\cef\` with SHA-256 verification and manual fallback.
- Do not use Microsoft WebView2, WinForms, or WPF in this project.
- Keep product, assembly, mutex, updater repository, solution, and publish artifact identities distinct as `MuGenAI-CEF`.
- Preserve the source project's navigation/OAuth allowlists, fail-closed external URI handling, fail-closed permission prompts, exact-host media approval, safe downloads, token redaction, and verified-update behavior.
- Keep UI, application log messages, source documentation, and terminal output in English; communicate with the user in Indonesian.
