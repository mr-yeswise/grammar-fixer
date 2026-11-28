"""OpenAI-compatible chat client for whatever endpoint the user configures.

Deliberately stdlib-only (urllib) so the app has zero pip dependencies on
Fedora: `python3` + PyGObject for the GUI is the whole footprint.

The request shape (messages, temperature, max_tokens) comes from the shared
spec in `prompts/contract.json`, through `prompts.mode_spec()`; timings and
retry policy stay in the local config.
"""

from __future__ import annotations

import difflib
import http.client
import json
import re
import time
import urllib.error
import urllib.request
from dataclasses import dataclass

from . import __version__
from .config import Config, validate_base_url
from .prompts import (TEXT_CLOSE, TEXT_OPEN, VERDICTS, mode_spec, system_prompt,
                      wrap_user_text)

RETRY_STATUS = {408, 429, 500, 502, 503, 504}
# Some endpoints (Cloudflare in front of api.groq.com, among others) answer 403
# "error code: 1010" to the default Python-urllib User-Agent, so every request
# must send its own.
USER_AGENT = f"grammarfix/{__version__} (+linux)"

_THINK = re.compile(r"<think>.*?</think>", re.DOTALL | re.IGNORECASE)
_TAGS = re.compile(r"<[^>]+>")


class ApiError(RuntimeError):
    """Any failure that should be shown to the user, never silently swallowed."""

    def __init__(self, message: str, status: int | None = None):
        super().__init__(message)
        self.status = status


# shown whenever the endpoint is still empty (there is no vendor default on purpose)
NOT_CONFIGURED = (
    "configure base URL and model first — Preferences → Connection, or "
    "`grammarfix config --set base_url=https://… model=…`"
)


