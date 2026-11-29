## What this changes

<!-- One or two sentences. Link the issue it closes. -->

Closes #

## Platform

- [ ] Windows (`src/GrammarFixer/`)
- [ ] Linux (`linux/`)
- [ ] Shared prompt spec (`prompts/`)
- [ ] Docs only

## Checks run

- [ ] `dotnet build src/GrammarFixer/GrammarFixer.csproj -c Release`
- [ ] `cd linux && python3 -P tests/test_client.py`
- [ ] `cd linux && python3 -P tests/test_gui_settings.py` (UI changes)
- [ ] `cd linux && ./packaging/build-rpm.sh`
- [ ] `cd linux && ./packaging/appimage/build-appimage.sh`

## Notes

<!-- Behaviour changes, doc updates, changelog entry. Prompt or spec changes
must update `spec_version`, `CHANGELOG.md`, and both apps. -->
