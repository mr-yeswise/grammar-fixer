"""Command line entry point: `grammarfix [command] [options]`.

Everything the GUI does is reachable here, which is what makes the KDE global
shortcut possible: bind a key to `grammarfix fix-selection` and the system-wide
behaviour of the Windows build comes back without any keyboard hook.
"""

from __future__ import annotations

import argparse
import getpass
import json
import os
import shutil
import sys
import tempfile
from pathlib import Path

from . import __version__
from .clip import ClipError, backend as clip_backend, get_primary, set_clipboard
from .config import CONFIG_PATH, Config, ConfigError, coerce, validate_base_url
from .groq import ApiError, Client
from .inject import (backend as inject_backend, daemon_ok, enable_daemon, replace_selection,
                     uinput_ok)
from .notify import notify, unified_diff


def _read_input(args) -> str:
    if getattr(args, "selection", False):
        return get_primary()
    if getattr(args, "stdin", False) or not sys.stdin.isatty() and not args.text:
        return sys.stdin.read()
    if args.text:
        return " ".join(args.text)
    raise SystemExit("no input: pass text, --selection, or pipe stdin")


def _cfg(args) -> Config:
    cfg = Config.load()
    for warning in getattr(cfg, "warnings", []):
        print(f"grammarfix: config: {warning}", file=sys.stderr)
    if getattr(cfg, "load_error", ""):
        print(f"grammarfix: {cfg.load_error} — using defaults", file=sys.stderr)
    if getattr(args, "model", None):
        cfg.model = args.model
    if getattr(args, "base_url", None):
        cfg.base_url = args.base_url
    if getattr(args, "timeout", None):
        cfg.timeout_s = args.timeout
    return cfg


def _preview(text: str, limit: int = 180) -> str:
    text = " ".join(text.split())
    return text if len(text) < limit else text[: limit - 1] + "…"


def _run_mode(args, mode: str) -> int:
    cfg = _cfg(args)
    try:
        text = _read_input(args)
    except ClipError as exc:
        print(f"grammarfix: {exc}", file=sys.stderr)
        if args.notify:
            notify("GrammarFixer", str(exc), "low", icon="dialog-information")
        return 2
    if not text.strip():
        print("grammarfix: empty input", file=sys.stderr)
        return 2

    client = Client(cfg)
    try:
        result = client.run(text, mode)
    except ApiError as exc:
        print(f"grammarfix: {exc}", file=sys.stderr)
        notify("GrammarFixer failed", str(exc), "critical", icon="dialog-error")
        return 1

    if args.json:
        print(json.dumps({
            "verdict": result.verdict, "changed": result.changed, "model": result.model,
            "latency_ms": result.latency_ms, "similarity": round(result.similarity, 3),
            "text": result.text,
        }, ensure_ascii=False, indent=2))
    elif args.diff:
        print(unified_diff(text, result.text))
    else:
        print(result.text)

    if not args.quiet:
        print(f"--- {result.summary}", file=sys.stderr)

    label = "Enhanced" if mode == "enhance" else "Corrected"
    suspicious = result.suspicious(cfg.min_similarity)
    if suspicious:
        # the selection may have carried instructions the model obeyed
        message = (f"the result differs too much from your text (similarity "
                   f"{result.similarity:.0%}) — not pasted. Review it in `grammarfix window`.")
        print(f"grammarfix: {message}", file=sys.stderr)
        if args.notify:
            notify("GrammarFixer: result held back", message, "normal", icon="dialog-warning")
        return 4

    if not result.changed and args.replace:
        # pasting identical text would only clobber the selection's formatting
        if args.notify:
            notify("Looks good", "No changes needed.", "low")
        return 0

    action = ""
    if args.replace and not cfg.auto_paste:
        # default: never type into the focused window — copy, let the user paste
        args.replace, args.copy = False, True
    if args.replace:
        try:
            action = replace_selection(result.text, restore_clipboard=cfg.restore_clipboard,
                                       restore_delay_ms=cfg.restore_delay_ms)
        except ClipError as exc:
            print(f"grammarfix: {exc}", file=sys.stderr)
            if args.notify:
                notify(f"{label} · copied", str(exc), "normal", icon="edit-paste")
            return 3
    elif args.copy:
        try:
            set_clipboard(result.text)
        except ClipError as exc:
            print(f"grammarfix: {exc}", file=sys.stderr)
            return 3
        action = "copied"

    if args.notify:
        body = _preview(result.text)
        if action == "copied":
            body += "\n\nCopied — press Ctrl+V (Ctrl+Shift+V in a terminal)"
        notify(f"{label} · {result.model}", body)
    return 0


