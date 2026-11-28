#!/usr/bin/env bash
# Build the Fedora RPM locally — no root needed to build, root only to install.
#
#   ./packaging/build-rpm.sh
#   sudo dnf install ./build/rpm/RPMS/noarch/grammarfix-*.rpm
#
# Everything is staged under linux/build/ so the repo stays clean; that path is
# gitignored.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"   # linux/packaging
LINUX_DIR="$(dirname "$HERE")"                          # linux
REPO_DIR="$(dirname "$LINUX_DIR")"                      # repo root
NAME=grammarfix
VER="$(sed -n 's/^Version:[[:space:]]*//p' "$HERE/$NAME.spec" | head -1)"
TOPDIR="$LINUX_DIR/build/rpm"
STAGE="$TOPDIR/stage"

if ! command -v rpmbuild >/dev/null; then
  echo "rpmbuild missing: sudo dnf install rpm-build" >&2
  exit 1
fi

rm -rf "$TOPDIR"
mkdir -p "$TOPDIR"/{BUILD,BUILDROOT,RPMS,SOURCES,SPECS,SRPMS,stage}

PKGDIR="$STAGE/$NAME-$VER"
mkdir -p "$PKGDIR"
cp -r "$LINUX_DIR/grammarfix" "$PKGDIR/grammarfix"
cp -r "$HERE" "$PKGDIR/packaging"
find "$PKGDIR" -name '__pycache__' -type d -exec rm -rf {} + 2>/dev/null || :

# The prompt spec is shared with the Windows build, so it lives at the repo root
# and is copied into the package as data: grammarfix/spec/{grammar.md,
# enhance.md,contract.json}. prompts.py reads it from there at run time.
if [[ ! -f "$REPO_DIR/prompts/contract.json" ]]; then
  echo "missing $REPO_DIR/prompts/contract.json — the package would ship without its prompts" >&2
  exit 1
fi
mkdir -p "$PKGDIR/grammarfix/spec"
cp "$REPO_DIR"/prompts/*.md "$REPO_DIR/prompts/contract.json" "$PKGDIR/grammarfix/spec/"

cp "$LINUX_DIR/README.md" "$PKGDIR/README.md"
if [[ -f "$REPO_DIR/LICENSE" ]]; then cp "$REPO_DIR/LICENSE" "$PKGDIR/LICENSE"; fi

tar -C "$STAGE" -czf "$TOPDIR/SOURCES/$NAME-$VER.tar.gz" "$NAME-$VER"

rpmbuild -bb \
  --define "_topdir $TOPDIR" \
  --define "_sourcedir $TOPDIR/SOURCES" \
  --define "_builddir $TOPDIR/BUILD" \
  --define "_rpmdir $TOPDIR/RPMS" \
  --define "_specdir $TOPDIR/SPECS" \
  --define "_srcrpmdir $TOPDIR/SRPMS" \
  "$HERE/$NAME.spec"

echo
echo "built:"
find "$TOPDIR/RPMS" -name '*.rpm' -printf '  %p  (%s bytes)\n'
echo
echo "install with:"
echo "  sudo dnf install $(find "$TOPDIR/RPMS" -name '*.rpm' | head -1)"
