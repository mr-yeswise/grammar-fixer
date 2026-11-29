# Windows distribution note — unsigned GrammarFixer.exe

Where the Windows artifacts stand, why SmartScreen reacts to them, and what is still open on the winget side. Current for the 1.3.0 release.

## 1. What the asset is

- `GrammarFixer.exe`, published to GitHub Releases by `.github/workflows/build.yml` on release events. The same job uploads it as a CI artifact on every push to `main`.
- **Self-contained single-file**: `--self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -r win-x64` (the csproj sets the same properties). No .NET runtime on the user's machine.
- **Unsigned**: no signing step in the workflow; the MSIX signing block is commented out. Every new version starts with zero SmartScreen reputation.
- **No bundled engine.** Since 1.3.0 the app is AI-only: the user configures an OpenAI-compatible endpoint and a model. There is no local LanguageTool tier, no Java requirement and no jars.

## 2. Channels

| Channel | State | Notes |
|---|---|---|
| GitHub Releases | primary | `GrammarFixer.exe`, the Fedora RPM and the AppImage on the same tag |
| Scoop | usable | [`scoop/grammarfixer.json`](scoop/grammarfixer.json) is installable straight from this repo's `main`; the hash is pinned, see [`scoop/README.md`](scoop/README.md) |
| winget | staged, not submitted | manifests in [`winget/mr-yeswise.GrammarFixer/1.3.0/`](winget/mr-yeswise.GrammarFixer/1.3.0/); `winget install` will not resolve until they are merged into `microsoft/winget-pkgs` |

A dedicated Scoop bucket repo would make `checkver`/`autoupdate` work automatically, but none exists (a `grammar-fixer-scoop` repository returns 404), so the URL install does not self-update.

## 3. What winget acceptance depends on

- Unsigned portable exes are accepted, just slower: a winget-pkgs maintainer states that a signature is not required, and that static analysis and reputation building take extra time ([microsoft/winget-pkgs#2701](https://github.com/microsoft/winget-pkgs/issues/2701)).
- `portable` is the right `InstallerType` for a portable exe, per [Validation.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md). Portable submissions were paused in 2022 ([#67263](https://github.com/microsoft/winget-pkgs/issues/67263)) until the winget 1.3 client shipped; whether that is fully historical in 2026 is unverified.
- Every submission passes a validation pipeline that includes a multi-engine static AV scan. A blocking detection yields `Binary-Validation-Error`, which no moderator can waive ([ValidationFailureGuide.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md), [Policies.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md)).
- The risk for this binary is its behaviour profile: a global low-level keyboard hook (`WH_KEYBOARD_LL`), text read and rewritten through UI Automation, and synthesized input. Heuristic engines associate that combination with keyloggers. No public data exists on how a scanner treats this exact file; only a submission would show it. If it is flagged, signing the exe (an OV certificate, or Azure Artifact Signing) is the documented way out, and it also fixes the per-version SmartScreen reset.

## 4. SmartScreen and how users get past it safely

Microsoft SmartScreen gates files on publisher reputation (a trusted signature) and hash reputation (many clean downloads of that exact file). An unsigned first release has neither, so Windows shows the hard "Windows protected your PC" block; reputation does not carry over between versions without a signature. On Windows 11 with Smart App Control enforced, an unsigned file can be blocked outright.

The text intended for the README and the release notes:

> **The first Windows run shows a SmartScreen warning — that is expected.** The exe is unsigned and has no download history yet, so Windows shows "Windows protected your PC". It is not a malware detection. Download it only from the release page, check the SHA256 (the value is pinned in `packaging/windows/scoop/grammarfixer.json`), then click **More info → Run anyway**. The app requests no administrator rights. Where SmartScreen or Smart App Control is enforced by policy, an administrator has to allow the file.

Open item: the hash is currently published only in the Scoop manifest. Posting the SHA256 of each asset in the release body would give one place to check all three files.

## 5. Sources

- https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md — installer types, PUA policy
- https://github.com/microsoft/winget-pkgs/issues/2701 — unsigned installers explicitly OK (maintainer)
- https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md — validation pipeline, portable type
- https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md — non-waivable `Binary-Validation-Error`
- https://github.com/microsoft/winget-pkgs/issues/67263 — 2022 portable-submission pause
- https://learn.microsoft.com/en-us/windows/package-manager/package/repository — submission and validation process
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation — SmartScreen signals, unsigned behavior, per-version reset, Smart App Control
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options — signing options
