# Fourth correction round: level crossings and Shoreline over Central

[Correction rounds](README.md) | Previous: [Third correction round](03-crime-and-police.md) | Next: [Fifth correction round](05-moffett-airfield.md)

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

## Outcome (version 4)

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

## Known limitations (crossings)

The limitations of the [previous round](03-crime-and-police.md#known-limitations-police-and-crime) still apply, except that the raised hubs at the Central Expressway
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
