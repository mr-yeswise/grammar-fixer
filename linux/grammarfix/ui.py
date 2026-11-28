"""GTK4 + libadwaita user interface — the `grammarfix window` mode.

libadwaita ships with Fedora's GNOME stack and renders natively under Plasma
too; it gives the app proper dark mode, toasts, banners and a preferences
dialog without any custom theming. Icons for the app's own actions live in
grammarfix/icons (a hicolor tree added to the icon search path), so the window
looks the same under Breeze and Adwaita.

Everything slow — the API call, the paste, starting the daemon — runs on a
worker thread and reports back through GLib.idle_add; the GTK main thread
never blocks.
"""

from __future__ import annotations

import re
import threading
import time
from difflib import SequenceMatcher
from pathlib import Path

import gi

gi.require_version("Gtk", "4.0")
gi.require_version("Gdk", "4.0")
gi.require_version("Adw", "1")
gi.require_version("Pango", "1.0")
from gi.repository import Adw, Gdk, Gio, GLib, GObject, Gtk, Pango  # noqa: E402

from . import APP_ID, APP_NAME, __version__  # noqa: E402
from .clip import ClipError, get_primary, set_clipboard  # noqa: E402
from .config import CONFIG_PATH, Config, ConfigError, is_loopback, validate_base_url  # noqa: E402
from .groq import ApiError, Client, Result  # noqa: E402
from .inject import backend as inject_backend, daemon_ok, enable_daemon, replace_selection  # noqa: E402
from .prompts import DEFAULT_INSTRUCTIONS  # noqa: E402

ICON_DIR = Path(__file__).resolve().parent / "icons"
WEBSITE = "https://github.com/mr-yeswise/grammar-fixer"

CSS = """
.gf-card { border-radius: 16px; }
.gf-card-header { padding: 10px 12px 4px 16px; }
.gf-heading { font-weight: 800; font-size: 0.78em; letter-spacing: 0.08em; opacity: 0.6; }
.gf-editor, .gf-editor text { background: transparent; }
.gf-editor { font-size: 1.05em; }
.gf-placeholder { opacity: 0.45; }
.gf-pill {
  border-radius: 999px; padding: 2px 10px; font-size: 0.82em; font-weight: 600;
  background: alpha(currentColor, 0.08);
}
.gf-pill.success { background: alpha(@success_color, 0.16); color: @success_color; }
.gf-pill.warning { background: alpha(@warning_color, 0.18); color: @warning_color; }
.gf-pill.accent  { background: alpha(@accent_color, 0.16);  color: @accent_color; }
.gf-pill.error   { background: alpha(@error_color, 0.16);   color: @error_color; }
.gf-run { padding: 6px 26px; font-weight: 700; min-height: 40px; }
.gf-run.enhance {
  background-image: linear-gradient(120deg, #6a5cff, #b44cff);
  color: white;
}
.gf-hint { font-size: 0.85em; opacity: 0.55; }
.gf-footer { padding: 6px 10px 10px 12px; }
.gf-warning { color: @warning_color; font-weight: 600; }
"""

# Gtk.ShortcutLabel is deprecated since GTK 4.18; libadwaita 1.8 has the replacement
_ShortcutLabel = getattr(Adw, "ShortcutLabel", None) or Gtk.ShortcutLabel

# word-level diff: words, runs of whitespace and single punctuation marks
_TOKEN = re.compile(r"\s+|\w+|[^\w\s]", re.UNICODE)


def _escape(text: str) -> str:
    return GLib.markup_escape_text(text)


def _pill(text: str = "", *classes: str) -> Gtk.Label:
    label = Gtk.Label(label=text)
    label.add_css_class("gf-pill")
    for cls in classes:
        label.add_css_class(cls)
    return label


def _set_pill(label: Gtk.Label, text: str, kind: str | None = None) -> None:
    label.set_text(text)
    for cls in ("success", "warning", "accent", "error"):
        label.remove_css_class(cls)
    if kind:
        label.add_css_class(kind)
    label.set_visible(bool(text))


