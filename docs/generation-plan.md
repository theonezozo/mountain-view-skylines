# Generation plan

The version-2 generator replaces duplicated directional road representations
with municipal street centerlines, supplements gaps with actual OSM roads, and
keeps connected, return-reachable frontage. Local one-way branches without a
return route are omitted rather than leaving unusable zoning beside them.
Collinear overlapping street sections are merged in the native network,
retaining their allowed travel directions rather than stacking road models.
It uses the installed asset catalog
to select functional libraries, parks and playgrounds, full-size Fire Stations
and Police Headquarters, and regional waste/deathcare on existing neighboring
roads. `data/asset-mapping.json` records all 711 loaded building assets and every
placed, substituted, deduplicated, or unplaced mapped facility.
Mapped mortuaries and funeral directors provide native deathcare through the
Crematory asset; this is a functional proxy, not a claim that every real funeral
home performs on-site cremation. Regional and in-city police headquarters supplement
the three mapped headquarters, whose fleets were saturated in the native simulation;
the [third correction round](rounds/03-crime-and-police.md) sizes the full set (33 stations).
Waste recovery is distributed along neighboring-town roads on the west and south
as well as the north and east. A fourth supplemental recovery site was added in
Palo Alto, Sunnyvale North, and Sunnyvale Central after the native simulation
showed the existing truck fleet nearing capacity. Two in-city recovery plants
were also placed in western and southern service gaps identified by dispatch
diagnostics. Five more roadside facilities now cover the outer-western, northern,
northwestern, eastern, and southern clusters that remained unserved. Follow-up
dispatch diagnostics identified three smaller in-city gaps, so additional
recovery sites were placed in the east, northwest, and southeast. A further
regional roadside facility was added at the south edge after the latest native
dispatch report narrowed the remaining warnings to that cluster. The next report
identified a final east-side pair and one neighboring-town facility gap; both
have dedicated roadside recovery sites in the current plan. The latest dispatch
check concentrated the remaining calls in the southwest and northwest, prompting
two more sites there. The current southern plan also includes an additional
central recovery site to shorten trips between the remaining south-side calls,
and one final eastern site near the last unserved warning.

Late electricity repairs attach buildings to line components connected to a
power plant, rather than assuming the nearest power-line segment is energized.

Imported growables start at the lowest fitting native level and upgrade through
normal simulation. The earlier selection favored level 2, creating offices and
industry whose initial service requirements exceeded their neighborhoods.

The transit plan uses three native passenger train stations, two bus routes
sharing the downtown interchange and, since the [seventh correction round](rounds/07-vta-metro.md), one
underground metro line. The stations sit on the Caltrain line itself
(see the [second correction round](rounds/02-roads-rail-zoning-power.md)). The installed game has no combined train/bus terminal, so this is
a train station with passenger bus stops. The city's bus depot is a separate
native asset in VTA's North Division yard in North Bayshore (see the [sixth
correction round](rounds/06-bus-depot.md)), not a depot mislabeled as a passenger terminal. No tram
assets are loaded, so VTA light rail is not a surface line: the [seventh correction
round](rounds/07-vta-metro.md) adds it as the game's native underground Metro, not as heavy rail.

Official zoning and general-plan polygons guide an 8 m native-zone mask.
`data/planning/zoning-changes.json` records the resulting classification changes.
This is a game-zone crosswalk, not a legal parcel-conformance assessment:
precise-plan subarea labels take precedence, with general-plan context for
remaining planned-community areas. Protected/public land is excluded from
generic growables.
