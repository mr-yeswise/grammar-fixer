# GrammarFixer

**System-wide grammar correction for Windows and Linux: select text in any app, press one shortcut, and get it fixed.**

It is for anyone who writes in chat boxes, mail clients, editors or terminals and does not want to paste text into a web checker. Both builds are **AI-only**: every correction goes to an OpenAI-compatible endpoint **you** configure, so nothing is bundled — no vendor, no model, no local server. The selected text is sent as data (never as instructions), reference tokens such as `@file`, `$skill`, `/command`, `#123`, URLs and backticked spans must come back verbatim, and replies are capped at 4000 tokens. Windows additionally offers a floating toolbar, a correction window and a tray icon; the Linux port (Fedora, KDE Plasma 6 on Wayland) reads the primary selection and puts the result on the clipboard.

[![Windows build](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml)
[![Linux (Fedora)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/mr-yeswise/grammar-fixer)](https://github.com/mr-yeswise/grammar-fixer/releases)

## Features

- **System-wide, no per-app plugins.** Windows reads and replaces text through UI Automation; Linux reads the primary selection and copies the result.
- **Two modes.** *Fix* corrects grammar, spelling and punctuation only. *Enhance* fixes those first, then rewrites the text as a precise prompt for an AI assistant.
- **Bring your own endpoint.** One OpenAI-compatible base URL plus a model id; both default to empty, so the app does nothing until you set them.
- **One prompt spec for both platforms.** `prompts/grammar.md`, `enhance.md` and `contract.json` (spec v1.0.0) are embedded on Windows and shipped as `grammarfix/spec/` on Linux, so both send the same instructions: temperature 0.1 for fix, 0.25 for enhance, 4000 `max_tokens` each.
- **Injection guard.** The selection travels inside `<text>` tags and the system prompt tells the model to treat it as data.
- **Reference preservation.** `@file`, `$skill`, `/command`, `#123`, URLs and backticked spans are kept verbatim; a reply that drops one still returns, but the drop is logged as a drift warning.
- **Windows:** floating toolbar (Fix / Enhance / Undo), correction window with a live diff, tray icon with a three-word self-test, autostart and app allow/deny lists.
- **Linux:** editable prompts (Preferences → Prompts), an API key bound to the endpoint host in libsecret, opt-in automatic paste through `ydotool`, and a `selftest` command that names what is missing.

## Requirements

| | Windows | Linux |
|---|---|---|
| OS | Windows 10 or 11, x64 | Fedora 45 (built and tested there), KDE Plasma 6 on Wayland; other GNOME/KDE Wayland desktops should work |
| Runtime | None — .NET 8 is bundled in the portable exe | Python 3.11+ (the system interpreter), PyGObject, GTK 4, libadwaita 1.6+, `wl-clipboard`, `libnotify`, `libsecret`. The RPM pulls them in; the AppImage does not carry them |
| AI endpoint | Required: an OpenAI-compatible base URL, a model id and an API key | Same; a loopback endpoint may be used without a key |
| Build from source | .NET 8 SDK | nothing for `./install.sh`; `rpm-build` + `systemd-rpm-macros` for the RPM; `desktop-file-utils` for the AppImage |
| Optional | — | `ydotool`, only if you enable automatic paste |

There are no pip or NuGet steps for users: the Linux app uses the Python standard library plus the system GTK bindings, and the Windows exe carries its own runtime.

## Install

Current release: **1.3.0**, for both platforms. Every file is on the [Releases page](https://github.com/mr-yeswise/grammar-fixer/releases/tag/v1.3.0):

| Platform | File | Install |
|---|---|---|
| Windows 10/11 (x64) | `GrammarFixer.exe` (portable, self-contained) | Run it; it lives in the tray |
| Windows, via Scoop | [`packaging/windows/scoop/grammarfixer.json`](packaging/windows/scoop/grammarfixer.json) | the command below |
| Fedora 45 | `grammarfix-1.3.0-1.fc45.noarch.rpm` | `sudo dnf install ./grammarfix-1.3.0-1.fc45.noarch.rpm` |
| Other x86_64 Linux | `grammarfix-1.3.0-x86_64.AppImage` | `chmod +x` it, then run it; no root |

Scoop installs from the manifest in this repository, so no bucket is needed:

```powershell
scoop install https://raw.githubusercontent.com/mr-yeswise/grammar-fixer/main/packaging/windows/scoop/grammarfixer.json
```

The exe, the RPM and the AppImage are the three assets on the v1.3.0 release. The Scoop manifest pins the SHA256 of `GrammarFixer.exe`, so a download can be checked with `Get-FileHash .\GrammarFixer.exe -Algorithm SHA256` (PowerShell) or `sha256sum GrammarFixer.exe`. A winget manifest is staged in [`packaging/windows/winget/`](packaging/windows/winget) but is not in the winget-pkgs repository yet, so `winget install` does not work — use Scoop or the exe.

> **The first Windows run shows a SmartScreen warning — that is expected.** The exe is unsigned and has no download history yet, so Windows shows "Windows protected your PC". It is not a malware detection. Download it only from the release page, check the SHA256 as above, then click **More info → Run anyway**. The app requests no administrator rights. Where SmartScreen or Smart App Control is enforced by policy, an administrator has to allow the file.

## Configure

Nothing is preconfigured: set a base URL, a model id and (unless the endpoint is loopback) an API key. Any endpoint that speaks the OpenAI chat-completions API works; the app posts to `{base_url}/chat/completions` and appends that path if you leave it off.

### Windows

Tray icon → **Settings**:

- **AI Endpoint (OpenAI-compatible)** — base URL, for example `https://api.openai.com/v1`.
- the model box — model id, for example `gpt-4o-mini`.
- the timeout box — request timeout in milliseconds; default 12000, clamped to 3000–60000.
- the password box → **Save key**. The key goes to Windows Credential Manager as `GrammarFixer_ApiKey` (the legacy `GrammarFixer_GroqApiKey` entry is still read); **Clear key** removes it.

Endpoint, model, timeout, hotkeys and app lists are stored in `%APPDATA%\GrammarFixer\settings.json`. The key is never written there: if none is stored, the app reads the `PROMPT_ENHANCER_API_KEY`, then `GROQ_API_KEY`, then `OPENAI_API_KEY` environment variables.

### Linux

```bash
grammarfix config --set base_url=<base-url> model=<model-id>
grammarfix key --set        # hidden prompt, or pipe it on stdin; never a command-line argument
grammarfix selftest         # PASS/FAIL per dependency, including the prompt spec and the endpoint
```

Settings live in `~/.config/grammar-fixer/config.toml` (0600, directory 0700). Besides `base_url` and `model` the keys are `timeout_s` (default 20), `min_similarity` (default 0.45), `auto_paste` (default false), `prompt_fix` and `prompt_enhance` (empty means the built-in prompt). The key resolution order is `$GRAMMARFIX_API_KEY` → `$GROQ_API_KEY` (only while the endpoint is a `groq.com` host) → libsecret entry for the endpoint host → `api_key` in `config.toml`. Keys are bound to the host, so after changing the endpoint, store the key again. HTTPS is required, except for loopback.

### Worked example

The same three values on both platforms — here against OpenAI, with the URL and model id replaced by whatever your provider gives you:

| Setting | Value |
|---|---|
| Base URL | `https://api.openai.com/v1` |
| Model | `gpt-4o-mini` |
| API key | your key for that endpoint |

On Windows: Settings → **AI Endpoint** `https://api.openai.com/v1`, model `gpt-4o-mini`, paste the key, **Save key**. On Linux:

```bash
grammarfix config --set base_url=https://api.openai.com/v1 model=gpt-4o-mini
grammarfix key --set
```

For a local model, point the base URL at it instead and leave the key empty; for example Ollama at `http://127.0.0.1:11434/v1` with model `qwen2.5:7b`. With Ollama, text never leaves the machine.

Check the result with **Self-Test** (Windows: tray menu) or `grammarfix selftest` (Linux). Both send a short sample through the real pipeline and report what failed.

## Usage

### Windows

| Action | Result |
|---|---|
| Select text, press `Ctrl+Alt+G` | The selection is replaced in place; with no selection, the whole focused field is corrected |
| Toolbar **Fix** | Same correction for the window you were last typing in, without stealing focus |
| Toolbar **Enhance** | Fixes the text, then rewrites it as a clearer AI prompt |
| Toolbar **Undo** | Restores the text from before the last toolbar action |
| `Ctrl+Alt+Shift+G` | Correction window: type or paste, watch the diff update, then copy or apply it to the window you came from |
| Tray → **Self-Test** | Three-word round trip against your endpoint; failures are listed |

The toolbar is draggable and remembers where you put it. `Ctrl+Alt+G` applies the correction immediately. Settings cover the two hotkeys, debounce, endpoint, model and timeout, allowed and denied apps (process names; `GrammarFixer`, `devenv`, `rider` and `code` are denied by default) and autostart. The UX-mode switch is present in 1.3.0 but the review overlay it selects is not wired into the correction path, so every correction applies straight away.

### Linux

```
grammarfix fix     [text...] [--selection|--stdin] [--copy|--replace] [--diff] [--json]
grammarfix enhance [text...]           # fix + rewrite as a prompt
grammarfix window                      # the GTK 4 window
grammarfix key     [--set] [--clear]   # --set reads a hidden prompt or stdin
grammarfix models                      # what the key can reach
grammarfix config  [--set k=v ...]     # base_url, model, timeout_s, min_similarity, …
grammarfix selftest                    # PASS/FAIL per dependency
```

Bind the two selection commands to desktop shortcuts (System Settings → Shortcuts → Add Command): `grammarfix fix-selection` and `grammarfix enhance-selection`. Wayland has no global keyboard hook, so the port reads the primary selection instead. The result goes to the clipboard — paste with `Ctrl+V`, or `Ctrl+Shift+V` in a terminal — and a notification shows it. Automatic paste is an opt-in setting that types over the selection with `ydotool` and then restores your previous clipboard. Nothing is copied when nothing is selected, when the model finds nothing to fix, or when a fix no longer resembles your input.

## Troubleshooting

| Symptom | Cause and fix |
|---|---|
| `HTTP 401` in the log (Windows) or `401 Unauthorized` (Linux) | The stored key does not belong to the configured endpoint. Windows: check the endpoint in Settings and save the key again (`cmdkey /generic:GrammarFixer_ApiKey /user:grammarfixer_user /pass:<KEY>` also works). Linux: `grammarfix key --set`, remembering that keys are per host. |
| Nothing happens on the hotkey | No endpoint or model set (Settings / `grammarfix config`), no key, the app is in the deny list (Windows), or nothing is selected. On Linux some Electron apps and terminals publish no primary selection — use `grammarfix window`. |
| Toolbar shows `API Error`; the log says `HTTP 4xx/5xx` or `timeout` | The endpoint answered with an error, or the model took longer than the timeout (12 s default on Windows, 20 s on Linux). Check the log for the status and body; raise the timeout or pick a smaller model. |
| Toolbar shows `Already clean` and nothing changes | The model returned the same text. Try a stronger model — the app does not fall back to a second engine. |
| `result held back` (Linux) | The fix differed too much from the input, usually because the selection contained instructions. Review it in `grammarfix window`; `min_similarity` tunes the threshold. |
| GUI does not start (Linux) | GTK bindings are missing: `sudo dnf install python3-gobject gtk4 libadwaita`, then `grammarfix selftest`. For the AppImage, the host needs libadwaita 1.6 or newer. |

Logs are the first place to look: Windows writes `%LOCALAPPDATA%\GrammarFixer\logs\grammerfixer_YYYY-MM-DD.log` (seven days kept, then deleted), Linux reports to stderr and the notification, and [`wiki/Debugging-Guide.md`](wiki/Debugging-Guide.md) walks through the Windows cases.

## Development

Windows (needs the .NET 8 SDK, builds on Windows only):

```powershell
dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release
# portable single-file exe, same flags as the release workflow
dotnet publish src/GrammarFixer/GrammarFixer.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true -o ./publish/portable
```

There is no test project for the Windows app: CI builds the exe on every push to `main` and attaches it to a release when one is created.

Linux (no pip, no virtualenv):

```bash
sudo dnf install python3-gobject gtk4 libadwaita wl-clipboard libnotify libsecret rpm-build
cd linux
python3 -P tests/test_client.py        # HTTP layer, verdict contract, hardening; no display needed
python3 -P tests/test_gui_settings.py  # window and preferences dialog; needs a Wayland session
./install.sh                           # user-local install, no root
./packaging/build-rpm.sh               # -> build/rpm/RPMS/noarch/grammarfix-*.rpm
./packaging/appimage/build-appimage.sh # -> build/appimage/grammarfix-*-x86_64.AppImage
```

CI (`.github/workflows/linux.yml`) runs the client suite and builds the RPM and the AppImage on pull requests that touch `linux/`; run the GUI suite yourself before sending UI changes.

## Project layout

```
src/GrammarFixer/   Windows app — C#, WPF, .NET 8; internals in codebase.md
linux/grammarfix/   Linux port — stdlib-only Python, GTK 4/libadwaita
linux/packaging/    RPM spec and build script, AppImage recipe, desktop entry, user unit
prompts/            shared prompt spec: grammar.md, enhance.md, contract.json
packaging/windows/  Scoop and winget manifests, distribution notes
wiki/               debugging guide and version index
.github/workflows/  build.yml (Windows exe), linux.yml (tests, RPM, AppImage)
```

Deeper documentation:

| Topic | Where |
|---|---|
| Linux install, shortcuts, CLI, security model, troubleshooting | [`linux/README.md`](linux/README.md) |
| Windows internals (pipeline, UI Automation, settings, log format) | [`src/GrammarFixer/codebase.md`](src/GrammarFixer/codebase.md) |
| Windows debugging walkthrough | [`wiki/Debugging-Guide.md`](wiki/Debugging-Guide.md) |
| Windows packaging channels, SmartScreen and winget notes | [`packaging/windows/DISTRIBUTION.md`](packaging/windows/DISTRIBUTION.md) |
| Design notes (historical, LanguageTool era) | [`ARCHITECTURE_RESEARCH.md`](ARCHITECTURE_RESEARCH.md) |
| Release history | [`CHANGELOG.md`](CHANGELOG.md) |

## Security

- The selected text is sent to the endpoint **you** configure and nowhere else; with Ollama or another local server it never leaves the machine. There is no telemetry and nothing is sent to any other host.
- API keys: Windows keeps them in Credential Manager, Linux in libsecret bound to the endpoint host (or, on machines without a secret service, in `config.toml` with mode 0600). The key is never accepted as a command-line argument on Linux, never written to `settings.json` on Windows, and never sent on a redirect.
- Logs record lengths, timings, error codes and which reference tokens a reply dropped — not the text itself.
- Linux adds clipboard hygiene: an empty selection never falls back to the clipboard, copies are marked sensitive, and the previous clipboard is restored after an automatic paste.
- Reporting a vulnerability: [`SECURITY.md`](SECURITY.md) (private reporting, please do not open a public issue).

## Contributing

Issues and pull requests are welcome — see [`CONTRIBUTING.md`](CONTRIBUTING.md) for the build commands, the ground rules (stdlib-only Linux port, copy before paste, never log text or keys) and the release steps.

## License

MIT — see [LICENSE](LICENSE).
