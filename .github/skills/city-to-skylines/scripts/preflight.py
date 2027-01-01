#!/usr/bin/env python3
"""Read-only check that this Mac can build and run a Cities: Skylines city with the generator.

    preflight.py [--repo PATH] [--json] [--network]

Prints PASS, WARN, FAIL or INFO for each check and exits 1 if any check FAILs. It installs, starts, stops and
writes nothing. Paths mirror scripts/build_mod.py and scripts/install_mod.py: macOS and the default Steam library.
"""
import argparse
import json
import platform
import re
import shutil
import subprocess
import sys
import urllib.request
from pathlib import Path

sys.dont_write_bytecode = True  # read-only includes leaving no __pycache__ beside this script or in the skill folder

import area  # this skill's other helper, in the same folder

TESTED_GAME = "1.21.2-f5"
MANAGED = ("mscorlib", "System", "System.Core", "System.Xml", "UnityEngine", "ColossalManaged", "ICities",
           "Assembly-CSharp")
SETTINGS_MAGIC = b"CGSF\x04\x00"
MIN_PYTHON = (3, 9)
MIN_FREE_GIB = 5
USER_AGENT = "city-to-skylines-skill/0.1 (+https://github.com/theonezozo/mountain-view-skylines)"
SDK_FIX = ("From the repository root: curl -fsSL https://dot.net/v1/dotnet-install.sh -o /tmp/dotnet-install.sh "
           "&& bash /tmp/dotnet-install.sh --channel 8.0 --install-dir .tools/dotnet")
PIP_FIX = ".venv/bin/python -m pip install -r requirements.txt"
VENV_FIX = "python3 -m venv .venv && " + PIP_FIX
VENV_REBUILD = "python3 -m venv --clear .venv && " + PIP_FIX
VENV_VERSION = "import sys; print('python', sys.version_info[0], sys.version_info[1])"
VENV_IMPORTS = "import numpy, PIL, shapely"
CENTRE = re.compile(r"^CENTER_(LAT|LON)\s*=\s*(-?\d+(?:\.\d+)?)", re.M)
SPLIT = re.compile(r"^OSM_SPLIT\s*=\s*(\d+)\b", re.M)
SHIPPED_LOOP = "for row in range(5):"  # the downloader as shipped: 5 x 5 boxes, split 1
BOUNDS = re.compile(rb'<bounds minlat="(-?[\d.]+)" minlon="(-?[\d.]+)" maxlat="(-?[\d.]+)" maxlon="(-?[\d.]+)"')
TILE_FILE = re.compile(r"osm-\d+-\d+\.xml")
MAX_SPLIT = 10
CACHE_FIX = ("Ask the user, then move the old downloads aside, for example mv data/cache ../cache-<old city>: "
             "the downloader reuses any cached file with a matching name and never checks its area")
GRID_FIX = ("Ask the user, then move the cached osm-*.xml files aside, for example mkdir ../osm-old && "
            "mv data/cache/osm-*.xml ../osm-old/: the downloader reuses a file by name, so a box of another grid "
            "would be taken for this one")
SPLIT_FIX = ("Declare OSM_SPLIT = <n> beside CENTER_LAT in scripts/fetch_geography.py, equal to the split its loop "
             "iterates, so that this check can compare the cached boxes with it")


class Host:
    """What the checks ask of the machine; the tests substitute their own."""

    def __init__(self, home=None):
        self.home = Path(home) if home else Path.home()
        self.system = platform.system()
        self.machine = platform.machine()
        self.version = platform.mac_ver()[0]
        self.python = sys.version_info[:3]
        self.interpreter = sys.executable

    def run(self, *command):
        """(return code, stdout); (None, "") when the command cannot be run."""
        try:
            done = subprocess.run(command, capture_output=True, text=True, timeout=60)
        except (OSError, subprocess.TimeoutExpired):
            return None, ""
        return done.returncode, done.stdout.strip()

    def free_gib(self, path):
        return shutil.disk_usage(path).free / 2**30

    def reachable(self, url, method):
        request = urllib.request.Request(url, method=method, headers={"User-Agent": USER_AGENT})
        try:
            with urllib.request.urlopen(request, timeout=20) as response:
                return response.status < 400
        except OSError:
            return False


