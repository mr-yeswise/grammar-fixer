# Contributing

Issues and pull requests are welcome. Please open an issue before a large change so we can agree on the approach first. For a security problem, use the private route in [`SECURITY.md`](SECURITY.md) instead of a public issue.

## Layout

| Path | What |
|---|---|
| `src/GrammarFixer/` | Windows app: C#, WPF, .NET 8. Architecture notes in [`src/GrammarFixer/codebase.md`](src/GrammarFixer/codebase.md) |
| `linux/` | Linux port: stdlib-only Python, GTK 4/libadwaita, RPM and AppImage packaging. Details in [`linux/README.md`](linux/README.md) |
| `prompts/` | Shared prompt spec (`grammar.md`, `enhance.md`, `contract.json`) embedded into both builds — edit these, not a copy inside the apps |
| `packaging/windows/` | Scoop and winget manifests, distribution notes |
| `.github/workflows/` | `build.yml` builds and publishes the Windows exe; `linux.yml` tests the port and builds the RPM and AppImage |

## Windows

The Windows app needs the .NET 8 SDK and builds on Windows only:

```powershell
dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release
```

There is no test project yet; `dotnet build` plus the tray's **Self-Test** against a real endpoint is what reviewers use.

## Linux

The port needs no pip packages or virtualenv. On Fedora:

```bash
sudo dnf install python3-gobject gtk4 libadwaita wl-clipboard libnotify libsecret rpm-build
cd linux
python3 -P tests/test_client.py        # HTTP layer + hardening; no display or network needed
python3 -P tests/test_gui_settings.py  # window and preferences dialog; needs a Wayland session
./install.sh                           # user-local install, no root
./packaging/build-rpm.sh               # builds build/rpm/RPMS/noarch/grammarfix-*.rpm
./packaging/appimage/build-appimage.sh # builds build/appimage/grammarfix-*-x86_64.AppImage
```

CI runs the client suite and builds both packages on every pull request that touches `linux/`. Run the GUI suite yourself before sending UI changes; it needs a Wayland session and a session bus.

## Ground rules

- Keep the Linux port stdlib-only. A new runtime dependency needs a strong reason and a matching `Requires:` in `linux/packaging/grammarfix.spec`.
- Copy to the clipboard by default. Automatic paste must stay opt-in.
- Never log, print or store API keys or selected text.
- Prompt changes go into `prompts/`, with `spec_version` and the changelog updated together; both apps must keep passing their prompt-spec checks.
- When you change behaviour, update the docs that describe it (`README.md`, `linux/README.md`, `src/GrammarFixer/codebase.md`) and add a `CHANGELOG.md` entry.

## Pull requests

1. Branch from `main`, keep the change focused, and make sure the relevant build and test commands above pass.
2. Describe the problem and the fix in the PR, and link the issue it closes.
3. Do not bump the version or tag in a feature PR — releases are cut separately.

## Releasing

1. Bump the version together — `GrammarFixer.csproj`, `linux/grammarfix/__init__.py`, the spec's `Version:` and `%changelog`, the Scoop and winget manifests — add a `CHANGELOG.md` entry, and merge to `main`.
2. Publish a GitHub release with a tag like `v2.0.0`. `build.yml` attaches `GrammarFixer.exe`; `linux.yml` attaches the Fedora RPM and the AppImage.
3. Set the Scoop `hash` and the winget `InstallerSha256` to the SHA256 of the attached exe, and add the checksums to the release notes.
