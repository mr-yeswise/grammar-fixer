"""In-place replacement: paste the corrected text over the current selection.

Wayland forbids synthetic input by design, so there is no equivalent of
SendInput. The only supported routes are the kernel's uinput device (ydotool)
or the zwp_virtual_keyboard protocol (wtype). Both need a one-time setup, so
this module detects them and reports precisely what is missing instead of
silently doing nothing.

X11 sessions can use xdotool.

The ydotool daemon is only ever started on explicit request (`grammarfix
setup-ydotool` or the button in Preferences) — never as a side effect of the
hotkey, because it is a keystroke-injection service that then runs at every
login.
"""

from __future__ import annotations

import errno
import os
import shutil
import socket
import stat
import subprocess
import time
from pathlib import Path

from .clip import ClipError, restore, set_clipboard, snapshot

UINPUT = "/dev/uinput"
UNIT = "grammarfix-ydotoold"


def _session_is_wayland() -> bool:
    return bool(os.environ.get("WAYLAND_DISPLAY")) or os.environ.get("XDG_SESSION_TYPE") == "wayland"


def backend() -> tuple[str, str]:
    """(name, hint) for the best available injector."""
    if shutil.which("ydotool"):
        return "ydotool", ""
    if shutil.which("wtype"):
        return "wtype", ""
    if not _session_is_wayland() and shutil.which("xdotool"):
        return "xdotool", ""
    return "none", (
        "in-place replace needs ydotool (recommended on KDE Wayland):\n"
        "    sudo dnf install ydotool\n"
        "    grammarfix setup-ydotool\n"
        "Without it: press Ctrl+V after the text is copied, or use `grammarfix window`."
    )


def runtime_dir() -> Path | None:
    """$XDG_RUNTIME_DIR, or /run/user/<uid> if it exists and is ours — never /tmp.

    A world-writable fallback would let any local user plant a socket there and
    receive (or answer) our keystroke requests.
    """
    uid = os.getuid()
    for candidate in (os.environ.get("XDG_RUNTIME_DIR"), f"/run/user/{uid}"):
        if not candidate:
            continue
        path = Path(candidate)
        try:
            st = path.stat()
        except OSError:
            continue
        if stat.S_ISDIR(st.st_mode) and st.st_uid == uid and not st.st_mode & 0o077:
            return path
    return None


def socket_path() -> Path | None:
    runtime = runtime_dir()
    return runtime / ".ydotool_socket" if runtime else None


def _socket_answers(path: Path) -> bool:
    """Is a daemon actually bound to this socket (not just a stale file)?"""
    for kind in (socket.SOCK_DGRAM, socket.SOCK_STREAM):
        sock = socket.socket(socket.AF_UNIX, kind)
        try:
            sock.settimeout(1.0)
            sock.connect(str(path))
            return True
        except OSError as exc:
            if exc.errno == errno.EPROTOTYPE:
                continue  # wrong socket type, try the other one
            return False
        finally:
            sock.close()
    return False


def uinput_ok() -> tuple[bool, str]:
    if os.access(UINPUT, os.W_OK):
        return True, f"{UINPUT} writable"
    return False, (
        f"no write access to {UINPUT}. On Fedora KDE the per-user grant (uaccess) comes "
        "from kde-connect's udev rule (40-kdeconnect-uinput.rules); install kde-connect, "
        "or add a udev rule tagging uinput with uaccess"
    )


def daemon_ok() -> tuple[bool, str]:
    """Is there a ydotoold *this user owns* that answers on its socket?"""
    if not shutil.which("ydotool"):
        return False, "ydotool is not installed (sudo dnf install ydotool)"
    sock = socket_path()
    if sock is None:
        return False, "no private runtime directory ($XDG_RUNTIME_DIR) — not using a shared /tmp socket"
    try:
        st = sock.stat()
    except FileNotFoundError:
        if Path("/tmp/.ydotool_socket").exists():
            return False, (
                "a ydotoold socket exists in /tmp (root daemon or another user) — it is not "
                "used. Stop a root daemon with: sudo systemctl disable --now ydotool; then "
                "run: grammarfix setup-ydotool"
            )
        return False, f"ydotoold is not running (no {sock}) — run: grammarfix setup-ydotool"
    except OSError as exc:
        return False, f"cannot inspect {sock}: {exc}"
    if not stat.S_ISSOCK(st.st_mode):
        return False, f"{sock} is not a socket"
    if st.st_uid != os.getuid():
        return False, f"{sock} belongs to uid {st.st_uid}, not you — refusing to use it"
    if not _socket_answers(sock):
        return False, f"{sock} is stale (no daemon answers) — run: grammarfix setup-ydotool"
    return True, str(sock)


