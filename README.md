# GrammarFixer

Select text in any app, press a shortcut, and the corrected version takes its place. Runs on Windows and Linux, with the language model of your choice.

![Text in a message field is selected, Ctrl+Alt+G is pressed, and the corrected text replaces it](docs/images/demo.gif)

[![Windows build](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/build.yml)
[![Linux (Fedora)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml/badge.svg)](https://github.com/mr-yeswise/grammar-fixer/actions/workflows/linux.yml)
[![Latest release](https://img.shields.io/github/v/release/mr-yeswise/grammar-fixer)](https://github.com/mr-yeswise/grammar-fixer/releases/latest)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

GrammarFixer connects to an OpenAI-compatible endpoint that you provide. That can be a hosted service or a model on your own computer. There is no account, no telemetry and no preset provider.

[Install](#install) · [Use](#use) · [How it works](#how-it-works) · [Privacy](#privacy) · [Build](#build-from-source)

## Two modes

**Fix** corrects grammar, spelling and punctuation, and leaves tone, wording and formatting alone. The correction window marks every change.

![The correction window with the original text on the left and the corrected text with six marked changes on the right](docs/images/correction-window.png)

**Enhance** turns a rough note into a clear prompt for an AI assistant. It keeps the requirements you wrote and does not answer the prompt.

![The same window in Enhance mode: one rough sentence becomes a short, structured prompt](docs/images/enhance.png)

In both modes, `@files`, `/commands`, `#123`, URLs and text in backticks should come back exactly as you wrote them. A reply that loses one is recorded in the log on Windows.

## Install

| System | Download from the [latest release](https://github.com/mr-yeswise/grammar-fixer/releases/latest) | Then |
|---|---|---|
| Windows 10 or 11, x64 | `GrammarFixer.exe` | Run it. It appears in the system tray. |
| Fedora 45 | `grammarfix-<version>.noarch.rpm` | `sudo dnf install ./grammarfix-*.noarch.rpm` |
| Other Linux, x86_64 | `grammarfix-<version>-x86_64.AppImage` | `chmod +x` the file and run it |

Then enter a base URL, a model and, for a hosted service, an API key.

The [installation guide](docs/install.md) goes through each step, including the SmartScreen notice on Windows, a setup without an API key, and the shortcuts on Linux.

## Use

### Windows

| | |
|---|---|
| `Ctrl+Alt+G` | Fixes the selected text, or the whole field if nothing is selected |
| `Ctrl+Alt+Shift+G` | Opens the correction window |
| Widget | Fix, Enhance and Undo next to the text field you are typing in |

![The widget in four states: closed, opened, after a fix, and with an error](docs/images/widget.png)

To see a result before it is written, turn on **Review suggestions** in Settings:

![A review card above a text field shows three changes with Dismiss and Replace buttons](docs/images/review.png)

### Linux

Bind `grammarfix fix-selection` to a desktop shortcut. The result goes to the clipboard, ready to paste. There is also a window and a command line:

```bash
grammarfix window
grammarfix fix "She have finished the report."
grammarfix enhance --selection
```

<img src="docs/images/linux-window.png" width="620" alt="The Linux window with a corrected text and its changes marked">

All settings are described in [Configuration](docs/configuration.md).

## How it works

![Selected text goes from any app through GrammarFixer to your endpoint, and the checked reply goes back](docs/images/how-it-works.svg)

The two apps are separate programs that share one [prompt specification](prompts/): the instructions, temperatures, token limits and the patterns for references.

- **Reading text on Windows.** UI Automation comes first. Apps that do not support it, which includes many Electron apps, are handled through the clipboard. This runs on its own thread, so the keyboard hook and the interface are not held up.
- **Reading text on Linux.** Wayland has no global keyboard hooks, so a desktop shortcut starts the command and the primary selection supplies the text. Automatic paste is available but off by default.
- **Selected text is data.** It is sent between tags, and the prompt tells the model to ignore instructions inside it. The Linux app also holds back a fix that differs too much from the original.
- **Incomplete replies are discarded.** On Windows, an answer cut off at the length limit never replaces your text.
- **Few dependencies.** The Linux app uses the Python standard library and the system's GTK bindings. The Windows app is a single file that includes its .NET runtime.

The [code reference](src/GrammarFixer/codebase.md) covers the details and the reasons behind them.

## Privacy

- Selected text goes to the endpoint you configure and nowhere else. With a model on your own computer, it stays there.
- API keys are kept in Windows Credential Manager or in libsecret on Linux. Each key is tied to the host it was entered for.
- Logs contain lengths, timings and error codes, not your text or your keys.

More in [SECURITY.md](SECURITY.md).

## Current limits

- The Windows app is not code-signed, so SmartScreen shows a notice on first start.
- The widget appears only in apps that report their text field to Windows. The shortcut also works in the others.
- Undo after fixing a selection can leave the corrected text next to the restored original.
- The Linux app is built and tested on Fedora. Other distributions need GTK 4 and libadwaita 1.6 or later.

## Build from source

Windows, with the .NET 8 SDK or later:

```powershell
dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release
```

Linux:

```bash
cd linux
python3 -P tests/test_client.py
./install.sh
```

Packaging and the remaining tests are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Repository

| Path | Content |
|---|---|
| [`src/GrammarFixer/`](src/GrammarFixer) | Windows app: C#, WPF, .NET 8 |
| [`linux/`](linux) | Linux app: Python, GTK 4, libadwaita, with RPM and AppImage packaging |
| [`prompts/`](prompts) | Prompt specification shared by both |
| [`packaging/windows/`](packaging/windows) | Scoop and winget manifests |
| [`docs/`](docs) | Installation and configuration |

Changes are listed in the [changelog](CHANGELOG.md).

## License

[MIT](LICENSE)
