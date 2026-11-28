#!/usr/bin/env bash
# Build the GrammarFixer AppImage — same staging rules as build-rpm.sh, one
# file instead of a package.
#
#   ./packaging/appimage/build-appimage.sh
#   -> build/appimage/grammarfix-<version>-x86_64.AppImage
#
# v1 scope: the AppImage carries the *application* — package, prompt spec,
# icons, desktop entry and the AppRun launcher — and runs it on the host's
# GTK4/libadwaita/PyGObject, which is what install.sh needs too. It is not
# self-contained. Why that is the reliable route here, and what a fully bundled
# build would cost: packaging/appimage/README.md.
#
# Everything is staged under linux/build/appimage/ so the repo stays clean; that
# path is gitignored (linux/build/).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"   # linux/packaging/appimage
PKG_DIR="$(dirname "$HERE")"                            # linux/packaging
LINUX_DIR="$(dirname "$PKG_DIR")"                       # linux
REPO_DIR="$(dirname "$LINUX_DIR")"                      # repo root
NAME=grammarfix
VER="$(sed -n 's/^Version:[[:space:]]*//p' "$PKG_DIR/$NAME.spec" | head -1)"
ARCH="${ARCH:-$(uname -m)}"
BUILD="$LINUX_DIR/build/appimage"
APPDIR="$BUILD/AppDir"

# appimagetool is pinned by version *and* digest. Upstream (tag 1.9.1) publishes
# no checksum file of its own, so the digest below was recorded from that
# release's asset; if the asset is ever replaced, this build fails rather than
# running an unknown binary. Add a digest for another architecture via
# APPIMAGETOOL_SHA256=... when you build there for the first time.
APPIMAGETOOL_VERSION=1.9.1
case "$ARCH" in
  x86_64)
    APPIMAGETOOL_ARCH=x86_64
    APPIMAGETOOL_SHA256=ed4ce84f0d9caff66f50bcca6ff6f35aae54ce8135408b3fa33abfc3cb384eb0
    ;;
  aarch64)
    APPIMAGETOOL_ARCH=aarch64
    APPIMAGETOOL_SHA256="${APPIMAGETOOL_SHA256:-}"
    ;;
  armv7l)
    APPIMAGETOOL_ARCH=armhf
    APPIMAGETOOL_SHA256="${APPIMAGETOOL_SHA256:-}"
    ;;
  *)
    echo "appimage: unsupported architecture '$ARCH'" >&2
    exit 1
    ;;
esac

TOOLS="$BUILD/tools"
TOOL="$TOOLS/appimagetool-$APPIMAGETOOL_ARCH.AppImage"
OUT="$BUILD/$NAME-${VER:-0}-$ARCH.AppImage"

die() { echo "appimage: $*" >&2; exit 1; }

[[ -n "$VER" ]] || die "cannot read Version: from $PKG_DIR/$NAME.spec"

# appimagetool hard-requires desktop-file-validate (it dies without it) and
# sha256sum/tar for the checksum and the staging step.
command -v desktop-file-validate >/dev/null || die \
  "desktop-file-validate missing: sudo dnf install desktop-file-utils  |  sudo apt-get install desktop-file-utils"
command -v sha256sum >/dev/null || die "sha256sum missing (coreutils)"
command -v tar >/dev/null || die "tar missing"
command -v curl >/dev/null || command -v wget >/dev/null || die "need curl or wget to fetch appimagetool"

fetch() {  # url dest
  if command -v curl >/dev/null; then
    curl -fsSL --retry 3 --retry-delay 2 -o "$2" "$1"
  else
    wget -q -O "$2" "$1"
  fi
}

# AppImages need FUSE. Containers and locked-down runners do not have it, and
# the type-2 runtime can extract itself into $TMPDIR instead when asked.
run_tool() {
  if APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" --version >/dev/null 2>&1; then
    APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" "$@"
  else
    "$TOOL" --appimage-extract-and-run "$@"
  fi
}

echo "==> $NAME $VER AppImage ($ARCH)"
rm -rf "$BUILD/AppDir" "$BUILD/verify"
mkdir -p "$BUILD" "$TOOLS"

echo "==> appimagetool $APPIMAGETOOL_VERSION (pinned)"
if [[ -s "$TOOL" ]] && [[ -n "$APPIMAGETOOL_SHA256" ]] \
   && [[ "$(sha256sum "$TOOL" | awk '{print $1}')" == "$APPIMAGETOOL_SHA256" ]]; then
  echo "    cached: $TOOL"
else
  rm -f "$TOOL"
  fetch "https://github.com/AppImage/appimagetool/releases/download/$APPIMAGETOOL_VERSION/appimagetool-$APPIMAGETOOL_ARCH.AppImage" "$TOOL" \
    || die "download of appimagetool $APPIMAGETOOL_VERSION failed"
fi
chmod 0755 "$TOOL"
[[ -n "$APPIMAGETOOL_SHA256" ]] || die \
  "no pinned SHA-256 for $ARCH: set APPIMAGETOOL_SHA256 to the sha256 of appimagetool-$APPIMAGETOOL_ARCH.AppImage $APPIMAGETOOL_VERSION"
ACTUAL="$(sha256sum "$TOOL" | awk '{print $1}')"
[[ "$ACTUAL" == "$APPIMAGETOOL_SHA256" ]] || die \
  "appimagetool checksum mismatch: expected $APPIMAGETOOL_SHA256, got $ACTUAL"
