# Importer requests

The importer does nothing until it is asked. `python3 scripts/install_mod.py --request <name>` copies the
compiled mod and the generation plan into the game's mod folder, enables the mod and writes a one-shot
`request.txt` there. The next launch of the game (the command is in [Rebuilding](rebuilding.md)) consumes the
request and carries it out. Only one request can be pending at a time, and the game has to be fully quit while
the installer runs. `--frames N` sets the length of a soak and applies to `crime`, `airport` and `metro` only.

| Request | What it does | Details |
|---|---|---|
| `build` | Builds the city from the generation plan and saves it under a unique timestamp | [Rebuilding](rebuilding.md) |
| `probe` | Initializes a fresh empty city and exports the installed prefab inventory | [Probe and verify](#probe-and-verify) |
| `verify` | Reloads the recorded city, checks it after at least 16,384 more simulation frames and photographs it; saves nothing | [Probe and verify](#probe-and-verify) |
| `repair` | Aligns the recorded city's supplemental service buildings with their road, restores native utility elevations and connects facilities to the distribution junctions | [Repair](#repair) |
| `integrate` | Resumes a failed integration checkpoint for targeted repairs and repeats the native checks | [Integration checkpoints](#integration-checkpoints) |
| `settle` | Resumes the same checkpoint and runs a shorter service check before verification | [Integration checkpoints](#integration-checkpoints) |
| `diagnose` | Loads the integration checkpoint, exports diagnostic tables and saves nothing | [Integration checkpoints](#integration-checkpoints) |
| `crime` | Runs the recorded city read-only and records its crime state | [Crime soak](#crime-soak) |
| `airport` | Adds the plan's airport to a city that has none and runs it read-only | [Airport soak](#airport-soak) |
| `metro` | Runs the city's metro read-only, adding the metro first to a city that has none | [Metro soak](#metro-soak) |
| `terrain` | Applies a corrected heightmap to the recorded city and saves a new copy | [Terrain-only correction](#terrain-only-correction) |
| `audit` | Exports a read-only native zoning inventory | [Audit and lots](#audit-and-lots) |
| `lots` | Also restores the coast and fits incompatible imported growables to native zone cells | [Audit and lots](#audit-and-lots) |

## Probe and verify

`--request probe` only initializes a fresh empty city and exports the installed
prefab inventory. `--request verify` reloads the recorded generated city and
checks its contents after at least 16,384 more simulation frames, recording native
overview, downtown, and Shoreline screenshots plus close-ups of the three freeway
interchanges, the Southbay/Central Expressway overpass, the
downtown station, the railway's level crossing at Rengstorff Avenue, Shoreline
Boulevard's overpass above Central Expressway, Moffett Federal Airfield, the bus depot in VTA's North
Division yard, and the metro: a station entrance in Downtown Mountain View, one in Moffett Park, the
whole tunnel from above in the underground view, and the first train in that view. It makes no zoning,
power or road repairs and saves nothing: it
only waits for the game's pending path calculations and electricity grid before
checking, so a pass shows the saved city is sound as delivered. Its checks include that no active building
has a disabled network node (`verification-nodes.tsv`; see the [seventh correction round](rounds/07-vta-metro.md#a-defect-the-first-soak-found)). Both exit when
finished.

## Repair

The targeted `--request repair` aligns the recorded city's supplemental service buildings
with their road, restores native utility elevations, and connects facilities
to the ordinary distribution junctions. The old version-1 repair supplies a
central utility campus; version 2 instead uses its catalogued regional roadside
facilities and never creates that campus. Water/wastewater budgets are set to
125% day and night. Treatment sites use the native outlet offset and water-search
radius, and foundation grading preserves their existing receiving water.
Mapped water bodies and each treatment outlet's receiving water retain their
target level while accepting treated effluent.
Station approaches use smooth curves with small, nonzero switch angles.
The game's cyclic junction ordering is checked as well as graph connectivity:
exactly coincident fork tangents can look connected while blocking native routes.
Train stops select their intended platforms explicitly. Route checks wait for
the native pathfinding workers and consume their actual results; a queued path
is not treated as either a successful connection or a definitive failure.
Bulk construction is finalized against the
native simulation clock without advancing the displayed city date; verification
counts only the real simulation frames that follow. A new timestamped save is
written only after the city passes service checks, without overwriting the original.

## Integration checkpoints

A failed final build check saves a separately named **Mountain View Integration**
checkpoint and leaves `save-name.txt` unchanged. This is diagnostic work, not a
playable deliverable. `--request integrate` explicitly resumes that checkpoint
for targeted street-overlap, rail-switch, lot, utility, water-level, and
planned-transit repairs and repeats the native checks;
`--request settle` resumes the same checkpoint, applies any newly planned
supplemental waste sites, and runs a shorter 4,096-frame service check before
verification. Both requests leave the delivered save untouched if verification
fails.
Transit recovery replaces only the three named routes in the [generation plan](generation-plan.md).
Deathcare diagnostics record waiting-building timers, dead citizens, incoming
hearses, and the fleet's actual destinations and path states before and after
the integration run.
`--request diagnose` loads the integration checkpoint, probes native directed
train-lane paths, service coverage, fleet utilization, road traffic, and water
levels, exports `diagnostic-*.tsv`, and exits without
saving. It does not replace the delivered city.

## Crime soak

`--request crime [--frames N]` loads the recorded city and runs it read-only for N
simulation frames (default 98,304: 34 to 50 minutes of real time after the load,
depending on the number of police cars) and saves nothing. Every 4,096 frames it
records, in `crime-timeline.tsv`, the buildings
that show the crime notice, the crime buffer per citizen in bands, police cars by state,
jail occupancy, unemployment and happiness; at the start and at the end it writes
per-station and per-building detail (`crime-{start,end}-{stations,buildings}.tsv`:
distance to the nearest headquarters, buffer, whether a car is already on its way).
An optional `crime-experiment.tsv` in the mod folder applies what-if changes to the
soaked city only, one tab-separated line each: `station <prefab> <x> <z> <angle> <name>`,
`remove <name>` or `budget <service> <percent>`. Delete it before measuring a city as
delivered.

## Airport soak

`--request airport [--frames N]` loads the recorded city, which must have no airport (the
version-4 save qualifies; the version-5, version-6 and version-7 saves already have one and are refused), adds the plan's
airport roads and building with the build's own routines, and runs it read-only for N simulation
frames (default 16,384: about five minutes of real time at speed 3) and saves nothing. Before the
soak it lets the game settle for three rounds of 2,048 frames: after the first it links the
airport to the airplane connection, and after each of the others it settles the connection paths.
It then writes `airport-audit.tsv`, `airport-outside.tsv` and the path diagnostic
`airport-paths.tsv`. During the soak it samples every plane each 64 frames into
`airport-timeline.tsv` (a row whenever the number of planes, or of planes flying, landing, taking
off, stopped or waiting, changes, and at least every 1,024 frames), redirects the first plane
waiting at the outside stop to the airport's stop to force a landing, and photographs the airfield
at the start, at the first landing and boarding, and a quarter, half and three quarters of the way
through. It audits the airport again at the end (`airport-audit-end.tsv`,
`airport-outside-end.tsv`) and exits.

## Metro soak

`--request metro [--frames N]` loads the recorded city and runs its metro read-only for N simulation
frames (default 16,384; at least 4,096) and saves nothing. A city with no metro (the version-6 save
qualifies) first gets the plan's six station entrances, its tunnel and its line, built with the
importer's own routines; a city that already has its metro (the version-7 save, which logs `The saved
city already has its metro`) is soaked as it is. Either way the run starts by auditing the network nodes
of every active building and writing the census of disabled ones to `metro-nodes.tsv`. Before the soak
it lets the game settle for two rounds of 2,048 frames, settling the line's paths after each, audits the
metro without requiring trains (`metro-audit.tsv`) and photographs the entrances in Downtown Mountain
View and Moffett Park. The soak starts at midday; every 64 frames it samples every metro train, the
passengers aboard them, the passengers aboard every other passenger train (the log calls them `Caltrain
riders`) and the citizens waiting at a metro stop into `metro-timeline.tsv` (a row whenever the trains'
states change, and at least every 1,024 frames, so the passenger counts are in the rows that are kept but
do not trigger one). At the end it settles the paths again, audits with trains required
(`metro-audit-end.tsv`), logs `Metro passengers: peak riders=…`, photographs the whole tunnel in the
underground view and the first train, and exits. A fault in that last audit, or a soak in which no
passenger ever boards a metro train, fails the run and writes `error.txt`; the first audit's fault count
is only logged.

## Terrain-only correction

For a terrain-only correction, `.venv/bin/python scripts/prepare_geography.py
--terrain-only` preserves the existing street graph and building sites.
Then `python3 scripts/install_mod.py --request terrain` applies the corrected
heightmap to the recorded city on the next automated game launch, refreshes
native terrain geometry, reuses existing water sources, and removes obsolete
trees from restored lakebeds. The water-floor buffers are synchronized before
resetting surface water, avoiding artificial flood waves from gradual
terraforming. It saves a new copy only after checking services, flooded buildings,
seven coastal land samples, and the presence of water in Shoreline Lake.
`verification-coast.tsv` records the measured ground and water levels.

## Audit and lots

`--request audit` exports a read-only native zoning inventory. `--request lots`
also restores the coast and fits incompatible imported growables to actual
native zone cells, retaining their building IDs and residents where possible.
The original delivered repair fitted roughly 4,000 lots and omitted five that
had no collision-free native placement nearby. Version-2 checks require at least
99% residential-building retention over 16,384 reload frames, no electricity,
water, road-access, garbage, or deathcare warnings, and no conflicts with the
official-zone crosswalk. They also require connected native roads, accessible
services, correctly typed named assets, and complete bus/train routes with
ready paths and actual vehicles.
`deliverables/v2/saved-city-report.txt` describes the saved state;
`deliverables/v2/reload-verification.txt` describes its separate reload run.

## Matching generation plan

Only run repair/terrain/lots/verify with the matching [generation plan](generation-plan.md) installed
(`install_mod.py` copies `city.xml`, `terrain.raw`, `zoning.raw` and
`zone-target.raw` into the mod folder).
The original delivered backup can be loaded normally without running the importer.
