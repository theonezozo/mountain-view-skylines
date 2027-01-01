---
name: city-to-skylines
description: "Build a playable Cities: Skylines (the 2015 game, CS1, not Cities: Skylines II) save of a real city, town or neighbourhood from OpenStreetMap, open elevation data and municipal GIS, by adapting the Mountain View reference generator and importer mod in this repository. Use when the user wants to recreate, replicate, import or generate a real place as a Cities: Skylines city or .crp save, to reuse this repo's plan generator and C# mod for another city, or to verify and repair such a build. Runs an interview, environment preflight, area and data setup, generator adaptation, build, verification and play-and-fix rounds on macOS with Steam. Needs a Mac, the owned game and hours of unattended game time."
license: MIT
compatibility: "macOS with Steam and Cities: Skylines 1 (tested with 1.21.2-f5), Python 3.9 or newer, a .NET 8 SDK for the mod build, and network access to OpenStreetMap and elevation servers. Windows and Linux are untested."
metadata:
  author: theonezozo
  version: "0.1.0"
  reference-city: "Mountain View, California"
---

# City to Skylines

Turn a real place into a playable Cities: Skylines (CS1) save. This repository is the reference implementation: a
Python generator turns public map data into a plan for Mountain View, California, and a C# mod, compiled against the
player's own game, builds that plan through the game's API and saves it. This skill carries the method to another city.

Paths in code spans are relative to the repository root. `$SKILL` is the folder that holds this file:
`$SKILL/scripts/area.py` is this skill's helper, `scripts/fetch_geography.py` is the generator's. Nothing sets `$SKILL`
for you and each command may run in a fresh shell, so resolve it once and put the absolute path into every command:

```bash
SKILL=; for d in .github/skills .claude/skills .agents/skills ~/.copilot/skills ~/.agents/skills ~/.claude/skills; do
  [ -f "$d/city-to-skylines/SKILL.md" ] && { SKILL=$(cd "$d/city-to-skylines" && pwd); break; }; done; echo "$SKILL"
```

If it prints nothing, ask the user where the skill is installed.

## Set expectations first

The generator is a worked example, not a configurable tool. Mountain View is written into it: the centre, the
boundary relation, the municipal GIS server and its zoning codes, three Caltrain stations, an airfield, a bus depot, a
metro line and about 80 service buildings at fixed coordinates that soak tests asked for. A new city is **a fork plus
adaptation, done in rounds with the user watching**. Mountain View itself took seven. No other city has been built
this way yet, so say that you are the first and report surprises. Agree a tier before starting:

| Tier | Contains | Needs |
|---|---|---|
| 1 | Terrain, roads, buildings and zoning; the services OSM maps (fire, police, schools, hospitals, libraries, parks); a hand-placed utility core (power, water, sewage, waste, deathcare) | OSM and elevation; official zoning if the city has it; a rule that places the utility core |
| 2 | A railway with its stations | Rail in OSM |
| 3 | An airport, a bus depot, a metro, and extra police, waste, power and water found by soaks | Real data for each, and several rounds |

