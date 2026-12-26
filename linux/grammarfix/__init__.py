"""GrammarFixer for Linux — fix grammar or enhance prompts, system-wide.

Ported from the Windows WPF app (src/GrammarFixer) for Fedora / KDE Plasma 6
on Wayland. The Windows build relied on UI Automation, WH_KEYBOARD_LL and the
Windows Credential Manager; none of those exist here, so this port uses:

  * primary selection (wl-paste --primary) instead of UIA TextPattern reads
  * wl-copy + ydotool/wtype instead of SendInput for in-place replacement
  * a KDE global shortcut instead of a low-level keyboard hook
  * libsecret (secret-tool) or a 0600 file instead of Credential Manager
"""

__version__ = "2.0.0"
APP_ID = "io.github.mr_yeswise.GrammarFixer"
APP_NAME = "GrammarFixer"
