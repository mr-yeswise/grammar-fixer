# Changelog

Windows and Linux used to be versioned separately; the per-platform history is below. 1.3.0 is the first release where both ship the same version, so it is documented once, at the top. Linux entries are mirrored in `linux/packaging/grammarfix.spec`.

## 2.0.0 (2026-12-26)

### Both platforms

- **Clearer prompts (prompt spec v1.1.0).** Fix changes only what is wrong, keeps the tone and returns correct text unchanged. Enhance is no longer limited to coding prompts, keeps every requirement, name, number and example instead of aiming for 1200 characters, and keeps a method you asked for. Both correct swapped y and z from switching between German and English keyboards.

### Windows

- **Settings opens in front.** Opening Settings or the correction window from the floating widget put the window behind the current app or left the keyboard there. Both now come to the front with focus, and Settings opens only once.
- Settings scrolls and keeps Save in view. Before, everything below the app lists was cut off, including the endpoint, the key and the Save button.
- **The floating toolbar is now a small button** that opens and closes with a click, next to the text field you are typing in. It hides when no text field is in use. Drag it to change its place at the field. Only an error opens it by itself.
- **The app lists work.** The widget and the fix shortcut are off in denied apps and, if the allowed list is not empty, in every app that is not on it. Names must match the process name; `code` no longer also means `codex`.
- **Review before replacing.** "Review suggestions" shows every result next to the text field with Replace and Dismiss. Turning off "Replace text without asking" does the same for the shortcut only. Both settings did nothing before.
- **"Start with Windows" stays off** when you turn it off. Every start used to turn it back on.
- **Faster and smoother.** Reading and pasting text no longer blocks the interface or the keyboard hook, fixed waits are replaced by waiting for the actual event, one keyboard hook replaces three, and the connection to the endpoint is opened ahead of time.
- **Fixes no longer fail or stall in apps that need the clipboard.** GrammarFixer and the other app could wait on each other for the clipboard until the copy timed out, which ended in "Empty box".
- New dark developer look for the widget, Settings and the correction window: green for the main action, blue for focus, thin borders. The correction window marks changed words; unchanged text used to be invisible. **Replace selection** always pastes over the selection and never replaces the whole field.
- **Several AI endpoints.** Settings saves any number of endpoints, each with its own model and API key, and switches between them, there or in the correction window. The endpoint and key you already use are taken over.
- **Pick the model from a list** loaded from the endpoint. Typing a name still works.
- **Test button.** Settings tries the chosen endpoint, key and model before anything is saved. **Save key** stores a key on its own.
- **Errors say what is wrong**, for example a refused key, an unknown model, no quota or no connection, instead of "API Error". The log has the error code, host and model, never the text or the key.
- Replies from local routers that add stream lines to a normal answer are read instead of failing.
- **Two seconds faster with an endpoint on this computer.** With `localhost` in the address, Windows first waited two seconds on IPv6 whenever a new connection was needed, which was nearly every fix. IPv4 and IPv6 are now tried together.
- **Context for the AI.** Notes you write in Settings, such as technical terms, product names and tone, go along with every fix and enhance so the model understands the text better. They are kept in `context.md` next to the settings, and the model is told to keep them out of the result. Lines with an email address or a long number are not sent.
- **Cut-off answers are not used.** If the model stops at its length limit, the widget says "Cut off" and your text stays as it was. Before, the end of a long text could be lost.
- New app icon, sharp at every size. The tray icon is green when on, blue while working and grey when off.
- **The correction window can also enhance.** Choose Fix grammar or Enhance at the top.
- An API key is only used for the host it was entered for. Endpoints on this computer, such as Ollama, work without a key.
- Results are no longer reused after switching to another endpoint or model.
- If you switch windows while a fix is running, the result goes back to the window it came from, or to the clipboard if Windows refuses the switch.
- The log no longer contains the name of the text field, which in some apps is the text itself.
- Self-Test no longer freezes the app.

## 1.3.0 (2026-11-28)

