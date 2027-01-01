# Verification

A city is not verified because nothing complained. It is verified when every gate passes on the saved city **and**
on a separate game run that loads the save and advances at least 16,384 more frames, **and** counters prove the
simulation was doing something while it ran.

## The gates

These are the five outcomes every Mountain View build showed on both runs (`docs/rounds/README.md`). Keep them, and add
your city's own as rounds find defects. The importer enforces them with tolerances, and with some numbers that are
Mountain View's own (next section).

1. No native simulation errors.
2. No road-access, abandoned, flooded, electricity, water or insufficient-service warnings.
3. No building without power and no unconnected power pole.
4. No level 2 or 3 workplace below its service floor.
5. No conflict with the target zoning (trivially true if you built no zoning).

`verify` writes `verification.txt` and the `verification-*.tsv` tables into the mod folder; the list is in
`docs/rebuilding.md`. Copy the ones you cite into `deliverables/`.

## What `verify` enforces

`Verify` at the end of `mod/CityBuilder.cs` is the authority, and it differs from the list above:

- **Counted against the plan** (citywide totals; no check matches a planned site or building to a real one): at least
  90% of the planned homes exist and 90% of the planned buildings are completed; there are at least as many network
  segments as planned roads (pipes and power lines count too, so this proves little about roads), two citizens per
  residential building and as many police headquarters as planned; at most one invalid lot per 1,000 homes. Flooded
  buildings, simulation errors and coastal-terrain failures must be zero.
- **Services:** an outside connection exists; electricity, water and sewage are in use and their capacity covers the
  demand; no water pollution; at least one garbage truck has been created (anywhere, moving or not).
- **Tolerances:** abandoned buildings and electricity-timer warnings up to 1% of the completed ones; crime notices up to
  0.2%; open cells with the wrong official zone up to one in 1,000 of those assigned; at most 1% of populated buildings
  beyond `PoliceNearLimit` of a police station and none beyond `PoliceFarLimit`.
- **Strict:** no water, road-access, service, unserved garbage or deathcare problem; no power notice, unconnected pole
  or disabled network node; no starved upgrade, zoning conflict or sewage outlet without nearby water; and no
  connection failure: an isolated road node, a building without a return route, a transit line that is incomplete or
  has no vehicles, a wrong junction or level crossing, an outside connection without its building or flow, or a station
  or airport not linked to them.
- **Mountain View's numbers:** population, tiles, fleets, coastal points, police load and the connectivity seed
  ([fixtures to replace](adapting-to-a-new-city.md#verification-fixtures)).

Quote the figures in `verification.txt`, not only the pass line.

## Prove activity, not silence

Zero warnings in a city that never ran is a pass that proves nothing. Assert the opposite as well:

- **Frames advanced.** At least 16,384 after the reload. The importer finalises bulk construction without advancing
  the displayed date, so verification counts only the real frames that follow (`docs/mod-requests.md`).
- **Vehicles and riders above zero** wherever the plan has transit. `verify` audits routes, paths and vehicles and
  refuses a disabled station node, but it does not count passengers. Only the `metro` soak does: it fails the run if
  no passenger ever boards a metro train. Nothing fails a run for empty heavy-rail trains (the soak only reports
  `peak Caltrain riders`), so for a railway ask the user to watch one carry people in phase 7. In the seventh round the
  metro passed every audit while carrying nobody in all 139 timeline samples: its station nodes were disabled, and the
  game's passenger routing does not use a stop on a disabled node. The fix is that every building is created through
  `CityBuilder.Building()`, which calls `BuildingManager.UpdateFlags` right after making it active, and that `verify`
  audits disabled nodes (`verification-nodes.tsv`). The final soak logged `samples with riders=385 of 385`
  (`deliverables/v7/metro-soak.log`).

## Put each check at the cheapest layer that can see the defect

| Layer | Cost | What it sees |
|---|---|---|
| Plan tests, `tests/` | about 7 seconds | geometry and data: crossings, dead ends, reachability from the map edge, clearance, grades, footprints, the zone crosswalk |
| Plan report and `layout-preview.png` | seconds | counts, categories, skipped buildings, a layout that looks wrong |
| `verify` | 7 to 8 minutes | every gate and audit on the saved city |
| `diagnose`, `settle` | 2 to 5 minutes | service coverage, path states and fleet use on a checkpoint |
| Soaks: `crime`, `airport`, `metro` | 5 to 50 minutes | behaviour over time |

Both defects of the fourth round (level crossings drawn as bridges, Shoreline welded into Central) were "in the
generation plan, not in the importer" (`docs/rounds/04-level-crossings-and-shoreline.md`), so a plan test was the
right place for them. When a round finds a defect, write the check that would have found it at the cheapest layer
and keep it.

## Which soaks to run

- Always: `verify` on every delivered save.
- `crime` once the city has a real population. Mountain View's soak on the 67,450-citizen version 2 showed crime
  notices rising and every patrol car out; the fix, 33 police stations sized from the settled city, came from that
  soak's per-station and per-building tables (`docs/rounds/03-crime-and-police.md`).
- `airport` only if your plan has one, after its plan tests pass. The request adds the **plan's** airport to the
  **recorded** save (the one named in `save-name.txt`, the latest build), so the plan must hold the airport and the save
  must not: the importer throws "The city plan has no airport" or "The city already has an airport" otherwise
  (Mountain View's version 4 qualified; versions 5 to 7 did not). So build and verify a city from a plan without the
  airport, switch the airport on in the plan, request the soak, and only then build the final city from that plan. The
  final build replaces the recorded save, and a later airport soak would be refused. Two things make the trial honest:
  - **Keep the airfield's ground work in the baseline.** The soak adds only the airport's roads and building (roads of
    kind `airpath` or from `synthetic-airport-access`, buildings of kind `airport`). It does not redo terrain, zoning
    or tree clearance. In Mountain View's generator those come from the planned airport: `prepare_foundations` grades
    under the building and its access road and levels the strip (`flatten`), the zoning grid leaves the strip unzoned
    (`unzoned`) and trees keep clear of it (`avoid`), all in `scripts/prepare_geography.py`. A generator that skips the
    airport altogether does none of this, so build the baseline from the full plan with just those roads and that
    building taken out of the written `city.xml`. This comes from reading the code; no other city has done it.
  - **`AIRPORT TEST COMPLETE` is not a pass.** It prints whenever the frames ran. The soak only logs `AuditAirport`'s
    fault count (no airport or apron, a notice on either, no power, water or road access, or a connection whose path
    was not found), unlike `metro`, whose last audit fails the run. So read both `Airport audit:` lines of `run.log` for
    `faults=0` and the completion line for `landing=True`. The soak forces that landing by redirecting a waiting plane,
    so it shows that the airport can receive one, not that the city draws air traffic; `boarding=True` adds only that a
    plane then stood at the stop (no passengers are counted). Look at `airport-timeline.tsv` and the photographs too.
- `metro` only if your plan has one, after its plan tests pass. It adds the metro to a save without one, or soaks the
  one that is there, and fails if no passenger ever boards.

## Reporting honestly

- Quote the figure and the file it came from. Do not turn a failure into a pass by rewording it.
- Say which checks ran and which did not. "Verified" means the gates passed with activity proven; "playable" is a
  claim you can make only after the user has loaded the save and played it (phase 7 of the skill).
- A checkpoint (`<prefix> Integration ...`) is never a delivery, however close it looks.
