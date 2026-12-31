# Correction rounds

After the first delivery, the city was corrected and extended in six rounds, each delivering a new save. A round's
page says what was wrong or missing, what changed in the [generation plan](../generation-plan.md) and the importer,
what the verification measured and what is still not right. Its known limitations add to the previous round's.

| Round | Delivered | What it changed |
|---|---|---|
| [Second](02-roads-rail-zoning-power.md) | version 2 | Roads, rail, zoning, power and workplace levels |
| [Third](03-crime-and-police.md) | version 3 | Crime and police |
| [Fourth](04-level-crossings-and-shoreline.md) | version 4 | Level crossings and Shoreline over Central |
| [Fifth](05-moffett-airfield.md) | version 5 | Moffett Federal Airfield (KNUQ) |
| [Sixth](06-bus-depot.md) | version 6 | The bus depot in VTA's North Division yard |
| [Seventh](07-vta-metro.md) | version 7 | VTA light rail as an underground metro |

## Verification

Each build is checked twice: on the saved city, and after a separate game run loads the save and advances at least
16,384 more simulation frames. The reports and photographs are in `deliverables/vN/`. In every round, both runs had:

- no native simulation errors;
- no road-access, abandoned, flooded, electricity, water or insufficient-service warnings;
- no building without power and no unconnected power pole;
- no level 2–3 workplace below its service floor;
- no conflict with the official zoning.

Each round's *Outcome* table adds the figures that vary and the gates specific to that round.

## Deliveries

Earlier deliveries stay in the repository for comparison. Version 7 is the current one
([Playing](../playing.md) says how to load it).

| Version | Save | Folder | How it differs | Changed by |
|---|---|---|---|---|
| 7 | `Mountain View Recreation 20261213-181920` | `deliverables/v7/` | The current delivery | |
| 6 | `Mountain View Recreation 20261213-070147` | `deliverables/v6/` | The same city without the metro | The [seventh correction round](07-vta-metro.md) adds the metro |
| 5 | `Mountain View Recreation 20261213-042559` | `deliverables/v5/` | The same city with its bus depot beside the downtown Transit Center | The [sixth correction round](06-bus-depot.md) moves the depot to VTA's North Division yard |
| 4 | `Mountain View Recreation 20261212-221458` | `deliverables/v4/` | The same city without the airport | The [fifth correction round](05-moffett-airfield.md) adds the airport |
| 3 | `Mountain View Recreation 20261212-085924` | `deliverables/v3/` | Draws the railway crossing at Rengstorff Avenue as an overpass and welds Shoreline Boulevard into Central Expressway | The [fourth correction round](04-level-crossings-and-shoreline.md) fixes both |
| 2 | `Mountain View Recreation 20261212-042958` | `deliverables/v2/` | Has too few police stations | The [third correction round](03-crime-and-police.md) fixes that |
| 1 | `Mountain View Recreation 20261206-100402` | `deliverables/` | The first delivery, which predates all the corrections | The [second correction round](02-roads-rail-zoning-power.md) is the first of them |
