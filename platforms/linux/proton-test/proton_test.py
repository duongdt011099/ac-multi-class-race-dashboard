#!/usr/bin/env python3
"""Checks whether the dashboard's way of running Assetto Corsa works under Proton.

It does what the Windows dashboard does: writes race.ini and mcr_session.json, starts acs.exe directly
(not through the AC launcher), notices when the game starts and stops, and looks for the result file the
Lua app saves. Needs Python 3.8 or newer and nothing else.

    python3 proton_test.py --check     looks only, changes nothing
    python3 proton_test.py             the full test

race.ini and mcr_session.json are put back afterwards. A report is written to proton-test-report.txt.
"""

import argparse
import json
import os
import re
import signal
import subprocess
import sys
import time
import uuid
from datetime import datetime, timezone
from pathlib import Path

APP_ID = "244210"
GAME_EXES = ("acs.exe", "assettocorsa.exe")
CSP_OVERRIDE = "dwrite=n,b"  # CSP is loaded through its own dwrite.dll, which Wine ignores by default
RESULT_WAIT_SECONDS = 12     # the dashboard waits 3 s, then looks once more after 6 s
SESSION_MINUTES = 2

lines = []
failures = 0


def say(text=""):
    text = str(text).replace(str(Path.home()), "~")  # keeps the user name out of a shared report
    print(text, flush=True)
    lines.append(text)


def result(state, name, detail=""):
    global failures
    failures += state == "FAIL"
    say(f"[{state:4}] {name}" + (f": {detail}" if detail else ""))


class Stop(Exception):
    """The test cannot go on; the reason has already been reported."""


def fail(name, detail=""):
    result("FAIL", name, detail)
    raise Stop


def read_text(path):
    try:
        return Path(path).read_text(encoding="utf-8", errors="replace")
    except OSError:
        return ""


def vdf_value(text, key):
    match = re.search(rf'"{re.escape(key)}"\s+"((?:\\.|[^"\\])*)"', text, re.IGNORECASE)
    return match.group(1).replace("\\\\", "\\") if match else None


def child(folder, *names):
    """Finds a path below a folder ignoring upper and lower case, as the game does under Wine."""
    current = Path(folder)
    for name in names:
        exact = current / name
        if not exact.exists():
            try:
                exact = next((p for p in current.iterdir() if p.name.lower() == name.lower()), None)
            except OSError:
                exact = None
            if exact is None:
                return None
        current = exact
    return current


# ---- Finding things -------------------------------------------------------------------------------

def steam_roots():
    home = Path.home()
    candidates = [
        home / ".steam/root",
        home / ".steam/steam",
        home / ".local/share/Steam",
        home / ".var/app/com.valvesoftware.Steam/.local/share/Steam",
        home / "snap/steam/common/.local/share/Steam",
    ]
    seen = []
    for path in candidates:
        if (path / "steamapps").is_dir() and path.resolve() not in seen:
            seen.append(path.resolve())
    return seen


def libraries(root):
    found = [root]
    text = read_text(root / "steamapps/libraryfolders.vdf")
    for raw in re.findall(r'"path"\s+"((?:\\.|[^"\\])*)"', text):
        path = Path(raw.replace("\\\\", "\\"))
        if path.is_dir() and path.resolve() not in found:
            found.append(path.resolve())
    return found


def installed_app(all_libraries, app_id):
    """The install folder of a Steam app and the library it is in."""
    for library in all_libraries:
        folder = vdf_value(read_text(library / f"steamapps/appmanifest_{app_id}.acf"), "installdir")
        if folder and (library / "steamapps/common" / folder).is_dir():
            return library / "steamapps/common" / folder, library
    return None, None


def find_proton(compat_data, override):
    """The Proton that last used the prefix. Another version could upgrade or break the prefix."""
    if override:
        path = Path(override).expanduser().resolve()
        return path.parent if path.is_file() else path
    for line in read_text(compat_data / "config_info").splitlines():
        if not line.startswith("/"):
            continue
        for parent in Path(line).parents:
            if (parent / "proton").is_file():
                return parent
    return None


