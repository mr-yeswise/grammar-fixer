# Windows distribution note — unsigned GrammarFixer.exe

Research + recommendation for distributing `GrammarFixer.exe` (self-contained single-file, unsigned) through **Scoop** and **winget**. Written for v1.0.0.

## 1. What the asset is

- `GrammarFixer.exe`, published to GitHub Releases of `mr-yeswise/grammar-fixer` on release events (`.github/workflows/build.yml`).
- **Self-contained single-file** (`--self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -r win-x64` in `build.yml`; csproj matches). Users need no .NET runtime. The local LanguageTool Java tier is **not** bundled — it is a documented user-side requirement (Java 11+).
- The exe is **unsigned** (no signing step in the workflow; the MSIX signing block is commented out).

## 2. Does winget-pkgs accept unsigned portable exes?

**Yes — with caveats.** Sources (retrieved 2026-11-28):

- winget-pkgs maintainer (denelon) in [microsoft/winget-pkgs#2701](https://github.com/microsoft/winget-pkgs/issues/2701): *"Some formats do require a signature, but we don't require a signature in the repository here. If you have an unsigned EXE installer, that's OK. It may just take some extra time for our static analysis to complete, and for the installer to gain sufficient reputation to be approved."* — unsigned is explicitly allowed; slow path, not a no.
- `portable` is an accepted `InstallerType` in the community repo: the [package-request template](https://deepwiki.com/microsoft/winget-pkgs/3.2.2-requesting-new-packages) lists "A portable .EXE application" as an accepted installer type, and [Validation.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md) says an installer that is a portable executable "should use `InstallerType: portable` instead of `exe`". Portable submissions were once paused (2022 PSA [microsoft/winget-pkgs#67263](https://github.com/microsoft/winget-pkgs/issues/67263)) until the winget 1.3 client rolled out; that client is now the baseline (schemas 1.6+ target it), so the pause is historical. **[unverified]** I have not read a 2026-dated statement confirming portable submissions are actively merged again — expect normal moderation.
- Every submission runs a 10-step [validation pipeline](https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md): schema check, domain checks, **multi-engine static AV scan (ESRP) of the installer**, clean-environment install test, and a Defender scan of installed files. From [ValidationFailureGuide.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md): *"ESRP scan blocking detections result in the `Binary-Validation-Error` label. This label cannot be waived by a moderator or administrator."*
- [Policies.md](https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md): strict PUA policy — *"If a package is flagged by any of the security scans in the validation pipeline, it cannot be accepted into the repository, regardless of the application's legitimacy or intent."*

**The real risk for this specific exe:** GrammarFixer installs a global low-level keyboard hook (`WH_KEYBOARD_LL`), reads/rewrites text in arbitrary apps via UI Automation, and can synthesize input. Heuristic AV engines commonly associate that behavior profile with keyloggers/PUAs. Whether the winget-pkgs ESRP scan or a user's Defender flags it is **unverified** — no public data for this binary. If it is flagged, `Binary-Validation-Error` is not waivable. Mitigations if it happens: sign the exe (see §4), build a reputation with downloads first, or ask Microsoft Defender to review as a false positive.

## 3. Why SmartScreen / Defender flag it, and how users get past it safely

**Why the warning shows.** Microsoft SmartScreen gates downloads on two signals: publisher reputation (is the file signed by a known, trusted certificate?) and file-hash reputation (has this exact file been downloaded by many users without incident?). For an **unsigned** file both are zero: Microsoft's [SmartScreen reputation documentation](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) states unsigned files show the hard *"Windows protected your PC"* block requiring *More info → Run anyway*, and — importantly for v1 — **reputation must be rebuilt from zero for every new version**, because unsigned releases can't inherit publisher identity between builds. Two compounding factors:

- On Windows 11 with **Smart App Control** enabled, unsigned files can be blocked outright unless they have positive reputation (same Microsoft doc).
- Low-reputation unsigned exes are also the profile heuristic Defender/AV engines watch; a first-download detection is possible and independent of SmartScreen.

**How users get past it safely (this paragraph is the one to paste into README.md or the release notes):**

> **First run shows a SmartScreen warning — that's expected.** GrammarFixer.exe is a portable, unsigned build: Windows has no signing certificate or download history for it yet, so SmartScreen shows "Windows protected your PC" (or a similar warning) the first time you run it. This is not a malware detection and does not go away by "fixing" your PC. To proceed safely: (1) download the exe only from the official [Releases page](https://github.com/mr-yeswise/grammar-fixer/releases); (2) on that page, verify the published SHA256 matches your download (Windows: `Get-FileHash GrammarFixer.exe` in PowerShell; macOS/Linux: `shasum -a 256 GrammarFixer.exe`) — if it differs, delete the file and re-download; (3) with a verified file, click **More info → Run anyway**. The app lives in the tray and requests no administrator rights. If your organization enforces SmartScreen or Smart App Control policy, an IT administrator must allow the file.

The SHA256 must be published in the GitHub release body at release time (the manifests carry the same hash, so there is a single source of truth to publish once).

## 4. Go/no-go: winget at v1

**GO — conditional.** Ship the winget manifest set (in `winget/`), unsigned, for v1.0.0, subject to all of:

1. Repo is public and the release with the real asset exists before the PR (manifest URLs must resolve; the repo is private today).
2. `InstallerSha256` in `mr-yeswise.GrammarFixer.installer.yaml` is replaced with the real hash and the same hash is posted in the release body.
3. You are prepared for the validation pipeline to spend days on the static-analysis/reputation path (explicit maintainer statement, #2701) and for the **non-waivable PUA/AV risk** from the keyboard-hook behavior (§2). If the PR gets `Binary-Validation-Error`, the fallback is to sign (Artifact Signing ~$9.99/mo per [Microsoft code-signing options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options), or an OV cert ~$150–300/yr) and resubmit — note signing also fixes the per-version SmartScreen reset for regular users.
4. `InstallationNotes` in the locale manifest already tells winget users about the unsigned exe, so the SmartScreen prompt is not a surprise at install time.

**What is NOT go:** treating winget as the primary channel at v1. Scoop (own bucket, `scoop/`) plus the direct GitHub Release download are the primary channels; winget is the discovery channel for later. If the v1 PR is rejected or stuck in validation, nothing in the plan breaks — the Scoop bucket and the release page stand alone.

**Unverified claims in this note (flagged inline):** current acceptance status of `portable`-type PRs in 2026 (last hard evidence is the template + 2022 PSA); any ESRP/Defender verdict on this specific exe (no public data exists yet — it will only be knowable by submitting).

## 5. Sources

- https://github.com/microsoft/winget-pkgs/blob/master/doc/Policies.md — installer types, PUA policy
- https://github.com/microsoft/winget-pkgs/issues/2701 — unsigned installers explicitly OK (maintainer)
- https://github.com/microsoft/winget-pkgs/blob/master/doc/Validation.md — 10-step pipeline, portable type, silent-install test
- https://github.com/microsoft/winget-pkgs/blob/master/doc/ValidationFailureGuide.md — non-waivable `Binary-Validation-Error`, ESRP
- https://github.com/microsoft/winget-pkgs/issues/67263 — 2022 portable-submission PSA (historical)
- https://deepwiki.com/microsoft/winget-pkgs/3.2.2-requesting-new-packages — accepted installer types incl. portable .EXE
- https://github.com/microsoft/winget-pkgs/blob/master/doc/manifest/schema/1.6.0/installer.md — schema 1.6.0 installer fields
- https://github.com/microsoft/winget-pkgs/blob/master/doc/manifest/schema/1.6.0/defaultLocale.md — schema 1.6.0 locale fields
- https://learn.microsoft.com/en-us/windows/package-manager/package/repository — submission/validation process
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation — SmartScreen signals, unsigned behavior, per-version reset, Smart App Control
- https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options — signing options and cost
