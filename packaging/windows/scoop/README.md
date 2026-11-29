# GrammarFixer — Scoop manifest

Manifest: `grammarfixer.json` (app name `grammarfixer`), pinned to version 1.3.0.

## Install

The manifest lives in this repository, so no bucket is needed:

```powershell
scoop install https://raw.githubusercontent.com/mr-yeswise/grammar-fixer/main/packaging/windows/scoop/grammarfixer.json
```

Scoop keeps the app under `scoop/apps/grammarfixer/current` and validates the
`hash` field against the downloaded `GrammarFixer.exe` before installing. An
install that fails the hash check means the download was corrupted or replaced —
delete it and download again from the release page.

A manifest installed from a URL is not a bucket entry, so `scoop update` will not
pick up a new version: check the [releases
page](https://github.com/mr-yeswise/grammar-fixer/releases) and reinstall with
the same command. A dedicated bucket repository (`<bucket>/<app>.json`) would
make `checkver`/`autoupdate` work automatically; this repo has none yet.

## Maintaining the manifest

`hash` must be the SHA256 of the exact release asset, in lowercase hex:

```powershell
scoop hash https://github.com/mr-yeswise/grammar-fixer/releases/download/v1.3.0/GrammarFixer.exe
# or, after downloading:
Get-FileHash .\GrammarFixer.exe -Algorithm SHA256
```

Recompute the hash and bump `version` for **every release** — the asset name does
not change between versions, only the tag in the URL, so `autoupdate` rewrites
the tag on its own. Never commit a placeholder hash: Scoop validates it on
install and rejects the manifest.

## Why a tray app has an empty `shortcuts`

GrammarFixer has no Start-menu entry to launch — it lives in the system tray and starts on login. The manifest therefore uses `bin` (makes `GrammarFixer.exe` callable from PATH) and declares no shortcuts. If you want a first-run launcher, add `"shortcuts": [["GrammarFixer.exe", "GrammarFixer"]]` — the tray app will start and sit in the tray.

## Pre-release checklist

1. Release tag `v1.3.0` (or later) exists with `GrammarFixer.exe` attached.
2. `hash` is the real SHA256 of that asset and `version` matches the tag.
3. `scoop install <raw manifest URL>` succeeds in a clean user profile, and `grammarfixer` starts from the tray.