def find_documents(prefix):
    user = prefix / "drive_c/users/steamuser"
    options = [p for p in (child(user, "Documents"), child(user, "My Documents")) if p]
    for path in options:
        if child(path, "Assetto Corsa"):
            return path
    return options[0] if options else None


# ---- Watching processes ---------------------------------------------------------------------------

def exe_name(arg):
    """'Z:\\games\\acs.exe' -> 'acs.exe'"""
    return re.split(r"[\\/]", arg.strip().strip('"'))[-1].lower()


def game_processes(proc=Path("/proc")):
    """Running game processes as pid -> (kernel name, first argument).

    Only the first argument counts: the Proton and container scripts around the game also have
    acs.exe in their command line, further along.
    """
    found = {}
    for entry in proc.iterdir():
        if not entry.name.isdigit():
            continue
        try:
            argv = (entry / "cmdline").read_bytes().split(b"\0")
            comm = (entry / "comm").read_text(errors="replace").strip()
            state = (entry / "stat").read_text(errors="replace").rsplit(")", 1)[-1].split()[0]
        except (OSError, IndexError):
            continue  # ended while being read, or belongs to someone else
        first = argv[0].decode(errors="replace")
        if state != "Z" and exe_name(first) in GAME_EXES:
            found[int(entry.name)] = (comm, first)
    return found


def steam_running(proc=Path("/proc")):
    return any(read_text(p / "comm").strip() == "steam" for p in proc.iterdir() if p.name.isdigit())


# ---- The test session -----------------------------------------------------------------------------

def ini(*sections):
    text = []
    for name, values in sections:
        text.append(f"[{name}]")
        text += [f"{key}={value}" for key, value in values.items()]
        text.append("")
    return "\r\n".join(text)


def build_race_ini(car, skin, track, layout):
    """One car, a short practice. Follows Builders/RaceIniBuilder.cs."""
    return ini(
        ("BENCHMARK", {"ACTIVE": 0}),
        ("REPLAY", {"ACTIVE": 0}),
        ("REMOTE", {"ACTIVE": 0, "SERVER_IP": "", "SERVER_PORT": "", "NAME": "", "TEAM": "", "GUID": "",
                    "REQUESTED_CAR": "", "PASSWORD": ""}),
        ("RESTART", {"ACTIVE": 0}),
        ("__PREVIEW_GENERATION", {"ACTIVE": 0}),
        ("LIGHTING", {"SUN_ANGLE": 16, "CLOUD_SPEED": "0.200"}),
        ("RACE", {"MODEL": car, "MODEL_CONFIG": "", "SKIN": skin, "TRACK": track, "CONFIG_TRACK": layout,
                  "AI_LEVEL": 100, "CARS": 1, "DRIFT_MODE": 0, "FIXED_SETUP": 0, "PENALTIES": 1,
                  "JUMP_START_PENALTY": 0, "RACE_LAPS": 0}),
        ("OPTIONS", {"USE_MPH": 0}),
        # The launch id must be new every time, or the Lua app switches itself off.
        ("HEADER", {"VERSION": 2, "__CM_FEATURE_SET": 2, "__MCR_DASHBOARD": 1,
                    "__MCR_LAUNCH_ID": uuid.uuid4().hex, "__MCR_QUICK_RACE": 1}),
        ("LAP_INVALIDATOR", {"ALLOWED_TYRES_OUT": -1}),
        ("CAR_0", {"SETUP": "", "SKIN": skin, "MODEL": "-", "MODEL_CONFIG": "", "BALLAST": 0, "RESTRICTOR": 0,
                   "DRIVER_NAME": "Proton Test", "NATIONALITY": "", "NATION_CODE": ""}),
        ("GHOST_CAR", {"RECORDING": 0, "PLAYING": 0, "LOAD": 0, "FILE": "", "ENABLED": 0,
                       "SECONDS_ADVANTAGE": 0}),
        ("GROOVE", {"VIRTUAL_LAPS": 10, "MAX_LAPS": 30, "STARTING_LAPS": 0}),
        ("TEMPERATURE", {"AMBIENT": 18, "ROAD": 14}),
        ("WEATHER", {"NAME": "3_clear"}),
        ("WIND", {"SPEED_KMH_MIN": 5.5, "SPEED_KMH_MAX": 5.5, "DIRECTION_DEG": 340}),
        ("DYNAMIC_TRACK", {"SESSION_START": 200, "RANDOMNESS": 200, "LAP_GAIN": 132, "SESSION_TRANSFER": 200}),
        ("SESSION_0", {"NAME": "Practice", "TYPE": 1, "DURATION_MINUTES": SESSION_MINUTES, "SPAWN_SET": "PIT"}),
    )


