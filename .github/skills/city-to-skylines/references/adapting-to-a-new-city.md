# Adapting the generator to a new city

Mountain View is written into the generator in dozens of places and into the importer in a few. This page lists
them in the order to work through them. Paths in code spans are relative to the repository root.

## The method: peel the hard stops

The plan stage is cheap and deterministic. `scripts/prepare_geography.py` takes about two minutes for Mountain
View and, with the same cached inputs, regenerates the shipped `data/` byte for byte (only `prepared_at_utc` in the
report changes), so `git diff --stat data/` shows exactly what an edit did. Fresh downloads differ, because OSM
changes. Its failures are specific:

1. Run it on your cached data and read the first `ValueError` or `FileNotFoundError`.
2. The message names the next Mountain View assumption. Remove it, generalise it or stub it, and say which in the commit message.
3. Run it again. When it completes, read `data/preparation-report.json` and look at `data/layout-preview.png`.

Two experiments on the shipped Mountain View inputs, each a scratch clone, show what to expect:

- **No official street centerlines.** An empty `data/planning/street-centerlines.geojson` is accepted. The road
  network is then built from OSM alone (16,400 nodes and 18,445 segments, against 17,918 and 20,214 with the
  official layer) and the run goes through airport and metro planning. It stops in `make_city_sites` with
  `Essential place has no fitting real road frontage: VTA North Division - Bus Operations`. The blocker was a
  hard-coded place, not the missing layer.
- **No zoning.** Empty `zoning.geojson` and `general-plan.geojson` let the whole plan stage complete: 13,365
  buildings against 13,023, roads unchanged. Building kinds fall back to OSM tags and land use (more residential
  and offices, far less high-density residential), and `data/zone-target.raw` is all zero, so no unbuilt land is
  zoned for growth.

Neither result was loaded into the game. They show that the plan stage tolerates missing official layers, not that
the city plays well without them.

## Where Mountain View is written in

Work through the table from the top. A row's second column names the symbols to look for.

