"""Clipboard / selection access on Wayland and X11.

The Windows build read the focused control through UI Automation. Linux has no
equivalent that works across toolkits, but Wayland gives us something better for
this use case: the *primary selection* is whatever the user has highlighted, in
any app, with no permission and no keystroke (wl-paste --primary).

Two rules this module keeps:

  * Selection reads never fall back to the clipboard. An empty selection used to
    send whatever was last copied — often a password — to the cloud and paste it
    at the cursor.
  * Text this app puts on the clipboard is marked sensitive (wl-copy
    --sensitive), so Klipper and other managers do not keep it in history, and
    the user's previous clipboard is put back after an in-place paste.
"""

from __future__ import annotations

import shutil
import subprocess
from dataclasses import dataclass

TEXT_TYPES = ("text/plain;charset=utf-8", "text/plain", "UTF8_STRING", "STRING", "TEXT")
# KDE/KeePassXC mark secrets with this type; such content is restored as sensitive too
SECRET_HINT = "x-kde-passwordManagerHint"


class ClipError(RuntimeError):
    pass


class NothingSelected(ClipError):
    pass


@dataclass
class Snapshot:
    """One clipboard flavour, enough to put back what the user had copied."""

    mime: str
    data: bytes


def _run(cmd: list[str], stdin: str | None = None, timeout: float = 5.0) -> str:
    try:
        proc = subprocess.run(cmd, input=stdin, capture_output=True, text=True,
                              encoding="utf-8", errors="replace", timeout=timeout)
    except FileNotFoundError as exc:
        raise ClipError(f"{cmd[0]} not installed") from exc
    except subprocess.SubprocessError as exc:
        raise ClipError(f"{cmd[0]} failed: {exc}") from exc
    if proc.returncode != 0:
        raise ClipError(f"{cmd[0]} exited {proc.returncode}: {proc.stderr.strip()[:200]}")
    return proc.stdout


def _run_bytes(cmd: list[str], timeout: float = 5.0) -> bytes | None:
    try:
        proc = subprocess.run(cmd, capture_output=True, timeout=timeout)
    except (OSError, subprocess.SubprocessError):
        return None
    return proc.stdout if proc.returncode == 0 else None


def backend() -> str:
    if shutil.which("wl-paste") and shutil.which("wl-copy"):
        return "wayland"
    if shutil.which("xclip"):
        return "xclip"
    if shutil.which("xsel"):
        return "xsel"
    return "none"


def _wayland_types(primary: bool) -> list[str]:
    cmd = ["wl-paste", "--list-types"] + (["--primary"] if primary else [])
    out = _run_bytes(cmd)
    if out is None:
        return []
    return [line.strip() for line in out.decode("utf-8", "replace").splitlines() if line.strip()]


def _wayland_text(primary: bool) -> str:
    types = _wayland_types(primary)
    if not types:
        raise NothingSelected("nothing is selected — highlight some text first"
                              if primary else "the clipboard is empty")
    mime = next((t for t in TEXT_TYPES if t in types), None)
    if mime is None:
        what = "selection" if primary else "clipboard"
        raise NothingSelected(f"the {what} is not text ({types[0]})")
    cmd = ["wl-paste", "--no-newline", "--type", mime] + (["--primary"] if primary else [])
    return _run(cmd)


def get_primary() -> str:
    """The highlighted text in the active app. Never falls back to the clipboard."""
    b = backend()
    if b == "wayland":
        text = _wayland_text(primary=True)
    elif b == "xclip":
        text = _run(["xclip", "-selection", "primary", "-o"])
    elif b == "xsel":
        text = _run(["xsel", "--primary", "--output"])
    else:
        raise ClipError("no clipboard tool found (install wl-clipboard)")
    if not text.strip():
        raise NothingSelected("nothing is selected — highlight some text first")
    return text


def get_clipboard() -> str:
    b = backend()
    if b == "wayland":
        return _wayland_text(primary=False)
    if b == "xclip":
        return _run(["xclip", "-selection", "clipboard", "-o"])
    if b == "xsel":
        return _run(["xsel", "--clipboard", "--output"])
    raise ClipError("no clipboard tool found (install wl-clipboard)")


def set_clipboard(text: str, sensitive: bool = True) -> None:
    b = backend()
    if b == "wayland":
        _copy_wayland(text.encode("utf-8"), "text/plain;charset=utf-8", sensitive)
        return
    if b == "xclip":
        _run(["xclip", "-selection", "clipboard"], stdin=text)
        return
    if b == "xsel":
        _run(["xsel", "--clipboard", "--input"], stdin=text)
        return
    raise ClipError("no clipboard tool found (install wl-clipboard)")


def snapshot() -> Snapshot | None:
    """Capture the current clipboard (one flavour) so it can be restored.

    None means "was empty" (or unreadable); restore() then clears instead.
    Rich formats keep their best single flavour: an image stays an image, a
    rich-text copy comes back as its plain text.
    """
    b = backend()
    if b == "wayland":
        types = _wayland_types(primary=False)
        if not types:
            return None
        mime = next((t for t in TEXT_TYPES if t in types), None)
        if mime is None:
            mime = next((t for t in types if "/" in t and t != SECRET_HINT), types[0])
        data = _run_bytes(["wl-paste", "--no-newline", "--type", mime])
        if data is None:
            return None
        return Snapshot(mime, data)
    if b in {"xclip", "xsel"}:
        try:
            return Snapshot("text/plain;charset=utf-8", get_clipboard().encode("utf-8"))
        except ClipError:
            return None
    return None


def restore(snap: Snapshot | None) -> None:
    """Put a snapshot back (always as sensitive: it may have been a password)."""
    b = backend()
    if b == "wayland":
        if snap is None:
            _run_bytes(["wl-copy", "--clear"])
            return
        _copy_wayland(snap.data, snap.mime, sensitive=True)
        return
    if snap is not None and b in {"xclip", "xsel"}:
        set_clipboard(snap.data.decode("utf-8", "replace"), sensitive=True)


def _copy_wayland(data: bytes, mime: str, sensitive: bool) -> None:
    """wl-copy forks and stays resident to own the selection.

    Waiting for it to exit (subprocess.run) therefore times out even though the
    clipboard was set correctly, so drive it with Popen and treat a still-living
    child as success — it exits by itself once another client takes ownership.
    """
    cmd = ["wl-copy", "--type", mime] + (["--sensitive"] if sensitive else [])
    try:
        proc = subprocess.Popen(cmd, stdin=subprocess.PIPE, stdout=subprocess.DEVNULL,
                                stderr=subprocess.PIPE)
    except FileNotFoundError as exc:
        raise ClipError("wl-copy not installed (dnf install wl-clipboard)") from exc
    try:
        if proc.stdin is not None:
            proc.stdin.write(data)
            proc.stdin.close()
    except (BrokenPipeError, OSError):
        pass
    try:
        proc.wait(timeout=2.0)
    except subprocess.TimeoutExpired:
        return  # resident, owns the clipboard — correct behaviour
    if proc.returncode != 0:
        detail = ""
        if proc.stderr:
            detail = proc.stderr.read().decode("utf-8", "replace").strip()[:200]
        raise ClipError(f"wl-copy exited {proc.returncode}: {detail}")