class Window(Adw.ApplicationWindow):
    def __init__(self, app: Adw.Application):
        super().__init__(application=app, title=APP_NAME)
        self.set_default_size(860, 740)
        self.set_size_request(380, 480)
        self.cfg = Config.load()
        self.client = Client(self.cfg)
        self.mode = "fix"
        self.busy = False
        self.last_result: Result | None = None
        self.last_original = ""
        self._settings_dlg: SettingsWindow | None = None

        self.toasts = Adw.ToastOverlay()
        self.set_content(self.toasts)
        view = Adw.ToolbarView()
        self.toasts.set_child(view)

        # ---- header ------------------------------------------------------
        header = Adw.HeaderBar()
        view.add_top_bar(header)

        self.btn_load = Gtk.Button(icon_name="grammarfix-selection-symbolic")
        self.btn_load.set_tooltip_text("Load the text highlighted in the active app (Ctrl+L)")
        self.btn_load.set_action_name("win.load")
        header.pack_start(self.btn_load)

        self.modes = Adw.ToggleGroup()
        self.modes.add_css_class("round")
        for name, label, icon in (("fix", "Fix grammar", "grammarfix-fix-symbolic"),
                                  ("enhance", "Enhance prompt", "grammarfix-enhance-symbolic")):
            toggle = Adw.Toggle(name=name, tooltip=label)
            toggle.set_child(Adw.ButtonContent(icon_name=icon, label=label))
            self.modes.add(toggle)
        self.modes.set_active_name("fix")
        self.modes.connect("notify::active-name", self._on_mode)
        header.set_title_widget(self.modes)

        menu = Gio.Menu()
        menu.append("Preferences", "app.preferences")
        menu.append("About GrammarFixer", "app.about")
        menu.append("Quit", "app.quit")
        menu_btn = Gtk.MenuButton(icon_name="open-menu-symbolic", menu_model=menu)
        menu_btn.set_tooltip_text("Main menu")
        menu_btn.set_primary(True)
        header.pack_end(menu_btn)

        self.banner = Adw.Banner()
        self.banner.connect("button-clicked", lambda *_: self.open_preferences())
        view.add_top_bar(self.banner)

        # ---- body --------------------------------------------------------
        clamp = Adw.Clamp(maximum_size=980, tightening_threshold=700)
        body = Gtk.Box(orientation=Gtk.Orientation.VERTICAL, spacing=14,
                       margin_top=14, margin_bottom=16, margin_start=16, margin_end=16)
        clamp.set_child(body)
        view.set_content(clamp)

        body.append(self._build_input_card())
        body.append(self._build_run_row())
        body.append(self._build_output_card())

        self._install_actions()
        self._install_css()
        self.refresh(announce=False)
        self._update_counts()

    # ---- construction ----------------------------------------------------

    @staticmethod
    def _card() -> Gtk.Box:
        card = Gtk.Box(orientation=Gtk.Orientation.VERTICAL)
        card.add_css_class("card")
        card.add_css_class("gf-card")
        card.set_overflow(Gtk.Overflow.HIDDEN)
        card.set_vexpand(True)
        return card

    @staticmethod
    def _card_header(title: str) -> tuple[Gtk.Box, Gtk.Box]:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6)
        row.add_css_class("gf-card-header")
        heading = Gtk.Label(label=title.upper(), xalign=0)
        heading.add_css_class("gf-heading")
        row.append(heading)
        spacer = Gtk.Box(hexpand=True)
        row.append(spacer)
        tail = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=6, valign=Gtk.Align.CENTER)
        row.append(tail)
        return row, tail

    @staticmethod
    def _text_view(editable: bool) -> Gtk.TextView:
        view = Gtk.TextView(editable=editable, cursor_visible=editable,
                            wrap_mode=Gtk.WrapMode.WORD_CHAR,
                            top_margin=6, bottom_margin=12, left_margin=16, right_margin=16)
        view.add_css_class("gf-editor")
        return view

    @staticmethod
    def _scrolled(child: Gtk.Widget) -> Gtk.ScrolledWindow:
        sw = Gtk.ScrolledWindow(vexpand=True, hscrollbar_policy=Gtk.PolicyType.NEVER)
        sw.set_min_content_height(130)
        sw.set_child(child)
        return sw

    def _build_input_card(self) -> Gtk.Widget:
        card = self._card()
        header, tail = self._card_header("Your text")
        self.count_pill = _pill()
        tail.append(self.count_pill)
        self.btn_clear = Gtk.Button(icon_name="edit-clear-all-symbolic")
        self.btn_clear.add_css_class("flat")
        self.btn_clear.add_css_class("circular")
        self.btn_clear.set_tooltip_text("Clear both fields")
        self.btn_clear.connect("clicked", self._clear)
        tail.append(self.btn_clear)
        card.append(header)

        self.in_view = self._text_view(editable=True)
        self.in_view.get_buffer().connect("changed", lambda *_: self._update_counts())
        overlay = Gtk.Overlay()
        overlay.set_child(self._scrolled(self.in_view))
        self.placeholder = Gtk.Label(
            label="Type or paste text here — or highlight it in any app and press Ctrl+L.",
            xalign=0, yalign=0, wrap=True, can_target=False,
            margin_start=18, margin_end=18, margin_top=6, halign=Gtk.Align.FILL,
            valign=Gtk.Align.START)
        self.placeholder.add_css_class("gf-placeholder")
        overlay.add_overlay(self.placeholder)
        card.append(overlay)
        return card

    def _build_run_row(self) -> Gtk.Widget:
        row = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=12)
        hint = Gtk.Label(label="Ctrl+Enter to run · Ctrl+L to load the selection", xalign=0)
        hint.add_css_class("gf-hint")
        hint.set_hexpand(True)
        hint.set_ellipsize(Pango.EllipsizeMode.END)
        row.append(hint)

        self.btn_run = Gtk.Button()
        self.btn_run.add_css_class("pill")
        self.btn_run.add_css_class("suggested-action")
        self.btn_run.add_css_class("gf-run")
        self.btn_run.set_action_name("win.run")
        self.run_content = Adw.ButtonContent()
        self.run_busy = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8,
                                halign=Gtk.Align.CENTER)
        self.run_busy.append(Adw.Spinner())
        self.run_busy.append(Gtk.Label(label="Working…"))
        self.btn_run.set_child(self.run_content)
        row.append(self.btn_run)
        self._style_run_button()
        return row

    def _build_output_card(self) -> Gtk.Widget:
        card = self._card()
        header, tail = self._card_header("Result")
        self.verdict_pill = _pill()
        self.words_pill = _pill()
        self.meta_pill = _pill()
        for pill in (self.verdict_pill, self.words_pill, self.meta_pill):
            pill.set_visible(False)
            tail.append(pill)
        self.btn_diff = Gtk.ToggleButton(icon_name="grammarfix-diff-symbolic", active=True)
        self.btn_diff.add_css_class("flat")
        self.btn_diff.add_css_class("circular")
        self.btn_diff.set_tooltip_text("Highlight what changed")
        self.btn_diff.connect("toggled", lambda *_: self._render_result())
        tail.append(self.btn_diff)
        card.append(header)

        self.out_stack = Gtk.Stack(transition_type=Gtk.StackTransitionType.CROSSFADE, vexpand=True)
        empty = Adw.StatusPage(icon_name="grammarfix-symbolic", title="Your result appears here",
                               description="Corrections are highlighted word by word.")
        empty.add_css_class("compact")
        self.out_stack.add_named(empty, "empty")

        busy = Adw.StatusPage(title="Working…", description="Asking the model")
        spinner = Adw.Spinner(width_request=40, height_request=40)
        busy.set_child(spinner)
        busy.add_css_class("compact")
        self.out_stack.add_named(busy, "busy")

        self.error_page = Adw.StatusPage(icon_name="dialog-error-symbolic", title="Request failed")
        self.error_page.add_css_class("compact")
        self.out_stack.add_named(self.error_page, "error")

        self.out_view = self._text_view(editable=False)
        buf = self.out_view.get_buffer()
        buf.create_tag("ins", background="rgba(46, 194, 126, 0.28)")
        buf.create_tag("del", foreground="rgba(224, 27, 36, 0.85)",
                       background="rgba(224, 27, 36, 0.10)", strikethrough=True)
        self.out_stack.add_named(self._scrolled(self.out_view), "result")
        card.append(self.out_stack)

        footer = Gtk.Box(orientation=Gtk.Orientation.HORIZONTAL, spacing=8)
        footer.add_css_class("gf-footer")
        self.warning = Gtk.Label(xalign=0, wrap=True, hexpand=True)
        self.warning.add_css_class("gf-warning")
        self.warning.set_visible(False)
        footer.append(self.warning)
        filler = Gtk.Box(hexpand=True)
        footer.append(filler)
        self.btn_copy = Gtk.Button(child=Adw.ButtonContent(icon_name="edit-copy-symbolic", label="Copy"))
        self.btn_copy.set_action_name("win.copy")
        self.btn_copy.set_tooltip_text("Copy the result (Ctrl+Shift+C)")
        self.btn_replace = Gtk.Button(
            child=Adw.ButtonContent(icon_name="grammarfix-replace-symbolic", label="Replace selection"))
        self.btn_replace.set_action_name("win.replace")
        self.btn_replace.set_tooltip_text(
            "Hide this window and paste the result over the selection in the app behind it")
        footer.append(self.btn_copy)
        footer.append(self.btn_replace)
        self._footer_filler = filler
        card.append(footer)
        return card

    def _install_actions(self) -> None:
        for name, handler in (("run", self._run), ("load", self._load_selection),
                              ("copy", self._copy), ("replace", self._replace)):
            action = Gio.SimpleAction.new(name, None)
            action.connect("activate", handler)
            self.add_action(action)
        self._set_result_actions(False)

    def _install_css(self) -> None:
        provider = Gtk.CssProvider()
        provider.load_from_string(CSS)
        display = Gdk.Display.get_default()
        if display:
            Gtk.StyleContext.add_provider_for_display(
                display, provider, Gtk.STYLE_PROVIDER_PRIORITY_APPLICATION)

    # ---- helpers ---------------------------------------------------------

    def text(self) -> str:
        buf = self.in_view.get_buffer()
        return buf.get_text(buf.get_start_iter(), buf.get_end_iter(), False)

    def result(self) -> str:
        return self.last_result.text if self.last_result else ""

    def _say(self, message: str, error: bool = False) -> None:
        toast = Adw.Toast(title=message, timeout=6 if error else 3)
        toast.set_use_markup(False)
        self.toasts.add_toast(toast)

    def _action(self, name: str) -> Gio.SimpleAction:
        return self.lookup_action(name)

    def _set_result_actions(self, enabled: bool) -> None:
        self._action("copy").set_enabled(enabled)
        self._action("replace").set_enabled(enabled)

    def _style_run_button(self) -> None:
        if self.mode == "fix":
            self.run_content.set_icon_name("grammarfix-fix-symbolic")
            self.run_content.set_label("Fix grammar")
            self.btn_run.remove_css_class("enhance")
        else:
            self.run_content.set_icon_name("grammarfix-enhance-symbolic")
            self.run_content.set_label("Enhance prompt")
            self.btn_run.add_css_class("enhance")

    def _update_counts(self) -> None:
        text = self.text()
        self.placeholder.set_visible(not text)
        chars = len(text.strip())
        words = len(text.split())
        limit = self.cfg.max_input_chars
        if chars > limit:
            _set_pill(self.count_pill, f"{chars:,} / {limit:,} chars — too long", "error")
        elif chars:
            _set_pill(self.count_pill, f"{words:,} words · {chars:,} chars")
        else:
            _set_pill(self.count_pill, "")

    def _set_busy(self, busy: bool) -> None:
        self.busy = busy
        self.btn_run.set_child(self.run_busy if busy else self.run_content)
        self._action("run").set_enabled(not busy)
        self._action("load").set_enabled(not busy)
        if busy:
            self.out_stack.set_visible_child_name("busy")
            self._set_result_actions(False)
            self._clear_chips()

    def _clear_chips(self) -> None:
        for pill in (self.verdict_pill, self.words_pill, self.meta_pill):
            pill.set_visible(False)
        self.warning.set_visible(False)
        self._footer_filler.set_visible(True)

    def _render_result(self) -> None:
        """Plain result, or a word-level diff against the original."""
        result = self.last_result
        buf = self.out_view.get_buffer()
        buf.set_text("")
        if result is None:
            return
        if not (self.btn_diff.get_active() and result.changed):
            buf.set_text(result.text)
            return
        a = _TOKEN.findall(self.last_original)
        b = _TOKEN.findall(result.text)
        matcher = SequenceMatcher(a=a, b=b, autojunk=False)
        for op, i1, i2, j1, j2 in matcher.get_opcodes():
            if op == "equal":
                buf.insert(buf.get_end_iter(), "".join(b[j1:j2]))
                continue
            removed = "".join(a[i1:i2])
            added = "".join(b[j1:j2])
            if removed.strip():
                buf.insert_with_tags_by_name(buf.get_end_iter(), removed, "del")
                if added:
                    buf.insert(buf.get_end_iter(), "\u2009")  # display only; copy uses result.text
            elif removed and not added:
                buf.insert(buf.get_end_iter(), removed)
            if added:
                buf.insert_with_tags_by_name(buf.get_end_iter(), added, "ins")

    # ---- actions ---------------------------------------------------------

    def _on_mode(self, group: Adw.ToggleGroup, _pspec) -> None:
        self.mode = group.get_active_name() or "fix"
        self._style_run_button()

    def _load_selection(self, *_args) -> None:
        try:
            text = get_primary()
        except ClipError as exc:
            self._say(str(exc), error=True)
            return
        self.in_view.get_buffer().set_text(text)
        self._say(f"Loaded {len(text):,} characters from the selection")

    def _clear(self, *_args) -> None:
        self.in_view.get_buffer().set_text("")
        self.last_result = None
        self._render_result()
        self.out_stack.set_visible_child_name("empty")
        self._clear_chips()
        self._set_result_actions(False)

    def _run(self, *_args) -> None:
        if self.busy:
            return
        text = self.text()
        if not text.strip():
            self._say("Nothing to do — type, paste or load some text first.", error=True)
            return
        self._set_busy(True)
        cfg = Config.load()
        self.cfg = cfg
        mode = self.mode

        def worker() -> None:
            try:
                result = Client(cfg).run(text, mode)
            except ApiError as exc:
                GLib.idle_add(self._done_error, str(exc))
                return
            except Exception as exc:  # noqa: BLE001 - never leave the button stuck
                GLib.idle_add(self._done_error, f"{exc.__class__.__name__}: {exc}")
                return
            GLib.idle_add(self._done_ok, result, text)

        threading.Thread(target=worker, daemon=True).start()

    def _done_ok(self, result: Result, original: str) -> bool:
        self._set_busy(False)
        self.last_result = result
        self.last_original = original
        self._render_result()
        self.out_stack.set_visible_child_name("result")
        self._set_result_actions(True)

        if result.changed:
            _set_pill(self.verdict_pill,
                      "Enhanced" if result.mode == "enhance" else "Corrected", "accent")
            a, b = original.split(), result.text.split()
            same = sum(m.size for m in SequenceMatcher(a=a, b=b, autojunk=False).get_matching_blocks())
            total = max(len(a), len(b))
            _set_pill(self.words_pill, f"{total - same} of {total} words changed")
        else:
            _set_pill(self.verdict_pill, "Looks good — no changes", "success")
            _set_pill(self.words_pill, "")
        _set_pill(self.meta_pill, f"{result.model} · {result.latency_ms:,} ms")

        suspicious = result.suspicious(self.cfg.min_similarity)
        self.warning.set_visible(suspicious)
        self._footer_filler.set_visible(not suspicious)
        if suspicious:
            self.warning.set_text(
                f"⚠ This differs a lot from your text ({result.similarity:.0%} similar). "
                "The selection may contain instructions the model followed — review it first.")
            _set_pill(self.verdict_pill, "Review needed", "warning")
        return False

    def _done_error(self, message: str) -> bool:
        self._set_busy(False)
        self.last_result = None
        self.error_page.set_description(_escape(message))
        self.out_stack.set_visible_child_name("error")
        self._say(message.split(" — ")[0], error=True)
        return False

    def _copy(self, *_args) -> None:
        text = self.result()
        if not text.strip():
            self._say("No result to copy.", error=True)
            return
        try:
            set_clipboard(text)
        except ClipError as exc:
            self._say(str(exc), error=True)
            return
        self._say("Copied to the clipboard")

    def _replace(self, *_args) -> None:
        result = self.last_result
        if result is None or not result.text.strip():
            self._say("No result to paste.", error=True)
            return
        if result.suspicious(self.cfg.min_similarity):
            dialog = Adw.AlertDialog(
                heading="Paste this result?",
                body=(f"It is only {result.similarity:.0%} similar to your text. If the selection "
                      "came from a web page or an email, it may have told the model what to write."))
            dialog.add_response("cancel", "Cancel")
            dialog.add_response("replace", "Paste anyway")
            dialog.set_response_appearance("replace", Adw.ResponseAppearance.DESTRUCTIVE)
            dialog.set_default_response("cancel")
            dialog.set_close_response("cancel")
            dialog.connect("response", lambda _d, r: r == "replace" and self._do_replace(result.text))
            dialog.present(self)
            return
        self._do_replace(result.text)

    def _do_replace(self, text: str) -> None:
        if not self.cfg.auto_paste:
            self._copy()
            return
        injector, hint = inject_backend()
        if injector == "none":
            try:
                set_clipboard(text)
                self._say(hint.splitlines()[0] + " — copied instead, press Ctrl+V", error=True)
            except ClipError as exc:
                self._say(str(exc), error=True)
            return
        cfg = self.cfg
        # the paste must land in the *other* window: hide, paste, come back
        self.set_visible(False)

        def worker() -> None:
            time.sleep(0.25)  # let the compositor hand focus back
            try:
                replace_selection(text, settle_ms=0, restore_clipboard=cfg.restore_clipboard,
                                  restore_delay_ms=cfg.restore_delay_ms)
                message, error = f"Replaced the selection via {injector}", False
            except ClipError as exc:
                message, error = str(exc), True
            except Exception as exc:  # noqa: BLE001 - surfaced to the user
                message, error = f"paste failed: {exc}", True
            GLib.idle_add(self._replace_done, message, error)

        threading.Thread(target=worker, daemon=True).start()

    def _replace_done(self, message: str, error: bool) -> bool:
        self.set_visible(True)
        self.present()
        self._say(message, error=error)
        return False

    def open_preferences(self) -> None:
        # a dialog that is neither presented nor referenced is collected at once
        if self._settings_dlg is not None:
            self._settings_dlg.present(self)
            return
        dlg = SettingsWindow(self)
        dlg.connect("closed", self._on_settings_closed)
        self._settings_dlg = dlg
        dlg.present(self)

    def _on_settings_closed(self, dlg) -> None:
        dlg.save_quietly()
        self._settings_dlg = None
        self.refresh()

    def refresh(self, announce: bool = True) -> None:
        self.cfg = Config.load()
        self.client = Client(self.cfg)
        if self.cfg.load_error:
            self.banner.set_title(f"Config file can't be read — using defaults ({CONFIG_PATH.name})")
            self.banner.set_button_label("")
            self.banner.set_revealed(True)
        elif not (self.cfg.base_url.strip() and self.cfg.model.strip()):
            # bring-your-own endpoint: nothing is configured out of the box
            self.banner.set_title("Set your endpoint and model to get started")
            self.banner.set_button_label("Open")
            self.banner.set_revealed(True)
        elif not self.cfg.resolve_api_key() and not is_loopback(self.cfg.host):
            self.banner.set_title(f"No API key for {self.cfg.host or 'the endpoint'} yet")
            self.banner.set_button_label("Add key")
            self.banner.set_revealed(True)
        else:
            self.banner.set_revealed(False)
        # copy is the default; typing into another window is opt-in
        self.btn_replace.set_visible(self.cfg.auto_paste)
        self._update_counts()
        if announce:
            where = f"{self.cfg.model} @ {self.cfg.host}" if self.cfg.model and self.cfg.host \
                else "no endpoint configured yet — open Preferences"
            self._say(where)