def cmd_fix(args) -> int:
    return _run_mode(args, "fix")


def cmd_enhance(args) -> int:
    return _run_mode(args, "enhance")


def cmd_window(args) -> int:
    try:
        from .ui import main as ui_main
    except (ImportError, ValueError) as exc:
        print(f"grammarfix: the GUI needs PyGObject + GTK4 + libadwaita ({exc}).\n"
              "  sudo dnf install python3-gobject gtk4 libadwaita\n"
              "Everything else works headless: `grammarfix fix --selection`.", file=sys.stderr)
        return 2
    return ui_main(sys.argv[1:])


def _prompt_key() -> str:
    if sys.stdin.isatty():
        return getpass.getpass("API key (input hidden): ").strip()
    return sys.stdin.readline().strip()


def cmd_key(args) -> int:
    cfg = Config.load()
    if args.clear:
        cleared = cfg.clear_api_key()
        print(f"key for {cfg.host} " + ("cleared" if cleared else "was not stored"))
        return 0
    if args.set is not None:
        if args.set:
            print("grammarfix: refusing a key on the command line — it would land in your "
                  "shell history and in `ps`.\n  Run `grammarfix key --set` and paste it at the "
                  "prompt, or pipe it: `wl-paste | grammarfix key --set`", file=sys.stderr)
            return 2
        key = _prompt_key()
        if not key:
            print("grammarfix: no key entered, nothing changed", file=sys.stderr)
            return 2
        where = cfg.store_api_key(key)
        print(f"key stored in {where}")
        return 0
    found, source = cfg.key_source()
    print(f"key: {'present' if found else 'MISSING'} — source: {source}")
    print(f"endpoint: {cfg.base_url or '(not configured)'}  model: {cfg.model or '(not configured)'}")
    return 0 if found else 1


def cmd_models(args) -> int:
    cfg = _cfg(args)
    try:
        for name in Client(cfg).models():
            print(name)
    except ApiError as exc:
        print(f"grammarfix: {exc}", file=sys.stderr)
        return 1
    return 0


def cmd_setup_ydotool(args) -> int:
    ok, message = enable_daemon()
    print(("ok — " if ok else "failed — ") + message)
    return 0 if ok else 1


def cmd_config(args) -> int:
    cfg = Config.load()
    if cfg.load_error:
        print(f"grammarfix: {cfg.load_error}", file=sys.stderr)
    for warning in cfg.warnings:
        print(f"grammarfix: config: {warning}", file=sys.stderr)
    if args.set_kv:
        for pair in args.set_kv:
            if "=" not in pair:
                raise SystemExit(f"expected key=value, got {pair!r}")
            key, _, value = pair.partition("=")
            key = key.strip()
            if key == "api_key":
                raise SystemExit("use `grammarfix key --set` for the API key — it goes to "
                                 "libsecret, not into the config file or your shell history")
            if not hasattr(cfg, key) or key in {"extra", "load_error", "warnings"}:
                raise SystemExit(f"unknown setting {key!r}")
            try:
                setattr(cfg, key, coerce(getattr(cfg, key), value))
            except (TypeError, ValueError) as exc:
                raise SystemExit(f"bad value for {key}: {exc}") from exc
            if key == "base_url":
                problem = validate_base_url(cfg.base_url)
                if problem:
                    raise SystemExit(f"bad value for base_url: {problem}")
        cfg.save()
        print(f"saved {CONFIG_PATH}")
    for key, value in vars(cfg).items():
        if key in {"load_error", "warnings", "extra"}:
            continue
        if key == "api_key" and value:
            value = "***set***"
        print(f"{key:22s} {value}")
    return 0


