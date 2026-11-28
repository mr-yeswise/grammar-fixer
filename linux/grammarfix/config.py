"""Configuration + secret resolution for the Linux port.

Windows stored settings in %APPDATA% and the key in Credential Manager.
Here: ~/.config/grammar-fixer/config.toml (0600, directory 0700) and the API
key resolved in this order, first hit wins:

  1. $GRAMMARFIX_API_KEY in the environment (sent to whatever endpoint is set)
  2. $GROQ_API_KEY — only while the endpoint is a groq.com host
  3. libsecret, stored per endpoint host
     (`secret-tool lookup service grammarfix key api@<host>`)
  4. `api_key` in config.toml  (kept for machines without a secret service)

There is no default endpoint and no default model: the app is bring-your-own
(any OpenAI-compatible URL). An unconfigured install raises a "configure base
URL and model" error instead of calling a vendor, and `Client._check()` is the
only place that decides.

Keys are bound to the host they were saved for, so switching the endpoint to
another provider never ships the old provider's key there. The pre-binding
libsecret item (`key api`) is treated as a Groq key, because Groq was the only
endpoint it could have been saved for by default.

The KDE wallet is deliberately not used: on this box it pops a dialog on every
cold start, which is exactly the annoyance this app should not add.
"""

from __future__ import annotations

import ipaddress
import json
import os
import stat
import subprocess
import tomllib
from dataclasses import dataclass, field, asdict
from pathlib import Path
from urllib.parse import urlsplit

CONFIG_DIR = Path(os.environ.get("XDG_CONFIG_HOME", Path.home() / ".config")) / "grammar-fixer"
CONFIG_PATH = CONFIG_DIR / "config.toml"
SECRET_BASE = ("service", "grammarfix", "key")
LEGACY_SECRET_ATTRS = (*SECRET_BASE, "api")  # before keys were bound to a host
# the endpoint 1.0/1.1 defaulted to; only the legacy-key migration uses it now
DEFAULT_HOST = "api.groq.com"

# settings from older versions, ignored without a warning
LEGACY_KEYS = {"paste_after_replace"}

_TRUE = {"1", "true", "yes", "on"}
_FALSE = {"0", "false", "no", "off"}


class ConfigError(RuntimeError):
    """The config file exists but could not be used; never overwrite it silently."""


