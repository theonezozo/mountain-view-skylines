# Build your own city

This repository ships a [GitHub Copilot skill](../.github/skills/city-to-skylines/SKILL.md), `city-to-skylines`, that
guides an agent through building a playable Cities: Skylines save of another real place. Paths in code spans are
relative to the repository root.

## What to expect

The generator is a worked example, not a configurable tool: Mountain View is written into it. A new city is a fork
plus adaptation, done in rounds with you watching. Mountain View took seven, and **no other city has been built this
way yet**. The agent agrees a tier with you first:

| Tier | Contains |
|---|---|
| 1 | Terrain, roads, buildings and zoning; the services OSM maps (fire, police, schools, hospitals, libraries, parks); and a small hand-placed utility core (power, water, sewage, waste, deathcare) |
| 2 | A railway with its stations |
| 3 | An airport, a bus depot, a metro, and extra police, waste, power and water found by soak tests |

Start with Tier 1, which is still real work: the importer builds only the pipe and line grids, so the agent has to place
the power, water and sewage plants, and its final check has Mountain View's thresholds in it (25,000 citizens, for one),
which the agent scales to your city with you. You need a Mac with Steam and the 2015 game (not Cities: Skylines II),
Python 3.9 or newer, GitHub Copilot with skills, and time: each game run is minutes to an hour on your Mac, and the
playing and fixing rounds are yours. The playable area is 9.6 km square, so a large city means choosing a core.

## Install the skill

1. **Open this repository.** Clone it, start Copilot in the clone, and the skill in `.github/skills/city-to-skylines/`
   loads on its own. `/skills list` should show it; `/skills reload` picks up a fresh copy.
2. **For every project.** Copy the folder into your personal skills:
   `mkdir -p ~/.copilot/skills && cp -R .github/skills/city-to-skylines ~/.copilot/skills/`. The agent then offers to
   clone this repository when you start from another directory.
3. **With the GitHub CLI** (a preview feature):
   `gh skill install theonezozo/mountain-view-skylines city-to-skylines --allow-hidden-dirs --scope user`.
   `--allow-hidden-dirs` is needed because the skill lives under `.github/`.

## Start a project

```text
/city-to-skylines Zurich, Switzerland
Use the city-to-skylines skill to recreate the old town of Edinburgh as a Tier 1 city. I own the base game and After Dark.
Use the city-to-skylines skill to check whether my Mac is ready.
```

| Phase | What happens | Where it asks you |
|---|---|---|
| 0 Interview | Place, tier, DLC, data, time, privacy, where to work | Everything, in one round |
| 1 Workspace | Branch or fork, environment check, baseline tests | Where to work (a local clone creates nothing remote, a fork does); before creating a branch; before installing anything |
| 2 Area and data | The centre on the grid, elevation, map and GIS downloads | Which GIS fallback to use; before the first download |
| 3 and 4 Adapt and test | Replace Mountain View's assumptions; the plan stage runs in about two minutes | When a choice changes how the city looks |
| 5 Build | Compile the mod, probe your game's assets, seed, build | **Before every installer run and game launch**, as one step: the installer queues the request that the launch carries out |
| 6 Verify | A separate run reloads the save and checks every gate | Before the launch |
| 7 Play and fix | You load the save and describe what you see | You lead |
| 8 Deliver | `deliverables/`, README, limits and data notices | Before any commit, push or pull request |

## Giving feedback

Describe what you see in plain words: "the trains are empty", "a power cut in the north", "this road just stops".
Do not diagnose. The agent turns each observation into a hypothesis, tests it at the cheapest layer and delivers a
new save version; it never overwrites an old one.

## Where things go

- Generated saves land in `~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/`. Load one with
  **Load Game**, as described in [Playing](playing.md).
- The importer's log and reports are in its folder under `Addons/Mods/` in the same data folder.
- Verified deliveries go to `deliverables/<name>-v<N>/` with their checksums and reports.

## Helpers you can run yourself

```bash
python3 .github/skills/city-to-skylines/scripts/preflight.py --repo .       # is this Mac ready? read-only
python3 .github/skills/city-to-skylines/scripts/area.py --lookup "Zurich"   # centre and OSM boundary relation
python3 .github/skills/city-to-skylines/scripts/area.py --lat 47.3769 --lon 8.5417
```

The first needs a checkout with a .NET SDK in `.tools/dotnet` and a `.venv` to pass every check; its output says what is
missing, and it also checks that a download cache belongs to the area and the grid you are working on. The second asks
OpenStreetMap's Nominatim service once.

## Status and limits

- **Verified:** the helper scripts and their tests (`tests/test_skill.py`), the skill's structure with
  `gh skill publish --dry-run`, a local install with `gh skill install --from-local`, and, in a scratch clone, that the
  plan stage regenerates Mountain View's plan from cached inputs and tolerates empty street and zoning layers.
- **Not verified:** a city other than Mountain View, an agent session actually loading the skill in a fresh clone,
  `gh skill install` from GitHub, and Windows or Linux.
- **Honest limits:** the importer's Mountain View assumptions are listed in the skill's
  [adaptation reference](../.github/skills/city-to-skylines/references/adapting-to-a-new-city.md). Buildings are the
  game's stock assets, so a city's look is approximate (see [Accuracy limits](accuracy-and-limits.md)). Extra police,
  waste, power and water come from soaks, not from data. The importer's final check carries Mountain View's numbers
  (25,000 citizens, garbage-truck and hearse capacity of 200 and 80, eight coastal sample points on its bay shore) and it
  has one sea level, with a sea taken from SRTM only north of a fixed line, so a high city, an elevated lake or a coast
  elsewhere needs the terrain re-based.
- **What would make it turnkey:** a per-city profile holding the centre, boundary, GIS layers, zone crosswalk and
  optional features, so that adapting means filling in a profile and not editing the generator.

## Legal

Data keeps the terms of its sources ([Data sources and attribution](data-sources.md)): credit OpenStreetMap
contributors, honour your city's GIS terms, and never ship the game's assemblies. This project is unofficial and not
affiliated with Paradox Interactive or Colossal Order.
