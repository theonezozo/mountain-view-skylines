# Pitfalls

What went wrong in Mountain View, and the traps in the tooling and the data. Expect your city to hit the same classes
of problem; every one was found by a check, not by looking at the city. Sources are in `docs/rounds/`.

## How Mountain View failed, round by round

| Failure | What happened | What to do instead |
|---|---|---|
| Crossings and dead ends (round 2) | Edges crossed without sharing a node, dead ends stopped a few metres short of a street, and roads stacked | Classify every crossing: flat ones and near dead ends become junctions, grade-separated ones become overpasses with clearance and grade limits. Test that every road can be entered from the map edge and left again the way traffic flows |
| A divided road counted twice (round 2) | The official centerline of Central Expressway ran between its two OSM carriageways and stacked three roads on one corridor | Where OSM maps both carriageways, drop the official centerline (`CARRIAGEWAY_ROADS`) |
| Workplaces too grand (generation plan) | Starting growables at level 2 created offices and industry whose service needs their neighbourhoods could not meet | Start at the lowest fitting level and let the simulation upgrade them |
| Crime (round 3) | Twelve police stations were too few and too concentrated; every patrol car was out and crime notices kept rising | Crime comes from every building, not only homes. Size police from a soak of the settled city, not from a guess |
| Bridges where there were none (round 4) | Every road over the railway was a raised deck: all 18, of which eight (Rengstorff Avenue and seven mapped `railway=level_crossing`) should be at grade | Use the OSM level-crossing tag to give road and track one shared node |
| A welded junction (round 4) | A street bridge over a freeway, drawn flat, became a six-way junction and lifted the whole junction 7 m | Treat a street bridge over a freeway-class road as one span |
| One airport prefab (round 5) | The game has a single fixed `Airport` lot, so Moffett's two long runways cannot be reproduced | Say so in the limits page |
| An ambiguous lookup (round 6) | The depot stood beside the downtown Transit Center instead of at VTA's North Division yard, and a tag lookup could not have found the right one: the data holds several `depot=bus` polygons | Name the OSM ids and fail loudly if they are missing |
| A metro that carried nobody (round 7) | Station nodes stayed disabled because buildings were made active without a state refresh, and every audit still passed | Create buildings only through `CityBuilder.Building()` and assert riders above zero |
| A feature the game cannot do (round 7) | The installed game loads no tram or light-rail asset | Read the native catalog before promising a feature |

Rules that came out of it: resolve geometry in the plan, where a test takes seconds; keep growth honest by starting low;
size services by soak, not by guess; and fail loudly on missing data instead of placing something plausible.

## Tooling traps

- **One-shot requests.** `install_mod.py --request <name>` writes a `request.txt` that the game consumes as it starts. A
  failed run is never retried, and only one request can be pending.
- **Requests are checked before anything is installed.** The installer refuses to run while a request is pending, and
  refuses a soak `--frames` outside 4,096 to 4,294,967,295, before it copies a file or edits the game's settings. A
  request that was queued anyway (by hand, or by an older installer) is carried out at the next game start of any kind,
  and one the importer refuses stays pending and blocks the installer. Tell the user before removing it
  ([pipeline](pipeline.md#when-a-run-fails)).
- **Save names.** `<prefix> <yyyyMMdd-HHmmss>` in local time; the importer does not check whether that name exists, so
  list `Saves/` before and after a launch that saves ([pipeline](pipeline.md#launching-the-game)).
- **Two launches for the first build.** The first `build` saves an empty seed and quits. Repeat it after
  `INITIALIZATION READY`.
- **Sleep kills runs.** A Mac sleep trips the driver's 600-second per-step deadline. Start the game through
  `caffeinate -dimsu`, placed after the `SteamAppId=...` assignments ([pipeline](pipeline.md#launching-the-game)).
- **C# 5 only.** The mod is compiled with `/langversion:5`: no `?.`, no `$"..."`, no `nameof`, no `=>` members, no `out var`.
- **The game must be fully quit** before the installer runs, and no second city may be loaded during a request.
- **Name guards.** A half-renamed city makes the importer refuse its own seed; see
  [adapting](adapting-to-a-new-city.md#rename-the-city-consistently).
- **No railway, no build.** `ConnectTrainStations` throws without a rail corridor, and no plan test can see it.
- **Fixed photographs.** `verify` photographs Mountain View coordinates; in another city the pictures show nothing useful.
- **Scale.** Mountain View's 18,234 buildings and 30,949 road segments are already a large city for this game. Compare
  your plan's counts with them, and expect trouble well above them.

## Data traps

- **OSM refuses big boxes.** The map call returns HTTP 400 above 50,000 nodes, and a 1,920 m box over a dense city
  centre can pass that. `area.py --split 2` (or higher) prints the smaller boxes, but nothing uses them yet: change the
  5 x 5 loop in `fetch_geography.py` to iterate them (same `osm-<row>-<col>.xml` names, and write `data/sources.json`
  from the same list), declare `OSM_SPLIT = <n>` beside `CENTER_LAT` so that preflight's `cache` check knows the grid,
  and change the `!= 26` check in `load_osm` to the new count. `download` retries only 429, 502, 503 and 504, so a 400
  fails at once, and the boxes fetched before it stay cached under names the new grid reuses for different boxes: with
  the user's yes, move the cached `osm-*.xml` files aside before the first download at a new split.
- **Cached files are reused by name.** `download` never checks a file's area, so a `data/cache/` left from another city,
  or from a download at another split, is taken for this one, and `data/sources.json` then records the new URLs for the
  old data. Preflight's `cache` check catches both.
- **The downloader ends with Mountain View's layers.** `main` calls `fetch_planning`, which writes Mountain View's
  zoning, centerlines and attribution into `data/planning/`
  ([adapting](adapting-to-a-new-city.md#data-that-is-not-there)).
- **One sea level.** Lakes above the sea become pits, and the sea comes from SRTM alone: it is carved only where SRTM
  is under 0.6 m and z is above 2,200 m, which is Mountain View's bay. Mapped water areas of at least 1,500 m2 are
  carved wherever they lie, but the open sea is not an area, so a coast elsewhere gets none. Smoothed heights are
  clipped at 983.98 m ([adapting](adapting-to-a-new-city.md#one-sea-level)).
- **Overpass failed for us.** Earlier attempts returned HTTP 406 and server errors. A descriptive User-Agent, or a
  regional extract, may work; it is untested.
- **Elevation voids.** `make_terrain` stops on an unfilled void inside the area. Above about 59 degrees SRTM runs out.
- **Boundaries.** A relation whose outer ways do not close polygonises to nothing; `load_osm` rejects a boundary under
  20 km2. Fix the check for a small town, and check the relation in an OSM viewer first.
- **Data moves.** OSM changes daily, so a fresh download will not reproduce your last plan. Keep `data/cache/` while
  you iterate and record what you used in `data/sources.json`.
