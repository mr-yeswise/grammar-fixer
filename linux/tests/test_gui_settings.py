#!/usr/bin/env python3
"""GUI integration test — builds the real window, runs a real request against a
local mock endpoint, and edits the real preferences dialog.

    XDG_RUNTIME_DIR=/run/user/1000 WAYLAND_DISPLAY=wayland-1 \
    DBUS_SESSION_BUS_ADDRESS=unix:path=/run/user/1000/bus \
    /usr/bin/python3 tests/test_gui_settings.py

It does not need a visible desktop (a locked screen is fine), but it does need a
session bus and a display, because GTK must actually instantiate the widgets.
Set GF_SCREENSHOTS=<dir> to also save PNGs of the window and the dialog.
"""

from __future__ import annotations

import os
import sys
import tempfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
sys.path.insert(0, str(Path(__file__).resolve().parent))

import gi  # noqa: E402

gi.require_version("Gtk", "4.0")
gi.require_version("Adw", "1")
from gi.repository import GLib, Gtk  # noqa: E402

import grammarfix.config as cfgmod  # noqa: E402
from grammarfix.ui import App, SettingsWindow  # noqa: E402
from test_client import serve  # noqa: E402  (the same mock OpenAI endpoint)

TMP = Path(tempfile.mkdtemp(prefix="grammarfix-gui-"))
cfgmod.CONFIG_DIR = TMP / "grammarfix"
cfgmod.CONFIG_PATH = cfgmod.CONFIG_DIR / "config.toml"
cfgmod.secret_lookup = lambda attrs=None: ""  # never touch the real keyring
SHOTS = os.environ.get("GF_SCREENSHOTS")

results: list[tuple[str, bool, str]] = []


def check(name: str, ok: bool, detail: str = "") -> None:
    results.append((name, ok, detail))


def screenshot(widget: Gtk.Widget, name: str) -> None:
    if not SHOTS:
        return
    width, height = widget.get_width(), widget.get_height()
    if width <= 0 or height <= 0:
        return
    paintable = Gtk.WidgetPaintable.new(widget)
    snap = Gtk.Snapshot()
    paintable.snapshot(snap, width, height)
    node = snap.to_node()
    if node is None:
        return
    texture = widget.get_native().get_renderer().render_texture(node, None)
    Path(SHOTS).mkdir(parents=True, exist_ok=True)
    texture.save_to_png(str(Path(SHOTS) / f"{name}.png"))


def later(ms: int, fn, *args) -> None:
    GLib.timeout_add(ms, lambda: (fn(*args), False)[1])


def step_run(app: App, state: dict) -> None:
    win = app.props.active_window
    check("main window created", win is not None)
    if win is None:
        app.quit()
        return
    state["win"] = win
    check("no key banner for a localhost endpoint", not win.banner.get_revealed())
    win.in_view.get_buffer().set_text("He go home and buyed a apple.")
    check("placeholder hides once text is typed", not win.placeholder.get_visible())
    win._run()
    check("run disables itself while busy", not win.lookup_action("run").get_enabled())
    later(1500, step_run_done, app, state)


def step_run_done(app: App, state: dict) -> None:
    win = state["win"]
    check("result page shown", win.out_stack.get_visible_child_name() == "result",
          win.out_stack.get_visible_child_name())
    check("result text", win.result() == "He go home and buyed a apple.".replace("He go home", "He goes home"),
          win.result())
    check("verdict pill says Corrected", win.verdict_pill.get_text() == "Corrected",
          win.verdict_pill.get_text())
    buf = win.out_view.get_buffer()
    tags = set()
    it = buf.get_start_iter()
    while True:
        tags.update(t.props.name for t in it.get_tags())
        if not it.forward_char():
            break
    check("changes are highlighted (ins + del)", {"ins", "del"} <= tags, str(tags))
    check("copy enabled after a result", win.lookup_action("copy").get_enabled())
    check("Replace hidden while automatic paste is off", not win.btn_replace.get_visible())
    screenshot(win, "window-result")

    # the crash case from the review: a JSON error body with a string "error"
    cfg = cfgmod.Config.load()
    cfg.model = "err-string"
    cfg.save()
    win._run()
    later(1500, step_error_done, app, state)


def step_error_done(app: App, state: dict) -> None:
    win = state["win"]
    check("API error shows the error page", win.out_stack.get_visible_child_name() == "error",
          win.out_stack.get_visible_child_name())
    check("run button usable again after an error", win.lookup_action("run").get_enabled())
    screenshot(win, "window-error")

    win.open_preferences()
    dlg = win._settings_dlg
    check("preferences open as a dialog", dlg is not None and win.get_visible_dialog() is dlg)
    if dlg is None:
        app.quit()
        return
    state["dlg"] = dlg
    later(400, step_settings, app, state)


