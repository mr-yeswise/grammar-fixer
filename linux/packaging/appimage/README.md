# GrammarFixer AppImage — build recipe and scope

`build-appimage.sh` produces `build/appimage/grammarfix-<version>-x86_64.AppImage`
from this directory plus `linux/grammarfix/` and the shared prompt spec in
`prompts/` at the repo root. It is the AppImage sibling of `../build-rpm.sh`:
same staged payload, same spec gate, same "fail the build instead of shipping a
half package" rule.

```
packaging/appimage/
  build-appimage.sh     stage the AppDir, verify the tool, package, verify the result
  AppRun                entry point: finds a python3 with gi, prints a real error if none
  grammarfix.desktop    Exec=grammarfix window, same StartupWMClass as the RPM
  README.md             this file
```

## Build

```bash
cd linux
./packaging/appimage/build-appimage.sh
# -> build/appimage/grammarfix-2.0.0-x86_64.AppImage
./build/appimage/grammarfix-2.0.0-x86_64.AppImage selftest
```

Needs `bash`, `curl` (or `wget`), `sha256sum`, `tar` and **`desktop-file-validate`**
(`desktop-file-utils`) — appimagetool refuses to run without that last one. No
root, no rpmbuild, no compiler. Everything, including the pinned appimagetool,
lands under `linux/build/appimage/` (gitignored).

The script does not trust its own output: after appimagetool runs it unpacks the
finished `.AppImage` (`--appimage-extract`) and fails unless `AppRun`, the
desktop entry, the icon and all three spec files are present and non-empty.

CI: the `appimage` job in `.github/workflows/linux.yml` runs the same script on
`ubuntu-latest` (installing only `desktop-file-utils`) and uploads the artifact.
It invokes `bash ./packaging/appimage/build-appimage.sh` so the job does not
depend on the file mode in the git index.

## Contents of the AppImage

```
AppRun                                                    launcher (interpreter probe)
grammarfix.desktop  grammarfix.svg                        entry point + icon
usr/lib/grammarfix/grammarfix/                            the package
usr/lib/grammarfix/grammarfix/spec/{grammar.md,enhance.md,contract.json}
usr/share/applications/grammarfix.desktop
usr/share/icons/hicolor/{scalable,symbolic}/apps/…
usr/share/doc/grammarfix/{README.md,LICENSE}
```

The spec files are staged from `../prompts` and the build fails if any of the
three is missing or empty, exactly like `build-rpm.sh` and the RPM's `%install`
check. `grammarfix selftest` re-checks them at run time ("prompt spec" line).

## Is it self-contained? No — and that is deliberate

v1 bundles the application and nothing from the GTK stack: the host must have
`python3` ≥ 3.11 with PyGObject, GTK4 and libadwaita ≥ 1.6 (Fedora 45+, or
`dnf install python3-gobject gtk4 libadwaita`). `AppRun` probes for that and
prints the per-distro install line when it is missing; the CLI path keeps
working without GTK. `GRAMMARFIX_PYTHON=/usr/bin/python3` overrides the
interpreter search when a venv's `python3` shadows the system one.

Why not bundle GTK4/libadwaita/PyGObject:

- **No distro-agnostic base carries the libadwaita this app needs.** The GTK
  stack is not pip-installable (no PyGObject wheels; `gi` is a C extension
  ABI-locked to one CPython minor version). Recipes therefore vendor distro
  packages. Ubuntu 24.04/25.04 ship libadwaita 1.5/1.7 — below the 1.6 that
  `ui.py` needs (`Adw.Spinner`, `Adw.PreferencesDialog`) — so appimage-builder
  and linuxdeploy-plugin-gtk recipes on an Ubuntu runner produce an AppImage
  that fails on the first widget.
- **Vendoring Fedora's stack pins the same baseline as the RPM.** Copying
  Fedora 45's python + gi + GTK + typelibs + GSettings schemas into an AppDir
  works, but the result needs Fedora 45's (or newer) glibc, i.e. exactly the
  machines the RPM already covers — a bigger artifact with the same support
  matrix, and a hand-maintained list of typelibs and `GDK_PIXBUF_MODULE_FILE`
  glue that no one can test outside Fedora.
- **It matches how the app is designed.** `linux/README.md`: "Stdlib-only
  Python + PyGObject for the window. No pip, no venv, no bundled jars." The
  interpreter that ships `gi` is the system one, which is also why the RPM
  launcher and `install.sh` pin an absolute `python3`.

So the AppImage buys what it can honestly buy: one file, no root, no package
manager, no `~/.local` copy to get out of step with the RPM, and the app plus
its prompt spec carried inside it. On Fedora the RPM is still the better
install; on other distributions the AppImage is one command and no root.

**v2, if self-containment is ever required:** build the AppDir from a Fedora 45
image with the full GTK stack (python + typelibs + libs + schemas), or wrap a
PyInstaller onedir build, and keep the same spec/icon/AppRun contract. Both
trade the portability an AppImage is supposed to give for the Fedora glibc
baseline, so they only make sense once the app's libadwaita floor drops or a
newer-GTK base image exists.

## Tool pinning

`appimagetool` is pinned to release **1.9.1** and verified by SHA-256 before it
runs; a mismatch aborts the build. Upstream publishes no checksum file of its
own, so the digest is recorded here from that release's asset (x86_64). Other
architectures require `APPIMAGETOOL_SHA256=…` on the first build.
