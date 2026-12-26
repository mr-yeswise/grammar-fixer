# Changelog

The release history is [`CHANGELOG.md`](../CHANGELOG.md) at the repository root: it has the full
per-platform notes, and Linux entries are mirrored in `linux/packaging/grammarfix.spec`. This page is
only the version index.

Windows and Linux were numbered separately until 1.3.0; from 1.3.0 on they share one version, so the
two `1.0.0` rows below are those separate tracks.

| Version | Date | Platform | What changed |
|---|---|---|---|
| `2.0.0` | 2026-12-26 | Windows + Linux | Windows: new widget and look, several endpoints, review before replacing, context notes, clear error messages. Both: shared prompt spec v1.1.0 |
| `1.3.0` | 2026-11-28 | Windows + Linux | AI-only on both: the local LanguageTool/JRE tier is gone, no endpoint or model is bundled, shared prompt spec v1.0.0 |
| `1.2.0` | 2026-11-21 | Linux | Copy by default, editable prompts, enhance corrects grammar first |
| `1.1.0` | 2026-11-21 | Linux | Security hardening (host-bound keys, clipboard restore, sandboxed ydotool), new libadwaita UI |
| `1.0.0` | 2026-11-21 | Linux | First Fedora package: CLI, GTK 4 window, settings dialog, desktop entry, icons |
| `1.0.0` | 2026-09-30 | Windows | Hybrid LanguageTool + AI tier, selection-only in-place replace, key in Credential Manager |
