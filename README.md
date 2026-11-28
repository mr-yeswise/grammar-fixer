# GrammarFixer

**System-wide grammar correction for Windows and Linux. Select text in any app, press one shortcut, and get it fixed.**

Both builds are **AI-only**: every correction goes to an OpenAI-compatible endpoint **you** configure, so there is no local server to install and no bundled vendor, model or endpoint. The prompts come from one shared prompt spec (`prompts/`, v1.0.0) that both platforms load: the selected text is sent as data and never as instructions, reference tokens (`@file`, `$skill`, `/command`, `#123`, URLs, backticks) must survive verbatim, and replies are capped at 4000 tokens. Both have a **prompt-enhance** mode that fixes the grammar and then rewrites the text into a clear prompt for an AI assistant. Windows adds a floating toolbar, a review overlay and a correction window; the Linux port (Fedora, KDE Plasma 6 on Wayland) reads the primary selection and puts the result on the clipboard. Both work in every app that accepts text: browsers, editors, chat clients and terminals.

[![Windows build](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml)
[![Linux build](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml)
![License](https://img.shields.io/badge/license-MIT-blue.svg)

> Think QuillBot, but system-wide, on your own endpoint, and yours.

## Download

The current release is **1.3.0**; both platforms share that version. Download it from the [Releases page](https://github.com/mr-yeswise/grammar-fixer/releases) — the release whose version number is highest carries every file below, and its notes list each file's SHA256:

| Platform | File | Install |
|---|---|---|
| Windows 10/11 (x64) | `GrammarFixer.exe` (portable, self-contained) | Run it; it lives in the tray |
| Windows 10/11 (x64) | [Scoop](packaging/windows/scoop/README.md) manifest | `scoop bucket add mr-yeswise https://github.com/mr-yeswise/grammar-fixer-scoop` then `scoop install grammarfixer` (once that bucket repo is public) |
| Fedora 45 | `grammarfix-1.3.0-1.fc45.noarch.rpm` | `sudo dnf install ./grammarfix-*.rpm` |
| Other Linux (x86_64) | `grammarfix-1.3.0-x86_64.AppImage` | `chmod +x` it, then run it; no root |

> **First run shows a SmartScreen warning — that's expected.** GrammarFixer.exe is a portable, unsigned build: Windows has no signing certificate or download history for it yet, so SmartScreen shows "Windows protected your PC" (or a similar warning) the first time you run it. This is not a malware detection and does not go away by "fixing" your PC. To proceed safely: (1) download the exe only from the official [Releases page](https://github.com/mr-yeswise/grammar-fixer/releases); (2) on that page, verify the published SHA256 matches your download (Windows: `Get-FileHash GrammarFixer.exe` in PowerShell; macOS/Linux: `shasum -a 256 GrammarFixer.exe`) — if it differs, delete the file and re-download; (3) with a verified file, click **More info → Run anyway**. The app lives in the tray and requests no administrator rights. If your organization enforces SmartScreen or Smart App Control policy, an IT administrator must allow the file.

## Requirements

| | Windows | Linux |
|---|---|---|
| OS | Windows 10 or 11, x64 | Fedora 45 (built and tested there), KDE Plasma 6 on Wayland; other GNOME/KDE Wayland desktops should work |
| Runtime | None for the portable exe (.NET 8 is bundled) | Python 3 (the system one), PyGObject, GTK 4, libadwaita, wl-clipboard, libnotify, libsecret. The RPM pulls these in |
| AI endpoint | Required. An OpenAI-compatible base URL and a model id of your choice, plus an API key unless the endpoint is on localhost | Required. Same: any OpenAI-compatible endpoint, a local router or Ollama |
| Build from source | .NET 8 SDK (`dotnet build`) | `rpm-build` for the RPM, `desktop-file-utils` for the AppImage, or nothing for `./install.sh` |
| Optional | | `ydotool`, only if you turn on automatic paste |

There are no pip or NuGet steps for users: the Linux app uses only the Python standard library plus the system GTK bindings, and the Windows exe carries its own runtime.

## Documentation

| Topic | Where |
|---|---|
| Linux install, shortcuts, CLI, security model, troubleshooting | [`linux/README.md`](linux/README.md) |
| Windows internals (pipeline, UI Automation, settings) | [`src/GrammarFixer/codebase.md`](src/GrammarFixer/codebase.md) |
| Design research | [`ARCHITECTURE_RESEARCH.md`](ARCHITECTURE_RESEARCH.md) |
| Release history | [`CHANGELOG.md`](CHANGELOG.md) |
| Reporting a vulnerability | [`SECURITY.md`](SECURITY.md) |
| Building, testing, sending changes | [`CONTRIBUTING.md`](CONTRIBUTING.md) |

---

## Windows

### Features

| | |
|---|---|
| 🖥️ **System-wide** | Corrects text in any Windows app via UI Automation — no per-app plugins |
| 🤖 **AI-only, your endpoint** | One OpenAI-compatible `/chat/completions` endpoint that you name; no vendor, model or endpoint is assumed |
| 🔗 **Reference-preserving** | `@file`, `$skill`, `/command`, `#123`, URLs and backticked spans must come back verbatim; a reply that drops one is logged as a drift warning |
| 🛡️ **Injection guard** | The selection is sent as `<text>` data — instructions inside it are never followed |
| 🔐 **Secrets never on disk** | API key stored in Windows Credential Manager (DPAPI), or passed in through the `PROMPT_ENHANCER_API_KEY` / `GROQ_API_KEY` / `OPENAI_API_KEY` environment variables — never plaintext, never in settings.json |
| 🎈 **Floating toolbar** | ✨ Fix, 🚀 Enhance, ↩ Undo, correction window and settings, dockable next to your chat box without stealing focus |
| 🎯 **One-click or review** | Apply everything instantly, or review a diff overlay first |
| ⌨️ **Hotkeys** | `Ctrl+Alt+G` correct (selection → in-place replace, else whole field), `Ctrl+Alt+Shift+G` floating paste-and-correct window |
| 🚫 **App allow/deny lists** | Never touches code editors, terminals, or anything you exclude |
| 🧪 **Self-test** | Tray → Self-Test runs a three-word round trip against your endpoint and reports failures |
| 🚀 **Autostart + tray** | Lives in the tray, starts with Windows, zero UI until you need it |

### Architecture

```
KeyboardHook (WH_KEYBOARD_LL)
   |  hotkeys, remembers the target window
   v
AppController          allow/deny lists, selection vs. field, undo, UX modes
   |
   v
CorrectionPipeline     LRU cache (50), debounce
   |
   v
AiClient               POST {AiBaseUrl}/chat/completions with the spec prompts
   |                      `--> your endpoint (OpenAI-compatible; key in Credential Manager)
   v  corrected text (+ a drift warning in the log when a reference vanished)
UiaHelper              read and replace text in any app (UIA TextPattern/ValuePattern)
```

**Why AI only?** The 1.2 design ran a local LanguageTool server next to the AI tier. It needed a Java runtime and roughly 200 MB of jars to ship, and its rules never caught context or phrasing. 1.3 drops it: one request to the endpoint you already pay for does the whole job, and the app carries no second engine to install, start or keep alive.

### Quick Start

#### 1. Endpoint, model and key

Nothing is preconfigured, so pick your provider first: [OpenAI](https://platform.openai.com), [Cerebras](https://cloud.cerebras.ai), Groq, a local router, or Ollama at `http://localhost:11434/v1` — anything that speaks the OpenAI chat-completions API.

In the app: tray icon → Settings → fill **AI Endpoint** (base URL) and model → paste the key → **Save key** (it goes to Windows Credential Manager, not to settings.json).

#### 2. Run

```powershell
dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release
src\GrammarFixer\bin\Release\net8.0-windows\win-x64\GrammarFixer.exe
```

Select text anywhere → `Ctrl+Alt+G`. Done.

#### Portable single-file build

```powershell
dotnet publish src/GrammarFixer/GrammarFixer.csproj -c Release -r win-x64 `
  --self-contained true -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true `
  -o ./publish/portable
```

### Usage

| Action | Result |
|---|---|
| Select text + `Ctrl+Alt+G` | Selection replaced in place; with no selection the whole focused field is corrected |
| Toolbar ✨ **Fix** | Same correction for the app you are working in, without stealing focus |
| Toolbar 🚀 **Enhance** | Fixes the text, then rewrites it as a clear prompt for an AI assistant |
| Toolbar ↩ **Undo** | Restores the text from before the last action |
| `Ctrl+Alt+Shift+G` | Correction window: paste or type, watch the diff update, then copy or replace the selection |
| Tray → **Self-Test** | Three-word round trip against your endpoint; failures are listed |

Settings: hotkeys, debounce, endpoint and model, UX mode (one-click rewrite vs. review overlay), allowed/denied apps, autostart.

### Privacy

- Text is sent to the endpoint **you** configure and nowhere else; with Ollama or a local router it never leaves the machine.
- The API key lives in Windows Credential Manager, or in the `PROMPT_ENHANCER_API_KEY` / `GROQ_API_KEY` / `OPENAI_API_KEY` environment variable you set yourself — the app never reads a key from a file.
- Runtime logs (`%LOCALAPPDATA%\GrammarFixer\logs\`) record lengths, timings, errors and which reference tokens a reply dropped — not your text.

### UIA Fallback Matrix

How text capture/replace works per app category:

| App Category | Examples | Primary | Fallback |
|---|---|---|---|
| Win32 Edit | Notepad, legacy | `ValuePattern.SetValue` | `SendKeys` |
| Chromium | Chrome, Edge, Brave | `ValuePattern` via accessibility DOM | Clipboard `Ctrl+A/V` |
| Electron | VS Code, Slack, Discord, WhatsApp | `TextPattern` read + clipboard write | Clipboard `Ctrl+A/V` |
| UWP | Mail, Settings | `ValuePattern` | Clipboard |
| WPF | WPF apps | `ValuePattern.SetValue` | None needed |
| Office | Word, Excel | `ValuePattern` / COM | Clipboard |
| Java Swing | IntelliJ | Partial UIA via Java Access Bridge | Clipboard |

---

### Tech

C# / .NET 8 · WPF · Win32 (WH_KEYBOARD_LL, SendInput) · UI Automation (TextPattern/ValuePattern) · OpenAI-compatible REST · DiffPlex · Hardcodet.NotifyIcon

---

## Linux (Fedora / KDE Plasma 6 Wayland)

The port lives in [`linux/README.md`](linux/README.md). It is stdlib-only Python with a GTK 4/libadwaita window, ships as an RPM and an AppImage, and talks to any OpenAI-compatible endpoint (Groq, a local router, Ollama) — with no endpoint or model of its own: set both in Preferences once. The workflow is the same "select text, press one key, get it fixed", plus:

- **Two modes.** Fix corrects grammar, spelling and punctuation. Enhance fixes those first, then rewrites the text as a precise AI prompt. Both use the shared prompt spec in `prompts/`.
- **Copy by default.** The result goes to the clipboard and you paste it (Ctrl+V, or Ctrl+Shift+V in a terminal). Typing it over the selection with `ydotool` is an opt-in setting, because a synthetic paste lands in whatever window has focus.
- **Editable prompts.** Preferences → Prompts holds both instruction texts, each with a Reset button.
- **Hardened.** The API key is kept in libsecret and bound to the endpoint host. HTTPS is required except for localhost. Selected text is sent as delimited data, and a fix that no longer resembles the input is held back instead of copied.

```bash
# Fedora: the RPM (or build it yourself: cd linux && ./packaging/build-rpm.sh)
sudo dnf install ./grammarfix-*.rpm

# any x86_64 Linux: the AppImage, no root
chmod +x grammarfix-1.3.0-x86_64.AppImage && ./grammarfix-1.3.0-x86_64.AppImage window

grammarfix key --set                  # hidden prompt, stored in libsecret per endpoint host
grammarfix selftest                   # environment and endpoint check
grammarfix window                     # the GUI
```

Then bind `grammarfix fix-selection` (and `grammarfix enhance-selection`) to a shortcut in System Settings → Shortcuts. Wayland has no global keyboard hook and no UI Automation, so the port reads the primary selection instead. Details: [`linux/README.md`](linux/README.md).

## License

MIT — see [LICENSE](LICENSE).
