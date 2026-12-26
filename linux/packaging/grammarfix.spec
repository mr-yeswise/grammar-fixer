# The package installs into the build host's python site-packages. python3-devel
# (for %%{python3_sitelib}) is not needed for that, but the result is tied to one
# Python minor version — hence the python(abi) requirement below: a Fedora
# Python upgrade then asks for a rebuilt grammarfix instead of silently leaving
# `ModuleNotFoundError: grammarfix` behind.
%global pyver      %(/usr/bin/python3 -c "import sys;print('%d.%d'%sys.version_info[:2])")
%global pysitelib  /usr/lib/python%{pyver}/site-packages
%global unit       grammarfix-ydotoold.service

Name:           grammarfix
Version:        2.0.0
Release:        1%{?dist}
Summary:        Fix grammar or enhance prompts with AI, in any application

License:        MIT
URL:            https://github.com/mr-yeswise/grammar-fixer
Source0:        %{name}-%{version}.tar.gz
BuildArch:      noarch

BuildRequires:  systemd-rpm-macros
Requires:       python(abi) = %{pyver}
Requires:       python3-gobject
Requires:       gtk4
Requires:       libadwaita
Requires:       wl-clipboard
Requires:       libnotify
Requires:       libsecret
Recommends:     ydotool

%description
GrammarFixer corrects the grammar, spelling and punctuation of highlighted text in
any application, or rewrites it into a precise prompt for an AI assistant.

Select text anywhere, press a shortcut, and the result is copied to the
clipboard, ready to paste. Typing it over the selection is an opt-in setting.
The AI tier works with any OpenAI-compatible endpoint (Groq, OpenAI, Cerebras,
Ollama, a local router) and ships with no endpoint or model of its own: set both
once in Preferences, and the prompt spec under /usr/lib/python*/site-packages/
grammarfix/spec/ does the rest. The API key is kept in libsecret, bound to the
endpoint it was saved for, never in a configuration file.

A GTK4/libadwaita window is included for the same work, with word-level change
highlighting and a preferences dialog for the endpoint, model and API key.

%prep
%setup -q

%build
# pure python, nothing to compile

%install
mkdir -p %{buildroot}%{pysitelib}
cp -r grammarfix %{buildroot}%{pysitelib}/grammarfix
find %{buildroot}%{pysitelib} -name '__pycache__' -type d -exec rm -rf {} + 2>/dev/null || :
# the shared prompt spec (prompts/ at the repo root, staged into grammarfix/spec
# by build-rpm.sh) is data the app cannot run without — fail the build, do not
# ship a package that would only have the fallback prompts
for f in grammar.md enhance.md contract.json; do
    test -s %{buildroot}%{pysitelib}/grammarfix/spec/$f || {
        echo "grammarfix: missing spec file $f in grammarfix/spec" >&2; exit 1; }
done

install -Dpm0755 packaging/grammarfix.sh %{buildroot}%{_bindir}/grammarfix
install -Dpm0644 packaging/grammarfix.desktop %{buildroot}%{_datadir}/applications/grammarfix.desktop
install -Dpm0644 grammarfix/icons/hicolor/scalable/apps/grammarfix.svg \
    %{buildroot}%{_datadir}/icons/hicolor/scalable/apps/grammarfix.svg
install -Dpm0644 grammarfix/icons/hicolor/scalable/apps/grammarfix-symbolic.svg \
    %{buildroot}%{_datadir}/icons/hicolor/symbolic/apps/grammarfix-symbolic.svg
install -Dpm0644 packaging/%{unit} %{buildroot}%{_userunitdir}/%{unit}

%post
%systemd_user_post %{unit}
update-desktop-database -q %{_datadir}/applications &>/dev/null || :
gtk4-update-icon-cache -q -t -f %{_datadir}/icons/hicolor &>/dev/null || :

%preun
%systemd_user_preun %{unit}

%postun
%systemd_user_postun_with_restart %{unit}
update-desktop-database -q %{_datadir}/applications &>/dev/null || :
gtk4-update-icon-cache -q -t -f %{_datadir}/icons/hicolor &>/dev/null || :