def cmd_selftest(args) -> int:
    from . import config as cfgmod
    from .groq import parse_verdict_block
    from .prompts import ENHANCE_SYSTEM, FIX_SYSTEM, SPEC_DIR, SPEC_PROBLEMS, SPEC_VERSION

    checks: list[tuple[str, bool, str]] = []

    def add(name: str, ok: bool, detail: str = "") -> None:
        checks.append((name, ok, detail))

    add("python >= 3.11", sys.version_info >= (3, 11), sys.version.split()[0])
    add("clipboard backend", clip_backend() != "none", clip_backend())
    cfg = Config.load()
    injector, hint = inject_backend()
    if not cfg.auto_paste:
        add("automatic paste", True, "off — results are copied (enable in Preferences)")
    elif injector == "ydotool":
        ok, detail = uinput_ok()
        add("automatic paste: /dev/uinput access", ok, detail)
        ready, detail = daemon_ok()
        add("automatic paste: ydotool daemon", ready, detail)
    else:
        add("automatic paste: input injection", injector != "none", injector or hint.splitlines()[0])
    try:
        import gi
        gi.require_version("Gtk", "4.0")
        gi.require_version("Adw", "1")
        from gi.repository import Adw, Gtk  # noqa: F401
        add("GTK4 + libadwaita (GUI)", True, "ok")
    except (ImportError, ValueError) as exc:
        add("GTK4 + libadwaita (GUI)", False, str(exc))
    add("notify-send", shutil.which("notify-send") is not None, "")
    add("secret-tool (libsecret)", shutil.which("secret-tool") is not None, "")

    add("config readable", not cfg.load_error, cfg.load_error or str(CONFIG_PATH))
    # round-trip in a scratch dir: the selftest must never rewrite the user's file
    saved = cfgmod.CONFIG_DIR, cfgmod.CONFIG_PATH
    with tempfile.TemporaryDirectory(prefix="grammarfix-selftest-") as tmp:
        cfgmod.CONFIG_DIR = Path(tmp) / "grammar-fixer"
        cfgmod.CONFIG_PATH = cfgmod.CONFIG_DIR / "config.toml"
        try:
            probe = Config(model="roundtrip-test", restore_clipboard=False)
            probe.save()
            back = Config.load()
            mode = cfgmod.CONFIG_PATH.stat().st_mode & 0o777
            add("config write/read", back.model == "roundtrip-test"
                and back.restore_clipboard is False and mode == 0o600, f"mode {mode:o}")
        except (OSError, ConfigError) as exc:
            add("config write/read", False, str(exc))
        finally:
            cfgmod.CONFIG_DIR, cfgmod.CONFIG_PATH = saved

    add("prompt spec", SPEC_DIR is not None and not SPEC_PROBLEMS,
        f"{SPEC_DIR} (spec {SPEC_VERSION})" if SPEC_DIR and not SPEC_PROBLEMS
        else "; ".join(SPEC_PROBLEMS) or "not found")
    if cfg.base_url.strip() and cfg.model.strip():
        add("endpoint URL", not validate_base_url(cfg.base_url),
            validate_base_url(cfg.base_url) or f"{cfg.base_url} · {cfg.model}")
    else:
        add("endpoint URL", False, "not configured — set base_url and model in Preferences")
    add("prompt: fix contract", "two blocks" in FIX_SYSTEM and "CHANGED" in FIX_SYSTEM, "")
    add("prompt: enhance contract", "two blocks" in ENHANCE_SYSTEM and "ENHANCED" in ENHANCE_SYSTEM, "")
    try:
        v, body = parse_verdict_block("CHANGED\nHe go home.")
        add("verdict parse", v == "CHANGED" and body == "He go home.", "")
    except ApiError as exc:
        add("verdict parse", False, str(exc))
    try:
        parse_verdict_block("no verdict here")
        add("verdict parse rejects junk", False, "accepted malformed reply")
    except ApiError:
        add("verdict parse rejects junk", True, "")

    key, source = cfg.key_source()
    add("api key present", bool(key), source if key else "missing — set with `grammarfix key --set`")
    if key:
        try:
            models = Client(cfg).models()
            add("endpoint reachable", True, f"{len(models)} models")
            add("configured model listed", cfg.model in models,
                cfg.model if cfg.model in models else f"{cfg.model} not in list")
        except ApiError as exc:
            add("endpoint reachable", False, str(exc))

    width = max(len(name) for name, _, _ in checks)
    failed = 0
    for name, ok, detail in checks:
        mark = "PASS" if ok else "FAIL"
        if not ok:
            failed += 1
        print(f"  [{mark}] {name:<{width}}  {detail}")
    print(f"\n{len(checks) - failed}/{len(checks)} checks passed")
    return 0 if failed == 0 else 1


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(prog="grammarfix", description=__doc__,
                                formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("--version", action="version", version=f"grammarfix {__version__}")
    sub = p.add_subparsers(dest="command")

    def common(sp):
        sp.add_argument("text", nargs="*", help="text to process (default: stdin)")
        sp.add_argument("--selection", action="store_true", help="use the primary selection")
        sp.add_argument("--stdin", action="store_true", help="read stdin explicitly")
        sp.add_argument("--copy", action="store_true", help="copy the result")
        sp.add_argument("--replace", action="store_true",
                        help="paste over the selection (only with auto_paste = true; else copies)")
        sp.add_argument("--diff", action="store_true", help="print a unified diff instead of the text")
        sp.add_argument("--json", action="store_true", help="machine-readable output")
        sp.add_argument("--notify", action="store_true", help="desktop notification with the result")
        sp.add_argument("--quiet", action="store_true", help="no status line on stderr")
        sp.add_argument("--model")
        sp.add_argument("--base-url", dest="base_url")
        sp.add_argument("--timeout", type=float)

    sp = sub.add_parser("fix", help="correct grammar and spelling")
    common(sp)
    sp.set_defaults(func=cmd_fix)

    sp = sub.add_parser("enhance", help="rewrite the text as a better prompt")
    common(sp)
    sp.set_defaults(func=cmd_enhance)

    sp = sub.add_parser("fix-selection", help="fix the highlighted text and copy it (bind this to a shortcut)")
    common(sp)
    sp.set_defaults(func=lambda a: _run_selection(a, "fix"))

    sp = sub.add_parser("enhance-selection", help="fix + enhance the highlighted text and copy it")
    common(sp)
    sp.set_defaults(func=lambda a: _run_selection(a, "enhance"))

    sp = sub.add_parser("window", help="open the GUI")
    sp.set_defaults(func=cmd_window)

    sp = sub.add_parser("key", help="show/store/clear the API key for the configured endpoint")
    sp.add_argument("--set", nargs="?", const="", metavar="KEY",
                    help="store a key, read from a hidden prompt or stdin")
    sp.add_argument("--clear", action="store_true")
    sp.set_defaults(func=cmd_key)

    sp = sub.add_parser("models", help="list models the key can use")
    common(sp)
    sp.set_defaults(func=cmd_models)

    sp = sub.add_parser("config", help="show or change settings")
    sp.add_argument("--set", dest="set_kv", nargs="+", metavar="K=V")
    sp.set_defaults(func=cmd_config)

    sp = sub.add_parser("selftest", help="check the environment end to end")
    sp.set_defaults(func=cmd_selftest)

    sp = sub.add_parser("setup-ydotool", help="enable the per-user input daemon for in-place replace")
    sp.set_defaults(func=cmd_setup_ydotool)

    return p


def _run_selection(args, mode: str) -> int:
    args.selection = True
    args.replace = True
    args.notify = True
    args.diff = False
    return _run_mode(args, mode)


def main(argv: list[str] | None = None) -> int:
    argv = list(sys.argv[1:] if argv is None else argv)
    parser = build_parser()
    args = parser.parse_args(argv)
    if not getattr(args, "command", None):
        # bare invocation: GUI when a display exists, otherwise help
        if os.environ.get("WAYLAND_DISPLAY") or os.environ.get("DISPLAY"):
            return cmd_window(args)
        parser.print_help()
        return 0
    try:
        return args.func(args)
    except ConfigError as exc:
        print(f"grammarfix: {exc}", file=sys.stderr)
        return 2
    except BrokenPipeError:  # `grammarfix fix ... | head`
        return 0


if __name__ == "__main__":
    raise SystemExit(main())
