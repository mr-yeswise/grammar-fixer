# Debugging Guide

## 1. Quick Health Check
```powershell
Get-Process GrammarFixer
Get-Content "$env:LOCALAPPDATA\GrammarFixer\logs\grammerfixer_*.log" | Select-Object -Last 30
```
- `MainWindowHandle : 0` is **normal** ? GrammarFixer runs as a tray/background WPF app. Look under **Background processes** or **Details** in Task Manager, and check the taskbar `^` overflow tray.

## 2. Common Failure Modes

### `WARN [CorrectAsync] AI: HTTP 401`
- **Cause:** The API key stored in Windows Credential Manager (`GrammarFixer_ApiKey`, or legacy fallback `GrammarFixer_GroqApiKey`) does not match `AiBaseUrl` in `%APPDATA%\GrammarFixer\settings.json`.
- **Example (2026-11-16):** `settings.json` pointed to `https://api.cerebras.ai/v1` while Credential Manager held a Groq key ? `401` on every request, silently returning `null`.
- **Fix:**
  1. Ensure `AiBaseUrl` and `AiModel` in `%APPDATA%\GrammarFixer\settings.json` match your key (e.g. `https://api.groq.com/openai/v1` + `qwen/qwen3.8-27b`).
  2. Update Credential Manager:
     ```powershell
     cmdkey /generic:GrammarFixer_ApiKey /user:grammarfixer_user /pass:<YOUR_API_KEY>
     ```

### `AI: no API key found`
- Neither `GrammarFixer_ApiKey` nor `GrammarFixer_GroqApiKey` is present in Windows Credential Manager, and none of `PROMPT_ENHANCER_API_KEY` / `GROQ_API_KEY` / `OPENAI_API_KEY` is set in the environment. Save it via Settings UI or `cmdkey`.

### Nothing Happens in a Specific App (e.g. Electron apps)
- Check `AllowedApps` in `%APPDATA%\GrammarFixer\settings.json` (typing watcher / floating pill only triggers for allowed process names unless `HotkeyOnlyMode` / `Ctrl+Alt+G` is used).
- `UiaHelper` falls back to clipboard (`Ctrl+C` / `Ctrl+V`) in Electron/browser apps where UI Automation `TextPattern` is unavailable.

### Stale Autostart Path
- `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\GrammarFixer` must point to:
  `"<repo-root>\publish\portable\GrammarFixer.exe"`

## 3. Rebuilding Portable Binary
```powershell
Stop-Process -Name "GrammarFixer" -Force -ErrorAction SilentlyContinue
dotnet publish "<repo-root>\src\GrammarFixer\GrammarFixer.csproj" -c Release -r win-x64 --self-contained true -o "<repo-root>\publish\portable"
```
