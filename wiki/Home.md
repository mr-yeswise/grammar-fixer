# GrammarFixer wiki

System-wide grammar correction for Windows and Linux, **AI-only** through an OpenAI-compatible `/chat/completions` endpoint you configure. No endpoint, model or vendor ships with either build: set both before the first correction.

## Pages

- [Debugging guide](Debugging-Guide.md) — where the Windows logs are, which Credential Manager entry holds the key, and the usual failure modes (`HTTP 401`, tray overflow, UIA and hotkey capture).
- [Changelog](Changelog.md) — version index; the full per-platform notes are in [`../CHANGELOG.md`](../CHANGELOG.md).

## Where things live (Windows)

- **Portable binary:** `publish/portable/GrammarFixer.exe` after a `dotnet publish`
- **Settings:** `%APPDATA%\GrammarFixer\settings.json` — endpoint, model, timeout, hotkeys, app lists (never the key)
- **Logs:** `%LOCALAPPDATA%\GrammarFixer\logs\grammerfixer_YYYY-MM-DD.log` (the `grammerfixer_` spelling is a legacy name), deleted after seven days
- **Autostart:** `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GrammarFixer`

## Where things live (Linux)

- **Config:** `~/.config/grammar-fixer/config.toml` (0600); the key lives in libsecret, bound to the endpoint host
- **Package:** `/usr/lib/python<version>/site-packages/grammarfix/` from the RPM, or `~/.local/share/grammarfix/` from `./install.sh`
- Details: [`../linux/README.md`](../linux/README.md)

## Start here

Install, configure and usage for both platforms: [`../README.md`](../README.md).
