# Third correction round: crime and police

[Correction rounds](README.md) | Previous: [Second correction round](02-roads-rail-zoning-power.md) | Next: [Fourth correction round](04-level-crossings-and-shoreline.md)

Many buildings showed the crime notice. `--request crime` (see [Importer requests](../mod-requests.md#crime-soak)) loaded the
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

## Outcome (version 3)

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

## Known limitations (police and crime)

The limitations of the [previous round](02-roads-rail-zoning-power.md#known-limitations) still apply, plus:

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
