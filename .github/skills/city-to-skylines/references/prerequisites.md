# Prerequisites

Run `python3 "$SKILL/scripts/preflight.py" --repo .` first; add `--network` to test the public data servers. It is
read-only, prints PASS, WARN, FAIL or INFO for each check and exits 1 if anything FAILs. Work through the FAILs in
order, tell the user what each one is for, and ask before installing anything.

| Check | Why it matters | When it FAILs |
|---|---|---|
| `platform`, `session` | `scripts/build_mod.py` and `scripts/install_mod.py` hard-code macOS paths, and the game needs the logged-in desktop | Windows and Linux are untested. Porting those two scripts and the launch command is a separate job; do not start it silently |
| `rosetta` | The game binary is Intel-only (`x86_64`), so Apple silicon runs it through Rosetta | The user runs `softwareupdate --install-rosetta` |
| `game`, `assemblies` | The mod compiles against eight of the game's assemblies and the importer runs inside the game. Cities: Skylines II is a different game and is not supported | The user installs the 2015 game (Steam app 255710). If Steam keeps it in another library, edit `GAME` in `scripts/build_mod.py` and the launch command |
| `steam` | The launch command needs Steam running. Whether it is signed in cannot be checked | The user starts Steam and signs in |
| `game-process` | The installer refuses to run beside the game | The user quits it. Never kill it yourself |
| `game-data` | The installer edits the game's settings file (it enables its own mod, with a backup in `build/`), which exists only after the game has run once | The user starts the game once and quits normally |
| `pending-request` | A one-shot `request.txt` runs at the next game start of any kind, and the installer refuses to run at all while one is waiting (before it copies or changes anything) | Tell the user what is waiting and delete it only with their yes |
| `dotnet` | `scripts/build_mod.py` compiles with the Roslyn in `.tools/dotnet`, a .NET 8 SDK | Download the installer, show the user, then run it; the command is in the preflight output |
| `python`, `python-packages` | Plan generation needs Python 3.9 or newer, and numpy, Pillow and shapely in `.venv`: every documented command runs `.venv/bin/python`, a global install does not count, and the `.venv`'s own Python must be 3.9 or newer. The check proves the imports; `requirements.txt` gives the supported ranges and the baseline tests in phase 1 are the compatibility check | `python3 -m venv .venv && .venv/bin/python -m pip install -r requirements.txt`; `python3 -m venv --clear .venv` first if the venv runs an old Python |
| `cache` | `data/cache/` must hold this area's downloads only: the downloader reuses any file with a matching name and never checks its area. Every cached `osm-<row>-<col>.xml` box must belong to the grid the downloader iterates: the 5 x 5 grid of the centre in `scripts/fetch_geography.py` while its loop is untouched, otherwise the split it declares as `OSM_SPLIT`. A rewritten loop without that declaration is a WARN, because the grid cannot be told | Ask the user, then move the old downloads aside (`mv data/cache ../cache-<old city>`), or only the `osm-*.xml` files when just the split changed |
| `disk` | Mountain View's downloads are 217 MB, and logs and screenshots grow with every run | Free at least 5 GiB |

The preflight cannot check that Steam is signed in, which DLC the player owns, or the game's version (the project is
tested with 1.21.2-f5). Ask the user for the DLC list, and say that a newer game may break the mod build.

## Time budget

Quote these as Mountain View figures from one Apple-silicon Mac, and expect a smaller city to run faster.

| Step | Time | Source |
|---|---|---|
| Download the public data | a few minutes, 217 MB | measured |
| Plan generation, `prepare_geography.py` | about 2 minutes | measured |
| Plan tests | about 7 seconds | measured |
| `build` request: the build launch, after the seed launch | about 22 minutes for 18,234 buildings | the project's run logs |
| `verify` | 7 to 8 minutes | the project's run logs |
| `settle`, `diagnose` | 4 to 5 and about 2 minutes | the project's run logs |
| `metro` soak | about 12 minutes for 24,583 frames | `deliverables/v7/metro-soak.log` |
| `airport` soak | about 5 minutes | `docs/mod-requests.md` |
| `crime` soak | 34 to 50 minutes for 98,304 frames | `docs/mod-requests.md` |

Every game run opens a 1200 x 800 game window (`-screen-fullscreen 0`) and loads the machine heavily; the importer
lets it run in the background and caps it at 30 frames per second. The user should not touch that window or run
heavy work beside it. For an unattended run start the game through `caffeinate -dimsu`
([pipeline](pipeline.md#launching-the-game) has the exact command), because a Mac sleep trips
the driver's 600-second per-step deadline and aborts the run.

## Where things live

| What | Where |
|---|---|
| The importer's folder, logs and reports | `~/Library/Application Support/Colossal Order/Cities_Skylines/Addons/Mods/<mod folder>/`: `run.log`, `error.txt`, `verification*.txt` and `.tsv`, screenshots |
| Generated saves | `~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/`, named `<prefix> <yyyyMMdd-HHmmss>.crp` |
| The game's own log | the path after `-logFile` in the launch command (`build/game-build.log` in `docs/rebuilding.md`) |
| Compiled mod, settings backup | `build/`, which is not in git |

## What this skill never does

Install Steam or the game, sign in for the user, accept a licence on their behalf, close their game, or overwrite,
move or delete any of their saves.