def build_manifest(car):
    """Follows SessionManifestBuilder.BuildQuickRace."""
    return json.dumps({
        "version": 1,
        "quickRace": True,
        "sessionType": "practice",
        "language": "en",
        "createdUtc": datetime.now(timezone.utc).isoformat(),
        "classes": [{"name": "Test", "order": 0, "color": "#e53935"}],
        "cars": [{"index": 0, "carId": car, "driverName": "Proton Test", "team": "", "class": "Test"}],
    }, indent=2)


def result_files(documents):
    folder = child(documents, "Assetto Corsa", "mcr-results")
    if folder is None:
        return {}
    return {p: p.stat().st_mtime_ns for p in folder.glob("*/*") if p.suffix.lower() == ".json"}


# ---- Steps ----------------------------------------------------------------------------------------

def check(args):
    roots = steam_roots()
    if not roots:
        fail("Steam", "no Steam folder found in the usual places")

    for root in roots:
        all_libraries = libraries(root)
        game, library = installed_app(all_libraries, APP_ID)
        if game:
            break
    else:
        fail("Assetto Corsa", "not installed in any Steam library (" + ", ".join(map(str, roots)) + ")")

    result("PASS", "Steam", root)
    result("PASS", "Assetto Corsa", game)
    if "/.var/app/" in str(root) or "/snap/" in str(root):
        result("WARN", "Steam package", "Flatpak or Snap Steam: starting Proton from outside it may not work")

    acs = child(game, "acs.exe")
    if acs is None:
        fail("acs.exe", "missing from the game folder")

    compat_data = library / "steamapps/compatdata" / APP_ID
    prefix = compat_data / "pfx"
    if not prefix.is_dir():
        fail("Proton prefix", f"{prefix} does not exist; start AC once from Steam with Proton")
    result("PASS", "Proton prefix", prefix)

    proton = find_proton(compat_data, args.proton)
    if proton is None or not (proton / "proton").is_file():
        fail("Proton", "could not tell which version AC uses; pass its folder with --proton")
    result("PASS", "Proton", f"{proton} ({read_text(proton / 'version').strip() or 'version unknown'})")

    runtime = None
    runtime_id = vdf_value(read_text(proton / "toolmanifest.vdf"), "require_tool_appid")
    if runtime_id:
        folder, _ = installed_app(all_libraries, runtime_id)
        if folder and (folder / "_v2-entry-point").is_file():
            runtime = folder / "_v2-entry-point"
    if runtime:
        result("PASS", "Steam runtime", runtime.parent)
    elif runtime_id:
        result("WARN", "Steam runtime", f"app {runtime_id}, which this Proton asks for, was not found")
    else:
        result("INFO", "Steam runtime", "this Proton does not ask for one")

    documents = find_documents(prefix)
    if documents is None:
        fail("Documents", "no Documents folder in the prefix; start AC once from Steam")
    if child(documents, "Assetto Corsa"):
        result("PASS", "Documents", documents.resolve())
    else:
        result("WARN", "Documents", f"{documents.resolve()} has no 'Assetto Corsa' folder yet")

    has_csp = child(game, "dwrite.dll") is not None and child(game, "extension") is not None
    result("PASS" if has_csp else "WARN", "Custom Shaders Patch",
           "" if has_csp else "not found, so the Lua app cannot run and there will be no result file")
    has_lua = child(game, "apps", "lua", "Multi_Class", "Multi_Class.lua") is not None
    result("PASS" if has_lua else "WARN", "Lua app",
           "" if has_lua else "copy assetto-corsa-app/Multi_Class to apps/lua/Multi_Class in the game folder")
    has_steam = steam_running()
    result("PASS" if has_steam else "WARN", "Steam is running",
           "" if has_steam else "start it and sign in before the full test")

    return dict(root=root, libraries=all_libraries, game=game, library=library, acs=acs, compat=compat_data,
                proton=proton, runtime=runtime, documents=documents, expects_result=has_csp and has_lua,
                steam=has_steam)