%files
%license LICENSE
%doc README.md
# the whole package, including the installed prompt spec (grammarfix/spec/)
%{pysitelib}/grammarfix
%{_bindir}/grammarfix
%{_datadir}/applications/grammarfix.desktop
%{_datadir}/icons/hicolor/scalable/apps/grammarfix.svg
%{_datadir}/icons/hicolor/symbolic/apps/grammarfix-symbolic.svg
%{_userunitdir}/%{unit}

%changelog
* Sat Dec 26 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 2.0.0-1
- Prompt spec v1.1.0: Fix changes only what is wrong and keeps the tone, Enhance
  works for any topic and keeps every detail and method the user asked for, and
  both correct y and z swapped by switching between German and English keyboards
- Version aligned with the Windows app: both ship 2.0.0

* Sat Nov 28 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.3.0-1
- Prompts now come from the shared prompt spec (prompts/ v1.0.0) that the
  Windows app also loads: grammar.md, enhance.md and contract.json are staged
  into the package as grammarfix/spec/ and read at run time; the RPM refuses to
  build if a spec file is missing or empty
- The spec carries the injection guard (selected text is data, never
  instructions) and the rule that reference tokens (@file, $skill, /command,
  #123, URLs, backticks) are kept verbatim; max_tokens is 4000 for both modes
- Bring your own endpoint: no endpoint or model is bundled, both stay empty
  until they are set in Preferences, and the API key is kept in libsecret bound
  to the endpoint host it was saved for
- AppImage build alongside the RPM (packaging/appimage/build-appimage.sh), with
  the same spec gate and a self-unpacking check on the finished file
- Version aligned with the Windows app: both ship 1.3.0

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.2.0-1
- Copy mode by default: results go to the clipboard (Ctrl+V / Ctrl+Shift+V);
  typing over the selection is an opt-in "Automatic paste" setting
- Preferences → Prompts: edit the fix and enhance instructions (Reset restores
  the defaults); the reply contract and data rule are always appended
- Enhance now corrects grammar, spelling and punctuation before rewriting
- Selftest only checks the typing daemon when automatic paste is on

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.1.0-1
- Security: an empty selection no longer falls back to the clipboard (it could send
  a copied password to the API and paste it); clipboard is restored after a paste
  and copies are marked sensitive so Klipper skips them
- Security: launcher runs python with -P (no module hijack from the current dir)
- Security: selected text is sent as delimited data; fix results that no longer
  resemble the input are held back instead of pasted
- Security: API keys are bound to the endpoint host; https required except for
  localhost; redirects refused; keys never accepted on the command line
- Security: ydotool daemon is sandboxed, uses an explicit 0600 socket in
  $XDG_RUNTIME_DIR (never /tmp), is bound to the graphical session, and is only
  started on request — never by the hotkey
- Fix: crash on some API error bodies; readable 403 explanations; <think> blocks
  from reasoning models are stripped; whitespace around the selection is kept
- Fix: a broken config file is reported instead of overwritten; "false" parses
  as false; the selftest no longer rewrites the user's config
- Packaging: python(abi) requirement, %%{_userunitdir}, systemd user scriptlets
- New libadwaita interface: mode switch, word-level change highlighting, toasts,
  banners, a preferences dialog, an about dialog and a new icon set

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.0.0-4
- Send a grammarfix User-Agent: api.groq.com (Cloudflare) rejected the default
  Python-urllib agent with HTTP 403 "error code: 1010"

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.0.0-3
- Fix the Settings button: the dialog is now presented and kept referenced

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.0.0-2
- Ship the per-user ydotool daemon unit, add connection test and in-place-replace
  controls to the settings dialog

* Sat Nov 21 2026 Fadi Abdul Salam <mr-yeswise@users.noreply.github.com> - 1.0.0-1
- Initial Fedora package: CLI, GTK4 window, settings dialog, desktop entry, icon
