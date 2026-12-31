# Mountain View for Cities: Skylines

A native Cities: Skylines (original) recreation of Mountain View, California.
This is **not a browser mockup**: the local importer builds a city through the
installed game's own simulation API and asks the game to save a `.crp` file.

## Recreation

- Real OpenStreetMap street geometry and street names, including Castro Street,
  El Camino Real, US 101, SR 85, SR 237, and the Caltrain corridor.
- Approximately 10,900 real building sites guide the import. The delivered
  save holds 18,234 native buildings (11,323 of them homes, the rest grown by the
  simulation on zoned land) and about 65,000 citizens.
- A 17.28 km terrain map at approximately 1:1 geographic scale, with all 25
  central tiles unlocked.
- Named neighborhoods, parks, Shoreline, Googleplex, Computer History Museum,
  City Hall, El Camino Hospital, and an approximate Hangar One.
- Underground water pipes, native overhead electricity distribution, service facilities,
  water treatment, and outside highway/rail connections.
- Moffett Federal Airfield (KNUQ): the game's native Airport and its apron, with the
  runway laid over the real one, an access road, and intercity flights to the edge of
  the map (see the fifth correction round below).
- The city's one native Bus Depot, in VTA's North Division yard on La Avenida in North
  Bayshore (see the sixth correction round below).
- VTA's light rail as one native underground Metro line: the Orange Line's six stations
  inside the map, as Metro Entrances on streets beside the real ones, joined by a tunnel
  that follows the real alignment, with trains running its length (see the seventh
  correction round below).

**Accuracy limits:** architecture uses existing game models, not exact custom
models of Mountain View buildings. Buildings are fitted to the game's lot
sizes; some cannot fit and are omitted. Municipal services are supplemented
with fictional regional roadside facilities (power, water, sewage, garbage,
deathcare and police), some in neighboring towns, for playability. Outlying highway
and railway extensions are synthetic connections to the game boundary.
Imported growables are snapped to collision-free native zoning cells within
64 metres of their original placements, sometimes using smaller models. This
prevents the game from automatically demolishing mismatched imported lots.
Coastal elevation is smoothed and adjusted around mapped land use and known
roads/buildings. Mapped water multipolygons preserve Shoreline Lake; incomplete
outer Bay/slough polygons retain a simplified elevation-based shoreline.
The railway corridor carries a native Caltrain passenger line with three stations
and intercity trains (see the second correction round below). VTA light rail is a
native underground Metro, not a surface line, and each entrance stands on the nearest
suitable street rather than on the real platform (see the seventh correction round
below). The airfield is the game's fixed-size Airport placed over the middle of
runway 14L/32R, so it has one 480 m runway instead of Moffett's two parallel
2.5-2.8 km runways, and its flights are the game's intercity planes.

## Playing

The generated save is written to:

```text
~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/
```

