# Sixth correction round: the bus depot at VTA's North Division yard

[Correction rounds](README.md) | Previous: [Fifth correction round](05-moffett-airfield.md) | Next: [Seventh correction round](07-vta-metro.md)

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

## Outcome (version 6)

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

## Known limitations (bus depot)

The limitations of the [previous round](05-moffett-airfield.md#known-limitations-airport) still apply, plus:

- The depot is the game's fixed 48 × 48 m `Bus Depot`, set over the real Coach Terminal garage; that building's
  shape, the yard's bus parking and its other buildings are not reproduced.
- It faces an unnamed service road inside the yard, not La Avenida itself, and the buses leave by that road.
- The plan places a single Bus Depot, as before. The other `depot=bus` polygons in the data are not used.
- The two routes and their stops are unchanged, so each bus now starts from the yard instead of from the Transit
  Center. The verification checks that each route is complete, with ready paths and vehicles, not how the buses
  move through North Bayshore.
