# Changelog

Windows and Linux used to be versioned separately; the per-platform history is below. 1.3.0 is the first release where both ship the same version, so it is documented once, at the top. Linux entries are mirrored in `linux/packaging/grammarfix.spec`.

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
