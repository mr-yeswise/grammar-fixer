# Debugging Guide (Windows)

## 1. Quick health check

```powershell
Get-Process GrammarFixer
Get-Content "$env:LOCALAPPDATA\GrammarFixer\logs\grammerfixer_*.log" | Select-Object -Last 30
```

- `MainWindowHandle : 0` is normal: GrammarFixer runs as a tray application. Look for it under **Background processes** in Task Manager, or behind the `^` overflow arrow in the taskbar.
- The log file is written per day and deleted after seven days on startup. `Tray → View Logs...` opens the folder.

## 2. Common failure modes

### `WARN [CorrectAsync] AI: HTTP 401`

- **Cause:** the stored key does not belong to `AiBaseUrl` in `%APPDATA%\GrammarFixer\settings.json`. A key saved for one provider stays in Credential Manager when the endpoint changes.
- **Example (2026-11-16):** `settings.json` pointed at `https://api.cerebras.ai/v1` while Credential Manager held a Groq key — `401` on every request, and every correction silently returned nothing.
- **Fix:**
  1. Make `AiBaseUrl` and `AiModel` in `%APPDATA%\GrammarFixer\settings.json` match the key's provider.
  2. Save the key again, either in Settings (**Save key**) or from a shell:
     ```powershell
     cmdkey /generic:GrammarFixer_ApiKey /user:grammarfixer_user /pass:<YOUR_API_KEY>
     ```

### `AI: no API key found`

- Neither `GrammarFixer_ApiKey` nor the legacy `GrammarFixer_GroqApiKey` is in Credential Manager, and none of `PROMPT_ENHANCER_API_KEY`, `GROQ_API_KEY`, `OPENAI_API_KEY` is set in the environment. Save the key in Settings.

### Nothing happens when the hotkey is pressed

- Endpoint or model is empty (`AiBaseUrl` / `AiModel`), or no key is stored — the log shows `AI: no API key found`.
- The foreground app is in `DeniedApps` (default: `GrammarFixer`, `devenv`, `rider`, `code`), or `AllowedApps` is non-empty and does not include it.
- Nothing was selected and the focused control exposed no text to UI Automation. Try the correction window (`Ctrl+Alt+Shift+G`) and paste the text there.

### The correction lands in the wrong place

- `UiaHelper` writes to the window that had focus when the hotkey fired. The keyboard hook refreshes that handle on every keystroke, so click into the target field first.
- In Electron and browser apps without a usable `TextPattern`, the app falls back to clipboard `Ctrl+A` / `Ctrl+V`; that fallback also needs the target window focused.

### Stale autostart path

- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GrammarFixer` must point at the exe that is actually installed, e.g. `"<path>\GrammarFixer.exe"`. Re-save Settings → Start with Windows after moving the file.

## 3. Rebuilding the portable binary

```powershell
Stop-Process -Name "GrammarFixer" -Force -ErrorAction SilentlyContinue
dotnet publish "src/GrammarFixer/GrammarFixer.csproj" -c Release -r win-x64 --self-contained true -o "publish/portable"
```

`PublishSingleFile` and the self-extract flags come from the csproj, so the output is a single `GrammarFixer.exe`. Run **Self-Test** from the tray afterwards: it sends a short sample through the real pipeline and lists which words failed.
