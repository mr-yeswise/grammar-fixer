"""Desktop notifications (libnotify) and small text helpers."""

from __future__ import annotations

import difflib
import shutil
import subprocess


def available() -> bool:
    return shutil.which("notify-send") is not None


def notify(summary: str, body: str = "", urgency: str = "normal", icon: str = "grammarfix") -> None:
    """Transient, so corrected (possibly private) text does not pile up in the
    notification history. `--` stops a body starting with "-" being read as an option."""
    if not available():
        return
    try:
        subprocess.run(
            ["notify-send", "--app-name", "GrammarFixer", "--urgency", urgency,
             "--icon", icon, "--transient", "--hint", "string:desktop-entry:grammarfix",
             "--", summary, body],
            capture_output=True, timeout=5,
        )
    except (OSError, subprocess.SubprocessError):
        pass


def unified_diff(before: str, after: str) -> str:
    diff = difflib.unified_diff(
        before.splitlines(keepends=True),
        after.splitlines(keepends=True),
        fromfile="original", tofile="result", n=2,
    )
    return "".join(diff) or "(no changes)"


def changed_words(before: str, after: str) -> tuple[int, int]:
    """(changed, total) word counts — a cheap size signal for the status line."""
    a = before.split()
    b = after.split()
    matcher = difflib.SequenceMatcher(a=a, b=b, autojunk=False)
    same = sum(block.size for block in matcher.get_matching_blocks())
    return max(len(a), len(b)) - same, max(len(a), len(b))