def step_settings(app: App, state: dict) -> None:
    win, dlg = state["win"], state["dlg"]
    screenshot(win, "preferences")
    dlg.entries["base_url"].set_text("http://example.com/v1")
    check("plain http to a remote host is refused", dlg._save() is False)
    check("…and not persisted", cfgmod.Config.load().base_url == state["base"],
          cfgmod.Config.load().base_url)

    dlg.entries["base_url"].set_text("http://127.0.0.1:18099/v1")
    dlg.entries["model"].set_text("gui-test-model")
    dlg.entries["timeout_s"].set_value(7.5)
    dlg.entries["restore_clipboard"].set_active(False)
    check("restore option inactive while auto paste is off",
          not dlg.entries["restore_clipboard"].get_sensitive())
    dlg.entries["prompt_fix"].get_buffer().set_text("Fix only British spelling.")
    check("valid settings save", dlg._save() is True)
    check("custom fix prompt persisted", cfgmod.Config.load().prompt_fix == "Fix only British spelling.",
          cfgmod.Config.load().prompt_fix)
    check("untouched enhance prompt stored as default ('')", cfgmod.Config.load().prompt_enhance == "")
    from grammarfix.prompts import DEFAULT_INSTRUCTIONS
    dlg.entries["prompt_fix"].get_buffer().set_text(DEFAULT_INSTRUCTIONS["fix"])
    dlg.entries["auto_paste"].set_active(True)
    dlg._save()
    check("reset prompt goes back to the default", cfgmod.Config.load().prompt_fix == "")
    check("auto paste can be enabled", cfgmod.Config.load().auto_paste is True)
    check("Replace shown once auto paste is on", win.btn_replace.get_visible())
    cfg = cfgmod.Config.load()
    check("base_url persisted", cfg.base_url == "http://127.0.0.1:18099/v1", cfg.base_url)
    check("model persisted", cfg.model == "gui-test-model", cfg.model)
    check("timeout persisted", cfg.timeout_s == 7.5, str(cfg.timeout_s))
    check("restore_clipboard persisted", cfg.restore_clipboard is False, str(cfg.restore_clipboard))
    mode = oct(cfgmod.CONFIG_PATH.stat().st_mode & 0o777)
    check("config is 0600", mode == "0o600", mode)
    check("parent refreshed its config", win.cfg.model == "gui-test-model", win.cfg.model)

    # "Test connection" against a dead endpoint reports failure, not a crash
    dlg2 = SettingsWindow(win)
    dlg2.entries["base_url"].set_text("http://127.0.0.1:1/v1")
    dlg2.entries["model"].set_text("nothing")
    dlg2._test(None)
    state["dlg2"] = dlg2
    check("test button disables while probing", dlg2.test_btn.get_sensitive() is False)
    later(2500, finish, app, state)


def finish(app: App, state: dict) -> None:
    state["dlg"].set_visible_page(state["dlg"].prompts_page)
    later(400, finish2, app, state)


def finish2(app: App, state: dict) -> None:
    screenshot(state["win"], "preferences-prompts")
    dlg2: SettingsWindow = state["dlg2"]
    text = dlg2.test_row.get_subtitle()
    check("failed connection is reported", text.startswith("Failed —"), text)
    check("test button re-enabled", dlg2.test_btn.get_sensitive() is True)
    app.quit()


def main() -> int:
    if not (os.environ.get("DBUS_SESSION_BUS_ADDRESS") or os.environ.get("DISPLAY")
            or os.environ.get("WAYLAND_DISPLAY")):
        print("no session bus / display — skipping GUI test")
        return 0

    srv, base = serve()
    cfgmod.Config(base_url=base, model="mock-small", retries=0, timeout_s=5).save()
    # a distinct application id, so a running GrammarFixer window cannot
    # swallow the activation (GApplication is single-instance per id)
    app = App(application_id="io.github.mr_yeswise.GrammarFixer.Test")
    state: dict = {"base": base}
    later(700, step_run, app, state)  # after do_activate created the window
    app.run(["grammarfix-test"])
    srv.shutdown()

    failed = 0
    for name, ok, detail in results:
        print(f"  [{'PASS' if ok else 'FAIL'}] {name}" + (f"  {detail}" if not ok and detail else ""))
        failed += 0 if ok else 1
    print(f"\n{len(results) - failed}/{len(results)} GUI checks passed")
    return 0 if failed == 0 else 1


if __name__ == "__main__":
    raise SystemExit(main())