echo "    verified sha256 $ACTUAL"

echo "==> staging AppDir"
mkdir -p "$APPDIR/usr/bin" \
         "$APPDIR/usr/lib/$NAME" \
         "$APPDIR/usr/share/applications" \
         "$APPDIR/usr/share/icons/hicolor/scalable/apps" \
         "$APPDIR/usr/share/icons/hicolor/symbolic/apps" \
         "$APPDIR/usr/share/doc/$NAME"

cp -r "$LINUX_DIR/grammarfix" "$APPDIR/usr/lib/$NAME/grammarfix"
find "$APPDIR/usr/lib/$NAME" -name '__pycache__' -type d -prune -exec rm -rf {} + 2>/dev/null || :
find "$APPDIR/usr/lib/$NAME" -name '*.pyc' -delete 2>/dev/null || :

# The prompt spec is shared with the Windows build and lives at the repo root.
# prompts.py reads it from the package's spec/ directory, and the app cannot be
# useful without it — fail the build instead of shipping the fallback prompts.
if [[ ! -f "$REPO_DIR/prompts/contract.json" ]]; then
  die "missing $REPO_DIR/prompts/contract.json — the AppImage would ship without its prompts"
fi
install -d -m0755 "$APPDIR/usr/lib/$NAME/grammarfix/spec"
install -m0644 "$REPO_DIR"/prompts/*.md "$REPO_DIR/prompts/contract.json" \
    "$APPDIR/usr/lib/$NAME/grammarfix/spec/"
for f in grammar.md enhance.md contract.json; do
  [[ -s "$APPDIR/usr/lib/$NAME/grammarfix/spec/$f" ]] \
    || die "missing or empty spec file $f in grammarfix/spec"
done

install -m0644 "$LINUX_DIR/README.md" "$APPDIR/usr/share/doc/$NAME/README.md"
if [[ -f "$REPO_DIR/LICENSE" ]]; then
  install -m0644 "$REPO_DIR/LICENSE" "$APPDIR/usr/share/doc/$NAME/LICENSE"
fi

# Icons: hicolor for a host that inspects the AppDir, and the AppDir root
# because appimagetool resolves Icon= from the desktop file against the root.
install -m0644 "$LINUX_DIR/grammarfix/icons/hicolor/scalable/apps/grammarfix.svg" \
    "$APPDIR/usr/share/icons/hicolor/scalable/apps/grammarfix.svg"
install -m0644 "$LINUX_DIR/grammarfix/icons/hicolor/scalable/apps/grammarfix-symbolic.svg" \
    "$APPDIR/usr/share/icons/hicolor/symbolic/apps/grammarfix-symbolic.svg"
install -m0644 "$LINUX_DIR/grammarfix/icons/hicolor/scalable/apps/grammarfix.svg" \
    "$APPDIR/grammarfix.svg"

install -m0755 "$HERE/AppRun" "$APPDIR/AppRun"
install -m0644 "$HERE/grammarfix.desktop" "$APPDIR/grammarfix.desktop"
install -m0644 "$HERE/grammarfix.desktop" "$APPDIR/usr/share/applications/grammarfix.desktop"

echo "==> packaging"
# VERSION makes appimagetool stamp X-AppImage-Version into the embedded desktop
# entry; ARCH keeps the embedded runtime in step with the file name.
export ARCH VERSION="$VER"
run_tool --no-appstream "$APPDIR" "$OUT"

[[ -s "$OUT" ]] || die "appimagetool produced no output at $OUT"
chmod 0755 "$OUT"

# Real check, not a hope: unpack the finished AppImage and look at what is in it.
echo "==> verifying the AppImage contents"
mkdir -p "$BUILD/verify"
( cd "$BUILD/verify" && "$OUT" --appimage-extract >/dev/null ) \
  || die "cannot extract $OUT for verification"
ROOT="$BUILD/verify/squashfs-root"
for f in AppRun \
         grammarfix.desktop \
         grammarfix.svg \
         usr/lib/$NAME/grammarfix/__init__.py \
         usr/lib/$NAME/grammarfix/__main__.py \
         usr/lib/$NAME/grammarfix/spec/grammar.md \
         usr/lib/$NAME/grammarfix/spec/enhance.md \
         usr/lib/$NAME/grammarfix/spec/contract.json; do
  [[ -s "$ROOT/$f" ]] || die "missing or empty inside the AppImage: $f"
done
grep -q 'grammarfix' "$ROOT/grammarfix.desktop" || die "embedded desktop entry looks wrong"
rm -rf "$BUILD/verify"

echo
echo "built:"
find "$BUILD" -maxdepth 1 -name '*.AppImage' -printf '  %p  (%s bytes)\n'
echo "  sha256 $(sha256sum "$OUT" | awk '{print $1}')"
echo
echo "run it with:"
NAME_OUT="$(basename "$OUT")"
echo "  chmod +x $NAME_OUT && ./$NAME_OUT            # the window"
echo "  ./$NAME_OUT selftest                         # checks what the host is missing"
echo "  ./$NAME_OUT --help                           # every CLI subcommand"
echo
echo "note: GTK4/libadwaita/PyGObject come from the host in v1 — see linux/README.md"
