# GrammarFixer — Scoop manifest

Manifest: `grammarfixer.json` (app name `grammarfixer`). The hash field is a **TODO placeholder** — fill it before the manifest is usable.

## Filling the hash

The hash must be the SHA256 of the exact release asset, in lowercase hex:

```powershell
# from the release page URL, or after downloading GrammarFixer.exe:
scoop hash https://github.com/mr-yeswise/grammar-fixer/releases/download/v1.3.0/GrammarFixer.exe
# or:
Get-FileHash .\GrammarFixer.exe -Algorithm SHA256
```

Replace the `TODO:` string in `hash` with the value. Do not ship a manifest with the placeholder: Scoop validates the hash on install and rejects it.

Recompute the hash for **every new release** and bump `version` (the asset name does not change between versions, only the tag in the URL).

## Hosting options

**Option A — own bucket repo (recommended for v1).**
Create a public GitHub repo (e.g. `mr-yeswise/grammar-fixer-scoop`) with this JSON at the bucket root (Scoop expects `<bucket>/<app>.json`):

```
grammarfixer-scoop/
└── grammarfixer.json
```

Users then:

```
scoop bucket add mr-yeswise https://github.com/mr-yeswise/grammar-fixer-scoop
scoop install grammarfixer
```

`checkver` + `autoupdate` work once the repo is public: Scoop watchers pick up new GitHub tags and open PRs against your bucket automatically. This is the standard route for a repo that is private today — the bucket repo can be public immediately and just 404s on the asset URL until the release is cut.

**Option B — direct URL install (no bucket needed).**
Power users can install from a raw URL without any bucket:

```
scoop install https://raw.githubusercontent.com/mr-yeswise/grammar-fixer-scoop/main/grammarfixer.json
```

This only works once the file is public; it cannot be auto-updated by name. Use it as a stopgap for early adopters, not as the primary channel.

## Why a tray app has an empty `shortcuts`

GrammarFixer has no Start-menu entry to launch — it lives in the system tray and starts on login. The manifest therefore uses `bin` (makes `GrammarFixer.exe` callable from PATH) and declares no shortcuts. If you want a first-run launcher, add `"shortcuts": [["GrammarFixer.exe", "GrammarFixer"]]` — the tray app will start and sit in the tray.

## Pre-release checklist

1. Repo `mr-yeswise/grammar-fixer` is public.
2. Release tag `v1.3.0` (or later) exists with `GrammarFixer.exe` attached.
3. `hash` is the real SHA256 of that asset.
4. `winget validate`-style sanity: `scoop add` the bucket locally and `scoop install grammarfixer` in a clean user profile.
