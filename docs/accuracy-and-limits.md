# Accuracy limits

Where the city departs from the real Mountain View:

- Architecture uses existing game models, not exact custom
  models of Mountain View buildings. Buildings are fitted to the game's lot
  sizes; some cannot fit and are omitted.
- Municipal services are supplemented
  with fictional regional roadside facilities (power, water, sewage, garbage,
  deathcare and police), some in neighboring towns, for playability.
- Outlying highway
  and railway extensions are synthetic connections to the game boundary.
- Imported growables are snapped to collision-free native zoning cells within
  64 metres of their original placements, sometimes using smaller models. This
  prevents the game from automatically demolishing mismatched imported lots.
- Coastal elevation is smoothed and adjusted around mapped land use and known
  roads/buildings. Mapped water multipolygons preserve Shoreline Lake; incomplete
  outer Bay/slough polygons retain a simplified elevation-based shoreline.
- The railway corridor carries a native Caltrain passenger line with three stations
  and intercity trains (see the [second correction round](rounds/02-roads-rail-zoning-power.md)).
- VTA light rail is a
  native underground Metro, not a surface line, and each entrance stands on the nearest
  suitable street rather than on the real platform (see the
  [seventh correction round](rounds/07-vta-metro.md)).
- The airfield is the game's fixed-size Airport placed over the middle of
  runway 14L/32R, so it has one 480 m runway instead of Moffett's two parallel
  2.5-2.8 km runways, and its flights are the game's intercity planes.

Each [correction round](rounds/README.md) also lists the limitations specific to what it changed.