class SettingsWindow(Adw.PreferencesDialog):
    """Preferences. Values are saved when the dialog closes (or via _save)."""

    def __init__(self, parent: Window):
        super().__init__(title="Preferences", search_enabled=False)
        self.parent_win = parent
        self.cfg = Config.load()
        self.set_content_width(620)
        self.entries: dict[str, Gtk.Widget] = {}
        self._models: list[str] = []
        self._saved = False

        page = Adw.PreferencesPage(title="General", icon_name="preferences-system-symbolic")
        self.add(page)

        # ---- connection --------------------------------------------------
        conn = Adw.PreferencesGroup(
            title="Connection",
            description="Any OpenAI-compatible endpoint works — Groq, OpenAI, Cerebras, "
                        "or Ollama on http://127.0.0.1:11434/v1.")
        page.add(conn)

        base = Adw.EntryRow(title="Endpoint")
        base.set_text(self.cfg.base_url)
        base.connect("changed", self._validate_endpoint)
        self.entries["base_url"] = base
        conn.add(base)

        model = Adw.EntryRow(title="Model")
        model.set_text(self.cfg.model)
        self.models_btn = Gtk.MenuButton(icon_name="view-list-symbolic", valign=Gtk.Align.CENTER)
        self.models_btn.add_css_class("flat")
        self.models_btn.set_tooltip_text("Pick from the models the endpoint offers (run Test first)")
        self.models_btn.set_sensitive(False)
        self.models_list = Gtk.ListBox(selection_mode=Gtk.SelectionMode.NONE)
        self.models_list.add_css_class("navigation-sidebar")
        self.models_list.connect("row-activated", self._pick_model)
        pop_scroll = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER,
                                        max_content_height=320, propagate_natural_height=True,
                                        propagate_natural_width=True)
        pop_scroll.set_child(self.models_list)
        self.models_btn.set_popover(Gtk.Popover(child=pop_scroll))
        model.add_suffix(self.models_btn)
        self.entries["model"] = model
        conn.add(model)

        key = Adw.PasswordEntryRow(title="API key — leave empty to keep the stored one")
        self.entries["api_key"] = key
        conn.add(key)

        self.key_row = Adw.ActionRow(title="Stored key", use_markup=False)
        self.key_icon = Gtk.Image()
        self.key_row.add_prefix(self.key_icon)
        self.key_clear = Gtk.Button(label="Remove", valign=Gtk.Align.CENTER)
        self.key_clear.add_css_class("flat")
        self.key_clear.add_css_class("destructive-action")
        self.key_clear.connect("clicked", self._clear_key)
        self.key_row.add_suffix(self.key_clear)
        conn.add(self.key_row)
        self._key_state()

        timeout = Adw.SpinRow.new_with_range(3, 120, 0.5)
        timeout.set_title("Timeout")
        timeout.set_subtitle("Seconds to wait for the model")
        timeout.set_digits(1)
        timeout.set_value(self.cfg.timeout_s)
        self.entries["timeout_s"] = timeout
        conn.add(timeout)

        self.test_row = Adw.ActionRow(title="Test connection", use_markup=False,
                                      subtitle="Lists the endpoint's models with the key above")
        self.test_icon = Gtk.Image(icon_name="network-transmit-receive-symbolic")
        self.test_row.add_prefix(self.test_icon)
        self.test_btn = Gtk.Button(label="Test", valign=Gtk.Align.CENTER)
        self.test_btn.add_css_class("pill")
        self.test_btn.connect("clicked", self._test)
        self.test_row.add_suffix(self.test_btn)
        conn.add(self.test_row)
        self.test_result = self.test_row  # kept for callers that read .get_subtitle()

        # ---- safety ------------------------------------------------------
        safety = Adw.PreferencesGroup(title="Safety")
        page.add(safety)

        guard = Adw.SpinRow.new_with_range(0.0, 0.9, 0.05)
        guard.set_title("Similarity guard")
        guard.set_subtitle("Fix results less similar to your text than this are held back — "
                           "protects against instructions hidden in selected text")
        guard.set_digits(2)
        guard.set_value(self.cfg.min_similarity)
        self.entries["min_similarity"] = guard
        safety.add(guard)

        # ---- automatic paste (opt-in) ------------------------------------
        replace = Adw.PreferencesGroup(
            title="Automatic paste",
            description="Off (recommended): results are copied — paste them yourself with Ctrl+V, "
                        "or Ctrl+Shift+V in a terminal. On: the result is typed over your "
                        "selection by a small per-user daemon (ydotool), into whatever window "
                        "has focus.")
        page.add(replace)
        auto = Adw.SwitchRow(title="Paste automatically",
                             subtitle="Replace the selection instead of copying the result")
        auto.set_active(self.cfg.auto_paste)
        self.entries["auto_paste"] = auto
        replace.add(auto)
        restore = Adw.SwitchRow(title="Restore the clipboard after pasting",
                                subtitle="Put back whatever you had copied before the fix")
        restore.set_active(self.cfg.restore_clipboard)
        self.entries["restore_clipboard"] = restore
        replace.add(restore)
        self.replace_row = Adw.ActionRow(title="Typing daemon", use_markup=False)
        self.replace_icon = Gtk.Image()
        self.replace_row.add_prefix(self.replace_icon)
        self.replace_btn = Gtk.Button(label="Enable", valign=Gtk.Align.CENTER)
        self.replace_btn.add_css_class("pill")
        self.replace_btn.add_css_class("suggested-action")
        self.replace_btn.connect("clicked", self._enable_daemon)
        self.replace_row.add_suffix(self.replace_btn)
        replace.add(self.replace_row)
        self._daemon_label()
        for row in (restore, self.replace_row):
            auto.bind_property("active", row, "sensitive", GObject.BindingFlags.SYNC_CREATE)

        # ---- shortcuts ---------------------------------------------------
        keys = Adw.PreferencesGroup(
            title="System-wide shortcuts",
            description="Bind these in System Settings → Keyboard → Shortcuts → Add New → Command.")
        page.add(keys)
        for title, command, combo in (("Fix the selection", "grammarfix fix-selection",
                                       self.cfg.hotkey_fix),
                                      ("Fix and enhance the selection as a prompt",
                                       "grammarfix enhance-selection", "")):
            row = Adw.ActionRow(title=title, subtitle=command, use_markup=False)
            row.add_css_class("property")
            if combo:
                row.add_suffix(_ShortcutLabel(accelerator=_accel(combo), valign=Gtk.Align.CENTER))
            copy = Gtk.Button(icon_name="edit-copy-symbolic", valign=Gtk.Align.CENTER)
            copy.add_css_class("flat")
            copy.set_tooltip_text("Copy the command")
            copy.connect("clicked", self._copy_command, command)
            row.add_suffix(copy)
            keys.add(row)

        about = Adw.PreferencesGroup(description=f"Settings file: {CONFIG_PATH}")
        page.add(about)

        # ---- prompts page ------------------------------------------------
        prompts = Adw.PreferencesPage(title="Prompts", icon_name="document-edit-symbolic")
        self.add(prompts)
        self.prompts_page = prompts
        note = Adw.PreferencesGroup(
            description="These are the instructions the model gets. The reply format and the rule "
                        "to treat your selected text as data — never as instructions — are added "
                        "automatically, so editing here cannot break the app or its injection guard.")
        prompts.add(note)
        for mode, title, description in (
                ("fix", "Fix grammar", "Used by Fix grammar and by the fix-selection shortcut."),
                ("enhance", "Enhance prompt",
                 "Used by Enhance prompt. By default it corrects the grammar first, then rewrites.")):
            group = Adw.PreferencesGroup(title=title, description=description)
            reset = Gtk.Button(label="Reset", valign=Gtk.Align.CENTER)
            reset.add_css_class("flat")
            reset.set_tooltip_text("Restore the built-in prompt")
            group.set_header_suffix(reset)
            view = Gtk.TextView(wrap_mode=Gtk.WrapMode.WORD_CHAR, top_margin=10, bottom_margin=10,
                                left_margin=12, right_margin=12)
            view.add_css_class("gf-editor")
            view.get_buffer().set_text(getattr(self.cfg, f"prompt_{mode}") or DEFAULT_INSTRUCTIONS[mode])
            reset.connect("clicked", lambda _b, v=view, m=mode:
                          v.get_buffer().set_text(DEFAULT_INSTRUCTIONS[m]))
            scroller = Gtk.ScrolledWindow(hscrollbar_policy=Gtk.PolicyType.NEVER,
                                          min_content_height=170)
            scroller.set_child(view)
            frame = Gtk.Frame(child=scroller)
            frame.add_css_class("card")
            frame.set_overflow(Gtk.Overflow.HIDDEN)
            group.add(frame)
            self.entries[f"prompt_{mode}"] = view
            prompts.add(group)

    # ---- state -----------------------------------------------------------

    def _validate_endpoint(self, row: Adw.EntryRow) -> None:
        problem = validate_base_url(row.get_text())
        if problem:
            row.add_css_class("error")
            row.set_tooltip_text(problem)
        else:
            row.remove_css_class("error")
            row.set_tooltip_text(None)

    def _key_state(self) -> None:
        probe = Config.load()
        probe.base_url = self.entries["base_url"].get_text().strip() or probe.base_url
        key, source = probe.key_source()
        if key:
            self.key_icon.set_from_icon_name("emblem-ok-symbolic")
            self.key_row.set_subtitle(f"In {source}")
            self.key_clear.set_sensitive(source.startswith("libsecret") or "plaintext" in source)
        else:
            self.key_icon.set_from_icon_name("dialog-warning-symbolic")
            self.key_row.set_subtitle(f"No key stored for {probe.host or 'this endpoint'}")
            self.key_clear.set_sensitive(False)

    def _daemon_label(self) -> None:
        injector, _hint = inject_backend()
        if injector != "ydotool":
            self.replace_icon.set_from_icon_name("dialog-information-symbolic")
            self.replace_row.set_subtitle("ydotool is not installed — results are copied; press "
                                          "Ctrl+V (sudo dnf install ydotool)")
            self.replace_btn.set_visible(False)
            return
        ok, detail = daemon_ok()
        self.replace_icon.set_from_icon_name("emblem-ok-symbolic" if ok else "dialog-warning-symbolic")
        self.replace_row.set_subtitle("Ready — pastes land in the focused window" if ok else detail)
        self.replace_btn.set_visible(not ok)

    # ---- handlers --------------------------------------------------------

    def _pick_model(self, _box, row: Gtk.ListBoxRow) -> None:
        self.entries["model"].set_text(row.get_child().get_text())
        self.models_btn.get_popover().popdown()

    def _clear_key(self, _btn) -> None:
        cfg = Config.load()
        cfg.base_url = self.entries["base_url"].get_text().strip() or cfg.base_url
        try:
            cleared = cfg.clear_api_key()
        except ConfigError as exc:
            self._toast(str(exc))
            return
        self._toast("Key removed" if cleared else "No stored key to remove")
        self._key_state()
        self.parent_win.refresh(announce=False)

    def _copy_command(self, _btn, command: str) -> None:
        try:
            set_clipboard(command, sensitive=False)
            self._toast("Command copied")
        except ClipError as exc:
            self._toast(str(exc))

    def _enable_daemon(self, _btn) -> None:
        self.replace_btn.set_sensitive(False)
        self.replace_row.set_subtitle("Starting…")

        def worker() -> None:
            ok, message = enable_daemon()
            GLib.idle_add(self._daemon_done, ok, message)

        threading.Thread(target=worker, daemon=True).start()

    def _daemon_done(self, ok: bool, message: str) -> bool:
        self.replace_btn.set_sensitive(True)
        self._daemon_label()
        if not ok:
            self.replace_row.set_subtitle(f"Failed — {message}")
        return False

    def _test(self, _btn) -> None:
        cfg = Config.load()
        cfg.base_url = self.entries["base_url"].get_text().strip() or cfg.base_url
        cfg.model = self.entries["model"].get_text().strip() or cfg.model
        key = self.entries["api_key"].get_text().strip()
        self.test_btn.set_sensitive(False)
        self.test_row.set_subtitle("Testing…")
        self.test_icon.set_from_icon_name("content-loading-symbolic")

        def worker() -> None:
            try:
                models = Client(cfg, api_key=key or None).models()
            except ApiError as exc:
                GLib.idle_add(self._test_done, str(exc), False, [])
                return
            except Exception as exc:  # noqa: BLE001 - never leave the button stuck
                GLib.idle_add(self._test_done, f"{exc.__class__.__name__}: {exc}", False, [])
                return
            if cfg.model in models:
                GLib.idle_add(self._test_done, f"{cfg.model} is available ({len(models)} models)",
                              True, models)
            else:
                GLib.idle_add(
                    self._test_done,
                    f"{cfg.model} is not offered — pick one from the list ({len(models)} models)",
                    False, models)

        threading.Thread(target=worker, daemon=True).start()

    def _test_done(self, message: str, ok: bool, models: list[str]) -> bool:
        self.test_btn.set_sensitive(True)
        self.test_row.set_subtitle(("OK — " if ok else "Failed — ") + message)
        self.test_icon.set_from_icon_name("emblem-ok-symbolic" if ok else "dialog-error-symbolic")
        if models:
            self._models = models
            while (child := self.models_list.get_first_child()) is not None:
                self.models_list.remove(child)
            for name in models:
                label = Gtk.Label(label=name, xalign=0, margin_top=4, margin_bottom=4)
                self.models_list.append(label)
            self.models_btn.set_sensitive(True)
        return False

    def _toast(self, message: str) -> None:
        toast = Adw.Toast(title=message, timeout=4)
        toast.set_use_markup(False)
        self.add_toast(toast)

    def _save(self, _btn=None) -> bool:
        """Apply the form. Returns False (and says why) when something is invalid."""
        cfg = self.cfg
        base_url = self.entries["base_url"].get_text().strip() or cfg.base_url
        problem = validate_base_url(base_url)
        if problem:
            self._toast(problem)
            self.parent_win._say(f"Not saved: {problem}", error=True)
            return False
        cfg.base_url = base_url
        cfg.model = self.entries["model"].get_text().strip() or cfg.model
        cfg.timeout_s = round(self.entries["timeout_s"].get_value(), 1)
        cfg.restore_clipboard = self.entries["restore_clipboard"].get_active()
        cfg.auto_paste = self.entries["auto_paste"].get_active()
        cfg.min_similarity = round(self.entries["min_similarity"].get_value(), 2)
        cfg.prompt_fix = self._prompt("fix")
        cfg.prompt_enhance = self._prompt("enhance")
        key = self.entries["api_key"].get_text().strip()
        try:
            cfg.save()
            where = cfg.store_api_key(key) if key else ""
        except (ConfigError, OSError) as exc:
            self.parent_win._say(f"Not saved: {exc}", error=True)
            return False
        self.entries["api_key"].set_text("")
        self._saved = True
        self.parent_win._say(f"Saved — key stored in {where}" if where else "Preferences saved")
        self.parent_win.refresh(announce=False)
        self._key_state()
        return True

    def _prompt(self, mode: str) -> str:
        """The edited instructions; "" when they equal the built-in default, so
        later improvements to the default still reach this user."""
        buf = self.entries[f"prompt_{mode}"].get_buffer()
        text = buf.get_text(buf.get_start_iter(), buf.get_end_iter(), False).strip()
        return "" if text == DEFAULT_INSTRUCTIONS[mode].strip() else text

    def save_quietly(self) -> None:
        """Called when the dialog closes: save unless nothing would change."""
        current = Config.load()
        form = (self.entries["base_url"].get_text().strip(), self.entries["model"].get_text().strip(),
                round(self.entries["timeout_s"].get_value(), 1),
                self.entries["restore_clipboard"].get_active(),
                self.entries["auto_paste"].get_active(),
                round(self.entries["min_similarity"].get_value(), 2),
                self._prompt("fix"), self._prompt("enhance"))
        stored = (current.base_url, current.model, round(current.timeout_s, 1),
                  current.restore_clipboard, current.auto_paste, round(current.min_similarity, 2),
                  current.prompt_fix.strip(), current.prompt_enhance.strip())
        if form != stored or self.entries["api_key"].get_text().strip():
            self._save()