def launch_command(env, method):
    verb = "waitforexitandrun"
    command = [str(env["proton"] / "proton"), verb, str(env["acs"])]
    if method == "runtime":
        command = [str(env["runtime"]), f"--verb={verb}", "--"] + command
    return command


def launch_environment(env):
    variables = dict(os.environ)
    # An AppImage sets these for itself; the game must not inherit them.
    for name in ("LD_LIBRARY_PATH", "PYTHONHOME", "PYTHONPATH"):
        variables.pop(name, None)
    variables.update(
        STEAM_COMPAT_DATA_PATH=str(env["compat"]),
        STEAM_COMPAT_CLIENT_INSTALL_PATH=str(env["root"]),
        STEAM_COMPAT_INSTALL_PATH=str(env["game"]),
        STEAM_COMPAT_LIBRARY_PATHS=":".join(str(p / "steamapps") for p in env["libraries"]),
        STEAM_COMPAT_APP_ID=APP_ID,
        SteamAppId=APP_ID,
        SteamGameId=APP_ID,
        # Newer Wine versions leave names out of acs.pdb that Custom Shaders Patch needs; see ProtonGameStarter.cs.
        WINE_DBGHELP_OLD_PDB="1",
    )
    overrides = variables.get("WINEDLLOVERRIDES", "")
    if "dwrite" not in overrides:
        variables["WINEDLLOVERRIDES"] = ";".join(filter(None, [overrides, CSP_OVERRIDE]))
    return variables


def watch_game(launcher, start_timeout):
    """Waits for the game to appear and then to go away, looking once a second like the dashboard."""
    began = time.monotonic()
    names = set()
    while not (running := game_processes()):
        if time.monotonic() - began > start_timeout:
            fail("Game starts", f"acs.exe did not appear within {start_timeout} s; see proton-output.log")
        if launcher.poll() is not None and time.monotonic() - began > 10:
            fail("Game starts", f"Proton ended with code {launcher.returncode} and no acs.exe; see proton-output.log")
        time.sleep(1)

    result("PASS", "Game starts", f"seen after {time.monotonic() - began:.0f} s")
    say()
    say(f"  Now in the game: enter the session, stay in the pits for {SESSION_MINUTES} minutes until the")
    say("  clock runs out, wait 10 more seconds, then quit the game as you normally do.")
    say()

    started = time.monotonic()
    while running:
        for pid, (comm, first) in running.items():
            if (comm, exe_name(first)) not in names:
                names.add((comm, exe_name(first)))
                say(f"  process {pid}: kernel name '{comm}', command '{first}'")
        time.sleep(1)
        running = game_processes()

    played = time.monotonic() - started
    result("PASS", "Game exit noticed", f"after {played:.0f} s")
    if played < 20:
        result("FAIL", "Game keeps running", "it closed within 20 s, probably a crash or a Steam error")
    plain = any(comm in ("acs", "AssettoCorsa") for comm, _ in names)
    result("INFO", "Current Windows check", "GetProcessesByName(\"acs\") would "
           + ("match by kernel name" if plain else "not match by kernel name; /proc/<pid>/cmdline is needed"))
    return played


def check_result(env, before):
    if not env["expects_result"]:
        result("SKIP", "Result file", "CSP or the Lua app is missing")
        return
    deadline = time.monotonic() + RESULT_WAIT_SECONDS
    while True:
        new = [p for p, stamp in result_files(env["documents"]).items() if before.get(p) != stamp]
        if new or time.monotonic() > deadline:
            break
        time.sleep(1)
    if not new:
        result("FAIL", "Result file", "none was saved. Was the clock at zero before you quit, and is the app "
               "switched on in the game?")
        return
    path = max(new, key=lambda p: p.stat().st_mtime_ns)
    try:
        json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        result("FAIL", "Result file", f"{path} cannot be read: {error}")
        return
    result("PASS", "Result file", path)


