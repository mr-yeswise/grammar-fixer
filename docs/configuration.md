# Configuration

For the first setup, see the [installation guide](install.md).

## Windows

Right-click the tray icon and choose **Settings**. Changes apply when you save.

| Setting | Meaning |
|---|---|
| Endpoint in use | Any number of endpoints can be saved, each with its own address, model and key. They can also be switched in the correction window. |
| Base URL | GrammarFixer sends requests to `{base_url}/chat/completions` and reads the model list from `{base_url}/models`. |
| API key | Kept in Windows Credential Manager and only used for the host it was entered for. **Save key** stores it immediately. |
| Timeout | In milliseconds. The default is 12000, and values from 3000 to 60000 take effect. |
| Context | Optional notes on terms, product names, tone or language. Up to 4000 characters are sent with every request. Lines with an email address or a long number are left out, but names are not recognised, so do not include personal information. |
| Shortcuts | One to fix the selection, one to open the correction window. |
| One-click rewrite, Review suggestions | Write each result immediately, or show it first with **Replace** and **Dismiss**. |
| Replace text without asking when I use the shortcut | Turn this off to review only the results of the shortcut. |
| Allowed and denied apps | Process names, one per line. If the allowed list is empty, GrammarFixer works in every app that is not denied. `GrammarFixer`, `devenv`, `rider` and `code` are denied by default. |

| File | Content |
|---|---|
| `%APPDATA%\GrammarFixer\settings.json` | All settings except keys |
| `%APPDATA%\GrammarFixer\context.md` | Context notes. Edits apply to the next request. |
| `%LOCALAPPDATA%\GrammarFixer\logs\` | Logs, deleted after seven days |

If the first endpoint has no stored key, the environment variables `PROMPT_ENHANCER_API_KEY`, `GROQ_API_KEY` and `OPENAI_API_KEY` are tried in that order.

## Linux

Use **Preferences** in the window, or the command line:

```bash
grammarfix config                      # show the settings
grammarfix config --set timeout_s=30   # change one
```

| Key | Default | Meaning |
|---|---|---|
| `base_url` | empty | Address of the endpoint. HTTPS is required unless it is on the same computer. |
| `model` | empty | Model name. `grammarfix models` lists what is available. |
| `timeout_s` | `20` | Seconds to wait for an answer |
| `min_similarity` | `0.45` | A fix that is less similar to the original than this is held back |
| `auto_paste` | `false` | Paste over the selection instead of copying. Needs `ydotool`, see the [Linux documentation](../linux/README.md#automatic-paste-opt-in-ydotool). |
| `prompt_fix`, `prompt_enhance` | empty | Your own instructions. Empty means the shared ones. |

The settings are stored in `~/.config/grammar-fixer/config.toml`, readable only by you.

The key is taken from the first of these that is set: `$GRAMMARFIX_API_KEY`, `$GROQ_API_KEY` (only for `groq.com`), libsecret, `config.toml`.

## Commands on Linux

```
grammarfix fix     [text...] [--selection|--stdin] [--copy|--replace] [--diff] [--json]
grammarfix enhance [text...]
grammarfix fix-selection
grammarfix enhance-selection
grammarfix window
grammarfix key     [--set] [--clear]
grammarfix models
grammarfix config  [--set key=value ...]
grammarfix selftest
```