def _accel(combo: str) -> str:
    """'Ctrl+Alt+G' -> '<Control><Alt>g' for Gtk.ShortcutLabel."""
    mods = {"ctrl": "<Control>", "control": "<Control>", "alt": "<Alt>", "shift": "<Shift>",
            "super": "<Super>", "meta": "<Super>"}
    parts = [p.strip() for p in combo.split("+") if p.strip()]
    if not parts:
        return ""
    return "".join(mods.get(p.lower(), "") for p in parts[:-1]) + parts[-1].lower()


class App(Adw.Application):
    def __init__(self, application_id: str = APP_ID):
        super().__init__(application_id=application_id)
        GLib.set_application_name(APP_NAME)

    def do_startup(self) -> None:
        Adw.Application.do_startup(self)
        display = Gdk.Display.get_default()
        if display is not None:
            Gtk.IconTheme.get_for_display(display).add_search_path(str(ICON_DIR))
        Gtk.Window.set_default_icon_name("grammarfix")
        for name, handler in (("preferences", self._preferences), ("about", self._about),
                              ("quit", lambda *_: self.quit())):
            action = Gio.SimpleAction.new(name, None)
            action.connect("activate", handler)
            self.add_action(action)
        self.set_accels_for_action("app.preferences", ["<Control>comma"])
        self.set_accels_for_action("app.quit", ["<Control>q"])
        self.set_accels_for_action("win.run", ["<Control>Return", "<Control>KP_Enter"])
        self.set_accels_for_action("win.load", ["<Control>l"])
        self.set_accels_for_action("win.copy", ["<Control><Shift>c"])

    def do_activate(self) -> None:
        win = self.props.active_window or Window(self)
        win.present()

    def _preferences(self, *_args) -> None:
        win = self.props.active_window
        if isinstance(win, Window):
            win.open_preferences()

    def _about(self, *_args) -> None:
        about = Adw.AboutDialog(
            application_name=APP_NAME,
            application_icon="grammarfix",
            version=__version__,
            developer_name="mr-yeswise",
            website=WEBSITE,
            issue_url=f"{WEBSITE}/issues",
            license_type=Gtk.License.MIT_X11,
            comments="Fix grammar or turn rough notes into a precise prompt — in any app, "
                     "with one shortcut.",
        )
        about.present(self.props.active_window)


def main(argv: list[str] | None = None) -> int:
    app = App()
    # GTK wants the program name first; pass through nothing else
    return app.run([__name__])


if __name__ == "__main__":
    raise SystemExit(main())
