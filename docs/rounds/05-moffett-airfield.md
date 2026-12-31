# Fifth correction round: Moffett Federal Airfield (KNUQ)

[Correction rounds](README.md) | Previous: [Fourth correction round](04-level-crossings-and-shoreline.md) | Next: [Sixth correction round](06-bus-depot.md)

The city had no airport. Moffett Federal Airfield lies about 3.6 km north-east of downtown and is mapped in the
OpenStreetMap data the plan already uses, but the asset mapping listed the game's `Airport` as
`no_matching_functional_site_selected`. It is `mapped` now: one native `Airport` stands at the airfield and is linked
by a flight path to an airplane connection on the map edge, which supplies the intercity flights.
`moffett-airfield.jpg` in `deliverables/v5/` is a native close-up of the reloaded city.

**What the game offers.** The installed game has one airport. The `Airport` (`TransportStationAI`, 16 × 8 cells,
128 × 64 m) is a roadside lot whose 480 m runway and taxiway are paths laid 124 m and 78 m from the lot's centre,
beyond the lot itself, with stops that run from the taxiway into the lot; an `Airport Apron` sub-building completes
it. Planes fly to and from the `Airplane Connection` outside building along `Airplane Path` segments, a network only
planes use. The lot is a fixed prefab, so Moffett's two parallel 2.5-2.8 km runways cannot be reproduced; the native
runway is laid over the middle of one of them.

**Plan.** `plan_airport` (`scripts/airport.py`, called from `prepare_geography.py`) adds:

- the `Airport`, named `Moffett Federal Airfield (KNUQ)`, at (2797.5, 2090.6). Its runway lies over the middle of OSM
  way 4338473 (`ref=14L/32R`, 2,803 m, the longer of the two parallel runways): the native runway's middle is 1,420 m
  from the real runway's south-east end and its axis 124 m from the lot's centre, on the side away from the access
  road;
- an airfield strip of 504 × 174 m around the lot and runway that is kept clear: no zone, tree or other building on or
  near it, and the ground levelled to the 44.0 m datum. The plan fails if a road comes within 6 m of the strip or the
  strip is not 60 m inside the playable area;
- the 50 m `Airfield Access Road`, from the nearest ground-level street node within 400 m whose straight run crosses
  no other road to a point one road width (8 m) short of the lot's road edge;
- one straight chain of 33 `Airplane Path` segments (34 nodes, 11.3 km). It starts 40 m beyond the runway's
  south-east end and runs south-south-east to the map edge, where the last node is the outside connection and carries
  the `Airplane Connection` building.

In the plan, nodes went from 17,918 to 17,953, segments from 20,214 to 20,248, outside nodes from 16 to 17 (14 road
connections, 2 train connections and the airplane connection) and building sites from 13,016 to 13,017.

**The connection path.** The first airport the importer built was linked to the airplane connection, but the paths of
the link stayed failed, so no plane could use it. `TransportStationAI.CreateConnectionLines` puts the outside stop at
the middle of the connection's last segment, and `PathManager.FindPathPosition` only considers segments with an end
node within 96 m of the position it looks up. The flight path's last segment was 341 m long, which put the stop about
170 m from both of its ends, so no segment was found. The last segment is now 120 m (`CONNECTION_STEP`), preceded by
32 segments of about 348 m, and a unit test requires half of it to stay below 96 m. The game also caps a plane's path
at 20 km (`AircraftAI.StartPathFind`); in the soak the path from the airport to the outside stop measured 12.5 km
(11.9 km back), including the runway and taxiways, well inside that limit.

**Importer.** The importer builds the flight path, the access road, the `Airport` and its `Airport Apron` from the
plan (`mod/CityBuilder.cs`) and joins the airport to the grid. The airport can only link to the outside connection
after the game's first network update has flagged the connection as incoming and outgoing, so
`RefreshStationConnections` (now covering airports as well as train stations) runs as a late build step and in the
integration repair. `VerifyOutsideConnections` (`mod/OutsideConnections.cs`) gates the build and the reload on the
airport: as many airplane connections and airports as planned, two connection nodes (one per direction) for each
airplane connection, no failed connection path, an apron whose parent is the airport, and an airport that is completed
and neither abandoned nor burned down. Its `airport` row in `verification-outside.tsv` also counts the intercity
planes. The audit and the soak's helpers are in `mod/Airport.cs` and `mod/AirportDiagnostics.cs`; `AirportTests` and
`AirportPlanTests` in `tests/test_geography.py` cover the plan side.

