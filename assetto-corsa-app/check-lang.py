"""Checks the in-game app's translations (Multi_Class/src/lang/*.lua) against en.lua.

Every language must use the keys of en.lua, no others, with the same placeholders (%s, %d, %%...) in
the same order. A key may be missing (the app then shows English); "<key>_one" (the singular form) may
be missing or drop its number. Run: python assetto-corsa-app/check-lang.py
"""
import pathlib, re, sys

LANG = pathlib.Path(__file__).parent / "Multi_Class" / "src" / "lang"
ENTRY = re.compile(r'^\s*\["([^"]+)"\]\s*=\s*"((?:[^"\\]|\\.)*)",\s*$')
PLACEHOLDER = re.compile(r"%[-+ #0]*\d*(?:\.\d+)?[sdifgxXq%]")


def read(path):
    entries = {}
    for n, line in enumerate(path.read_text(encoding="utf-8").splitlines(), 1):
        m = ENTRY.match(line)
        if m:
            if m.group(1) in entries:
                print(f"{path.name}:{n}: duplicate key {m.group(1)}")
            entries[m.group(1)] = m.group(2)
        elif line.strip().startswith('["'):
            print(f"{path.name}:{n}: line not understood: {line.strip()[:60]}")
    return entries


english = read(LANG / "en.lua")
problems = 0
for path in sorted(LANG.glob("*.lua")):
    if path.name == "en.lua":
        continue
    texts = read(path)
    for key in texts.keys() - english.keys():
        print(f"{path.name}: unknown key {key}"); problems += 1
    for key in english.keys() - texts.keys():
        if not key.endswith("_one"):
            print(f"{path.name}: missing {key} (English is shown)"); problems += 1
    for key, text in texts.items():
        if key not in english:
            continue
        want, got = PLACEHOLDER.findall(english[key]), PLACEHOLDER.findall(text)
        if got != want and not (key.endswith("_one") and got == [p for p in want if p not in ("%d",)]):
            print(f"{path.name}: {key} has placeholders {got}, en.lua has {want}"); problems += 1
print(f"{len(english)} keys, {problems} problem(s)")
sys.exit(1 if problems else 0)
