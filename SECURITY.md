# Security policy

GrammarFixer reads whatever text you select and sends it to the AI endpoint you configure, so bugs that leak text, keys or clipboard contents are treated as security issues.

## Reporting a vulnerability

Please don't open a public issue. Use GitHub's private reporting instead: **Security → Report a vulnerability** on this repository. Include the platform (Windows or Linux), the version (`grammarfix --version` on Linux; the release tag you downloaded for the exe) and the steps to reproduce.

You should get a reply within a week. Fixes ship as a new release, with credit in the changelog unless you'd rather stay anonymous.

## Supported versions

Only the latest release gets fixes. Windows and Linux share one version since 1.3.0.

## What the app is designed to protect

- **API keys.** Windows keeps them in Credential Manager, Linux in libsecret. Both bind a key to the endpoint host, so a changed endpoint URL cannot receive a key saved for another host. On Windows they are never written to the settings file. They are never accepted as command-line arguments and never sent across a redirect.
- **Your clipboard.** On Linux an empty selection never falls back to the clipboard, copies are marked sensitive for clipboard managers, and the previous clipboard is restored after an automatic paste.
- **Prompt injection.** Selected text is sent as delimited data. On Linux a fix that no longer resembles the input is held back instead of copied.
- **Transport.** Linux requires HTTPS except for localhost endpoints. Windows also accepts an `http://` address, for example for a model on your own network. Text and keys sent that way are not encrypted, so use HTTPS for anything outside it.
- **Nothing else leaves the machine.** Every network call both builds make goes to the endpoint you configured — the chat-completions request, the model list (Settings on Windows, `grammarfix models` on Linux) and, on Windows, an empty request that opens the connection early. No telemetry, no analytics, no update check.

The Linux security model is described in detail in [`linux/README.md`](linux/README.md#security).

## Out of scope

- What the endpoint you choose does with your text. Pick a provider you trust, or run a local model.
- Automatic paste on Linux types into whatever window has focus. It is off by default for that reason.