Recommend Tier 1, then add tiers in later rounds. Even Tier 1 needs two things no map supplies: the utility core,
because the importer builds only the pipe and line grids, and verification thresholds sized to your city
([adapting](references/adapting-to-a-new-city.md#verification-fixtures)). The playable area is 9.6 km square on a
17.28 km map, so a larger city needs a chosen core. Preparing and adapting is agent work; every game run is minutes to
an hour of the user's Mac, unattended.

## Ground rules

1. **Ask before every installer run and every game launch, as one step.** The installer copies files into the game's
   data folder, enables the mod in the game's settings (backed up in `build/`) and queues a request that the next game
   start carries out. Say how long the launch takes and that the user should leave the game window alone.
2. **Never touch the user's game or saves** beyond what the installer does. If `Cities` is running, ask the user to quit
   it; never kill it. Generated saves are named with a timestamp and the importer does not check that the name is free,
   so list the `Saves/` folder before a launch that saves and check afterwards that every file already there is
   unchanged. That detects a replaced save and cannot prevent one (a clash needs two saves in the same second, so it is
   unlikely). Never overwrite, move or delete a save you did not make.
3. **Requests are one-shot.** `scripts/install_mod.py --request <name>` is consumed at launch and a failed run is never
   retried silently. Read `run.log` before requesting again. Before it changes anything the installer refuses to run
   while a request is waiting, and refuses a soak's `--frames` outside 4,096 to 4,294,967,295
   ([pipeline](references/pipeline.md#when-a-run-fails)).
4. **C# 5 only** in `mod/*.cs` (`/langversion:5`): no `?.`, `$"..."`, `nameof`, `=>` members or `out var`.
5. **Create every building through `CityBuilder.Building()`.** It enables the building's network nodes; anything else
   leaves stations disabled and trains empty.
6. **Rename the importer's name guards together; never delete them.** They stop it touching any other city.
7. **Never claim success from silence.** Zero warnings count only with frames advanced and activity above zero
   ([verification](references/verification.md)).
8. **Public data only, with attribution** ([data and licences](references/data-and-licences.md)).
9. **Keep local files out of git:** `.tools/`, `.venv/`, `data/cache/`, `build/`, game assemblies, the user's saves.
10. **Ask before creating a branch, committing, pushing or opening a PR.** Making a repository public, force-pushing
    and rewriting history need the user's explicit approval.
11. **Ask what must stay out of the repository** (a home street, an address, a personal email), never write it
    yourself, and scan for it before anything is published.
12. **Show a command before running an installer.** Download a script, tell the user what it does, then run it; never
    pipe a download into a shell.

## Workflow

### 0. Interview

The user may already have named a city (`/city-to-skylines Zurich`). Before asking, say in plain text what the tiers
mean and what each phase costs, then ask everything in one round (use the `ask_user` tool if you have it):

- **Place**: its name and which part of it to build. `python3 "$SKILL/scripts/area.py" --lookup "<name>"` finds
  candidates, their centres, OSM boundary relations and how much of the 9.6 km square each fills.
- **Tier**: 1 recommended.
- **Game**: which DLC the player owns. It changes which native assets exist.
- **Data**: does the city publish open GIS street centerlines and zoning? "Not sure" means you search.
- **Time**: how much unattended game time per session.
- **Publishing and privacy**: private or public in the end, and anything that must stay out of the repository.
- **Where to work**: a branch `city/<name>` in this clone, or a fork.

Never guess the place or the tier. Defaults are fine for anything the user declines to answer.

### 1. Workspace and preflight

1. If the current directory is not a checkout of the reference repository (there is no `scripts/prepare_geography.py`),
   ask where to work, and wait for a yes before cloning: name the folder and say the download is about 130 MiB (the
   repository carries seven saves). `git clone https://github.com/theonezozo/mountain-view-skylines <folder>` makes a
   local copy and creates nothing remote; `gh repo fork ... --clone` creates a public fork on the user's GitHub account,
   so use it only when they ask for one.
2. Propose the branch or fork and wait for a yes. Do not develop on the reference city's branch, and leave other
   cities' `deliverables/` alone. Work in a clone whose `data/cache/` is empty or already yours.
3. Run `python3 "$SKILL/scripts/preflight.py" --repo .` ([prerequisites](references/prerequisites.md)). Fix each FAIL in
   order, explaining it and asking before installing anything. Re-run until there is none.
4. Baseline before any change: `.venv/bin/python -m unittest discover -s tests` passes and
   `python3 scripts/build_mod.py` compiles. If either fails, the environment is wrong; stop and fix that first.

### 2. Area and data

1. Confirm the place with the user. Give them an OpenStreetMap link to the centre
   (`https://www.openstreetmap.org/#map=13/<lat>/<lon>`) so they can see what the square covers.
2. `python3 "$SKILL/scripts/area.py" --lat <lat> --lon <lon>` prints the 25 OSM boxes, the elevation tiles, the
   constants it replaces and warnings. A dense centre needs `--split 2` or more, because the OSM map call refuses more
   than 50,000 nodes per box, and the downloader must then be changed and declare its grid as `OSM_SPLIT`
   ([pitfalls](references/pitfalls.md#data-traps)).
   Ask about the altitude as well: the importer has one sea level, so a high city or a lake above the sea needs the
   terrain re-based ([adapting](references/adapting-to-a-new-city.md#one-sea-level)).
3. Decide the data **before** downloading anything. Find the city's street and zoning layers, or choose a fallback with
   the user ([adapting](references/adapting-to-a-new-city.md#data-that-is-not-there)): it changes how the city looks.
4. Edit `scripts/fetch_geography.py`: the centre, the elevation tile names, your User-Agent and the city's GIS service
   and layers. Its `main` always ends by downloading Mountain View's layers, so for a fallback remove that call.
   Generalise `make_terrain` and point `load_osm` at your boundary file. Run preflight again: its `cache` check must
   pass, or the downloader will quietly reuse another area's tiles.
5. **Ask before downloading.** Say what: about 25 OpenStreetMap requests one second apart, the elevation tiles and the
   city's layers (217 MB for Mountain View). Then create the cache folder and fetch the boundary with
   `mkdir -p data/cache && curl -fSL https://api.openstreetmap.org/api/0.6/relation/<id>/full -o data/cache/<name>-boundary.xml`
   (the name that `load_osm` reads) and run `python3 scripts/fetch_geography.py`.

### 3. Adapt the generator

Follow [adapting](references/adapting-to-a-new-city.md): the table of where Mountain View is written in, the rename
procedure, the verification fixtures and the tier switches. The method is to **peel the hard stops**: run
`.venv/bin/python scripts/prepare_geography.py` (about two minutes), read the first error, remove or generalise that
assumption, and run again. Start with Tier 1's switches, including the utility core. Do not port Mountain View's
coordinates.

### 4. Test the plan before the game

Update `tests/test_geography.py` as you replace each seam, and keep the suite green; it takes seconds. It already
checks reachability from the map edge and overpass clearance and grade. Add what your data makes necessary, such as
loops and cul-de-sacs: test the shape of the problem, not one instance. Then look at `data/layout-preview.png` and
`data/preparation-report.json` with the user: counts by category, skipped buildings, stated limits.

### 5. Build

Follow [pipeline](references/pipeline.md) from stage 6.

1. `python3 scripts/build_mod.py`. Then a `probe` launch (ask first, as for every launch): copy the mod folder's
   `native-catalog.xml` into `data/`, re-run the plan and the tests, and fix the missing native assets it reports.
2. **Ask the user**, then request `build` and launch straight away
   ([pipeline](references/pipeline.md#launching-the-game)): the first launch saves an empty seed
   (`INITIALIZATION READY`), and a second `build` launch builds the city (`BUILD COMPLETE`, then `SAVED`).
3. Run the game as a background process and poll `run.log`. Report progress every few minutes and say what is not
   finished. On failure read `error.txt` and the end of `run.log`, fix the cause, and request again.

### 6. Verify

Request `verify` ([verification](references/verification.md)). Its thresholds include Mountain View's numbers, so scale
them in phase 3 or a smaller city ends in a checkpoint. Report each check with its file and figure, and the activity
counters. Add the soaks your tier needs, `crime` first once the city has a real population. `airport` adds the plan's
airport to the recorded save, so that save must have none and must already have the airfield's ground work, and its
completion line is not a pass ([order and checks](references/verification.md#which-soaks-to-run)). Only `metro` proves
riders. A checkpoint named `<prefix> Integration ...` is a diagnostic copy and never a delivery.

### 7. Play and fix

Ask the user to load the save (`docs/playing.md`), play for a while and say what they see in plain words: "the trains
are empty", "a power cut in the north", "traffic piles up at X". Do not ask for diagnoses. Turn each observation into
a hypothesis, test it at the cheapest layer, fix it in the plan or the importer, and deliver a new save version;
never overwrite an old one. Write each round up in `docs/rounds/` in the style of the existing pages: what was wrong,
the diagnosis with evidence, the change, how it was verified, what is still not right. Read
[pitfalls](references/pitfalls.md) before the first round: it lists how Mountain View's seven went.

### 8. Deliver

Copy the verified `.crp` to `deliverables/<name>-v<N>/` with `SHA256SUMS`, the reports and the photographs. Write the
README (what it is, how to load it, how to rebuild), a limits page saying what was not reproduced
(`docs/accuracy-and-limits.md` is the model), and the data notices. Decide with the user whether this repository is a
fork of the reference or a new city's own: for the latter, remove Mountain View's generated data and deliverables and
credit the reference project. Run the privacy checks in [data and licences](references/data-and-licences.md). Then
offer a pull request or a push; do neither unasked.

## Reporting and getting stuck

At the end of each phase say what ran, the evidence (file and figure), what is still unverified and the next step with
its cost. If the same error survives two different fixes, stop, summarise what you tried and learned, and ask the user.
Never bypass a guard, raise a limit or weaken a gate to make something pass.

## Reference files

- [Prerequisites](references/prerequisites.md): the preflight checks, the time budget, where files live.
- [Pipeline](references/pipeline.md): every stage, the launch command, log markers, what to do when a run fails.
- [Adapting to a new city](references/adapting-to-a-new-city.md): where Mountain View is written in, tiers, data fallbacks.
- [Verification](references/verification.md): the gates, proving activity, the cheapest layer for a check.
- [Pitfalls](references/pitfalls.md): how Mountain View failed round by round, tooling and data traps.
- [Data and licences](references/data-and-licences.md): sources and terms, being a good client, privacy.

The Mountain View docs that these summarise: `docs/rebuilding.md`, `docs/mod-requests.md`, `docs/playing.md`,
`docs/rounds/README.md`.
