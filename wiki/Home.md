# GrammarFixer Wiki

Windows system-wide grammar & spelling corrector (`.NET 8` / `WPF`), running **AI-only** via any OpenAI-compatible `/chat/completions` endpoint you configure. No endpoint, model or vendor ships with it: set both before the first correction.

## Pages
- [Debugging Guide](Debugging-Guide.md) - Log locations, Credential Manager keys, common failure modes (`HTTP 401`, tray overflow, UIA/hotkey capture).
- [Changelog](Changelog.md) - Release & build history (`v1.0` hybrid -> `v1.3` AI-only).

## Key Paths
- **Portable Binary:** `publish/portable/GrammarFixer.exe`
- **User Settings:** `%APPDATA%\GrammarFixer\settings.json`
- **Logs:** `%LOCALAPPDATA%\GrammarFixer\logs\grammerfixer_YYYY-MM-DD.log` *(note legacy `grammerfixer_` spelling)*
- **Windows Startup:** `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GrammarFixer`
