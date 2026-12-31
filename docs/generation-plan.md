# Generation plan

**Roads.** The generator replaces duplicated directional road representations with the municipal street centerlines,
fills gaps with actual OSM roads, and keeps connected, return-reachable frontage. Local one-way branches with no
return route are omitted rather than leaving unusable zoning beside them. Collinear overlapping sections are merged
in the native network, keeping their allowed travel directions rather than stacking road models.

**Assets.** The installed asset catalog selects functional libraries, parks and playgrounds, full-size Fire Stations
and Police Headquarters, and regional waste and deathcare on existing neighboring roads. `data/asset-mapping.json`
records all 711 loaded building assets and every placed, substituted, deduplicated or unplaced mapped facility.

**Deathcare and police.** Mapped mortuaries and funeral directors provide native deathcare through the Crematory
asset, a functional proxy rather than a claim that every funeral home cremates on site. Regional and in-city police
headquarters supplement the three mapped ones, whose fleets were saturated in the native simulation; the
[third correction round](rounds/03-crime-and-police.md) sizes the full set (33 stations).

**Waste recovery.** The plan has 32 supplemental `Waste Recovery` sites (the buildings of that name in
`data/city.xml`): 23 regional roadside facilities named for Sunnyvale (11), Los Altos (6), Palo Alto (5) and Moffett
(1), and 9 Mountain View plants. They were added over successive rounds of the native simulation's dispatch
diagnostics, wherever the truck fleet neared capacity or calls stayed unserved.

**Power.** Late electricity repairs attach buildings to line components connected to a power plant, rather than
assuming the nearest power-line segment is energized.

**Growables** start at the lowest fitting native level and upgrade through normal simulation. An earlier selection
favored level 2, which created offices and industry whose initial service requirements exceeded their neighborhoods.

**Transit.** Three native passenger train stations sit on the Caltrain line itself (see the
[second correction round](rounds/02-roads-rail-zoning-power.md)). Two bus routes share the downtown interchange; the
game has no combined train/bus terminal, so this is a train station with passenger bus stops. The bus depot is a
separate native asset in VTA's North Division yard in North Bayshore (see the
[sixth correction round](rounds/06-bus-depot.md)), not a depot mislabeled as a passenger terminal. No tram assets are
loaded, so VTA light rail is not a surface line: since the [seventh correction round](rounds/07-vta-metro.md) it is
one native underground Metro line, not heavy rail.

**Zoning.** Official zoning and general-plan polygons guide an 8 m native-zone mask, and
`data/planning/zoning-changes.json` records the resulting classification changes. This is a game-zone crosswalk, not
a legal parcel-conformance assessment: precise-plan subarea labels take precedence, with general-plan context for the
remaining planned-community areas. Protected and public land is excluded from generic growables.
