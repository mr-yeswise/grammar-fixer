# Contributing

Issues and pull requests are welcome. Please open an issue before a large change so we can agree on the approach first.

## Layout

| Path | What |
|---|---|
| `src/GrammarFixer/` | Windows app: C#, WPF, .NET 8. Architecture notes in `codebase.md` |
| `linux/` | Linux port: stdlib-only Python, GTK 4/libadwaita, RPM packaging |
| `.github/workflows/` | `build.yml` builds the Windows exe; `linux.yml` tests the port and builds the RPM |

## Windows

The Windows app needs the .NET 8 SDK and builds on Windows only:

```powershell
dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release
```

## Linux

The port needs no pip packages or virtualenv. On Fedora:

```bash
sudo dnf install python3-gobject gtk4 libadwaita wl-clipboard libnotify libsecret rpm-build
cd linux
python3 -P tests/test_client.py        # 56 checks, no display or network needed
python3 -P tests/test_gui_settings.py  # 31 checks, needs a Wayland session
./install.sh                           # user-local install, no root
./packaging/build-rpm.sh               # builds build/rpm/RPMS/noarch/grammarfix-*.rpm
```

CI runs the client suite and builds the RPM on every pull request that touches `linux/`. Run the GUI suite yourself before sending UI changes.

## Ground rules

- Keep the Linux port stdlib-only. A new runtime dependency needs a strong reason and a matching `Requires:` in `linux/packaging/grammarfix.spec`.
- Copy to the clipboard by default. Automatic paste must stay opt-in.
- Never log, print or store API keys or selected text.
- When you change behaviour, update the docs that describe it (`README.md`, `linux/README.md`, `src/GrammarFixer/codebase.md`) and add a `CHANGELOG.md` entry. For a Linux release, bump `linux/grammarfix/__init__.py` and the spec's `Version:` and `%changelog` together.

## Releasing

1. Bump the version and changelog as above, and merge to `main`.
2. Publish a GitHub release with a tag like `v1.3.0`. The workflows attach the Windows exe and the Fedora RPM to it.
