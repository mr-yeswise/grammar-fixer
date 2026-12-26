# Installation guide

Setting up GrammarFixer takes three steps: install the app, connect it to a model, and try it on a sentence.

- [Windows](#windows)
- [Linux](#linux)
- [Choosing an endpoint](#choosing-an-endpoint)
- [If something does not work](#if-something-does-not-work)

## Windows

You need Windows 10 or 11 (x64). Nothing else has to be installed.

### 1. Download and start

1. Download `GrammarFixer.exe` from the [latest release](https://github.com/mr-yeswise/grammar-fixer/releases/latest).
2. Move it to a folder where it can stay, for example `C:\Tools\GrammarFixer`. "Start with Windows" uses this location.
3. Start it. Windows shows **Windows protected your PC**, because the file is not code-signed. Choose **More info**, then **Run anyway**.

GrammarFixer has no main window. Its icon is in the system tray, possibly behind the `^` arrow.

If Smart App Control is on, or your organisation manages the PC, Windows may block the file completely. In that case an administrator has to allow it.

To check the download first, compare its hash with the one in the release notes:

```powershell
Get-FileHash .\GrammarFixer.exe -Algorithm SHA256
```

With [Scoop](https://scoop.sh), this command downloads the file and checks the hash for you:

```powershell
scoop install https://raw.githubusercontent.com/mr-yeswise/grammar-fixer/main/packaging/windows/scoop/grammarfixer.json
```

### 2. Connect a model

Right-click the tray icon and choose **Settings**.

<img src="images/settings-endpoint.png" width="536" alt="The endpoint section of Settings, filled in for a model on the same computer">

1. **Name**: anything that helps you recognise it.
2. **Base URL**: the address of the endpoint. See [Choosing an endpoint](#choosing-an-endpoint).
3. **API key**: the key for that service. Leave it empty for a model on your own computer.
4. **Model**: pick one from the list, or type its name.
5. Choose **Test**. It sends a short sample sentence before anything is saved.
6. Choose **Save**.

### 3. Fix a sentence

1. Type this in any text field: `She have finished the report yesterday.`
2. Select it and press `Ctrl+Alt+G`.

The corrected sentence replaces the selection. A small button also appears next to most text fields. Click it for Fix, Enhance and Undo.

### Update or remove

To update, choose **Exit** in the tray menu, replace the file with the new one and start it again. Your settings and keys are kept.

To remove GrammarFixer:

1. In Settings, turn off **Start with Windows**, choose **Clear key** for each endpoint, and save.
2. Choose **Exit** in the tray menu and delete `GrammarFixer.exe`.
3. Delete `%APPDATA%\GrammarFixer` (settings) and `%LOCALAPPDATA%\GrammarFixer` (logs).

## Linux

GrammarFixer is built and tested on Fedora 45 with KDE Plasma 6 on Wayland.

### 1. Install

**Fedora.** Download the `.rpm` file from the [latest release](https://github.com/mr-yeswise/grammar-fixer/releases/latest), then:

```bash
sudo dnf install ./grammarfix-*.noarch.rpm
```

**Other distributions.** Download the `.AppImage` file, then:

```bash
chmod +x grammarfix-*-x86_64.AppImage
./grammarfix-*-x86_64.AppImage selftest
```

The AppImage uses the system's own Python 3.11 or later, PyGObject, GTK 4, libadwaita 1.6 or later, `wl-clipboard`, `libnotify` and `libsecret`. `selftest` names anything that is missing. In the commands below, use the path of the AppImage instead of `grammarfix`.

### 2. Connect a model

For a model on your own computer:

```bash
grammarfix config --set base_url=http://127.0.0.1:11434/v1 model=qwen2.5:7b
```

For a hosted service, also store the key. The prompt hides what you type:

```bash
grammarfix config --set base_url=https://api.example.com/v1 model=your-model
grammarfix key --set
```

The same settings are in the window under **Preferences**:

<img src="images/linux-preferences.png" width="620" alt="Preferences on Linux with the endpoint, model and key">

Then check the setup:

```bash
grammarfix selftest
```

### 3. Add the shortcuts

In KDE, open **System Settings → Shortcuts → Add Command** and add:

| Command | Suggested shortcut |
|---|---|
| `grammarfix fix-selection` | `Ctrl+Alt+G` |
| `grammarfix enhance-selection` | `Ctrl+Alt+Shift+G` |

Select some text and press the shortcut. A notification shows the result, which is then on the clipboard. Paste it with `Ctrl+V`, or `Ctrl+Shift+V` in a terminal.

### Update or remove

```bash
sudo dnf upgrade ./grammarfix-*.noarch.rpm   # update
sudo dnf remove grammarfix                   # remove
```

Run `grammarfix key --clear` before removing the app to delete the stored key. Settings are in `~/.config/grammar-fixer`. For the AppImage, replace or delete the file.

## Choosing an endpoint

Any service that offers the OpenAI chat completions API works. Its documentation lists the base URL and the model names.

| | Base URL | API key |
|---|---|---|
| Ollama, on your computer | `http://127.0.0.1:11434/v1` | not needed |
| OpenAI | `https://api.openai.com/v1` | needed |
| Another compatible service | usually ends in `/v1` | usually needed |

To try GrammarFixer without an account, install [Ollama](https://ollama.com) and download a model:

```bash
ollama pull qwen2.5:7b
```

Larger models correct more reliably. Very small ones often miss mistakes.

## If something does not work

| What you see | What to do |
|---|---|
| **Not set up** or **No API key** | Complete step 2 and save. |
| **Key refused**, or `401` on Linux | The key does not belong to this endpoint. Enter it again. After changing the address, the key always has to be entered again. |
| **No connection** | Check the base URL. If the model runs on your computer, check that its server is running. |
| **Timed out** | The model took too long. Raise the timeout or choose a smaller model. A local model can be slow the first time, while it loads. |
| **Already clean**, although there is a mistake | The model returned the text unchanged. Try a larger model. |
| **Off in this app** | The app is on the denied list in Settings. Code editors are on it by default. |
| No button next to the text field | The app does not report its text field to Windows. `Ctrl+Alt+G` still works. |
| `nothing is selected` on Linux | Some apps do not share their selection. Use `grammarfix window` and paste the text there. |
| `result held back` on Linux | The answer differed too much from your text. Look at it in `grammarfix window`. |

On Windows, **View Logs** in the tray menu opens the log folder. The [debugging guide](../wiki/Debugging-Guide.md) explains the entries. For Linux, see the [Linux documentation](../linux/README.md#troubleshooting).