| File | Symbols | What to change |
|---|---|---|
| `scripts/fetch_geography.py` | `CENTER_LAT`, `CENTER_LON`, `CITY_GIS`, `PLANNING_LAYERS`, `fetch_planning` | The centre (`$SKILL/scripts/area.py` prints the values). The municipal ArcGIS server and the layer and field names. `main` always ends with `fetch_planning`, which raises on an empty layer and writes Mountain View's attribution into `data/planning/sources.json`: remove that call for a fallback (see below). The two elevation tile names and the 5 x 5 download loop in `main`. The User-Agent in `download`, which should name your project and give a way to contact you. `download` reuses any cached file with the same name without checking its area. |
| `scripts/prepare_geography.py` | `load_osm`, `BOUND`, `make_terrain`, `apply_surface_masks`, `main` | `load_osm` needs exactly 26 files (25 tiles and the boundary), names the boundary file and relation id, and rejects a boundary under 20 km2, which rules out a small town. `make_terrain` loops over two hard-coded elevation tiles with the row formula `38 - lats`, treats low ground north of z = 2,200 m as sea, and fixes one sea level ([One sea level](#one-sea-level)). `main` calls `plan_airport`, `plan_alignment`, `make_city_sites` and `build_tunnel` unconditionally. |
| `scripts/planning.py` | `permitted_kind`, `open_land_kind`, `Planning`, `ZONE_VALUES` | The zone crosswalk: 15 Mountain View zone codes plus general-plan codes become the five growable kinds. Rewrite it for your codes and keep `ZONE_VALUES`. `Planning` needs both layers to exist; an empty layer means no zoning. |
| `scripts/road_network.py` | `make_road_network`, `CARRIAGEWAY_ROADS`, `BOUNDARY` | Reads the official centerline fields `FULLNAME`, `ROADCLASS`, `ONEWAYDIR`, `CENTERLINETYPE` and `FeatureRepresented`. `CARRIAGEWAY_ROADS` names Central Expressway, which OSM draws as two carriageways; the road-class filter also special-cases Foothill Expressway. Hard stops: a junction of more than eight connections, a ramp cut off by the survey boundary, a missing railway corridor. |
| `scripts/stations.py` | `STATIONS`, `plan_stations` | Three Caltrain station node ids. Each lot is searched along one railway corridor. |
| `scripts/airport.py` | `RUNWAY_WAY`, `plan_airport`, `CONNECTION_STEP` | One OSM runway way id and many geometric `raise` checks. It returns `strip` and `access`, which the plan stage (`scripts/prepare_geography.py`) feeds to the zoning raster and the tree planner, so a stub must keep those keys. |
| `scripts/metro.py` | `STATIONS`, `LINE_NAME`, `plan_alignment`, `build_tunnel` | VTA's six stations and two route relations. The game's Metro needs 144 m station tracks, so each station becomes an entrance beside a street and one tunnel follows the alignment. |
| `scripts/city_sites.py` | `ASSETS`, `VTA_BUS_YARD`, `PATROL_POLICE`, `place_kind`, `place`, `make_city_sites` | `ASSETS` lists native prefab names that must exist in `data/native-catalog.xml` (a `--request probe` run writes a fresh one; copy it into `data/`). The depot sits on two named OSM ways and `make_city_sites` raises without them. Five mapped services are matched by name. About 80 supplemental police, waste, power, water and crematory sites are placed by calls to `place` at fixed coordinates, all `mandatory`, and so are the neighbouring towns' services and bus stops. `place_kind` classifies mapped places and never returns power, water or sewage: those buildings exist only because of the supplemental calls. `PATROL_POLICE` came from a citizen-weighted p-median over the settled city, so it cannot be derived before a first soak. |
| `mod/CityBuilder.cs` | `CorrectedPlan`, `ConnectTrainStations`, `Utilities`, `m_CityName` | Plans of version 2 (the only kind the generator writes) carry all geometry and facilities, so the branches with fixed utility coordinates are dead code. `Utilities` builds only the pipe and line grids: every power, water and sewage source comes from the plan's buildings. `ConnectTrainStations` throws `The surveyed Caltrain corridor is missing` when the plan has no railway, even with no stations; guard it. `CreateMetro` and `CreateTransit` return quietly when the plan has none. Ten of the twelve name guards are here. |
| `mod/MountainView.cs` | `Root`, `Name`, `m_CityName`, `m_MapName`, `CloseUps` | The mod folder, its display name, the city and map names of the empty seed, the three save-name prefixes and the `StartsWith` checks that read them back. `CloseUps` and the overview, downtown and shoreline cameras photograph fixed Mountain View coordinates for `verify`: replace them with your landmarks or empty the list. |
| `scripts/install_mod.py` | `MOD`, `DATA` | `MOD` must name the same folder as the importer's mod folder constant (Root, in `mod/MountainView.cs`). Both paths are macOS only. |
| `scripts/build_mod.py` | `GAME`, `MANAGED` | The game path (default Steam library). The output DLL name is also copied by the installer, so change both together if you rename it. |

`mod/Airport.cs`, `mod/Metro.cs` and `mod/NetworkRepair.cs` hold the other two name guards and a Shoreline and
Central Expressway crossing check; they report zero problems for a city without those names. `tests/test_geography.py`
names Mountain View places and OSM ids in about a dozen lines: update them as you replace each seam so the suite
stays green and describes your city.

## Rename the city consistently

The importer refuses to act on any city whose name is not the seed's name, so a half-finished rename stops the
build. Do not delete the guards; rename them together.

1. `grep -rn "m_CityName" mod/`: the twelve guards and the two assignments in `MountainView.cs` must all carry one new name.
2. The three save-name prefixes and the `StartsWith` checks beside them (`grep -rn "Mountain View " mod/`).
3. `Root` in `mod/MountainView.cs` and `MOD` in `scripts/install_mod.py`: one folder name, so your build never
   overwrites a Mountain View install's plan files in the game's mod folder.
4. Rebuild with `python3 scripts/build_mod.py`, then run the plan tests.

## Data that is not there

**Street centerlines and zoning** come from the city's ArcGIS REST service in Mountain View. Look for the same on
the city's open-data portal. If it has none, write the three layers under `data/planning/` as GeoJSON in WGS 84
and keep the property names the code reads (above): empty layers are accepted by the planner, as the experiments
show, and synthetic ones can be derived from OSM `highway` and `landuse`. `fetch_planning` itself raises on an empty
layer and writes Mountain View's attribution, so remove its call from `main` and write your own
`data/planning/sources.json`. State in the README which layers are official and which are derived. Ignore
`make_roads` in `prepare_geography.py`; nothing calls it.

**Elevation** is SRTM through the Skadi tiles on AWS. `area.py` lists the tiles for any centre. Each must be
3601 x 3601 big-endian 16-bit samples, and `make_terrain` stops on an unfilled void inside the area.

**Native assets** differ with the player's DLC. Run `probe` first, copy the mod folder's `native-catalog.xml` to
`data/`, re-run the plan and read the `Required functional native asset is missing` errors: they name what to
substitute in `ASSETS`.

## One sea level

The importer has one water level, 40 m. `make_terrain` smooths SRTM and stores it plus 40 (land never lower than 44),
carves the sea to 28 where SRTM is under 0.6 m and z is above 2,200 m (Mountain View's bay) and each mapped water
polygon of at least 1,500 m2 to 32, and `mod/CityBuilder.cs` puts every water source at 40. Nothing raises an error
when that is wrong for your place:

- A lake or reservoir above sea level becomes a pit about as deep as its altitude: its shore stands at altitude + 40 m,
  its bed is carved to 32 m and its water sits at 40 m.
- The sea comes only from the SRTM test, and only north of z = 2,200 m. A coast elsewhere gets no sea from it: its
  ground is plain land at 44 m. Mapped water areas of at least 1,500 m2 are carved wherever they lie, but the open sea
  is a coastline, not an area.
- Ponds under 1,500 m2 are not carved at all.
- The ceiling comes last: heights are clipped at the game's 1,023.98 m after the smoothing and the +40, so smoothed
  SRTM above 983.98 m is flattened.

For a high or inland city re-base the whole heightmap so that the main water surface sits at 40, change the sea, lake
and water-source levels together, and add a plan test that every lake bed lies below 40 and its shore above. For a
coast elsewhere replace the `zs > 2200` test with your own sea mask. Print the height range of `terrain.raw` (its
values divided by 64) before the first build.

## Verification fixtures

`Verify`, at the end of `mod/CityBuilder.cs`, runs when the build ends and again on a reload. Most of it is relative
to the plan, but some numbers are Mountain View's. A city that cannot meet them ends in an `Integration` checkpoint and
never a delivery. Re-derive each from your plan's size with the user and record why; deleting one to make a run pass
weakens a gate.

| File | Symbols | What it demands |
|---|---|---|
| `mod/CityBuilder.cs` | `Verify`, `m_finalCount`, `m_areaCount` | At least 25,000 citizens and all 25 map tiles unlocked |
| `mod/CityBuilder.cs` | `garbageTrucks`, `hearses` | At least 200 garbage trucks and 80 hearses of capacity, summed over the landfill and cemetery buildings (created garbage trucks are checked separately, and only one is needed) |
| `mod/CityBuilder.cs` | `CheckCoastalTerrain` | Eight fixed points on Mountain View's bay shore: seven must be dry land above 43 m and not wet, and the last is always tested as a lake. Replace them with points from your own plan, dry land you build on ending with one water point. An empty list turns the check off, and a city with no water must also change the lake test, or its last dry point fails |
| `mod/CityBuilder.cs` | `AuditConnections` | Road connectivity is tested from the road node nearest x = 0, z = -600. If that node sits on a disconnected fragment, the whole network is reported isolated: check it, or move the point onto your main street network |
| `mod/CrimeDiagnostics.cs` | `PoliceLoadMinimumCitizens`, `PoliceLoadPercent` | From 10,000 citizens, no police station may carry more than 12% of them |

## What each tier switches off

- **Tier 1.** In `main`, skip airport, metro and tunnel planning and keep the stub keys above. Make `plan_stations`
  return no stations when the data has no railway, and guard `ConnectTrainStations`. In `make_city_sites`, delete the
  depot, the named essentials and the Mountain View coordinate lists, and keep `ASSETS` and the loop over mapped places
  (it places the services OSM maps: fire and police stations, schools, hospitals, libraries and parks).
  Then **add a utility core**: a plan with no power, water or sewage buildings has no supply and fails `Verify`. Write a
  small rule that calls `place` for `"power"`, `"water"`, `"sewage"`, `"garbage"` and a crematory at points chosen on
  your own map (copy the arguments of the existing supplemental calls; `outside=True` puts a regional plant beyond the
  boundary), with water near each sewage outlet. Size it from the capacity and demand lines of `verification.txt`, not
  from Mountain View's counts. `Verify` also wants every populated building within `PoliceFarLimit` of a police
  station, so expect to add patrol stations after the first full build.
- **Tier 2.** Replace `STATIONS` with your stations and check that one unbranched track runs through the map.
- **Tier 3.** Each of airport, depot and metro needs OSM structures the code expects (a runway way, a depot
  polygon with a garage, light-rail relations). Adapt one at a time, with its own plan tests and its own soak, and soak
  the airport on a save built without it ([verification](verification.md#which-soaks-to-run)).

Supplemental services were found by soaks, not derived: police went from 12 to 33 stations after the crime soak and
32 waste-recovery sites were added from dispatch diagnostics (`docs/generation-plan.md`).
Do not port Mountain View's coordinates; port the method in [verification](verification.md).