def enable_daemon(wait_s: float = 3.0) -> tuple[bool, str]:
    """Enable and start the per-user daemon. Returns (ok, message)."""
    ok, detail = uinput_ok()
    if not ok:
        return False, detail
    # reenable (not enable) moves an older default.target link to the
    # graphical-session.target the unit now declares; restart picks up a new ExecStart
    for verb in ("reenable", "restart"):
        try:
            proc = subprocess.run(
                ["systemctl", "--user", verb, UNIT],
                capture_output=True, text=True, timeout=25,
            )
        except (OSError, subprocess.SubprocessError) as exc:
            return False, f"systemctl --user {verb} failed: {exc}"
        if proc.returncode != 0:
            detail_lines = (proc.stderr or proc.stdout).strip().splitlines()
            message = detail_lines[-1] if detail_lines else f"systemctl --user {verb} returned an error"
            if "not found" in message.lower():
                message += " — reinstall (RPM, or ./install.sh) so the user unit is present"
            return False, message
    # the unit is "active" before ydotoold has bound its socket
    deadline = time.monotonic() + wait_s
    while True:
        ok, detail = daemon_ok()
        if ok or time.monotonic() >= deadline:
            return ok, detail
        time.sleep(0.1)


def _paste_keystroke() -> None:
    name, hint = backend()
    if name == "none":
        raise ClipError("no input-injection tool available\n" + hint)
    try:
        if name == "ydotool":
            env = dict(os.environ)
            sock = socket_path()
            if sock is not None:
                env["YDOTOOL_SOCKET"] = str(sock)  # never let the client guess /tmp
            # 29 = KEY_LEFTCTRL, 47 = KEY_V (linux/input-event-codes.h)
            subprocess.run(["ydotool", "key", "29:1", "47:1", "47:0", "29:0"],
                           capture_output=True, timeout=10, check=True, env=env)
        elif name == "wtype":
            subprocess.run(["wtype", "-M", "ctrl", "-k", "v", "-m", "ctrl"],
                           capture_output=True, timeout=10, check=True)
        else:  # xdotool
            subprocess.run(["xdotool", "key", "--clearmodifiers", "ctrl+v"],
                           capture_output=True, timeout=10, check=True)
    except (OSError, subprocess.SubprocessError) as exc:
        raise ClipError(f"{name} could not send the paste keystroke: {exc}") from exc


def replace_selection(text: str, settle_ms: int = 120, restore_clipboard: bool = True,
                      restore_delay_ms: int = 600) -> str:
    """Paste `text` over the selection. Returns "pasted" or "copied".

    "copied" means no injector exists: the text stays on the clipboard for a
    manual Ctrl+V. A ClipError means the injector exists but is not usable; the
    text is on the clipboard then too.
    """
    name, _ = backend()
    if name == "none":
        set_clipboard(text)
        return "copied"
    if name == "ydotool":
        ok, detail = daemon_ok()
        if not ok:
            set_clipboard(text)
            raise ClipError(f"text is copied — press Ctrl+V. In-place paste is unavailable: {detail}")
    previous = snapshot() if restore_clipboard else None
    set_clipboard(text)
    time.sleep(settle_ms / 1000)  # let the clipboard owner settle before the paste
    _paste_keystroke()
    if restore_clipboard:
        # the target app fetches the data asynchronously after Ctrl+V; swapping
        # the clipboard back too early would paste the *old* content
        time.sleep(restore_delay_ms / 1000)
        try:
            restore(previous)
        except ClipError:
            pass  # the paste itself worked; a lost restore is not worth an error
    return "pasted"
