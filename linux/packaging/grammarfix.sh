#!/usr/bin/sh
# GrammarFixer — launcher installed by the grammarfix RPM.
#
# The absolute interpreter is deliberate: PyGObject (gi) is built for the system
# python only, so `python3` from an activated venv would fail to import the GUI.
# -P keeps the current directory off sys.path: without it, a tomllib.py (or any
# stdlib name) in the folder you run grammarfix from would execute as you.
exec /usr/bin/python3 -P -m grammarfix "$@"