@dataclass
class Config:
    # any OpenAI-compatible endpoint; empty until the user configures one
    # (no vendor default — see `groq.NOT_CONFIGURED`)
    base_url: str = ""
    model: str = ""
    timeout_s: float = 20.0
    # None: take the temperature the prompt spec (prompts/contract.json) gives the
    # mode; a number here is an explicit override for this user
    temperature_fix: float | None = None
    temperature_enhance: float | None = None
    max_input_chars: int = 12000
    # grammar fixes are word-level; a long tail of cold requests should not hang the UI
    retries: int = 1
    api_key: str = ""  # discouraged fallback, see module docstring
    hotkey_fix: str = "Ctrl+Alt+G"
    hotkey_window: str = "Ctrl+Alt+Shift+G"
    # Off (default): the result is copied and the user pastes it (Ctrl+V, or
    # Ctrl+Shift+V in a terminal). On: it is typed over the selection through
    # the ydotool daemon — convenient, but a keystroke into whatever has focus.
    auto_paste: bool = False
    # system-prompt instructions; "" means the built-in default (prompts.py).
    # The reply contract and the "text is data" rule are always appended.
    prompt_fix: str = ""
    prompt_enhance: str = ""
    # auto_paste only: put the user's previous clipboard back once the paste has landed
    restore_clipboard: bool = True
    restore_delay_ms: int = 600
    # fix mode refuses to paste a result this dissimilar to the input (0..1):
    # real corrections score 0.6+, an injected rewrite ~0.2
    min_similarity: float = 0.45
    extra: dict = field(default_factory=dict)

    # ---- persistence -----------------------------------------------------

    @classmethod
    def load(cls) -> "Config":
        """Read the config file. Never raises; problems are kept on the object.

        `load_error` (file unreadable / not TOML) makes `save()` refuse, so a
        typo in the file is reported instead of being replaced by defaults.
        `warnings` lists individual values that were ignored.
        """
        cfg = cls()
        cfg.load_error = ""
        cfg.warnings = []
        if not CONFIG_PATH.exists():
            return cfg
        try:
            data = tomllib.loads(CONFIG_PATH.read_text(encoding="utf-8"))
        except (OSError, UnicodeDecodeError, tomllib.TOMLDecodeError) as exc:
            cfg.load_error = f"{CONFIG_PATH}: {exc}"
            return cfg
        for key, value in data.items():
            if key.startswith("_") or key in {"extra", "load_error", "warnings"} | LEGACY_KEYS:
                continue
            if not hasattr(cfg, key):
                cfg.warnings.append(f"unknown setting {key!r} ignored")
                continue
            try:
                setattr(cfg, key, coerce(getattr(cfg, key), value))
            except (TypeError, ValueError) as exc:
                cfg.warnings.append(f"{key}: {exc} — using {getattr(cfg, key)!r}")
        return cfg

    def save(self, force: bool = False) -> None:
        if getattr(self, "load_error", "") and not force:
            raise ConfigError(
                f"not saving: the existing config could not be read ({self.load_error}). "
                "Fix or delete the file first."
            )
        CONFIG_DIR.mkdir(parents=True, exist_ok=True, mode=0o700)
        os.chmod(CONFIG_DIR, stat.S_IRWXU)
        lines = ["# GrammarFixer (Linux) — written by grammarfix", ""]
        for key, value in asdict(self).items():
            if key == "extra":
                continue
            if value is None:
                # unset override (temperature): absent means "take the spec's value"
                continue
            if isinstance(value, bool):
                lines.append(f"{key} = {'true' if value else 'false'}")
            elif isinstance(value, (int, float)):
                lines.append(f"{key} = {value}")
            else:
                # a JSON string literal is a valid TOML basic string (escapes newlines too)
                lines.append(f"{key} = {json.dumps(str(value), ensure_ascii=False)}")
        payload = ("\n".join(lines) + "\n").encode("utf-8")
        # created 0600 from the first byte — the file may hold a key
        tmp = CONFIG_PATH.with_name(CONFIG_PATH.name + ".tmp")
        fd = os.open(tmp, os.O_WRONLY | os.O_CREAT | os.O_TRUNC | os.O_NOFOLLOW, 0o600)
        try:
            os.fchmod(fd, 0o600)
            os.write(fd, payload)
            os.fsync(fd)
        finally:
            os.close(fd)
        os.replace(tmp, CONFIG_PATH)
        self.load_error = ""

    # ---- endpoint --------------------------------------------------------

    @property
    def host(self) -> str:
        return endpoint_host(self.base_url)

    # ---- secrets ---------------------------------------------------------

    def key_source(self) -> tuple[str, str]:
        """(key, where it came from) for the configured endpoint; ("", "none") if absent."""
        host = self.host
        value = os.environ.get("GRAMMARFIX_API_KEY", "").strip()
        if value:
            return value, "env $GRAMMARFIX_API_KEY"
        value = os.environ.get("GROQ_API_KEY", "").strip()
        if value and is_groq_host(host):
            return value, "env $GROQ_API_KEY"
        value = secret_lookup(host_attrs(host))
        if value:
            return value, f"libsecret ({host})"
        if host == DEFAULT_HOST:
            value = secret_lookup(LEGACY_SECRET_ATTRS)
            if value:
                return value, f"libsecret ({host}, legacy entry)"
        value = self.api_key.strip()
        if value:
            return value, f"{CONFIG_PATH} (plaintext)"
        return "", "none"

    def resolve_api_key(self) -> str:
        return self.key_source()[0]

    def store_api_key(self, key: str) -> str:
        """Store in libsecret for the current host when available; returns where it landed."""
        key = key.strip()
        if not key:
            return "unchanged"
        host = self.host
        if not host:
            # a key bound to "unknown" would never be found again
            raise ConfigError("set the base URL first — the key is stored per endpoint host")
        if secret_available():
            try:
                proc = subprocess.run(
                    ["secret-tool", "store", "--label", f"GrammarFixer API key ({host})",
                     *host_attrs(host)],
                    input=key, text=True, capture_output=True, timeout=10,
                )
                if proc.returncode == 0:
                    if host == DEFAULT_HOST:
                        secret_clear(LEGACY_SECRET_ATTRS)  # superseded by the bound entry
                    if self.api_key:
                        self.api_key = ""
                        self.save()
                    return f"libsecret ({host})"
            except (OSError, subprocess.SubprocessError):
                pass
        self.api_key = key
        self.save()
        return "config.toml (0600)"

    def clear_api_key(self) -> bool:
        cleared = secret_clear(host_attrs(self.host))
        if self.host == DEFAULT_HOST:
            cleared = secret_clear(LEGACY_SECRET_ATTRS) or cleared
        if self.api_key:
            self.api_key = ""
            self.save()
            cleared = True
        return cleared