**Landing soak.** A fresh city has no tourists waiting at the airplane connection, and the planes the game spawns
there wait about 3,000 frames and leave, so natural arrivals are rare. The
[airport soak](../mod-requests.md#airport-soak) (`--request airport`) therefore loads the version-4 save, adds the
plan's airport and runs it for 16,384 frames at speed 3, redirecting the first plane waiting at the outside stop to
the airport's stop to force a landing; it saves nothing. In `deliverables/v5/airport-timeline.tsv` the redirected
plane (7283) does what a passenger flight should: it waits at the outside stop and is redirected (frame 0), flies
(193), lands (7,937), taxis at the runway's north-west end (8,545), stops at the gate (9,153) for about 3,200 frames,
the game's loading wait, takes off (13,441) and flies again toward the outside stop (13,505). Plane 6715, which the
airport spawned itself, taxied to the runway's south-east end, took off to the north-west, turned back, flew the
whole path at about 1.7 km and was on the ground at the outside stop by frame 8,545, where it waited and was released
(gone by frame 14,017). Both audits, before and after the soak, report 0 faults, 1 airport, 34 flight-path nodes and
33 flight-path segments.

## Outcome (version 5)

The saved city and the reload both pass every gate under [Verification](README.md#verification) and the new airport
gate. The reload advanced the frame counter from 117,772 to 134,244; the reports are
`deliverables/v5/saved-city-report.txt` and `reload-verification.txt`. The figures that vary are below.

| | Saved city | After the reload |
|---|---:|---:|
| Buildings (homes) | 18,200 (11,326) | 18,280 (11,325) |
| Citizens | 60,643 | 65,051 |
| Airports / airplane connections / failed airplane paths | 1 / 1 / 0 | 1 / 1 / 0 |
| Native level crossings (8 planned), invalid crossings or Shoreline / Central joins | 8, 0 | 8, 0 |
| Garbage and deathcare warnings (none outside service coverage) | 0 and 6 | 0 and 6 |
| Crime warnings | 2 | 6 |
| Police headquarters | 33 | 33 |
| Populated buildings more than 1 km / 1.5 km from a headquarters | 24 / 0 of 12,421 | 26 / 0 of 12,504 |
| Citizens nearest to the busiest headquarters | 3,925 of 67,332 (5.8%) | 4,153 of 70,911 (5.9%) |
| Open cells with the wrong official zone (77–78 allowed) | 0 | 1 |
| Invalid lots flagged by the game (11 allowed) | 0 | 0 |
| Caltrain stops / trains / failed or pending paths | 4 / 4 / 0 | 4 / 4 / 0 |
| Electricity capacity / demand | 1,923,264 / 944,016 | 1,939,872 / 961,424 |
| Water capacity / demand | 2,570,112 / 1,142,288 | 2,570,112 / 1,171,984 |
| Sewage capacity / demand | 1,713,600 / 1,133,648 | 1,713,600 / 1,163,344 |

The airport row of the outside-connection report (`saved-city-outside.tsv` and `reload-verification-outside.tsv`) is
identical in both runs: `Moffett Federal Airfield (KNUQ)` at (2797.5, 44.0, 2090.6),
`connectionNodes=2;expected=2;waitingNodes=1;failedSegments=0`, its apron present, one intercity plane, `ok`. In both
runs the three Caltrain stations each have 4 connection nodes and no failed segment, and the outside connections are
17 (14 road, 2 train and 1 airplane connection). `deliverables/v5/` also holds the airport audit
(`airport-audit-end.tsv`), the path diagnostic (`airport-paths.tsv`), the soak's `airport-timeline.tsv` and
`airport-soak.log`, and photographs: `airport-landing-roll.jpg` (the plane on the runway after landing),
`airport-at-gate.jpg` (the plane at its gate) and the earlier close-ups.

## Known limitations (airport)

The limitations of the [previous round](04-level-crossings-and-shoreline.md#known-limitations-crossings) still apply,
plus:

- The airfield has one 480 m runway and one terminal apron, not Moffett's two parallel 2.5-2.8 km runways; the
  runway covers only the middle of the real 14L/32R, so its ends do not match the real ones.
- Flights are the game's own intercity planes between this airport and the airplane connection on the map edge; the
  importer defines no airplane lines and no airport-to-airport service.
- Arrivals follow the game's rule that a plane lands only when tourists wait at the airplane connection. The landing
  was shown in a soak that forces one; the delivered city is verified by the build and reload audits (connection
  nodes, paths, apron, power, an intercity plane), not by a landing of its own.
- The game flies planes 1.3-1.7 km above the ground along the flight path and lets them wander up to 500 m to either
  side. They land from the south-east, take off to the north-west, turn back in a wide loop to join the flight path
  again, and each stays at the gate for about 3,200 frames.
- The flight path is a straight line from the airfield to the map edge, not Moffett's real approach and departure
  routes.
