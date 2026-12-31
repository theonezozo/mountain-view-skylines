# Seventh correction round: VTA light rail as an underground metro

[Correction rounds](README.md) | Previous: [Sixth correction round](06-bus-depot.md)

The city had no light rail. VTA's Orange Line runs from Downtown Mountain View through Whisman, Middlefield,
Bayshore/NASA and Moffett Park to Lockheed Martin and on east, and the OpenStreetMap data the plan already uses
holds its two tracks (`railway=light_rail`), its stations and its two route relations (`10561835` and
`10561836`). The [second correction round](02-roads-rail-zoning-power.md) could not represent it, because the installed game loads no tram or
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

## A defect the first soak found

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

## Outcome (version 7)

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

## Known limitations (metro)

The limitations of the [previous round](06-bus-depot.md#known-limitations-bus-depot) still apply, except that the [second correction round's](02-roads-rail-zoning-power.md#known-limitations) "VTA light rail is not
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