def coerce(current, value):
    """Convert a TOML/CLI value to the type of the current setting, strictly."""
    if current is None:
        # an unset numeric override: the prompt spec supplies the default
        if isinstance(value, bool):
            raise ValueError(f"expected a number, got {value!r}")
        try:
            return float(value)
        except (TypeError, ValueError):
            raise ValueError(f"expected a number, got {value!r}") from None
    if isinstance(current, bool):
        if isinstance(value, bool):
            return value
        text = str(value).strip().lower()
        if text in _TRUE:
            return True
        if text in _FALSE:
            return False
        raise ValueError(f"expected true/false, got {value!r}")
    if isinstance(current, int) and not isinstance(value, bool):
        return int(value)
    if isinstance(current, float) and not isinstance(value, bool):
        return float(value)
    if isinstance(current, str):
        if not isinstance(value, str):
            raise ValueError(f"expected a string, got {value!r}")
        return value
    if isinstance(current, dict):
        if not isinstance(value, dict):
            raise ValueError(f"expected a table, got {value!r}")
        return value
    raise ValueError(f"unsupported value {value!r}")


def endpoint_host(url: str) -> str:
    try:
        return (urlsplit(url.strip()).hostname or "").lower()
    except ValueError:
        return ""


def is_groq_host(host: str) -> bool:
    return host == "groq.com" or host.endswith(".groq.com")


def is_loopback(host: str) -> bool:
    if host == "localhost" or host.endswith(".localhost"):
        return True
    try:
        return ipaddress.ip_address(host).is_loopback
    except ValueError:
        return False


def validate_base_url(url: str) -> str:
    """'' when the endpoint is acceptable, else a human-readable reason.

    The bearer key travels with every request, so plain http is only allowed to
    this machine (Ollama, a local router).
    """
    url = url.strip()
    if not url:
        return "no endpoint set — configure the base URL of your OpenAI-compatible API"
    try:
        parts = urlsplit(url)
    except ValueError as exc:
        return f"not a valid URL: {exc}"
    if parts.scheme not in {"https", "http"}:
        return f"endpoint must start with https:// (got {url!r})"
    if not parts.hostname:
        return f"endpoint has no host: {url!r}"
    if parts.username or parts.password:
        return "put the API key in the key field, not in the endpoint URL"
    if parts.scheme == "http" and not is_loopback(parts.hostname.lower()):
        return ("plain http would send your API key unencrypted — use https:// "
                "(http is only allowed for localhost)")
    return ""


def host_attrs(host: str) -> tuple[str, ...]:
    return (*SECRET_BASE, f"api@{host or 'unknown'}")


def secret_available() -> bool:
    return shutil_which("secret-tool") is not None


def secret_lookup(attrs: tuple[str, ...] = LEGACY_SECRET_ATTRS) -> str:
    if not secret_available():
        return ""
    try:
        proc = subprocess.run(
            ["secret-tool", "lookup", *attrs],
            capture_output=True, text=True, timeout=8,
        )
        if proc.returncode == 0:
            return proc.stdout.strip()
    except (OSError, subprocess.SubprocessError):
        pass
    return ""


def secret_clear(attrs: tuple[str, ...] = LEGACY_SECRET_ATTRS) -> bool:
    if not secret_available():
        return False
    try:
        proc = subprocess.run(["secret-tool", "clear", *attrs], capture_output=True, timeout=8)
        return proc.returncode == 0
    except (OSError, subprocess.SubprocessError):
        return False


def shutil_which(name: str) -> str | None:
    from shutil import which

    return which(name)