### Windows

- **AI-only.** The local LanguageTool tier is gone: no bundled server, no `tools/` download, no Java runtime requirement, no ~200 MB of jars. Every correction goes to the OpenAI-compatible `/chat/completions` endpoint you configure — the app is useless without one.
- **Bring your own endpoint.** Base URL and model both default to empty; nothing is assumed about the vendor. The API key still lives in Windows Credential Manager, with `PROMPT_ENHANCER_API_KEY` / `GROQ_API_KEY` / `OPENAI_API_KEY` as environment fallbacks, and settings written before v1.3 keep loading (the old engine choice is ignored).
- **Shared prompt spec v1.0.0.** `prompts/grammar.md`, `enhance.md` and `contract.json` are embedded at build time and parsed by `Core/PromptSpec.cs`, so Windows and Linux send the same instructions. `max_tokens` is 4000 for both modes (fix 0.1, enhance 0.25).
- **Injection guard.** The selected text is sent between `<text>` tags and treated as data; instructions inside it are never followed.
- **Reference preservation and drift warning.** `@file`, `$skill`, `/command`, `#123`, URLs and backticked spans are kept verbatim, and a reply that drops one is logged as a drift warning (the text is still returned).
- Typing no longer triggers an automatic correction. The keyboard hook only tracks the target window; corrections run from the hotkey, the floating toolbar or the correction window.
- Version 1.3.0, with Scoop and winget manifests updated to match.

### Linux

- Ship the same 1.3.0 version, packaging the shared prompt spec v1.0.0 as `grammarfix/spec/` (the RPM and AppImage refuse to build without it).
- AppImage build alongside the RPM.
- No endpoint or model is bundled: set both in Preferences; the key stays bound to the endpoint host.

## Linux

### 1.2.0 (2026-11-21)

- Copy mode is the default: results go to the clipboard and you paste them (Ctrl+V, or Ctrl+Shift+V in a terminal). Typing over the selection is an opt-in "Automatic paste" setting.
- Preferences → Prompts: the fix and enhance instructions can be edited, and Reset restores the defaults. The reply contract and the rule that selected text is data are always appended.
- Enhance mode corrects grammar, spelling and punctuation before it rewrites.
- `selftest` only checks the typing daemon when automatic paste is on.

### 1.1.0 (2026-11-21)

- Security: an empty selection no longer falls back to the clipboard, which could send a copied password to the API. The clipboard is restored after a paste, and copies are marked sensitive so clipboard managers skip them.
- Security: the launcher runs Python with `-P`, so modules in the current directory cannot hijack imports.
- Security: selected text is sent as delimited data. A fix that no longer resembles the input is held back instead of pasted.
- Security: API keys are bound to the endpoint host. HTTPS is required except for localhost, redirects are refused, and keys are never accepted on the command line.
- Security: the ydotool daemon is sandboxed, uses a 0600 socket in `$XDG_RUNTIME_DIR`, is bound to the graphical session and only starts on request.
- Fixes: a crash on some API error bodies; readable 403 explanations; `<think>` blocks from reasoning models are stripped; whitespace around the selection is kept; a broken config file is reported instead of overwritten.
- New libadwaita interface: mode switch, word-level change highlighting, toasts, banners, a preferences dialog, an about dialog and a new icon set.

### 1.0.0 (2026-11-21)

- First Fedora package: CLI, GTK 4 window, settings dialog, desktop entry and icon.
- Requests send a `grammarfix/<version>` User-Agent. Cloudflare in front of api.groq.com rejected Python's default agent with HTTP 403 "error code: 1010".

## Windows

### 1.0.0 (2026-09-30)

- Hybrid engine: local LanguageTool server for instant offline fixes, plus an AI tier for any OpenAI-compatible API.
- Selection-only correction with in-place replace (`Ctrl+Alt+G`) and a floating paste-and-correct window (`Ctrl+Alt+Shift+G`).
- API key stored in Windows Credential Manager. Tray icon, autostart, app allow and deny lists.