def result(name, status, detail, fix=""):
    return {"id": name, "status": status, "detail": detail, "fix": fix}


def check_platform(host):
    if host.system != "Darwin":
        return result("platform", "FAIL", f"{host.system} is not supported",
                      "The scripts hard-code macOS paths; port build_mod.py, install_mod.py and the launch command first")
    return result("platform", "PASS", f"macOS {host.version} ({host.machine})")


def check_rosetta(host):
    if host.machine != "arm64":
        return None
    if host.run("arch", "-x86_64", "/usr/bin/true")[0] == 0:
        return result("rosetta", "PASS", "Apple silicon with Rosetta (the game is an Intel build)")
    return result("rosetta", "FAIL", "Rosetta is not installed; the game is an Intel build", "softwareupdate --install-rosetta")


def check_session(host):
    code, name = host.run("launchctl", "managername")
    if name == "Aqua":
        return result("session", "PASS", "logged-in desktop session (Aqua)")
    return result("session", "WARN", f"session type {name or 'unknown'}, not Aqua",
                  "Run from Terminal on the logged-in desktop; the game needs a display and cannot start over SSH")


def check_repo(host, repo):
    if (repo / "scripts/build_mod.py").is_file() and (repo / "mod").is_dir():
        return result("repo", "PASS", f"generator checkout at {repo}")
    return result("repo", "FAIL", f"no scripts/build_mod.py and mod/ under {repo}", "Run from the repository root or pass --repo")


def check_game(host, game):
    if game.is_dir():
        return result("game", "PASS", f"found {game.name} in the default Steam library")
    return result("game", "FAIL", f"not found at {game}",
                  "Install Cities: Skylines (the 2015 game, Steam app 255710, not Cities: Skylines II) in the default Steam "
                  "library, or change GAME in scripts/build_mod.py and the launch command")


def check_assemblies(host, game):
    managed = game / "Contents/Resources/Data/Managed"
    missing = [name for name in MANAGED if not (managed / f"{name}.dll").is_file()]
    if not missing:
        return result("assemblies", "PASS", f"all {len(MANAGED)} assemblies the mod compiles against are present")
    return result("assemblies", "FAIL", "missing " + ", ".join(missing), "Verify the game's files in Steam")


def check_steam(host):
    if host.run("pgrep", "-x", "steam_osx")[0] == 0:
        return result("steam", "PASS", "Steam is running (whether you are signed in cannot be checked)")
    return result("steam", "FAIL", "Steam is not running", "Start Steam and sign in; the launch command needs it running")


def check_game_process(host):
    if host.run("pgrep", "-x", "Cities")[0] == 0:
        return result("game-process", "FAIL", "Cities is running",
                      "Quit it yourself; the installer refuses to run beside it and this skill never closes your game")
    return result("game-process", "PASS", "the game is not running")


def check_data(host, data):
    settings = data / "userGameState.cgs"
    if not settings.is_file():
        return result("game-data", "FAIL", f"no {settings.name} in {data}",
                      "Start the game once from Steam and quit it normally so it writes its settings")
    if settings.read_bytes()[:6] != SETTINGS_MAGIC:
        return result("game-data", "WARN", "unrecognised settings format",
                      "install_mod.py will stop; enable the mod through the Content Manager instead")
    return result("game-data", "PASS", f"settings found; generated saves appear in {data / 'Saves'}")


def check_pending(host, data):
    pending = sorted(path.parent.name for path in (data / "Addons/Mods").glob("*/request.txt"))
    if not pending:
        return result("pending-request", "PASS", "no importer request is waiting")
    return result("pending-request", "WARN", "a one-shot request is waiting in " + ", ".join(pending),
                  "The next game launch will carry it out and the installer refuses to run while it waits; tell the user "
                  "what is waiting and delete request.txt only with their yes")


def check_sdk(host, repo):
    dotnet = repo / ".tools/dotnet/dotnet"
    compilers = sorted((repo / ".tools/dotnet/sdk").glob("*/Roslyn/bincore/csc.dll"))
    if dotnet.is_file() and compilers:
        return result("dotnet", "PASS", f".NET SDK {compilers[-1].parents[2].name} in .tools/dotnet")
    return result("dotnet", "FAIL", "no .NET 8 SDK with Roslyn in .tools/dotnet", SDK_FIX)