Use **Load Game → Mountain View Recreation 20261213-181920**.
The city is saved paused, with 25 unlocked tiles. A byte-identical backup is in
`deliverables/v7/` (SHA-256 in `SHA256SUMS`), alongside genuine in-game
screenshots (re-encoded as JPEG to keep the repository small) and the
diagnostic reports of the save and of its separate reload run. The airport
soak in which a plane lands, boards and takes off stays in `deliverables/v5/`,
and the crime soak measurements of versions 2 and 3 in `deliverables/v3/`.
Earlier deliveries stay for comparison: version 6 (`Mountain View Recreation
20261213-070147`, in `deliverables/v6/`) is the same city without the metro, which
the seventh correction round below adds; version 5 (`Mountain View Recreation
20261213-042559`, in `deliverables/v5/`) is the same city with its bus depot
beside the downtown Transit Center, which the sixth correction round below moves
to VTA's North Division yard; version 4 (`Mountain View Recreation
20261212-221458`, in `deliverables/v4/`) is the same city without the airport,
which the fifth correction round below adds; version 3 (`Mountain View Recreation
20261212-085924`, in `deliverables/v3/`) draws the railway crossing at Rengstorff Avenue
as an overpass and welds Shoreline Boulevard into Central Expressway, which the fourth
correction round below fixes; version 2 (`Mountain View Recreation 20261212-042958`, in
`deliverables/v2/`) has too few police stations, which the third correction round
below fixes; and the first delivery, `Mountain View Recreation 20261206-100402`, in
`deliverables/`, predates all the corrections.

To restore the repository backup, copy the `.crp` file from `deliverables/v7/`
into the game's `Saves` directory above, then select it in **Load Game**.

The saved city has no flooded or abandoned buildings; no electricity, water,
sewage, road-access or insufficient-service warnings; no building without power
or with a disabled network node;
and ample electricity, water and sewage capacity. After a further 16,384
simulation frames from a cold reload it still has none of those. The game's
ordinary transient notices do appear while it runs (2 crime and 3 deathcare
notices and no garbage when saved; 4 crime, 4 deathcare and no garbage after the
reload).
Verification requires that none of the garbage or deathcare notices belongs to a
building outside its service coverage, and that crime notices stay below 0.2% of
the completed buildings with every populated building within reach of a police
headquarters (see the third correction round below).
The game's own check flags one lot as invalid, when saved and again after the reload
(verification allows one per thousand homes, 11 here). No existing save is
overwritten. The generator is not required to load the finished city: all content
is native game data and assets from the installed game (including any required DLC).

The local mod is inert without an explicit `request.txt`. It refuses to
generate into an existing city. Existing Workshop settings are not changed;
generation uses the game's `-noWorkshop` launch option.

## Corrected generation plan

The version-2 generator replaces duplicated directional road representations
with municipal street centerlines, supplements gaps with actual OSM roads, and
keeps connected, return-reachable frontage. Local one-way branches without a
return route are omitted rather than leaving unusable zoning beside them.
Collinear overlapping street sections are merged in the native network,
retaining their allowed travel directions rather than stacking road models.
It uses the installed asset catalog
to select functional libraries, parks and playgrounds, full-size Fire Stations
and Police Headquarters, and regional waste/deathcare on existing neighboring
roads. `data/asset-mapping.json` records all 711 loaded building assets and every
placed, substituted, deduplicated, or unplaced mapped facility.
Mapped mortuaries and funeral directors provide native deathcare through the
Crematory asset; this is a functional proxy, not a claim that every real funeral
home performs on-site cremation. Regional and in-city police headquarters supplement
the three mapped headquarters, whose fleets were saturated in the native simulation;
the third correction round below sizes the full set (33 stations).
Waste recovery is distributed along neighboring-town roads on the west and south
as well as the north and east. A fourth supplemental recovery site was added in
Palo Alto, Sunnyvale North, and Sunnyvale Central after the native simulation
showed the existing truck fleet nearing capacity. Two in-city recovery plants
were also placed in western and southern service gaps identified by dispatch
diagnostics. Five more roadside facilities now cover the outer-western, northern,
northwestern, eastern, and southern clusters that remained unserved. Follow-up
dispatch diagnostics identified three smaller in-city gaps, so additional
recovery sites were placed in the east, northwest, and southeast. A further
regional roadside facility was added at the south edge after the latest native
dispatch report narrowed the remaining warnings to that cluster. The next report
identified a final east-side pair and one neighboring-town facility gap; both
have dedicated roadside recovery sites in the current plan. The latest dispatch
check concentrated the remaining calls in the southwest and northwest, prompting
two more sites there. The current southern plan also includes an additional
central recovery site to shorten trips between the remaining south-side calls,
and one final eastern site near the last unserved warning.

Late electricity repairs attach buildings to line components connected to a
power plant, rather than assuming the nearest power-line segment is energized.

Imported growables start at the lowest fitting native level and upgrade through
normal simulation. The earlier selection favored level 2, creating offices and
industry whose initial service requirements exceeded their neighborhoods.

The transit plan uses three native passenger train stations, two bus routes
sharing the downtown interchange and, since the seventh correction round, one
underground metro line. The stations sit on the Caltrain line itself
(see below). The installed game has no combined train/bus terminal, so this is
a train station with passenger bus stops. The city's bus depot is a separate
native asset in VTA's North Division yard in North Bayshore (see the sixth
correction round), not a depot mislabeled as a passenger terminal. No tram
assets are loaded, so VTA light rail is not a surface line: the seventh correction
round adds it as the game's native underground Metro, not as heavy rail.

Official zoning and general-plan polygons guide an 8 m native-zone mask.
`data/planning/zoning-changes.json` records the resulting classification changes.
This is a game-zone crosswalk, not a legal parcel-conformance assessment:
precise-plan subarea labels take precedence, with general-plan context for
remaining planned-community areas. Protected/public land is excluded from
generic growables.

### Second correction round

**Roads.** Edges that cross without sharing a node are classified. Flat
crossings, and dead ends that stop a few metres short of another street, become
real junctions. Crossings at different levels (OSM bridges and tunnels, freeways
over streets, ramps, and roads over the railway other than the mapped level
crossings of the fourth correction round) become overpasses instead of
a flat junction. Only the end nodes of the upper road are raised, using the
game's own level-tangent curve (a segment bends between its end nodes as
`3t² − 2t³`), to clear the lower road by at least 7 m (10 m for shallow
crossings) with bounded grades; no node is placed above another road, and the
railway stays on the ground. The current plan has 125 such crossings (115 road
over road and 10 road over railway), none
that overlap along their length and none unresolved; `tests/test_geography.py`
requires at least 6 m of clearance on the game's curve and a lift of at most 25%
chord grade. Freeways are welded first, so streets join onto them instead of dragging
one carriageway end out of reach of its twin (the cause of the Southbay Freeway gap),
and a ramp that ends in the open is pruned back to its last junction. The pruning
follows the direction of travel: a ramp end inside the survey area that can only be
entered or only be left is dropped too, and the two SR-237 / North Mathilda ramps
that the survey boundary cuts off are joined to the synthetic highway extension.
Every road can therefore be entered from the map edge and left again the way
traffic flows (`test_every_road_can_be_entered_from_the_map_edge_and_left_again_in_its_direction_of_travel`).
Central Expressway is built from its two OSM carriageways only: the municipal
"Over Median" centerline (a Large Road) ran between them for 5.5 km and stacked
three roads on one corridor, so those records are skipped (`CARRIAGEWAY_ROADS`).
`lift_decks` then drops any raised span that would end in mid-air (a bridge to
nowhere; one stub of Whisman Station Drive was the only case), and the plan test
requires every dead end inside the map to sit on the ground.
Closed loop streets (circles and cul-de-sacs) are built as their real rings, with the street that
reaches each one attached, where the municipal centerline flattens a loop into one chord
(`named_loops`; `test_a_wide_named_loop_becomes_its_ring_with_the_way_that_reaches_it_and_loses_the_flattened_chord`
and `test_every_closed_loop_street_is_one_ring_entered_from_the_network_with_no_chord_across_it`).
Bay-shore sewage plants search farther along the shore for a road.

**Rail.** `scripts/stations.py` places each station on the corridor: it searches
along the track near the real station for a straight stretch whose 144 × 48 m lot
is clear of roads and faces a street, and tags the corridor edges inside the lot
(`station=` in `city.xml`). The importer replaces those edges with the native
Train Station's own platform tracks and joins them to the corridor beyond, so all
three stations are on the line. The corridor leaves the map as a chain of native
Train Connection Track, the only prefab that makes the game create a Train
Connection building, and the map-edge connections are at least 22 m apart (two
closer carriageways made the game silently skip a connection building). After a
station is built the importer re-runs its connection-line setup so intercity trains
can serve it. Verification checks this structurally and records
`verification-outside.tsv`: 16 outside nodes (14 road connections and 2 Train
Connection buildings), connection nodes at each station, and no failed segments.
Intercity train counts are logged rather than required, because they are a snapshot
of trains on their way: the saved city had two intercity trains at each of the three
stations, and after the reload Sunnyvale and San Antonio had two and Downtown
Mountain View one. The Caltrain line (San Antonio / Mountain View / Sunnyvale) has
four stops (the three stations, with Mountain View served again on its return
platform), four trains, and no failed or pending path.

**Zoning.** Besides the allowed-use mask (`data/zoning.raw`),
`data/zone-target.raw` holds the use unbuilt land should take under the official
layers: R1/R2/RMH low-density residential, R3/R4 high-density residential,
CN/CS/CRA commercial, CO office, MM industrial, ML industrial in OI-GI and C-I/RC
plan areas and office elsewhere, and mixed-use planned-community land commercial
except its residential-only and employment-character subareas. Public, agricultural
and protected land stays unzoned. After construction the importer zones every cell
that no building occupies in each roadside zone block, and again after the final
settling frames. Unzoned or wrongly zoned cells take the target; a cell whose zone
is already permitted keeps it so lots are not fragmented. Verification writes
`verification-zoning.tsv` and fails if more than a thousandth of the assigned open
cells (78 here) has the wrong zone: whenever a building changes, the game
recalculates the zone blocks beside it and copies cells between blocks that overlap,
so a handful of cells drift while a city runs. The saved city has none and the
reload had three, all listed in the file. Newly zoned land grows only near powered
buildings, so it may add some growth while the city settles.

**Power.** Verification also fails when any building shows the game's
no-electricity notification or any power pole shows the "not connected" icon
(`verification-power.tsv`). `FinalizeGrowth` re-zones and reconnects power after the
settling frames so buildings that appeared late are covered. The grid electrifies
new buildings a cycle or two after they appear, so `SettlePowerGrid` re-checks up to
six times, 512 frames apart, before the final audit. The game also flags a pole that
ends a single wire in a grid cell no building conducts to, even when it is energized;
`CloseDeadEndPoles` gives such a pole a second wire to the nearest pole with a free
slot. A private building's own pole has the same weakness after the save: the game
demolishes a lot whose zone cells drift, which leaves its pole as a dead end. The
first reload of version 7 lost one new office that way and failed on its lone pole,
so `ConnectPowerSupply` now wires every private building's pole twice, the second
time to one of the three nearest poles with a free slot within 400 m
(`backup wires=` in the log). Neither the saved city nor the reload has an unpowered
building or an unconnected pole.

**Workplace levels.** Industrial and office buildings upgrade only while the
services around them score high enough, and the game never downgrades them. A
level-2 industrial building that upgraded while an earlier build was still maturing
sat below the warning floor once the city settled, and the reload raised the game's
"not enough city services" notice on it. `DemoteStarvedUpgrades`
(`mod/LevelBalance.cs`) now returns a level-2 or level-3 workplace to a level-1 model
of its footprint when its own service score is within eight points of the floor (20
and 40 for industry, 30 and 60 for offices), and verification fails on any workplace
already below its floor. The delivered build returned one factory (score 24 against
a floor of 20); neither the saved city nor the reload has a workplace below its floor.

#### Outcome (version 2)

The importer built and saved the city; a separate game run then loaded the save and
advanced 16,384 more simulation frames before the same checks ran again
(`deliverables/v2/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,204 (11,358) | 18,293 (11,355) |
| Citizens | 60,319 | 65,016 |
| Native simulation errors | 0 | 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 3 | 2 and 3 |
| Crime warnings | 7 | 42 |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (78 allowed) | 0 | 3 |
| Invalid lots flagged by the game (11 allowed) | 2 | 3 |
| Electricity capacity / demand | 1,922,160 / 912,576 | 1,942,256 / 930,832 |
| Water capacity / demand | 2,570,112 / 1,127,360 | 2,570,112 / 1,158,736 |
| Sewage capacity / demand | 1,713,600 / 1,118,720 | 1,713,600 / 1,150,096 |

The reload's road table (`verification-road-traffic.tsv`, not kept in the repository)
holds 19,976 drivable segments. Of the version-2 plan's 110 overpass crossings, 92 are
road-over-road and 18 road-over-railway; the table shows the same 92 road crossings,
with 6.53 m minimum, 8.95 m median and 15.24 m maximum clearance and none under 6 m.
The only highway or ramp dead ends are the 14 connections at the map edge, matching
the 16 outside connections less the 2 train ones.

#### Known limitations

- Raised hubs at the Central Expressway cross streets and at Castro / Moffett are
  wedge-shaped where several decks meet; they are connected and clear of each other,
  so the flaw is cosmetic.
- Foothill Expressway follows the terrain up the foothills, and three of its segments
  are steeper than a 0.25 grade (up to 0.35).
- The road table has 1,943 interior dead-end nodes (cul-de-sacs and other street ends
  in the source data) and 89 roads cut where the 4,750 m survey area ends.
- VTA light rail is not represented; "passenger rail" is the Caltrain line.
- The San Antonio Road flyover at Central Expressway is not represented: its short
  bridge pieces were dropped, so the plan has no San Antonio Road between roughly
  (−2504, 1170) and (−2421, 1379).
- The game's transient crime, deathcare and garbage notices come and go while the
  city runs, and the game's own lot check flags one to three lots as invalid.

### Third correction round: crime and police

Many buildings showed the crime notice. `--request crime` (see Rebuilding) loaded the
version-2 save read-only, let it run for 98,304 frames and sampled the crime state every
4,096 frames (34 minutes of real time for version 2, 50 for version 3). The same soak
then measured the new save.

**Diagnosis.** Every building (homes, shops, offices and factories alike) adds to a
crime buffer every 256 frames, and a police car's arrival clears it. A building asks
for a car only when its buffer passes 25 per citizen and no car is already on its way;
it shows the crime notice above 60 per citizen (the major-problem flag above 90). A
car puts the criminals it arrests into the cells of its own station and lets them go
if those are full. Version 2's twelve stations (three mapped, nine supplemental) were
too few and too concentrated for this:

- Mountain View Police Department was the nearest station for 22,717 of the 67,450
  citizens (33.7%).
- 54.5% of the populated buildings were more than 1 km from any station, 34.2% more
  than 1.5 km and 16.5% more than 2 km (up to 2,662 m); 4,182 of the 4,261 buildings
  beyond 1.5 km lay south of that department.
- All 25 cars of every station were out at the first sample and stayed out (299 of 300
  at the end). Five jails ended at 55–60 of their 60 cells, and the game's
  "extra criminals" figure (arrested citizens a station had no cell for) reached 86
  although the city's jails were at 540 of 720.
