# Data sources and attribution

Geographic database: **[OpenStreetMap contributors](https://www.openstreetmap.org/copyright)**,
licensed under the [Open Database License](https://opendatacommons.org/licenses/odbl/1-0/).
Derived geographic data in `data/city.xml` is made available under ODbL.
Original downloads are retained locally in `data/cache/` and excluded from Git;
request URLs are recorded in `data/sources.json`. The municipal boundary is OSM relation
[1544956](https://www.openstreetmap.org/relation/1544956).

Municipal roads, zoning districts, and general-plan land use:
**[City of Mountain View GIS](https://maps.mountainview.gov/arcgis/rest/services/Public/)**,
referenced from the city's
[zoning page](https://developmentpermits.mountainview.gov/about-permits/zoning).
`data/planning/sources.json` records the exact official layers, query fields,
feature counts, and retrieval time. The zoning webpage and linked precise-plan
PDFs returned HTTP 403 during this work; the city's public GIS datasets were
accessible and are the source used here.

Elevation: [Mapzen/AWS Terrain Tiles](https://registry.opendata.aws/terrain-tiles/),
Skadi tiles `N37W123` and `N37W122`. The game uses a 40 m vertical datum offset,
1081 x 1081 unsigned 16-bit heights, and 64 height units per metre.
`heightmap.png` is north-up; `terrain.raw` is little-endian, south-to-north.

The project's own license and the notices for the City, USGS and game trademarks are in the
[README](../README.md#license).
