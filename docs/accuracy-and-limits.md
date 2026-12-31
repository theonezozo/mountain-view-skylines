# Accuracy limits

Where the city departs from the real Mountain View:

- **Buildings** use existing game models, not exact custom models of Mountain View buildings, fitted to the game's
  lot sizes; some cannot fit and are omitted. Imported growables are snapped to collision-free native zoning cells
  within 64 m of their original placements, sometimes with a smaller model, so the game does not demolish mismatched
  lots.
- **Services** are supplemented with fictional regional roadside facilities (power, water, sewage, garbage,
  deathcare and police), some in neighboring towns, for playability.
- **Outlying highways and railways** are synthetic connections to the game boundary.
- **Terrain and coast.** Elevation is smoothed and adjusted around mapped land use and known roads and buildings.
  Mapped water multipolygons preserve Shoreline Lake; incomplete outer Bay and slough polygons keep a simplified
  elevation-based shoreline.
- **Rail.** The railway corridor carries a native Caltrain passenger line with three stations and intercity trains
  (see the [second correction round](rounds/02-roads-rail-zoning-power.md)). VTA light rail is a native underground
  Metro, not a surface line, and each entrance stands on the nearest suitable street rather than on the real platform
  (see the [seventh correction round](rounds/07-vta-metro.md)).
- **Moffett Federal Airfield** is the game's fixed-size Airport over the middle of runway 14L/32R: one 480 m runway
  instead of two parallel 2.5-2.8 km ones, served by the game's intercity planes.

Each [correction round](rounds/README.md) also lists the limitations specific to what it changed.