def run_test(env, args):
    if not env["steam"]:
        fail("Steam is running", "start Steam and sign in first")
    if game_processes():
        fail("Game is closed", "Assetto Corsa is already running; close it first")

    skins = child(env["game"], "content", "cars", args.car, "skins")
    if skins is None:
        fail("Test car", f"{args.car} not found; choose another with --car")
    if child(env["game"], "content", "tracks", args.track) is None:
        fail("Test track", f"{args.track} not found; choose another with --track")
    skin = next((p.name for p in sorted(skins.iterdir()) if p.is_dir()), "-")

    method = args.method
    if method == "auto":
        method = "runtime" if env["runtime"] else "direct"
    if method == "runtime" and env["runtime"] is None:
        fail("Steam runtime", "not found; use --method direct")

    config = child(env["documents"], "Assetto Corsa", "cfg") or env["documents"] / "Assetto Corsa/cfg"
    config.mkdir(parents=True, exist_ok=True)
    contents = {
        child(config, "race.ini") or config / "race.ini": build_race_ini(args.car, skin, args.track, args.layout),
        child(config, "mcr_session.json") or config / "mcr_session.json": build_manifest(args.car),
    }
    originals = {path: path.read_bytes() if path.exists() else None for path in contents}
    before = result_files(env["documents"])
    launcher = None

    try:
        for path, text in contents.items():
            path.write_bytes(text.encode("utf-8"))
        command = launch_command(env, method)
        result("INFO", "Launch method", method)
        say("  " + " ".join(command))
        with open("proton-output.log", "wb") as log:
            launcher = subprocess.Popen(command, cwd=env["game"], env=launch_environment(env),
                                        stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT,
                                        start_new_session=True)
        watch_game(launcher, args.start_timeout)
        check_result(env, before)
    finally:
        # Only what this script started, and only if the game never came up or has already closed.
        if launcher and launcher.poll() is None and not game_processes():
            try:
                launcher.wait(timeout=15)
            except subprocess.TimeoutExpired:
                result("WARN", "Proton", "was still running 15 s after the game; stopped it")
                os.killpg(launcher.pid, signal.SIGTERM)
        for path, data in originals.items():
            if data is None:
                path.unlink(missing_ok=True)
            else:
                path.write_bytes(data)
        say("  race.ini and mcr_session.json were put back.")


def main():
    parser = argparse.ArgumentParser(description="Tests running Assetto Corsa through Proton for the dashboard.")
    parser.add_argument("--check", action="store_true", help="only look, start and change nothing")
    parser.add_argument("--method", choices=("auto", "runtime", "direct"), default="auto",
                        help="start Proton inside the Steam runtime, as Steam does, or directly")
    parser.add_argument("--proton", help="Proton folder to use instead of the one AC last used")
    parser.add_argument("--car", default="abarth500")
    parser.add_argument("--track", default="magione")
    parser.add_argument("--layout", default="")
    parser.add_argument("--start-timeout", type=int, default=180, metavar="SECONDS")
    args = parser.parse_args()

    if not sys.platform.startswith("linux"):
        sys.exit("Run this on the Linux machine that has Assetto Corsa installed.")

    say(f"Proton test, {datetime.now():%Y-%m-%d %H:%M}")
    os_name = re.search(r'^PRETTY_NAME="?([^"\n]*)', read_text("/etc/os-release"), re.MULTILINE)
    say(f"System: {os_name.group(1) if os_name else 'unknown'}, kernel {os.uname().release}")
    say()
    try:
        env = check(args)
        if not args.check:
            say()
            run_test(env, args)
    except Stop:
        pass
    except KeyboardInterrupt:
        result("FAIL", "Interrupted", "stopped by the user; the game may still be open")

    say()
    say(f"{failures} check(s) failed." if failures else "No check failed.")
    Path("proton-test-report.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print("Report saved to proton-test-report.txt")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