- Crime notices rose from 6 to 459 (3.5% of the buildings, 80 with the major-problem
  flag) and were still rising; only 144 of those 459 buildings had a car on the way.

Unemployment also climbed (28% to 50% in the soak, as citizens grew 30% and workplaces
15%) and feeds crime, but zoning follows the official map, so the fix is police coverage.

**Stations.** The city now has 33 Police Headquarters (the full-size "Police
Headquarters": 25 cars and 60 cells each): the three mapped stations, the nine earlier
supplemental ones and 21 new "Mountain View Police Headquarters N (supplemental)". The
first 20 sites are a citizen-weighted p-median over the homes of the settled city that
keeps the existing stations where they are and every site at least 450 m from its
neighbours (`PATROL_POLICE` in `scripts/city_sites.py`). The 21st covers the Google,
Intuit and Wisk office campuses in the north, which were over 1.4 km from every other
station. Each is fitted to real road frontage and placed before the growable buildings.
In the plan, 23 of 12,366 private buildings (all offices) are more than 1 km from a
station, none is more than 1.5 km (the worst is 1,224 m), no station is nearest to more
than 6.4% of the residents (estimated from the home types), and the closest two stations
are 564 m apart.

**Verification.** The build now fails unless the saved city has every planned station,
no populated building is more than 1,500 m from one, at most 1% of them are more than
1 km, no station is nearest to more than 12% of the citizens once there are 10,000, and
crime notices stay at or below 0.2% of the completed buildings.
`verification-police.tsv` lists each station and the citizens nearest to it, and
`test_police_headquarters_are_spread_so_patrol_cars_reach_every_building` applies the
same bounds to the plan. The first build, with 20 patrol stations, was stopped by the
1,500 m limit (the northern offices), which is why the 21st exists; a failed build saves
only an "Integration" checkpoint and leaves the delivered save alone.

#### Outcome (version 3)

The importer built and saved the city; a separate game run then loaded the save and
advanced 16,384 more simulation frames before the same checks ran again
(`deliverables/v3/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,200 (11,323) | 18,280 (11,323) |
| Citizens | 60,953 | 65,776 |
| Native simulation errors | 0 | 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 6 | 1 and 5 |
| Crime warnings (version 2: 7 and 42) | 2 | 3 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 25 / 0 of 12,413 | 27 / 0 of 12,488 |
| Citizens nearest to the busiest headquarters | 3,935 of 67,586 (5.8%) | 4,205 of 71,353 (5.9%) |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (77–78 allowed) | 0 | 2 |
| Invalid lots flagged by the game (11 allowed) | 1 | 3 |
| Electricity capacity / demand | 1,925,296 / 944,000 | 1,941,536 / 961,648 |
| Water capacity / demand | 2,570,112 / 1,143,456 | 2,570,112 / 1,174,656 |
| Sewage capacity / demand | 1,713,600 / 1,134,816 | 1,713,600 / 1,166,016 |

The 98,304-frame soak compares the two saves (`deliverables/v3/crime-soak-v2-*` and
`crime-soak-v3-*`: the timelines, the per-station tables at the end and the per-building
tables at the end, gzipped). Each cell reads version 2 / version 3 at the sample nearest
the frame:

| Soak frame | 0 | 32,768 | 65,536 | 98,304 |
|---|---:|---:|---:|---:|
| Crime notices | 6 / 2 | 86 / 7 | 240 / 4 | 459 / 11 |
| Of those, with the major-problem flag | 0 / 0 | 3 / 1 | 17 / 0 | 80 / 0 |
| Mean crime buffer per citizen | 7.53 / 6.35 | 10.43 / 5.44 | 13.38 / 5.46 | 15.01 / 6.06 |
| Unemployment | 28% / 24% | 39% / 35% | 47% / 43% | 50% / 46% |
| Patrol cars out (of 300 / of 825) | 300 / 253 | 300 / 562 | 300 / 703 | 299 / 745 |
| Criminals in jail (cells: 720 / 1,980) | 30 / 50 | 381 / 387 | 528 / 484 | 540 / 741 |
| "Extra criminals" (no cell free) | 0 / 0 | 26 / 0 | 74 / 0 | 86 / 0 |
| Citizens counted | 67,450 / 67,602 | 74,751 / 75,173 | 81,784 / 82,200 | 87,734 / 88,370 |

In the new city the crime notices stayed between 1 and 11 (the 11 at the end are 0.08% of
the 13,038 buildings counted, against 459 or 3.5% of 13,095 in version 2), with at most
one major-problem notice at a time. All 11 notices at the end had a car already on the
way, against 144 of 459, so they are the short wait for a dispatched car and not
unserved ground: eight of the buildings are within 500 m of a station, three within
1 km, and none is among the 40 buildings 1–1.5 km away. The farthest building is 1,248 m
from a station. The fullest jail held 37 of its 60 cells, and no criminal was left
without a cell. The citizen count grew about 30% during the soak in both runs.

#### Known limitations (police and crime)

The limitations above still apply, plus:

- The patrol fleet is busy but not saturated: 744 of its 825 cars were out in the final
  audit (745 at the 98,304-frame sample) and 10 of the 33 stations had all 25 out. The
  number out grew from 562 to 745 between frames 32,768 and 98,304 as unemployment rose,
  so a much longer run or more growth may need further stations or a higher Police
  budget (it stays at the game's 100% default).
- At the end of the soak 40 populated buildings (25 when saved, 27 after the reload) were
  1.0–1.25 km from a station: 39 offices, 37 of the 40 on the east edge and the other
  three on the northern shore. None is beyond 1.5 km and none had a crime notice.
- Unemployment still rises in a long run (24% to 46%): workplaces grew 13% while
  citizens grew 31%. Zoning follows the official map, so it is not rezoned for jobs.
- Crime is bounded, not zero: at any moment a handful of buildings show a notice while
  a car is on its way.

### Fourth correction round: level crossings and Shoreline over Central

The Caltrain line crossed Rengstorff Avenue on a raised deck, and Shoreline Boulevard was
welded into Central Expressway. In Mountain View the line crosses Rengstorff at grade, and
Shoreline passes over Central Expressway and is linked to it only by ramps.
`before-rengstorff-crossing.jpg` and `before-shoreline-over-central.jpg` in
`deliverables/v4/` are native close-ups of the version-3 save that show both.

**Diagnosis.** Both defects were in the generation plan, not in the importer:

- Every road that crossed the railway without sharing a node was classed as a bridge, so
  all 18 road-over-railway crossings of version 3 were raised decks. Rengstorff Avenue rose
  7 m over a railway on the ground, and seven more crossings that OpenStreetMap maps as
  `railway=level_crossing` were decks too: Castro Street, North Mary Avenue (twice), North
  Sunnyvale Avenue (twice), West Charleston Road and West Meadow Drive.
- OpenStreetMap draws a street bridge over a freeway-class road as one way per carriageway,
  and the official centerline of the street runs between them. Drawn flat, the Shoreline
  centerline met both Central Expressway carriageways in one six-way junction, and because
  Shoreline's deck over the railway was lifted from that junction's node, the whole junction
  stood 7 m up. Rengstorff / Central and Castro / Moffett / Central were raised hubs for the
  same reason.

**Level crossings.** `level_crossings` (`scripts/road_network.py`) gives a road and the track
one shared node where OpenStreetMap maps a `railway=level_crossing` within 30 m of where they
cross (`prepare_geography.py` reads those points from the source tags). A track node within
12 m moves onto the crossing rather than leave a stub of rail. The game turns such a node
into a level crossing with barriers and signals. A road over or under the railway elsewhere
stays a deck, and a station's own track is never crossed at grade. Eight of the 18 crossings
became level: South Rengstorff Avenue, Castro Street, North Mary Avenue (two), North
Sunnyvale Avenue (two), West Charleston Road and West Meadow Drive. The other 10 are mapped
bridges and none is within 100 m of a mapped level crossing (South Whisman Road, at 102 m, is
the nearest; the other nine are 360 m or more away): San Antonio Road and its ramp, Shoreline
Boulevard, SR 85 (twice), South Whisman Road, the Southbay Freeway (twice), and North Mathilda
Avenue and its ramp. With the railway decks gone, the hubs at Rengstorff / Central and Castro /
Moffett / Central are flat ground-level junctions again, and the plan has 16 raised nodes where
three or more roads meet, down from 48.

**Bridge spans.** `bridge_spans` and `span_decks` replace the flat centerline where an OSM street
bridge passes over a freeway-class road (the bridges of one street within 40 m of each other
are one span) and the centerline runs straight there: at least 30 m long, every vertex within
6 m of the chord. The replacement is one straight deck at level 1 that shares no node with the
carriageways below it. There are 11, 59 to 130 m long: Dana Street (two), El Camino Real,
Whisman Road, Shoreline Boulevard (two), Middlefield Road, Moffett Boulevard, San Antonio Road
(two) and Rengstorff Avenue. Shoreline's span over Central Expressway and the railway is 119 m
long and crests at 12.7 m, with 11.7 m and 9.0 m of clearance over the two carriageways. The
ramps join Shoreline at two ground-level junctions north of the crest (nodes 1021 and 1065, about
113 m and 243 m from it), so the street and the expressway share no node and meet only through
them.

**Importer.** `ConnectTrainStations` now skips nodes where a road meets the line (`MeetsRoad` in
`mod/CityBuilder.cs`): a level-crossing node must never be the place where a station approach
forks off the track. `AuditLevelCrossings` (`mod/NetworkRepair.cs`) runs with the other connection
checks and writes `verification-crossings.tsv`. It compares the nodes that carry the game's own
`LevelCrossing` flag with the plan's nodes shared by road and track, and it fails on any node that
joins a road and the track without the flag, on any node whose roads include both Central
Expressway and a Shoreline Boulevard segment (the ramps have no name, so they may join both), and
on a difference between the two counts. A mismatch fails the verification at the end of the build
and the reload verification. Run against the version-3 save as a control, it reported 0 of 8
native level crossings and 9 invalid joins, so the check does catch the old defect. Two new
close-ups, `rengstorff-crossing` and `shoreline-over-central`, frame the two places. The plan side
is covered by `test_roads_meet_the_railway_at_grade_exactly_where_level_crossings_are_mapped`,
`test_shoreline_passes_over_central_expressway_and_joins_it_only_by_ramps` and the new synthetic
cases in `RoadRepairTests`.

#### Outcome (version 4)

The importer built and saved the city; a separate game run then loaded the save and
advanced 16,384 more simulation frames before the same checks ran again
(`deliverables/v4/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,205 (11,328) | 18,282 (11,327) |
| Citizens | 60,795 | 65,162 |
| Native simulation errors | 0 | 0 |
| Native level crossings (8 planned), invalid crossings or Shoreline / Central joins | 8, 0 | 8, 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 5 | 1 and 4 |
| Crime warnings | 4 | 7 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 26 / 0 of 12,423 | 28 / 0 of 12,506 |
| Citizens nearest to the busiest headquarters | 3,896 of 67,456 (5.8%) | 4,127 of 71,108 (5.8%) |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (77–78 allowed) | 0 | 2 |
| Invalid lots flagged by the game (11 allowed) | 0 | 2 |
| Caltrain stops / trains / failed or pending paths | 4 / 4 / 0 | 4 / 4 / 0 |
| Electricity capacity / demand | 1,921,088 / 944,144 | 1,939,744 / 960,688 |
| Water capacity / demand | 2,570,112 / 1,143,024 | 2,570,112 / 1,171,920 |
| Sewage capacity / demand | 1,713,600 / 1,134,384 | 1,713,600 / 1,163,280 |

`verification-crossings.tsv` lists the eight crossings in both runs, each with two road and
two rail segments and the game's `LevelCrossing` flag set: South Rengstorff Avenue, Castro
Street, North Mary Avenue (two), North Sunnyvale Avenue (two), West Charleston Road and West
Meadow Drive. In the plan, nodes went from 17,902 to 17,918 and segments from 20,212 to
20,214, overpass crossings from 110 (92 road over road, 18 road over railway) to 125 (115
and 10: the spans add road-over-road crossings and the level crossings remove
road-over-railway ones), and building sites from 13,010 to 13,016 (they are fitted to the
street frontage, which changed). The highest deck is 15.0 m up. In `deliverables/v4/`,
`rengstorff-crossing.jpg` shows the line meeting Rengstorff at a signalled crossing on the
ground, with Rengstorff's junction with Central Expressway flat beside it, and
`shoreline-over-central.jpg` shows Shoreline as one deck over the expressway and the railway
with the ramps joining it at ground level to the north; the `before-*.jpg` close-ups show the
same places in the version-3 save.

#### Known limitations (crossings)

The limitations above still apply, except that the raised hubs at the Central Expressway
cross streets and at Castro / Moffett are ground junctions now, plus:

- Only the crossings that OpenStreetMap maps as `railway=level_crossing` are at grade. A
  crossing missing from the map would still be a deck.
- Only a two-way street whose centerline runs straight through a bridge span (30 m or more,
  every vertex within 6 m of the chord) is rebuilt as one deck; a one-way or curved bridge
  over a freeway keeps its earlier treatment.
- The plan's ramps between Shoreline and Central Expressway all leave Shoreline north of the
  expressway, and none joins the south end of the deck.
- The audit checks the nodes and the game's level-crossing flag, not the traffic flow at the
  eight crossings, where the game's own barriers and signals decide.

### Fifth correction round: Moffett Federal Airfield (KNUQ)

The city had no airport. Moffett Federal Airfield lies about 3.6 km north-east of downtown and is
mapped in the OpenStreetMap data the plan already uses, but the asset mapping listed the game's
`Airport` as `no_matching_functional_site_selected`. It is `mapped` now: one native `Airport` stands at
the airfield and is linked by a flight path to an airplane connection on the map edge, which supplies
the intercity flights. `moffett-airfield.jpg` in `deliverables/v5/` is a native close-up of the
reloaded city.

**What the game offers.** The installed game has one airport. The `Airport`
(`TransportStationAI`, 16 × 8 cells, 128 × 64 m) is a roadside lot whose 480 m runway and taxiway are
paths laid 124 m and 78 m from the lot's centre, beyond the lot itself, with stops that run from the
taxiway into the lot; an `Airport Apron` sub-building completes it. Planes fly to and from the
`Airplane Connection` outside building along `Airplane Path`
segments, a network only planes use. The lot is a fixed prefab, so Moffett's two parallel
2.5-2.8 km runways cannot be reproduced; the native runway is laid over the middle of one of them.

**Plan.** `plan_airport` (`scripts/airport.py`, called from `prepare_geography.py`) adds:

- the `Airport`, named `Moffett Federal Airfield (KNUQ)`, at (2797.5, 2090.6). Its runway lies over the
  middle of OSM way 4338473 (`ref=14L/32R`, 2,803 m, the longer of the two parallel runways): the
  native runway's middle is 1,420 m from the real runway's south-east end and its axis 124 m from the
  lot's centre, on the side away from the access road;
- an airfield strip of 504 × 174 m around the lot and runway that is kept clear: no zone is painted on
  it or within 8 m of it whatever the official map says, no tree or other building comes within 12 m,
  and the ground is levelled to the 44.0 m datum with a 16 m margin. The plan fails if a road comes
  within 6 m of the strip or the strip is not 60 m inside the playable area;
- the 50 m `Airfield Access Road`, from the nearest ground-level street node within 400 m whose
  straight run crosses no other road (node 21158 on an unnamed service road) to a point 8 m (one road
  width) short of the lot's road edge;
- one straight chain of 33 `Airplane Path` segments (34 nodes, 11.3 km). It starts 40 m beyond the
  runway's south-east end and runs south-south-east to the map edge at (7042.9, -8640.0), where the
  last node is the outside connection and carries the `Airplane Connection` building.

In the plan, nodes went from 17,918 to 17,953, segments from 20,214 to 20,248, outside nodes from 16
to 17 (14 road connections, 2 train connections and the airplane connection) and building sites from
13,016 to 13,017.

**The connection path.** The first airport the importer built was linked to the airplane connection,
but the paths of the link stayed failed, so no plane could use it.
`TransportStationAI.CreateConnectionLines` puts the outside stop at the middle of the connection's
last segment, and `PathManager.FindPathPosition` only considers segments with an end node within 96 m
of the position it looks up. The flight path's last segment was 341 m long, which put the stop about
170 m from both of its ends, so no segment was found. The last segment is now 120 m (`CONNECTION_STEP`),
preceded by 32 segments of about 348 m, and a unit test requires half of it to stay below 96 m. The game
also caps a plane's path at 20 km (`AircraftAI.StartPathFind`); in the soak the path from the airport
to the outside stop measured 12.5 km (11.9 km back), including the runway and taxiways, well inside
that limit.

**Importer.** `CreateRoads` (`mod/CityBuilder.cs`) builds the flight path as `Airplane Path` roads, the
last of them as `Airplane Connection Path`, and the access road as an ordinary street. `CreateBuildings`
places the `Airport` exactly as planned and creates its `Airport Apron` (`SubBuildings`), and
`ConnectPowerSupply` joins it to the grid. The airport can only link to the outside connection after
the game's first network update has flagged the connection as incoming and outgoing, so
`RefreshStationConnections` (now covering airports as well as train stations) runs as a late build step and
in the integration repair. `VerifyOutsideConnections` (`mod/OutsideConnections.cs`) gates both the build and
the reload on the airport: as many airplane connections and airports as planned, two connection nodes (one
per direction) for each airplane connection, no failed connection path, an `Airport Apron` whose parent is
the airport, and an airport that is completed and neither abandoned nor burned down. Its `airport` row in
`verification-outside.tsv` also counts the intercity planes. `mod/Airport.cs` holds the audit and the soak's
helpers (adding the airport, sampling and redirecting planes) and `mod/AirportDiagnostics.cs` the path
diagnostic. `AirportTests` (the generated plan: the lot, strip, access road and flight path) and
`AirportPlanTests` (synthetic cases: an access node is never chosen across another road, the road and
path are added to the network, and no airport is planned where a road crosses the strip) cover the plan side.

**Landing soak.** A fresh city has no tourists waiting at the airplane connection, and the planes the game
spawns there wait about 3,000 frames and leave, so natural arrivals are rare. `--request airport` loads
the recorded city, which must have no airport (version 4's), adds the plan's airport roads and building with
the build's own routines, lets it settle for three rounds of 2,048 frames, audits it and runs 16,384 frames at
speed 3 while sampling every plane every 64 frames. It redirects the first plane waiting at the outside
stop to the airport's stop to force a landing, and it saves nothing. In `deliverables/v5/airport-timeline.tsv`
the redirected plane (7283) does what a passenger flight should:

- frame 0: waits at the outside stop (7022, -8589); redirected to the airport;
- frame 193: flying; frame 7,937: landing, at (2915, 1438);
- frame 8,545: taxiing at the runway's north-west end; frame 9,153: stopped at the gate (2747, 2113),
  where it stays about 3,200 frames, the game's loading wait;
- frame 13,441: taking off; frame 13,505: flying again, toward the outside stop.

Plane 6715 is one the airport spawned itself: it taxied to the runway's south-east end, took off to the
north-west, turned back, flew the whole path at about 1.7 km and was on the ground at the outside stop by
frame 8,545, where it waited and was released (gone by frame 14,017). Both audits, before and after the
soak, report 0 faults, 1 airport, 34 flight-path nodes and 33 flight-path segments.

#### Outcome (version 5)

The importer built and saved the city with every verification gate passing, including the new airport
gate; a separate game run then loaded the save and advanced at least 16,384 more simulation frames (the
frame counter went from 117,772 to 134,244) before the same checks ran again
(`deliverables/v5/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,200 (11,326) | 18,280 (11,325) |
| Citizens | 60,643 | 65,051 |
| Native simulation errors | 0 | 0 |
| Airports / airplane connections / failed airplane paths | 1 / 1 / 0 | 1 / 1 / 0 |
| Native level crossings (8 planned), invalid crossings or Shoreline / Central joins | 8, 0 | 8, 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 6 | 0 and 6 |
| Crime warnings | 2 | 6 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 24 / 0 of 12,421 | 26 / 0 of 12,504 |
| Citizens nearest to the busiest headquarters | 3,925 of 67,332 (5.8%) | 4,153 of 70,911 (5.9%) |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (77–78 allowed) | 0 | 1 |
| Invalid lots flagged by the game (11 allowed) | 0 | 0 |
| Caltrain stops / trains / failed or pending paths | 4 / 4 / 0 | 4 / 4 / 0 |
| Electricity capacity / demand | 1,923,264 / 944,016 | 1,939,872 / 961,424 |
| Water capacity / demand | 2,570,112 / 1,142,288 | 2,570,112 / 1,171,984 |
| Sewage capacity / demand | 1,713,600 / 1,133,648 | 1,713,600 / 1,163,344 |

The airport row of the outside-connection report (`saved-city-outside.tsv` and
`reload-verification-outside.tsv`) is identical in both runs: `Moffett Federal Airfield
(KNUQ)` at (2797.5, 44.0, 2090.6), `connectionNodes=2;expected=2;waitingNodes=1;failedSegments=0`, its
apron present, one intercity plane, flags `Created, CustomName, Completed, Active, ZonesUpdated`, `ok`.
In both runs the three Caltrain stations each have 4 connection nodes and no failed segment, and the
outside connections are 17 (14 road, 2 train and 1 airplane connection, one `outside-node` row each).
Every gate passes in both runs. The counts that are not gates move as they do in any longer run: crime
notices went from 2 to 6 here (4 to 7 in version 4) and deathcare notices stayed at 6 (5 to 4 in version
4), with none unserved; the reload flags no lot as invalid and one cell with the wrong official zone,
where version 4's reload flagged two of each. `deliverables/v5/` also holds the airport audit
(`airport-audit-end.tsv`), the path diagnostic (`airport-paths.tsv`), the soak's `airport-timeline.tsv` and
`airport-soak.log`, and photographs: `airport-landing-roll.jpg` (the plane on the runway after landing),
`airport-at-gate.jpg` (the plane at its gate) and the earlier close-ups.

#### Known limitations (airport)

The limitations above still apply, plus:

- The airfield has one 480 m runway and one terminal apron, not Moffett's two parallel 2.5-2.8 km
  runways; the runway covers only the middle of the real 14L/32R, so its ends do not match the real ones.
- Flights are the game's own intercity planes between this airport and the airplane connection on the map
  edge; the importer defines no airplane lines and no airport-to-airport service.
- Arrivals follow the game's rule that a plane lands only when tourists wait at the airplane connection.
  The landing was shown in a soak that forces one; the delivered city is verified by the build and reload
  audits (connection nodes, paths, apron, power, an intercity plane), not by a landing of its own.
- The game flies planes 1.3-1.7 km above the ground along the flight path and lets them wander up to
  500 m to either side. They land from the south-east, take off to the north-west, turn back in a wide
  loop to join the flight path again, and each stays at the gate for about 3,200 frames.
- The flight path is a straight line from the airfield to the map edge, not Moffett's real approach and
  departure routes.

### Sixth correction round: the bus depot at VTA's North Division yard

The city's one `Bus Depot` stood beside the downtown Mountain View Transit Center, at the OpenStreetMap node
of the bus terminal on West Evelyn Avenue. The VTA depot in North Bayshore is the North Division yard at 1235
La Avenida, 2.0 km to the north. The data the plan uses already holds it as OSM way 39535727 (`depot=bus`,
"VTA North Division", 62,963 m²), with the Coach Terminal garage inside it as way 38082897 (5,536 m²). The
depot stands there now. `vta-bus-depot.jpg` in `deliverables/v6/` is a native close-up of the reloaded city.

**Plan.** `make_city_sites` (`scripts/city_sites.py`) names both ways (`VTA_BUS_YARD` and `VTA_BUS_GARAGE`) and
fails if either is missing from the download. The data holds other `depot=bus` polygons, so a tag lookup would
be ambiguous. It places the depot with the same lot search as every other site, anchored on a representative
point of the garage and given the yard as its site: the lot may face any road within 80 m of the yard, and its
centre has to lie within 40 m of the yard. The result:

- `VTA North Division - Bus Operations`, a 6 × 6 cell (48 × 48 m) `Bus Depot` (`DepotAI`) at (332.4, 1516.8),
  8.6 m from the anchor and wholly inside the yard. It stands over the garage (the lot covers 1,780 m² of the
  garage's footprint) and faces west onto a 77 m piece of the yard's unnamed service road (OSM way 90924915), at
  the setback every lot uses: the road's width plus half the lot's depth, 5 + 24 = 29 m from the centreline.
  That road reaches La Avenida within three segments, in the plan's one connected network;
- the office lot `VTA North Division Coach Terminal`, which the plan had grown on the garage, regrows on La
  Avenida inside the yard (343.5, 1573.4 in the plan);
- two small lots regrow on the ground the old depot freed at the Transit Center: the commercial `Yi Fang Tea`
  and a 2 × 2 home, both on West Evelyn Avenue.

In the plan, building sites went from 13,017 to 13,019 (commercial 342 to 343, homes 8,165 to 8,166) and the
sites with no collision-free frontage from 5,604 to 5,602. No road, node, station or bus route moved. A unit test
(`GeographyTests`) requires exactly one depot, a `Bus Depot` with `DepotAI`, inside the yard's bounding box,
overlapping no other building and set back from a street the way every frontage lot is.

**Importer.** Nothing but the photograph changed: `mod/MountainView.cs` adds the `vta-bus-depot` close-up to the
pictures each verification run takes. The importer already places every planned building, the depot included,
and joins it to the grid. The plan has no other depot, so every bus of the two routes (58 after the reload) now
leaves from the yard.

#### Outcome (version 6)

The importer built and saved the city with every verification gate passing; a separate game run then loaded the
save and advanced at least 16,384 more simulation frames (the frame counter went from 117,857 to 134,245) before
the same checks ran again (`deliverables/v6/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,213 (11,325) | 18,294 (11,325) |
| Citizens | 61,237 | 65,512 |
| Native simulation errors | 0 | 0 |
| Airports / airplane connections / failed airplane paths | 1 / 1 / 0 | 1 / 1 / 0 |
| Native level crossings (8 planned), invalid crossings or Shoreline / Central joins | 8, 0 | 8, 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 6 | 2 and 11 |
| Crime warnings | 2 | 5 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 26 / 0 of 12,422 | 27 / 0 of 12,498 |
| Citizens nearest to the busiest headquarters | 3,937 of 67,518 (5.8%) | 4,155 of 71,040 (5.8%) |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (77–78 allowed) | 0 | 1 |
| Invalid lots flagged by the game (11 allowed) | 0 | 2 |
| Public transport route failures (Caltrain and the two bus routes) | 0 | 0 |
| Electricity capacity / demand | 1,920,960 / 944,272 | 1,942,288 / 959,872 |
| Water capacity / demand | 2,570,112 / 1,144,176 | 2,570,112 / 1,171,584 |
| Sewage capacity / demand | 1,713,600 / 1,135,536 | 1,713,600 / 1,162,944 |

Both connection reports (`saved-city-connections.txt` and `reload-verification-connections.txt`) show no isolated
road node, no building without a return road route and no public transport route failure. After the reload the
city holds exactly one `DepotAI`, `VTA North Division - Bus Operations` at (332.4, 1516.8), completed and active
with no problem flagged, and `reload-verification-transit.tsv` lists the Caltrain line with 4 stops and 4 trains
and the two bus routes with 6 stops and 28 and 30 buses, none with a failed or pending path.

The airport row of the outside-connection report (`saved-city-outside.tsv` and `reload-verification-outside.tsv`)
is the same in both runs: `Moffett Federal Airfield (KNUQ)`,
`connectionNodes=2;expected=2;waitingNodes=1;failedSegments=0`, its apron present, one intercity plane, `ok`.
The three Caltrain stations each have 4 connection nodes, no failed segment and at least one intercity train, and
the outside connections are 17 (14 road, 2 train and 1 airplane connection). Every gate passes in both runs. The
counts that are not gates move as they do in any longer run: crime notices went from 2 to 5 here (2 to 6 in
version 5), deathcare notices from 6 to 11 (6 and 6 in version 5), and two garbage notices appeared after the
reload, on two industrial buildings in the east of the city, with none unserved. The reload flags two lots as
invalid (an office in the east and a home in the west) and one cell with the wrong official zone (in the west),
none of them near the depot or the Transit Center; version 5's reload flagged none and one, version 4's two of
each.

`deliverables/v6/` holds both runs' reports and tables and twelve native photographs, including
`vta-bus-depot.jpg`. It has no airport soak: that run needs a city without an airport (the version-4 save) and
stays in `deliverables/v5/`, and both audits above pass the airport as before.

#### Known limitations (bus depot)

The limitations above still apply, plus:

- The depot is the game's fixed 48 × 48 m `Bus Depot`, set over the real Coach Terminal garage; that building's
  shape, the yard's bus parking and its other buildings are not reproduced.
- It faces an unnamed service road inside the yard, not La Avenida itself, and the buses leave by that road.
- The plan places a single Bus Depot, as before. The other `depot=bus` polygons in the data are not used.
- The two routes and their stops are unchanged, so each bus now starts from the yard instead of from the Transit
  Center. The verification checks that each route is complete, with ready paths and vehicles, not how the buses
  move through North Bayshore.

### Seventh correction round: VTA light rail as an underground metro

The city had no light rail. VTA's Orange Line runs from Downtown Mountain View through Whisman, Middlefield,
Bayshore/NASA and Moffett Park to Lockheed Martin and on east, and the OpenStreetMap data the plan already uses
holds its two tracks (`railway=light_rail`), its stations and its two route relations (`10561835` and
`10561836`). The second correction round could not represent it, because the installed game loads no tram or
light-rail asset. It is one native `Metro` line now: six stations, a tunnel that follows the real alignment and
trains that run its length. `vta-metro-downtown.jpg`, `vta-metro-moffett-park.jpg`, `vta-metro-underground.jpg`
and `vta-metro-train.jpg` in `deliverables/v7/` are native close-ups of the reloaded city.

**Why underground.** The native `Metro` is the rail transit that fits a line like this one. A `Metro Entrance`
(`TransportStationAI`) is a 2 × 2 roadside lot whose own `Metro Station Track` runs 144 m across the lot's
width, 12 m below the ground and 12 m behind the lot's centre, and `Metro Track` tunnels join those tracks. At
grade the line would need 144 m station lots on the railway corridor, which has no room for them: the Downtown
corridor is 31-38 m wide and the line crosses or runs beside roads for most of its length. So each real
station becomes an entrance beside a street near it, and one tunnel follows the real alignment between them.

**Plan.** `plan_alignment`, `register_entrances` and `build_tunnel` (`scripts/metro.py`, called from
`prepare_geography.py` and `make_city_sites`) add:

- the alignment: the two main-line tracks (sidings, crossovers, yards and spurs left out) averaged into one
  8,367 m line, and the six stations inside the playable area, west to east, as the OpenStreetMap nodes of
  Downtown Mountain View, Whisman, Middlefield, Bayshore/NASA, Moffett Park and Lockheed Martin. The plan fails if
  a node is missing or does not carry the station's name, if consecutive stations are not at least 400 m apart
  along the line, or if the main line is not two plain open tracks. The closed historic Evelyn stop is not used,
  and the next stop after Lockheed Martin in both route relations, Borregas, lies beyond the playable area;
- six `Metro Entrance` lots, named `<station> VTA Light Rail Station`, placed with the same lot search as every
  other site and before any growable takes the frontage. An entrance must face a street, service road, one-way
  street, avenue or collector within 260 m of its real station, and its 144 m station track must run within about
  26° of the line and stay 20 m inside the playable area. Lots are tried every 8 m along each
  street and ranked by the distance of the station track's centre from the real station, plus a penalty for
  streets at an angle to the line:

  | Station | Street | Station track from the real station |
  |---|---|---:|
  | Downtown Mountain View | West Evelyn Avenue | 54 m |
  | Whisman | Campbell Drive | 5 m |
  | Middlefield | Logue Avenue | 84 m |
  | Bayshore/NASA | Manila Drive | 1 m |
  | Moffett Park | Manila Drive | 6 m |
  | Lockheed Martin | North Mathilda Avenue | 12 m |

- the tunnel: 136 `Metro Track` nodes and 141 segments (131 along the line and ten 24 m links that join each
  station track to it), 12 m below the ground, held in the plan's own `<metro>` element so that the road audits
  never see it. Between two stations it leaves the front of one station track, merges smoothly onto the real
  alignment, follows it in straight runs of at most 96 m and merges off again to the back of the next station
  track, 5,893 m in all and never more than 85 m from the alignment. The first station's back and the last
  station's front are dead ends: the native line stops at the Downtown Mountain View and Lockheed Martin
  entrances, and the real alignment goes on for 1.5 km past the second;
- the transit line `VTA Orange Line - Downtown Mountain View / Lockheed Martin` (`type="Metro"`) through the six
  stations, out and back, which makes 10 stops. `data/layout-preview.png` draws the tunnel, and the `metro` block
  of `data/preparation-report.json` records each entrance's street and lot and the tunnel's length.

In the plan, building sites went from 13,019 to 13,023: the six entrances, less two homes (8,166 to 8,164) that
lost their frontage to them, so the sites with no collision-free frontage went from 5,602 to 5,604. Two other
homes, on Campbell Drive and Abacus Loop, traded lots and the zone codes of their sites followed
(`data/planning/zoning-changes.json`). No road, road node, tree, lake or bus route changed: the plan still has
17,953 nodes and 20,248 segments, identical to the earlier plan's. `MetroTests` (the generated plan: each station
is a Metro Entrance on connected frontage beside the real station, the Orange Line is one Metro line through the
six stations from west to east, and the tunnel is one underground chain that meets each station track end and
stays inside the map) and `MetroPlanTests` (synthetic cases: only the two main tracks count and a branching
line is refused, the alignment runs between the tracks and the stations must be named and spaced along it, a
leg merges onto the alignment and off it in short smooth chords, and the tunnel ties each station track to the
next) cover the plan side.

**Importer.** The metro lives in `mod/Metro.cs`:

- `CreateBuildings` places the six entrances exactly as planned and `ConnectPowerSupply` joins them to the grid;
- `CreateMetro`, a new build step after `RefreshStationConnections`, builds the tunnel: a `Metro Track` node at
  every planned point, 12 m below the terrain, the segments between them and a link from each station track end
  to its stub. It fails if a native track end does not lie within 3 m of the planned link;
- `CreateTransit` builds the line from the plan. `MetroStop` puts each stop on the platform beside the lane that
  the trains of that direction use, and the returning direction stops at the platform across the track;
- `AuditMetro` is part of `Verify()`, so it gates both the build and the reload. It fails on a station without
  power, water, sewage or road access, with a notice, with a disabled network node or without its two native
  track ends; on fewer tunnel nodes or segments than planned, a flooded segment or a tunnel node within a metre
  of the surface; and on a line count other than one, a line that is not complete, one without its 10 stops, a
  failed or pending path, or no train. It writes `verification-metro.tsv`. The game asks for every segment's
  path again once per 4,096 frames, so an audit at an arbitrary moment can find a segment mid-request; each run
  therefore settles the line's paths in the same simulation step, just before the audit reads them.

Each verification run also takes four more native photographs: the Downtown Mountain View and Moffett Park
entrances from above, the whole tunnel in the game's underground view, and one train in that view. The game
draws a metro train in the underground view as a flat light-grey silhouette in the dark tunnel band, so
`vta-metro-train.jpg` shows where the train is rather than its model.

#### A defect the first soak found

The first version-7 build passed every gate, but its soak (`--request metro`, 24,582 frames) showed trains that
ran, stopped at stations and **carried nobody**: the `riders` count of all 139 summary rows of its timeline is 0
(`first-v7-soak-timeline.tsv.gz`), with up to four trains stopped at once. The tunnel, the line and the trains were
not the cause. When the game creates a building, the network nodes that it can switch off (a station's platforms and
pedestrian connections, for instance) start switched off, and it switches them on only when the building's
state changes while the simulation runs. The importer made each building active directly, so no state changed
and those nodes stayed disabled, and the game's passenger routing does not use a stop on a disabled node. No
earlier audit saw it: they check lines, paths and vehicles, and a train's route does not depend on the flag.

The delivered city had the same fault. A census of the version-6 save (`precheck-v6-disabled-nodes.tsv`) lists 32
disabled nodes on four buildings: 9 on each of the three Caltrain stations (seven `Pedestrian Connection Inside`
and two `Train Station Track` nodes) and 5 on the airport. A soak of that save with the plan's metro added by the
corrected importer (8,199 frames, `precheck-v6-soak.log`) set the two cases side by side: the new metro
entrances, with every node enabled, carried up to 91 riders (riders aboard in 117 of 129 samples), while no
other passenger train, Caltrain's or an intercity one, carried anyone at any sample (peak 0).

The first build was discarded and the importer changed:

- it asks the game to refresh a building's state (`BuildingManager.UpdateFlags`) right after making it active,
  which enables the nodes; every building the importer places goes through that one routine;
- every build and verify run audits the network nodes of all active buildings (`verification-nodes.tsv`, the
  `Building node audit` line of `run.log` and `Disabled network nodes on active buildings` in the report) and
  fails if any is disabled, and `AuditMetro` also counts `disabled=` on each station's nodes;
- the soak records the passengers aboard the trains and waiting at the stops, and fails if no passenger ever
  boards a metro train.

The version-7 save has no disabled node. The version-5 and version-6 saves, and the deliveries before them, keep
the flags they were built with and are left as delivered.

#### Outcome (version 7)

The importer built and saved the city with every verification gate passing; a separate game run then loaded the
save and advanced at least 16,384 more simulation frames (the frame counter went from 118,536 to 135,012) before
the same checks ran again (`deliverables/v7/saved-city-report.txt` and `reload-verification.txt`).

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,234 (11,323) | 18,314 (11,323) |
| Citizens | 65,382 | 72,344 |
| Native simulation errors | 0 | 0 |
| Metro stations / tunnel nodes and segments / flooded segments / audit faults | 6 / 136 and 141 / 0 / 0 | 6 / 136 and 141 / 0 / 0 |
| Metro line: stops, trains, failed or pending paths | 10, 5, 0 | 10, 5, 0 |
| Airports / airplane connections / failed airplane paths | 1 / 1 / 0 | 1 / 1 / 0 |
| Native level crossings (8 planned), invalid crossings or Shoreline / Central joins | 8, 0 | 8, 0 |
| Road-access, abandoned, flooded, electricity, water and insufficient-service warnings | 0 | 0 |
| Buildings without power, unconnected power poles | 0, 0 | 0, 0 |
| Network nodes still disabled on active buildings | 0 | 0 |
| Level 2–3 workplaces below their service floor | 0 | 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 3 | 0 and 4 |
| Crime warnings | 2 | 4 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 25 / 0 of 12,422 | 26 / 0 of 12,497 |
| Citizens nearest to the busiest headquarters | 4,008 of 70,988 (5.6%) | 4,342 of 76,859 (5.6%) |
| Official zoning conflicts | 0 | 0 |
| Open cells with the wrong official zone (77 allowed) | 0 | 5 |
| Invalid lots flagged by the game (11 allowed) | 1 | 1 |
| Public transport route failures (Caltrain, the two bus routes and the metro) | 0 | 0 |
| Electricity capacity / demand | 1,924,096 / 965,216 | 1,951,408 / 991,632 |
| Water capacity / demand | 2,570,112 / 1,183,968 | 2,570,112 / 1,231,824 |
| Sewage capacity / demand | 1,713,600 / 1,175,328 | 1,713,600 / 1,223,184 |

Both connection reports (`saved-city-connections.txt` and `reload-verification-connections.txt`) are identical:
19,972 drivable road segments, no isolated road node, no building without a return road route, no public
transport route failure, and all 8 level crossings. The two metro reports (`saved-city-metro.tsv` and
`reload-verification-metro.tsv`) are byte-identical as well. They list the six stations, each with its nine
native nodes (three underground and four surface pedestrian connections and two station-track nodes) and none
disabled; the tunnel's 136 nodes and 141 segments, every node 12.0 m below the ground and none flooded; and the
line with its 10 of 10 stops, 5 trains and no failed or pending path. `reload-verification-transit.tsv` lists the
Caltrain line with 4 stops and 4 trains, the two bus routes with 6 stops and 28 and 30 buses, and the Orange Line
(type `Metro`) with 10 stops and 5 trains.

The outside-connection reports (`saved-city-outside.tsv` and `reload-verification-outside.tsv`) show 17 outside
connections in both runs (14 road, 2 train and 1 airplane connection). Each Caltrain station has 4 connection
nodes, no failed segment and intercity trains (5, 4 and 4 for Downtown Mountain View, San Antonio and Sunnyvale
when saved; 7, 10 and 2 after the reload), and the airport row reads
`connectionNodes=2;expected=2;waitingNodes=1;failedSegments=0` with its apron and one intercity plane in the saved
city (`waitingNodes=0` after the reload). The counts that are not gates move as they do in any longer run: crime
notices went from 2 to 4 here (2 to 5 in version 6), deathcare notices from 3 to 4 (6 to 11 in version 6), and
no garbage notice appeared in either run (version 6's reload showed two). The reload flags five cells with the
wrong official zone, the nearest 481 m from a metro entrance (Whisman's), and one invalid lot, as when saved.

**Soak.** `--request metro` on the saved city (it already has its metro, so it adds nothing) found no disabled
node, audited the metro with no fault before and after 24,583 simulation frames (`metro-soak.log` and
`metro-soak-timeline.tsv.gz`; both audit tables were byte-identical to `saved-city-metro.tsv`, so they are not
repeated) and counted the passengers (the log's `Metro passengers` line covers all 385 samples, one every 64
frames; the timeline keeps 128 of them):

- riders were aboard the 5 trains (25 carriages, all underground) in all 385 of 385 samples, up to 196, rising and
  falling as trains loaded and unloaded: 115 at the first sample, then 122, 108, 99, 120 and 131 over the next
  1,800 frames;
- up to 150 citizens were waiting at a metro stop at the same time (146 in the rows the timeline keeps);
- up to 4,510 passengers were aboard the other passenger trains (the log's `Caltrain riders`, which counts
  Caltrain's own trains and the intercity trains that arrive from the edge of the map), against 0 in the
  version-6 soak before the fix.

`deliverables/v7/` holds both runs' reports and tables, the soak's log and timeline, the timeline of the first
build's soak and the version-6 census and soak that located the defect, and sixteen native photographs,
including the four `vta-metro-*.jpg` close-ups. It has no airport soak: that run needs a city without an
airport (the version-4 save) and stays in `deliverables/v5/`, and both audits above pass the airport as before.

#### Known limitations (metro)

The limitations above still apply, except that the second correction round's "VTA light rail is not
represented" no longer holds, plus:

- The line is underground and the real one is not. Each entrance is a 2 × 2 roadside lot on the nearest suitable
  street, not at the real platform, and its station track lies between 1 m and 84 m from the real station.
- The station tracks are the game's fixed 144 m, so the platforms do not match the real ones in length or
  position, and each entrance is the game's `Metro Entrance` model, not the real station's architecture.
- The tunnel runs from the Downtown Mountain View entrance to the Lockheed Martin entrance. The real line
  continues about 1.5 km past the Lockheed Martin station to Borregas, which lies outside the playable area, and
  the plan models none of it.
- The trains are the game's metro trains on one line that runs out and back, dispatched by the game's own rules.
  VTA's timetable and light-rail vehicles are not reproduced.
- In the underground view a train is a flat grey silhouette, so the photographs show its position, not its model.
- The soak shows that passengers board and leave the metro trains, not how many VTA would carry: the riders are the
  game's own citizens, and no figure was compared with VTA's boardings. Its `Caltrain riders` count includes every
  passenger train that is not a metro train, intercity trains among them.
- Only the version-7 save has none of the disabled network nodes described above; the earlier saves keep theirs.

## Rebuilding

The macOS tooling expects the standard Steam installation. Keep Steam signed
in and **fully quit Cities: Skylines before installation**. Install a .NET 8
SDK into `.tools/dotnet` if that local toolchain is absent.

```bash
python3 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
python3 scripts/fetch_geography.py
curl -fSL https://api.openstreetmap.org/api/0.6/relation/1544956/full \
  -o data/cache/mountain-view-boundary.xml
.venv/bin/python scripts/prepare_geography.py
python3 scripts/build_mod.py
python3 scripts/install_mod.py --request build
SteamAppId=255710 SteamGameId=255710 \
  "$HOME/Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app/Contents/MacOS/Cities" \
  -noWorkshop -screen-fullscreen 0 -logFile "$PWD/build/game-build.log"
```

Keep Steam running while the command launches the game. For an unattended run,
prefix the launch with `caffeinate -dimsu`: a Mac sleep trips the driver's
600-second per-step real-time deadline and aborts the run. The one-shot request
is consumed before generation, so a failed or interrupted run is not silently
retried. On the first build request, generation saves a uniquely named empty
**Mountain View Initialization** seed and exits. When `run.log` reports
`INITIALIZATION READY`, repeat `install_mod.py --request build` and the game
launch command. This fresh process initializes native simulation caches without
retaining two loaded cities in memory. Later builds reuse the unchanged empty
seed; its recorded instance identifier and empty contents are checked before
import. The builder then imports spatially grouped street/building batches,
populates the city, advances the simulation, saves under a unique timestamp,
and exits. This can take several minutes. Do not load another
city during generation. The session's autosave timer is stopped without changing
your saved autosave preference, protecting the existing automatic save.

Importer diagnostics:

```text
~/Library/Application Support/Colossal Order/Cities_Skylines/Addons/Mods/MountainViewRecreation/
  run.log
  logs/              # Earlier launches' run.log files, gzipped (newest 20 kept)
  error.txt          # Present if an earlier run encountered an error
  save-name.txt      # The most recent generated save name
  initialization-save.txt  # Empty seed name and instance identifier
  integration-save-name.txt  # Failed integration checkpoint, never a delivered city
  verification.txt
  verification-buildings.tsv
  verified-asset-mapping.tsv
  verification-road-access.tsv
  verification-transit.tsv
  verification-transit-paths.tsv
  verification-rail.tsv
  verification-connections.txt
  verification-crossings.tsv # Native level crossings and Shoreline / Central joins
  verification-junctions.tsv
  verification-deathcare.tsv
  verification-hearses.tsv
  verification-service-coverage.tsv
  verification-service-facilities.tsv
  verification-service-vehicles.tsv
  verification-road-traffic.tsv
  verification-outside.tsv   # Outside connections, train-station connection nodes and the airport
  verification-zoning.tsv    # Open cells whose zone differs from the official target
  verification-power.tsv     # Power poles flagged as not connected
  verification-police.tsv    # Each police headquarters and the citizens nearest to it
  verification-metro.tsv     # Metro stations, tunnel, line and trains (every build and verify run)
  verification-nodes.tsv     # Disabled network nodes on active buildings (header only when none)
  crime-timeline.tsv         # Crime and patrol-car samples written by --request crime
  crime-{start,end}-{stations,buildings}.tsv   # Per-station and per-building detail from --request crime
  airport-audit.tsv airport-outside.tsv        # Airport, apron, connection nodes and flight path before the soak
  airport-audit-end.tsv airport-outside-end.tsv   # The same after the soak (--request airport)
  airport-paths.tsv          # Path diagnostic of the airport's connection lines (--request airport)
  airport-timeline.tsv       # Plane samples written by --request airport
  metro-audit.tsv metro-audit-end.tsv   # Metro stations, tunnel, line and trains before and after the soak (--request metro)
  metro-nodes.tsv            # Census of disabled network nodes at the start of --request metro (header only when none)
  metro-timeline.tsv         # Train and passenger samples written by --request metro
  diagnostic-outside*.tsv    # Outside-connection audit from --request diagnose
  overview.png downtown.png shoreline.png   # Native screenshots written by settle/verify
  interchange-*.png overpass-*.png downtown-station.png   # Close-ups
  rengstorff-crossing.png shoreline-over-central.png   # Close-ups of the fourth correction round
  moffett-airfield.png       # Close-up of the fifth correction round
  vta-bus-depot.png          # Close-up of the sixth correction round
  vta-metro-{downtown,moffett-park,underground,train}.png   # Close-ups of the seventh correction round
  metro-{downtown,moffett-park,underground,train}.png   # The same views, taken by --request metro
  airport-{start,landing,boarding,1,2,3}.png   # Photos taken by --request airport
```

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
has a disabled network node (`verification-nodes.tsv`; see the seventh correction round). Both exit when
finished. The targeted
`--request repair` aligns the recorded city's supplemental service buildings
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

A failed final build check saves a separately named **Mountain View Integration**
checkpoint and leaves `save-name.txt` unchanged. This is diagnostic work, not a
playable deliverable. `--request integrate` explicitly resumes that checkpoint
for targeted street-overlap, rail-switch, lot, utility, water-level, and
planned-transit repairs and repeats the native checks;
`--request settle` resumes the same checkpoint, applies any newly planned
supplemental waste sites, and runs a shorter 4,096-frame service check before
verification. Both requests leave the delivered save untouched if verification
fails.
Transit recovery replaces only the three named routes in the generation plan.
Deathcare diagnostics record waiting-building timers, dead citizens, incoming
hearses, and the fleet's actual destinations and path states before and after
the integration run.
`--request diagnose` loads the integration checkpoint, probes native directed
train-lane paths, service coverage, fleet utilization, road traffic, and water
levels, exports `diagnostic-*.tsv`, and exits without
saving. It does not replace the delivered city.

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

Only run repair/terrain/lots/verify with the matching generation plan installed
(`install_mod.py` copies `city.xml`, `terrain.raw`, `zoning.raw` and
`zone-target.raw` into the mod folder).
The original delivered backup can be loaded normally without running the importer.

```bash
.venv/bin/python -m unittest discover -s tests -v
```

The installer only adds/enables its own mod entry. It preserves all other
settings entries and backs up the original settings file in `build/`.
No proprietary game assemblies are included: compilation references the
user's installed copy.

## Keeping logs small

Early builds left `build/` at 1.7 GiB, including one 1.4 GiB log. About 98% of the
log bytes were one pair of warnings repeated on every frame: the game re-enables
its Depth of Field camera effect each frame, and that shader is unsupported on
macOS/Metal.
While the importer is running a request it now removes that effect from the
camera (your saved graphics settings are not touched). It also gzips the previous
`run.log` to `logs/run-<UTC time>.log.gz` beside it on the next launch and keeps
the newest 20.

Logs that earlier launches left in `build/` can be shrunk with
`scripts/logs.py` (standard library only). Quit the game first; `--dry-run`
changes nothing and may be run at any time.

```bash
python3 scripts/logs.py archive --dry-run   # show what would change
python3 scripts/logs.py archive             # compact the newest logs, archive the rest
python3 scripts/logs.py compact FILE...     # compact individual .log/.log.gz files in place
```

Compacting keeps the first three copies of every exactly repeated log record
(`--copies` changes this), in their original order, and drops later copies.
Each omission is counted in an inline marker and a summary at the end of the
file, so no distinct line is lost. `archive` leaves the five newest logs in
place (compacted) and moves every older `.log`, `.log.gz` or top-level `.txt`
dump of at least 64 KiB to `build/archive/<name>-<modified time>.gz`. It records
each move in `build/archive/INDEX.tsv` with the sizes, omitted record count,
SHA-256 of the original, and a `duplicate_of` entry for byte-identical copies,
which are stored once. A replacement is read back and checked before its
original is deleted. Screenshots, `.tsv`/`.xml` analytics, snapshot folders and
save backups are never touched.

## Geography and attribution

Geographic database: **[OpenStreetMap contributors](https://www.openstreetmap.org/copyright)**,
licensed under the [Open Database License](https://opendatacommons.org/licenses/odbl/1-0/).
Derived geographic data in `data/city.xml` is made available under ODbL.
Original downloads are retained locally in `data/cache/` and excluded from Git;
request URLs are recorded in `data/sources.json`. The municipal boundary is OSM relation
[1544956](https://www.openstreetmap.org/relation/1544956).

Municipal roads, zoning districts, and general-plan land use:
**[City of Mountain View GIS](https://maps.mountainview.gov/arcgis/rest/services/Public/)**,
referenced from the city's
[zoning page](https://developmentpermits.mountainview.gov/about-permits/zoning).
`data/planning/sources.json` records the exact official layers, query fields,
feature counts, and retrieval time. The zoning webpage and linked precise-plan
PDFs returned HTTP 403 during this work; the city's public GIS datasets were
accessible and are the source used here.

Elevation: [Mapzen/AWS Terrain Tiles](https://registry.opendata.aws/terrain-tiles/),
Skadi tiles `N37W123` and `N37W122`. The game uses a 40 m vertical datum offset,
1081 x 1081 unsigned 16-bit heights, and 64 height units per metre.
`heightmap.png` is north-up; `terrain.raw` is little-endian, south-to-north.

## License

The code (`mod/`, `scripts/` and `tests/`) is released under the [MIT License](LICENSE).
The data keeps the terms of its sources, described in
[Geography and attribution](#geography-and-attribution) above. The `.crp` saves in
`deliverables/` are Cities: Skylines save files of that data and need the game to open;
no game assemblies are redistributed.

Notices:

- **City of Mountain View.** The City's GIS layers (road centerlines, zoning districts and
  general-plan land use, copied into `data/planning/`) are provided by the City "as is" and
  without warranty. This project is unofficial and is not endorsed by the City.
- **Elevation.** United States 3DEP (formerly NED) and global GMTED2010 and SRTM terrain data
  courtesy of the U.S. Geological Survey, via Mapzen/AWS Terrain Tiles.
- **Game.** Cities: Skylines is a trademark of Paradox Interactive. This project is unofficial
  and is not affiliated with or endorsed by Paradox Interactive or Colossal Order.

`data/preparation-report.json` records actual import counts and omissions.
`data/layout-preview.png` is a geography preview, not an in-game screenshot.
