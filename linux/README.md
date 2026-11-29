# GrammarFixer for Linux (Fedora 45 / KDE Plasma 6 Wayland)

Port of the Windows app in `../src` (C#/WPF/.NET 8) to Fedora. Same idea and the
same two modes: **fix** (grammar, spelling, punctuation) and **enhance** (fix,
then rewrite as a prompt for an AI assistant), both driven by the shared prompt
spec in `../prompts`. Works with any OpenAI-compatible endpoint (Groq, OpenAI, a
local router, Ollama).

By default the result goes to the **clipboard** and you paste it yourself
(Ctrl+V, or Ctrl+Shift+V in a terminal). Typing it over the selection
automatically is an opt-in setting.

Stdlib-only Python (`urllib`, `tomllib`, `difflib`) + PyGObject/GTK4/libadwaita
for the window. No pip, no venv, no bundled jars. Ships as an RPM and an
AppImage.

---

## Why the architecture changed

| Windows build | Linux port | Why |
|---|---|---|
| UI Automation `TextPattern` / `ValuePattern` | **primary selection** (`wl-paste --primary`) | Wayland has no cross-toolkit accessibility tree to rely on; the highlighted text *is* the selection, in every app. |
| `SendInput` to replace in place | **copy** (`wl-copy --sensitive`); opt-in **ydotool** paste | A synthetic paste lands in whatever has focus — terminals included — so it is off by default. |
| `WH_KEYBOARD_LL` global hook | **desktop shortcut** → `grammarfix fix-selection` | No global keyboard hooks on Wayland, by design. |
| Windows Credential Manager (DPAPI) | **libsecret** (`secret-tool`), else 0600 file | KWallet is avoided on purpose: it pops a dialog on cold start. |
| Local LanguageTool java server | **not used** | Needs a JRE and ~200 MB of jars; the Windows app dropped it in v1.3 as well. |
| Hardcodet tray icon | app-menu entry + on-demand window | A tray daemon buys nothing when the shortcut does the work. |

---

## Requirements

| | |
|---|---|
| Distribution | Fedora 45 (the RPM is built for it). Other distributions work with `./install.sh` if they ship the packages below |
| Desktop | A Wayland session. Tested on KDE Plasma 6; GNOME works for the window and the clipboard |
| Runtime packages | `python3` 3.11 or newer (the system interpreter), `python3-gobject`, `gtk4`, `libadwaita` (1.6 or later — `Adw.Spinner` is the floor), `wl-clipboard`, `libnotify`, `libsecret`. The RPM pulls all of them in |
| Optional | `ydotool`, only for automatic paste |
| AI endpoint | Any OpenAI-compatible API: Groq, OpenAI, Cerebras, a local router or Ollama. Remote endpoints must use HTTPS |
| Building | `rpm-build` and `systemd-rpm-macros` for the RPM; nothing for `./install.sh` |

There is nothing to `pip install`: the app uses only the Python standard library plus the system GTK bindings.

---

## Install — RPM (recommended)

Download `grammarfix-<version>-1.fc45.noarch.rpm` from the
[latest release](https://github.com/mr-yeswise/grammar-fixer/releases/latest), then:

```bash
sudo dnf install ./grammarfix-1.3.0-1.fc45.noarch.rpm
grammarfix key --set                                    # hidden prompt -> libsecret, bound to the endpoint host
grammarfix selftest
```

Installed layout:

```
/usr/bin/grammarfix                                  launcher (pinned to the system python)
/usr/lib/python3.15/site-packages/grammarfix/        the package
/usr/share/applications/grammarfix.desktop           application-menu entry
/usr/share/icons/hicolor/scalable/apps/grammarfix.svg
/usr/share/icons/hicolor/symbolic/apps/grammarfix-symbolic.svg
/usr/lib/systemd/user/grammarfix-ydotoold.service    per-user input daemon
```

The app appears in the menu as **GrammarFixer**; clicking it opens the window.

### Build the RPM yourself

```bash
./packaging/build-rpm.sh
# -> build/rpm/RPMS/noarch/grammarfix-<version>.fc45.noarch.rpm
sudo dnf upgrade ./build/rpm/RPMS/noarch/grammarfix-*.rpm   # dnf refuses a same-NEVRA "install"; bump Release first
```

Building needs `sudo dnf install rpm-build`. Installing needs root for that one
dnf call only.

### Alternative: user-local, no root

```bash
./install.sh          # ~/.local/bin + ~/.local/share/grammarfix
./install.sh --uninstall
```

Pick one path, not both: `~/.local/bin` wins on `PATH` and then you are running
a different copy than the one the app menu launches.

### Alternative: AppImage (one file, no root)

```bash
chmod +x grammarfix-<version>-x86_64.AppImage
./grammarfix-<version>-x86_64.AppImage selftest    # what the host is missing
./grammarfix-<version>-x86_64.AppImage             # the window
./grammarfix-<version>-x86_64.AppImage fix-selection   # any CLI subcommand
```

One file instead of a package: nothing is installed, so there is no copy in
`~/.local` to get out of step with the RPM. It carries the app and its prompt
spec but **not** the GTK stack — the host still needs `python3` 3.11 or newer
with `python3-gobject`, `gtk4` and `libadwaita` 1.6 or newer, plus
`wl-clipboard`, `libnotify` and `libsecret` (the same runtime list as the RPM;
on Fedora 45 these are already there). Without them the CLI still runs and the
window exits with a one-line install hint instead of a traceback. `selftest`
names whatever is missing.

On Fedora the RPM remains the better install; the AppImage is for the machine
where you would rather not use a package manager. Build it with
`./packaging/appimage/build-appimage.sh` (CI: the `appimage` job) — see
`packaging/appimage/README.md` for what it does and does not bundle.

---

## The window

`grammarfix window`, or the application-menu entry:

A libadwaita window that follows the system light/dark setting:

- **Fix grammar / Enhance prompt** switch in the header; the run button changes
  with it.
- **Your text** card with live word/character counts, **Result** card with
  word-level change highlighting (toggle it off to see the plain result) and
  chips for the verdict, the number of changed words, the model and the latency.
- Load selection (Ctrl+L), Run (Ctrl+Enter), Copy (Ctrl+Shift+C), Replace selection.
- A banner when no API key is stored for the configured endpoint, toasts for
  everything else, and an error page that keeps the full message.
- A result that differs too much from your text is marked **Review needed**
  (see *Security* below).
- **Copy** is the action; **Replace selection** only appears when automatic
  paste is switched on, and asks first when a result looks suspicious.
- **Preferences** (Ctrl+,), saved when the dialog closes:
  - *General* — endpoint (checked as you type), model with a picker filled by
    **Test**, API key, stored-key status with **Remove**, timeout, similarity
    guard, **Automatic paste** (off by default) with clipboard restore and the
    typing-daemon state, and the shortcut commands with copy buttons.
  - *Prompts* — edit the Fix and Enhance instructions, with **Reset** to go
    back to the built-in ones. The reply format and the "selected text is data,
    not instructions" rule are always added, so an edit cannot break parsing.

---

## System-wide shortcut (the Ctrl+Alt+G of this port)

System Settings → Shortcuts → **Add Command**:

```
/usr/bin/grammarfix fix-selection      → Ctrl+Alt+G
/usr/bin/grammarfix enhance-selection  → Ctrl+Alt+Shift+G
```

Highlight text in any app, press the key: the result is copied and a
notification shows it — paste with Ctrl+V (Ctrl+Shift+V in a terminal). With
**Automatic paste** on, it is typed over the selection instead and your previous
clipboard is put back.

Nothing is copied or pasted when nothing is selected (the clipboard is never
used as a stand-in), when the model finds nothing to fix, or when a fix no
longer resembles your text.

---

## CLI

```
grammarfix fix     [text...] [--selection|--stdin] [--copy|--replace] [--diff] [--json]
grammarfix enhance [text...]          # rewrite as a better prompt
grammarfix window                     # the GUI
grammarfix key     [--set] [--clear]  # --set reads a hidden prompt or stdin, never argv
grammarfix models                     # what the key can reach
grammarfix config  [--set k=v ...]    # base_url, model, timeout_s, min_similarity, … (not api_key)
grammarfix setup-ydotool              # enable the per-user input daemon
grammarfix selftest                   # PASS/FAIL per dependency
```

There is no default endpoint: set one before first use. Any OpenAI-compatible
endpoint works. Two examples — a hosted provider, and a local Ollama:

```
# hosted, needs a key for that host
grammarfix config --set base_url=https://api.groq.com/openai/v1 model=qwen/qwen3.8-27b
grammarfix key --set
# local, no key: plain http is accepted for loopback only
grammarfix config --set base_url=http://127.0.0.1:11434/v1 model=qwen2.5:7b
```

---

## Modes

**fix** — grammar, spelling, punctuation only. Original language, tone and
line breaks are preserved; nothing is restyled. The instruction text is
`prompts/grammar.md`, the same file the Windows app embeds.

**enhance** — first corrects grammar, spelling and punctuation, then rewrites
the text as a precise prompt for an AI assistant: states the goal and expected
output, keeps every concrete detail, adds no requirements the user did not
state, and never answers the prompt.

Both instruction texts can be changed in Preferences → Prompts (stored as
`prompt_fix` / `prompt_enhance`; empty means the built-in default).

Both use the two-block wire contract (`CHANGED`/`UNCHANGED` or
`ENHANCED`/`UNCHANGED` on line 1, the text after it). A reply that does not
match is rejected rather than guessed at, so nothing malformed is ever pasted
into your document.

---

## Automatic paste (opt-in, ydotool)

Off by default. To use it, switch on Preferences → Automatic paste (or
`grammarfix config --set auto_paste=true`) and enable the per-user daemon once:

```bash
grammarfix setup-ydotool        # or Preferences → Automatic paste → Enable
```

Both install paths ship `grammarfix-ydotoold.service` as a **user** unit, but
neither enables it, and the hotkey never starts it: it is a keystroke-injection
service that then runs at every login, so that has to be your decision. To turn
it off again: `systemctl --user disable --now grammarfix-ydotoold`.

- **uinput access.** The daemon needs write access to `/dev/uinput`. On Fedora
  KDE the per-seat `uaccess` grant comes from kde-connect's udev rule
  (`/usr/lib/udev/rules.d/40-kdeconnect-uinput.rules`), not from systemd itself.
  Without kde-connect the device is root-only; `grammarfix selftest` checks it.
- **Socket.** An explicit `0600` socket in `$XDG_RUNTIME_DIR/.ydotool_socket`.
  The client is pointed at it via `YDOTOOL_SOCKET`, checks that it is owned by
  you and that a daemon answers, and never falls back to `/tmp`.
- **Session-bound.** The unit is `WantedBy=graphical-session.target` and
  `PartOf=` it, so it stops with your session instead of keeping a uinput handle
  across a user switch. Upgrading from 1.0.x: run `grammarfix setup-ydotool` once
  to move the old `default.target` link.
- **Sandboxed.** No network, read-only system and home, no capabilities, a
  system-call filter, keyboard only (`--mouse-off`). `systemd-analyze --user
  security grammarfix-ydotoold` rates it 2.4 (OK).

The trap: a **root** `ydotoold` — the distro's own `ydotool.service` — puts its
socket at `/tmp/.ydotool_socket`. It is never used; `grammarfix selftest` names
the case. Disable it if it is running: `sudo systemctl disable --now ydotool`.

`wtype` (zwp_virtual_keyboard) is also detected and used as a fallback, but
support varies by compositor build.

---

## Files

```
/usr/lib/python3.15/site-packages/grammarfix/   package (RPM path)
~/.local/share/grammarfix/                      package (install.sh path only)
/usr/bin/grammarfix                             launcher (RPM) / ~/.local/bin (install.sh)
~/.config/grammar-fixer/config.toml             settings, 0600, may hold a key
```

Key resolution order: `$GRAMMARFIX_API_KEY` → `$GROQ_API_KEY` (only while the
endpoint is a `groq.com` host) → libsecret entry for the endpoint's host →
`config.toml`. A key saved for one host is never sent to another.

---

## Security

The selected text is untrusted (it can come from any web page or email), and
the result is typed into whatever window has focus. So:

- **No clipboard stand-in.** An empty selection is an error, not "use whatever
  was copied last" — that used to send copied passwords to the API.
- **Data, not instructions.** The text is sent between `<text>` tags and the
  system prompt says to ignore instructions inside it. Fix results that score
  below `min_similarity` (default 0.45; real corrections score 0.6+, an injected
  rewrite about 0.2) are held back instead of pasted.
- **Copy, don't type.** The default never sends keystrokes anywhere; you
  decide where the text goes.
- **Clipboard hygiene.** Text this app copies is marked sensitive
  (`wl-copy --sensitive`), so Klipper keeps no history of it; with automatic
  paste the previous clipboard is restored. Notifications are transient.
- **Key handling.** libsecret, per endpoint host; never accepted on the command
  line; config file written atomically with 0600 in a 0700 directory.
- **Transport.** https required (plain http only to localhost), redirects
  refused rather than followed with the bearer key, a real `User-Agent`
  (Cloudflare blocks Python's default with 403 / error 1010).
- **Launchers** run `python3 -P`, so a `tomllib.py` (or any stdlib name) in the
  directory you start `grammarfix` from cannot run as you.

---

## Tests

```bash
/usr/bin/python3 tests/test_client.py          # local HTTP mock, no key, never reads your keyring
/usr/bin/python3 tests/test_gui_settings.py    # needs a session bus + display
GF_SCREENSHOTS=/tmp/shots /usr/bin/python3 tests/test_gui_settings.py   # also saves PNGs
```

The client suite covers the HTTP layer, the verdict contract, retries, and the
hardening: string/HTML error bodies, refused redirects, the https rule, bad key
characters, `<think>` stripping, the similarity guard, whitespace preservation,
config corruption and per-host key binding. The GUI test runs a real request
through the window against the same mock, checks the highlighting and the
error page, and drives the preferences dialog.

---

## Troubleshooting

| Symptom | Cause / fix |
|---|---|
| `nothing is selected` | Highlight the text first. Some apps (Electron with a11y off, terminals) publish no primary selection — use `grammarfix window` and paste. |
| `401 Unauthorized` | `grammarfix key --set` again; `grammarfix key` shows which source is in use. Keys are per host: after changing the endpoint, store the key for the new one. |
| `403 Forbidden` | The message says why. Error 1010 means a firewall rejected the client (fixed in 1.0.0-4). Otherwise check the model is enabled for your account (`grammarfix models`) and that your network/VPN is not blocked. |
| `result held back` | The fix differed too much from your text — usually instructions inside the selection. Review it in `grammarfix window`; tune `min_similarity` if it misfires. |
| `malformed verdict line` | The model ignored the reply format. Reasoning models' `<think>` blocks are stripped; if it persists, choose another model. |
| `HTTP 429` | Groq rate limit — one automatic retry, then it reports. Switch to a lighter `model`. |
| Text pasted into the wrong window | Injection goes to the focused window; focus the target before pressing the shortcut. |
| `in-place paste is unavailable` | Only with automatic paste on: no daemon socket — run `grammarfix setup-ydotool`, and make sure a **root** ydotool is not running. |
| GUI does not start | `sudo dnf install python3-gobject gtk4 libadwaita`, then `grammarfix selftest`. |
| No tray icon | By design — the app-menu entry and the shortcut are the entry points. |
