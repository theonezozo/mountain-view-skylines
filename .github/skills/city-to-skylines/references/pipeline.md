# The pipeline, stage by stage

Commands run from the repository root. `docs/rebuilding.md` is the Mountain View version of this page and
`docs/mod-requests.md` describes every importer request.

| # | Stage | Command | Produces | Success looks like |
|---|---|---|---|---|
| 1 | Environment | `python3 "$SKILL/scripts/preflight.py" --repo .` | nothing | no FAIL |
| 2 | Public data | `python3 scripts/fetch_geography.py` | `data/cache/` (OSM tiles, elevation), `data/sources.json`, `data/planning/*.geojson` | `Downloaded:` or `Cached:` lines, no traceback |
| 3 | Boundary | `mkdir -p data/cache && curl -fSL https://api.openstreetmap.org/api/0.6/relation/<id>/full -o data/cache/<name>-boundary.xml` | the municipal boundary | a file that starts with `<osm` |
| 4 | Plan | `.venv/bin/python scripts/prepare_geography.py` | `data/city.xml`, `terrain.raw`, `zoning.raw`, `zone-target.raw`, `heightmap.png`, `layout-preview.png`, `preparation-report.json`, `asset-mapping.json` | the printed report; look at `layout-preview.png` |
| 5 | Plan tests | `.venv/bin/python -m unittest discover -s tests` | nothing | `OK` |
| 6 | Mod | `python3 scripts/build_mod.py` | `build/<name>.dll` | `Built ...` |
| 7 | Probe | `python3 scripts/install_mod.py --request probe`, then launch | the mod folder's `native-catalog.xml` | `PROBE COMPLETE` |
| 8 | Seed | `python3 scripts/install_mod.py --request build`, then launch | an empty `<prefix> Initialization` save | `INITIALIZATION READY` |
| 9 | Build | the same request and launch again | a `<prefix> Recreation <timestamp>` save | `BUILD COMPLETE`, then `SAVED` |
| 10 | Verify | `python3 scripts/install_mod.py --request verify`, then launch | reports and screenshots; no save | `RELOAD VERIFIED` |
| 11 | Soaks | `--request crime`, `airport` or `metro`, optionally with `--frames N` (4,096 to 4,294,967,295) | timelines | `CRIME SOAK COMPLETE`, `AIRPORT TEST COMPLETE` (it also prints with audit faults or no landing: [read the audit lines](verification.md#which-soaks-to-run)) or `METRO TEST COMPLETE` |

After stage 7 copy `native-catalog.xml` from the mod folder to `data/`, re-run stages 4 and 5, and rebuild the mod
if you changed `mod/`. The installer copies the DLL and the four plan files into the mod folder each time, enables
only its own mod and backs up the game's settings file in `build/`.

Two stages need consent before they start. Stage 2 downloads about 217 MB for Mountain View: ask first, and only after
preflight's `cache` check passes. Every stage that says `--request ... then launch` is two actions under one consent,
described next.

## Launching the game

Show the user the commands and the expected duration, and get a yes first. The yes covers both steps, because the
installer copies the DLL and plan files into the game's mod folder, enables the mod in the game's settings (backed up
in `build/`) and queues `request.txt`, and the next game start of any kind carries that request out. So queue and
launch back to back, never queue and wait. The installer refuses to run at all while a request is already waiting, before
it copies or changes anything; preflight's `pending-request` shows one without touching it. If one is waiting, say what
it is and ask before removing it. If the launch is declined or fails to start after queuing, tell the user, and remove
the stale `request.txt` only with their go-ahead. Before a launch that saves, list the saves
(`ls -l "$HOME/Library/Application Support/Colossal Order/Cities_Skylines/Saves"`): the importer names a save with the
second and does not check that the name is free, so afterwards every file listed before must be unchanged and a new
save must be the only addition. That detects a replaced save and cannot prevent one; a clash needs two saves in the same
second, so it is unlikely.

The game must be fully quit, and Steam running. Start the command as a background process and poll the log; do not
block on it.

```bash
SteamAppId=255710 SteamGameId=255710 caffeinate -dimsu \
  "$HOME/Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app/Contents/MacOS/Cities" \
  -noWorkshop -screen-fullscreen 0 -logFile "$PWD/build/game-build.log"
```

`caffeinate -dimsu` keeps the Mac awake for an unattended run. Keep it after the two `Steam...` assignments: placed in
front of them it would try to run `SteamAppId=255710` as a program, and the launch would fail after the request was
queued. Each request is consumed as the game starts and the game quits itself when the request finishes, so one launch
is one request.

## Watching a run

`run.log` in the mod folder holds one line per event, `<ISO 8601 time>Z <message>`, and the previous launch's log
is archived into `logs/`, so it always describes the current launch.

```bash
LOG="$HOME/Library/Application Support/Colossal Order/Cities_Skylines/Addons/Mods/<mod folder>/run.log"
tail -n 5 "$LOG"
grep -E "INITIALIZATION READY|BUILD COMPLETE|SAVED|CHECKPOINT|RELOAD VERIFIED|COMPLETE" "$LOG"
pgrep -x Cities > /dev/null && echo running || echo exited
```

| Line | Meaning |
|---|---|
| `Starting <mode>` | the request was read and consumed |
| `Loading saved city: ...` or `Level loaded: NewGame` | the game is in the right city |
| `INITIALIZATION READY: request build again in a fresh game process` | the seed is saved; repeat the build request |
| `BUILD COMPLETE: buildings=..., residents=..., roads=...` | construction finished; the check and the save follow |
| `SAVED <path> (<n> bytes)` | the playable save was written |
| `INTEGRATION CHECKPOINT ONLY: verification failed` | the final check failed, so only a diagnostic checkpoint was saved (below) |
| `RELOAD VERIFIED` | a separate `verify` run reloaded the save and passed every gate; it also deletes a stale `error.txt` |

`error.txt` in the mod folder is written when a run throws, and an earlier run's file can remain, so compare its
time with this launch. Report progress to the user every few minutes, and say what has not finished.

## When a run fails

Nothing retries silently: the request is gone. Read `error.txt` and the end of `run.log`, decide which stage failed
from the lines above, fix the cause in the plan or the importer, and request again. A failed final check saves a
**checkpoint** named `<prefix> Integration <timestamp>`: a diagnostic copy, never a delivery. `integrate` and
`settle` resume it for targeted repairs and `diagnose` exports tables without saving.

The exception is a request the importer refuses before it consumes it, such as a soak shorter than 4,096 frames. It logs
`ERROR: Unknown request`, leaves the game at its main menu and keeps `request.txt`, which runs again at the next launch.
The installer rejects a `--frames` outside 4,096 to 4,294,967,295 before it changes anything, so what remains is a
request queued by hand or by an older installer. Ask the user to quit the game, say that you will delete `request.txt`
from the mod folder, and do it only after their yes.

| Request | Use it for |
|---|---|
| `verify` | prove a saved city: reload it, advance at least 16,384 frames, check every gate, photograph; saves nothing |
| `settle`, `integrate` | repair a checkpoint, then verify |
| `diagnose` | export diagnostic tables from a checkpoint; saves nothing |
| `crime`, `airport`, `metro` | read-only soaks (`--frames N`, 4,096 to 4,294,967,295); `airport` adds the plan's airport to the recorded save, which must have none; `metro` adds the plan's metro to a recorded save without one and soaks an existing one |
| `terrain` | apply a corrected heightmap after `prepare_geography.py --terrain-only`, saving a new copy |
| `repair`, `audit`, `lots` | the Mountain View corrections of the early rounds; read `docs/mod-requests.md` before using them |

Never load a second city in the game while a request is running, and never run the installer with the game open.
