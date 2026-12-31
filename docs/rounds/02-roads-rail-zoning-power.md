# Second correction round

[Correction rounds](README.md) | Next: [Third correction round: crime and police](03-crime-and-police.md)

**Roads.** Edges that cross without sharing a node are classified. Flat
crossings, and dead ends that stop a few metres short of another street, become
real junctions. Crossings at different levels (OSM bridges and tunnels, freeways
over streets, ramps, and roads over the railway other than the mapped level
crossings of the [fourth correction round](04-level-crossings-and-shoreline.md)) become overpasses instead of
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

## Outcome (version 2)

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

## Known limitations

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