def check_python(host):
    if host.python >= MIN_PYTHON:
        return result("python", "PASS", "Python " + ".".join(map(str, host.python)))
    return result("python", "FAIL", "Python " + ".".join(map(str, host.python)) + f" is older than {MIN_PYTHON[0]}.{MIN_PYTHON[1]}",
                  "Install a newer Python 3")


def venv_version(output):
    """(major, minor) from the last line printed as `python <major> <minor>`; any other output is noise."""
    for line in reversed(output.splitlines()):
        words = line.split()
        if len(words) == 3 and words[0] == "python" and words[1].isdigit() and words[2].isdigit():
            return int(words[1]), int(words[2])
    return None


def check_dependencies(host, repo):
    venv = repo / ".venv/bin/python"
    if not venv.is_file():
        return result("python-packages", "FAIL", "no .venv in the repository; every documented command runs .venv/bin/python",
                      VENV_FIX)
    # -B keeps the probes from writing bytecode into the repository's environment.
    code, output = host.run(str(venv), "-B", "-c", VENV_VERSION)
    version = venv_version(output) if code == 0 else None
    if version is None:
        return result("python-packages", "FAIL", ".venv/bin/python did not report its version", VENV_REBUILD)
    if version < MIN_PYTHON:
        return result("python-packages", "FAIL",
                      f".venv/bin/python is {version[0]}.{version[1]}; the generator needs {MIN_PYTHON[0]}.{MIN_PYTHON[1]} or newer",
                      VENV_REBUILD)
    if host.run(str(venv), "-B", "-c", VENV_IMPORTS)[0] != 0:
        return result("python-packages", "FAIL", "numpy, Pillow or shapely cannot be imported with .venv/bin/python", VENV_FIX)
    return result("python-packages", "PASS",
                  f"numpy, Pillow and shapely import with .venv/bin/python (Python {version[0]}.{version[1]})")


def downloader_split(source):
    """The grid scripts/fetch_geography.py iterates: its OSM_SPLIT, or 1 while the shipped 5 x 5 loop is untouched.

    None when it cannot be told, for instance a loop rewritten without declaring OSM_SPLIT.
    """
    declared = SPLIT.search(source)
    if declared:
        return int(declared.group(1)) if 1 <= int(declared.group(1)) <= MAX_SPLIT else None
    return 1 if SHIPPED_LOOP in source else None


def tile_box(tile):
    """(west, south, east, north) from the bounds near the top of a cached OSM file; None if they cannot be read."""
    try:
        with tile.open("rb") as stream:
            found = BOUNDS.search(stream.read(4096))
        if found:
            south, west, north, east = (float(value) for value in found.groups())
            return west, south, east, north
    except (OSError, ValueError):
        pass
    return None


def in_grid(boxes, lat, lon, split):
    """Whether every cached box is a box of the grid that `split` cuts this centre's play area into."""
    expected = {item["file"]: item["bbox"] for item in area.osm_tiles(lat, lon, split)}
    return all(name in expected and all(abs(a - b) < 1e-5 for a, b in zip(box, expected[name]))
               for name, box in boxes.items())