class _NoRedirect(urllib.request.HTTPRedirectHandler):
    """API endpoints do not redirect; following one would resend the bearer key
    to wherever the Location header points."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):  # noqa: D401
        return None


_OPENER = urllib.request.build_opener(_NoRedirect)


@dataclass
class Result:
    verdict: str
    text: str
    changed: bool
    model: str
    latency_ms: int
    prompt_tokens: int | None = None
    completion_tokens: int | None = None
    mode: str = "fix"
    similarity: float = 1.0

    @property
    def summary(self) -> str:
        bits = [self.model, f"{self.latency_ms} ms", self.verdict]
        if self.completion_tokens:
            bits.append(f"{self.completion_tokens} tok")
        return " · ".join(bits)

    def suspicious(self, min_similarity: float) -> bool:
        """A fix that no longer resembles the input — likely an obeyed injection.

        Enhance mode rewrites on purpose, so it is never flagged.
        """
        return self.mode == "fix" and self.changed and self.similarity < min_similarity


def similarity(a: str, b: str) -> float:
    return difflib.SequenceMatcher(a=a, b=b, autojunk=False).ratio()


def parse_verdict_block(content: str) -> tuple[str, str]:
    """Split the two-block contract into (verdict, body).

    Raises ApiError when the model did not honour the contract — guessing here
    would risk pasting prose into the user's document.
    """
    text = content
    if "<think>" in text.lower():
        # reasoning models (Qwen3, DeepSeek-R1) prepend their chain of thought
        text = _THINK.sub("", text)
        if "<think>" in text.lower():
            raise ApiError("the model's reply was cut off while it was still reasoning "
                           "(raise the timeout or pick a non-reasoning model)")
    text = text.strip()
    if text.startswith("```"):
        # tolerate a fenced reply, keep the inside
        lines = text.splitlines()
        if lines and lines[0].startswith("```"):
            lines = lines[1:]
        if lines and lines[-1].strip().startswith("```"):
            lines = lines[:-1]
        text = "\n".join(lines).strip()
    if "\n" not in text:
        raise ApiError(f"malformed reply from model (no verdict line): {text[:80]!r}")
    verdict_line, body = text.split("\n", 1)
    verdict = verdict_line.strip().strip("*:").upper()
    body = body.strip("\r\n")
    if verdict not in {v for pair in VERDICTS.values() for v in pair}:
        # the model added prose before the verdict — refuse rather than paste it
        raise ApiError(f"malformed verdict line: {verdict_line[:80]!r}")
    # the input went out wrapped in <text> tags; some models echo them back
    stripped = body.strip()
    if stripped.startswith(TEXT_OPEN) and stripped.endswith(TEXT_CLOSE):
        body = stripped[len(TEXT_OPEN):-len(TEXT_CLOSE)].strip("\r\n")
    return verdict, body


def _error_detail(body: str) -> str:
    """Best-effort one-line reason from an error body (JSON, HTML or text)."""
    body = body.strip()
    if not body:
        return ""
    try:
        parsed = json.loads(body)
    except ValueError:
        parsed = None
    if isinstance(parsed, dict):
        err = parsed.get("error")
        if isinstance(err, dict):
            message = err.get("message") or err.get("code") or ""
            if message:
                return str(message)[:300]
        elif isinstance(err, str) and err:
            return err[:300]
        message = parsed.get("message") or parsed.get("detail")
        if isinstance(message, str) and message:
            return message[:300]
    if "<" in body and ">" in body:  # an HTML error page (Cloudflare, a proxy)
        body = _TAGS.sub(" ", body)
    return " ".join(body.split())[:200]


def _http_error_message(code: int, detail: str, reason: str) -> str:
    if code == 401:
        return ("401 Unauthorized — the API key is missing or wrong "
                "(set it with `grammarfix key --set`)")
    if code == 403:
        if "1010" in detail:
            return ("403 Forbidden — the endpoint's firewall (Cloudflare error 1010) "
                    "rejected this client")
        return (f"403 Forbidden — {detail or reason}. Check that the model is enabled for "
                "your account or project (`grammarfix models`), and that your network or "
                "region is not blocked (VPN?)")
    if code == 404 and not detail:
        return "404 Not Found — check the endpoint URL and the model name"
    if 300 <= code < 400:
        return (f"HTTP {code}: the endpoint tried to redirect — refusing to resend the API "
                "key; set the final URL as the endpoint")
    return f"HTTP {code}: {detail or reason}"


class Client:
    def __init__(self, cfg: Config, api_key: str | None = None):
        self.cfg = cfg
        self.api_key = (api_key if api_key is not None else cfg.resolve_api_key()).strip()

    # ---- plumbing --------------------------------------------------------

    def _check(self) -> None:
        base_url = self.cfg.base_url.strip()
        model = self.cfg.model.strip()
        if not base_url or not model:
            # no vendor default: an unconfigured install must say what is missing
            # instead of sending the selection somewhere
            raise ApiError(NOT_CONFIGURED)
        problem = validate_base_url(base_url)
        if problem:
            raise ApiError(problem)
        if self.api_key and not (self.api_key.isascii() and self.api_key.isprintable()
                                 and " " not in self.api_key):
            raise ApiError("the API key contains spaces or invisible characters "
                           "(a copy-paste artefact?) — store it again with `grammarfix key --set`")

    def _request(self, path: str, payload: dict | None, timeout: float) -> dict:
        self._check()
        url = self.cfg.base_url.strip().rstrip("/") + path
        data = json.dumps(payload).encode("utf-8") if payload is not None else None
        req = urllib.request.Request(url, data=data, method="POST" if data else "GET")
        req.add_header("User-Agent", USER_AGENT)
        req.add_header("Accept", "application/json")
        if data is not None:
            req.add_header("Content-Type", "application/json")
        if self.api_key:
            req.add_header("Authorization", f"Bearer {self.api_key}")
        try:
            with _OPENER.open(req, timeout=timeout) as resp:
                return json.loads(resp.read().decode("utf-8"))
        except urllib.error.HTTPError as exc:
            try:
                body = exc.read().decode("utf-8", "replace")
            except (OSError, http.client.HTTPException):
                body = ""
            raise ApiError(_http_error_message(exc.code, _error_detail(body), str(exc.reason)),
                           status=exc.code) from exc
        except urllib.error.URLError as exc:
            raise ApiError(f"cannot reach {url}: {exc.reason}") from exc
        except TimeoutError as exc:
            raise ApiError(f"timeout after {timeout:.0f}s ({url})") from exc
        except ValueError as exc:  # JSONDecodeError, UnicodeDecodeError
            raise ApiError(f"endpoint returned an unreadable reply: {exc}") from exc
        except (http.client.HTTPException, OSError) as exc:  # reset, RemoteDisconnected, …
            raise ApiError(f"connection to {url} failed: {exc.__class__.__name__}: {exc}") from exc

    def instructions(self, mode: str) -> str:
        return self.cfg.prompt_fix if mode == "fix" else self.cfg.prompt_enhance

    # ---- api -------------------------------------------------------------

    def models(self) -> list[str]:
        data = self._request("/models", None, self.cfg.timeout_s)
        items = data.get("data", []) if isinstance(data, dict) else []
        return sorted(str(item.get("id", "?")) for item in items if isinstance(item, dict))

    def run(self, text: str, mode: str = "fix") -> Result:
        mode = mode.lower()
        if mode not in VERDICTS:
            raise ApiError(f"unknown mode {mode!r} (use fix or enhance)")
        core = text.strip()
        if not core:
            raise ApiError("nothing to do — the input is empty")
        if len(core) > self.cfg.max_input_chars:
            raise ApiError(
                f"input is {len(core)} chars, limit is {self.cfg.max_input_chars} "
                "(raise max_input_chars in the config if you really need to)"
            )
        # whitespace around the selection (a trailing newline, indentation) is not
        # the model's business; put it back so the paste does not merge lines
        lead = text[: len(text) - len(text.lstrip())]
        trail = text[len(text.rstrip()):]
        # temperature and max_tokens come from the shared spec; a config value is
        # an explicit override (None = take the spec's)
        settings = mode_spec(mode)
        temp = self.cfg.temperature_fix if mode == "fix" else self.cfg.temperature_enhance
        payload = {
            "model": self.cfg.model,
            "messages": [
                {"role": "system", "content": system_prompt(mode, self.instructions(mode))},
                {"role": "user", "content": wrap_user_text(core)},
            ],
            "temperature": settings.temperature if temp is None else temp,
            "max_tokens": settings.max_tokens,
        }

        latency = 0
        for attempt in range(self.cfg.retries + 1):
            started = time.monotonic()
            try:
                data = self._request("/chat/completions", payload, self.cfg.timeout_s)
            except ApiError as exc:
                transient = exc.status in RETRY_STATUS
                if attempt < self.cfg.retries and transient:
                    time.sleep(1.5 * (attempt + 1))
                    continue
                raise
            latency = int((time.monotonic() - started) * 1000)
            break

        try:
            content = data["choices"][0]["message"]["content"]
        except (KeyError, IndexError, TypeError) as exc:
            raise ApiError("endpoint reply has no choices[0].message.content") from exc
        if not isinstance(content, str) or not content.strip():
            raise ApiError("model returned an empty completion")

        verdict, body = parse_verdict_block(content)
        body = body.strip()
        if not body:
            raise ApiError("model returned a verdict but no text")
        if verdict == "UNCHANGED":
            body = core  # never paste a silent rewrite labelled "unchanged"
        usage = data.get("usage") if isinstance(data.get("usage"), dict) else {}
        return Result(
            verdict=verdict,
            text=lead + body + trail,
            changed=body != core,
            model=str(data.get("model") or self.cfg.model),
            latency_ms=latency,
            prompt_tokens=usage.get("prompt_tokens"),
            completion_tokens=usage.get("completion_tokens"),
            mode=mode,
            similarity=similarity(core, body),
        )