def check_cache(host, repo):
    """The downloader reuses a cached file by name, so a box of another area or grid would be taken for this one."""
    tiles = sorted(path for path in (repo / "data/cache").glob("osm-*.xml") if TILE_FILE.fullmatch(path.name))
    if not tiles:
        return result("cache", "PASS", "no downloaded map tiles yet")
    try:
        source = (repo / "scripts/fetch_geography.py").read_text()
    except (OSError, ValueError):
        source = ""
    centre = dict(CENTRE.findall(source))
    if "LAT" not in centre or "LON" not in centre:
        return result("cache", "WARN", "cannot read the centre in scripts/fetch_geography.py to compare it with data/cache",
                      "Check by hand that the cached tiles belong to this area")
    lat, lon = float(centre["LAT"]), float(centre["LON"])
    boxes = {}
    for tile in tiles:
        box = tile_box(tile)
        if box:
            boxes[tile.name] = box
    unreadable = len(tiles) - len(boxes)
    if unreadable:
        unreadable_warning = result("cache", "WARN", f"cannot read the bounds of {unreadable} cached map tile(s)",
                                    "Check by hand that the cached tiles belong to this area")
        if not boxes:
            return unreadable_warning
    # Every readable box must belong to the grid the downloader iterates. A partial download is fine.
    split = downloader_split(source)
    if split is None or not in_grid(boxes, lat, lon, split):
        others = [other for other in range(1, MAX_SPLIT + 1) if other != split and in_grid(boxes, lat, lon, other)]
        if not others:
            return result("cache", "FAIL", "data/cache holds map tiles that do not fit one grid of the centre in "
                          "scripts/fetch_geography.py (another city, or boxes of more than one split)", CACHE_FIX)
        if split is None:
            return result("cache", "WARN", "cannot tell which grid scripts/fetch_geography.py iterates (it declares no "
                          f"OSM_SPLIT and the shipped 5 x 5 loop is gone); the cached tiles fit split {others[0]}", SPLIT_FIX)
        return result("cache", "FAIL", f"data/cache holds boxes of the split-{others[0]} grid, but "
                      f"scripts/fetch_geography.py iterates split {split}", GRID_FIX)
    if unreadable:
        return unreadable_warning
    size = 5 * split
    return result("cache", "PASS", f"{len(boxes)} cached map tile(s), all in the {size} x {size} grid of the centre in "
                  "scripts/fetch_geography.py")


def check_disk(host, repo):
    free = host.free_gib(repo if repo.exists() else Path.cwd())
    if free >= MIN_FREE_GIB:
        return result("disk", "PASS", f"{free:.0f} GiB free")
    return result("disk", "WARN", f"{free:.1f} GiB free", f"Free at least {MIN_FREE_GIB} GiB: downloads, logs and screenshots add up")


def check_network(host):
    found = []
    for identifier, name, url, method in (
        ("osm-api", "OpenStreetMap API", "https://api.openstreetmap.org/api/0.6/capabilities", "GET"),
        ("elevation", "elevation tiles", "https://s3.amazonaws.com/elevation-tiles-prod/skadi/N37/N37W122.hgt.gz", "HEAD"),
    ):
        if host.reachable(url, method):
            found.append(result(identifier, "PASS", f"{name} reachable"))
        else:
            found.append(result(identifier, "WARN", f"{name} not reachable", "Check the connection or proxy"))
    return found


def collect(host, repo, network=False):
    game = host.home / "Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app"
    data = host.home / "Library/Application Support/Colossal Order/Cities_Skylines"
    first = check_platform(host)
    if first["status"] == "FAIL":
        return [first]
    found = [first, check_rosetta(host), check_session(host), check_repo(host, repo), check_game(host, game),
             check_assemblies(host, game), check_steam(host), check_game_process(host), check_data(host, data),
             check_pending(host, data), check_sdk(host, repo), check_python(host), check_dependencies(host, repo),
             check_cache(host, repo), check_disk(host, repo)]
    if network:
        found.extend(check_network(host))
    found.append(result("game-version", "INFO", f"tested with game {TESTED_GAME}; the installed version cannot be "
                        "read, so a newer one may break the mod build"))
    found.append(result("unattended", "INFO", "for an unattended run start the game through caffeinate -dimsu, after the "
                        "SteamAppId assignments (references/pipeline.md has the command)",
                        "A Mac sleep trips the driver's 600-second per-step deadline and aborts the run"))
    return [item for item in found if item]


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--repo", default=".", help="the generator checkout (default: current directory)")
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--network", action="store_true", help="also check that the public data servers answer")
    args = parser.parse_args(argv)
    found = collect(Host(), Path(args.repo).resolve(), args.network)
    failed = [item for item in found if item["status"] == "FAIL"]
    if args.json:
        print(json.dumps(found, indent=2))
    else:
        for item in found:
            print(f"{item['status']:<5} {item['id']:<16} {item['detail']}")
            if item["fix"] and item["status"] != "PASS":
                print(f"{'':<22} -> {item['fix']}")
        counts = {status: sum(item["status"] == status for item in found) for status in ("FAIL", "WARN", "PASS")}
        print("\n" + ", ".join(f"{count} {status}" for status, count in counts.items()))
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
