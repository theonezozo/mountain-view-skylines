# Mountain View for Cities: Skylines

A native Cities: Skylines (original) recreation of Mountain View, California.
This is **not a browser mockup**: the local importer builds a city through the
installed game's own simulation API and asks the game to save a `.crp` file.

| The whole map | Downtown |
|---|---|
| ![In-game overview of the whole map](deliverables/v7/overview.jpg) | ![In-game view of downtown Mountain View](deliverables/v7/downtown.jpg) |

## What is in the city

- Real OpenStreetMap street geometry and street names, including Castro Street,
  El Camino Real, US 101, SR 85, SR 237, and the Caltrain corridor.
- Approximately 10,900 real building sites guide the import. The delivered
  save holds 18,234 native buildings (11,323 of them homes, the rest grown by the
  simulation on zoned land) and about 65,000 citizens.
- A 17.28 km terrain map at approximately 1:1 geographic scale, with all 25
  central tiles unlocked.
- Named neighborhoods, parks, Shoreline, Googleplex, Computer History Museum,
  City Hall, El Camino Hospital, and an approximate Hangar One.
- Underground water pipes, native overhead electricity distribution, service facilities,
  water treatment, and outside highway/rail connections.
- Moffett Federal Airfield (KNUQ): the game's native Airport and its apron, with the
  runway laid over the real one, an access road, and intercity flights to the edge of
  the map (see the [fifth correction round](docs/rounds/05-moffett-airfield.md)).
- The city's one native Bus Depot, in VTA's North Division yard on La Avenida in North
  Bayshore (see the [sixth correction round](docs/rounds/06-bus-depot.md)).
- VTA's light rail as one native underground Metro line: the Orange Line's six stations
  inside the map, as Metro Entrances on streets beside the real ones, joined by a tunnel
  that follows the real alignment, with trains running its length (see the
  [seventh correction round](docs/rounds/07-vta-metro.md)).

It is an approximation. Buildings use the game's existing models, fitted to its lot sizes (some do not fit and
are omitted), and the municipal services are supplemented with fictional regional facilities for playability.
[Accuracy limits](docs/accuracy-and-limits.md) lists every place where the city departs from the real one.

## Quick start

The paths and tooling here are for macOS, the platform the city was built and verified on.

### Play the city

The delivered city is a save file, so you do not need the importer to load it.

1. Copy `deliverables/v7/Mountain View Recreation 20261213-181920.crp` into
   `~/Library/Application Support/Colossal Order/Cities_Skylines/Saves/`.
2. Start Cities: Skylines and choose **Load Game → Mountain View Recreation 20261213-181920**.

The city is saved paused, with 25 unlocked tiles. All of its content is native game data and assets from the
installed game, including any required DLC. `shasum -a 256 -c SHA256SUMS`, run in `deliverables/v7/`, checks the
copy. [Playing](docs/playing.md) says what the verification of the save showed.

### Rebuild it from public data

You need macOS with the Steam copy of Cities: Skylines (the tooling expects the standard Steam installation),
Python 3 and a .NET 8 SDK in `.tools/dotnet`. Fully quit the game before the installer runs; keep Steam running
and signed in when the game launches.

```bash
python3 -m venv .venv
.venv/bin/python -m pip install -r requirements.txt
python3 scripts/fetch_geography.py
curl -fSL https://api.openstreetmap.org/api/0.6/relation/1544956/full \
  -o data/cache/mountain-view-boundary.xml
.venv/bin/python scripts/prepare_geography.py
python3 scripts/build_mod.py
python3 scripts/install_mod.py --request build
SteamAppId=255710 SteamGameId=255710 \
  "$HOME/Library/Application Support/Steam/steamapps/common/Cities_Skylines/Cities.app/Contents/MacOS/Cities" \
  -noWorkshop -screen-fullscreen 0 -logFile "$PWD/build/game-build.log"
```

The first build request only saves an empty seed city and exits. When `run.log` in the mod folder reports
`INITIALIZATION READY`, run the last two commands again: that run imports the city, advances the simulation,
checks it and saves it under a unique timestamp. This can take several minutes, and you should not load another
city meanwhile. The installer only enables its own mod entry (it backs up your settings file in `build/` first),
and the mod does nothing without a pending request.

[Rebuilding](docs/rebuilding.md) has the details and the reports the importer writes. [Importer
requests](docs/mod-requests.md) describes its other requests: verification, repairs and the soak tests.

### Run the tests

After the first two commands above (the virtual environment and its requirements):

```bash
.venv/bin/python -m unittest discover -s tests -v
```

### Build another city

A GitHub Copilot skill, `city-to-skylines`, guides an agent through adapting this generator to another real place.
It is a guided, multi-round project and not a switch: [Build your own city](docs/build-your-own-city.md) says what
to expect and how to install the skill.

## How it works

1. `scripts/fetch_geography.py` downloads the public data: OpenStreetMap, the City of Mountain View's GIS layers
   and elevation tiles.
2. `scripts/prepare_geography.py` turns it into the generation plan in `data/`: a connected road network,
   building sites fitted to the roads and to the game's assets, stations, zoning and terrain.
3. `scripts/build_mod.py` compiles the importer in `mod/` against your installed copy of the game, and
   `scripts/install_mod.py` installs it and queues a one-shot request.
4. The game runs the importer. It builds the city through the game's own simulation API, advances the simulation,
   checks the result against its verification gates and saves a `.crp` file.

## Repository layout

| Path | What it holds |
|---|---|
| `deliverables/` | The delivered saves (`.crp`) with the in-game screenshots and verification reports of each. `v7/` is the current delivery; [Deliveries](docs/rounds/README.md#deliveries) lists the earlier ones |
| `data/` | The generation plan (`city.xml`, `terrain.raw`, `zoning.raw` and `zone-target.raw`) and what it is made from: the City's official layers in `planning/`, `heightmap.png`, and `asset-mapping.json`, which records how each mapped place was matched to a game asset. See the [generation plan](docs/generation-plan.md) |
| `mod/` | The C# importer mod, compiled against your installed copy of the game. No game assemblies are included |
| `scripts/` | The Python tooling: fetching and preparing the data, building and installing the mod, and keeping its logs small |
| `.github/skills/city-to-skylines/` | The Copilot skill for building another city, with its references and two helper scripts |
| `tests/` | Unit tests of the generation plan, the installer, the log tools and the skill's helpers |
| `docs/` | The detailed documentation |
| `LICENSE`, `requirements.txt` | The MIT license and the Python dependencies |

`data/preparation-report.json` records actual import counts and omissions.
`data/layout-preview.png` is a geography preview, not an in-game screenshot.

## Documentation

The [documentation index](docs/README.md) lists every page. The main ones:

- [Playing](docs/playing.md): the delivered city and what its verification showed.
- [Rebuilding](docs/rebuilding.md): the full build instructions, the reports and the tests.
- [Importer requests](docs/mod-requests.md): verification, repairs and the soak tests.
- [Build your own city](docs/build-your-own-city.md): the Copilot skill for another city, and how to use it.
- [Generation plan](docs/generation-plan.md): what the generated plan contains.
- [Correction rounds](docs/rounds/README.md): how the city was corrected and extended after the first delivery.
- [Data sources and attribution](docs/data-sources.md): where the data comes from and under what terms.

## License

The code (`mod/`, `scripts/` and `tests/`) is released under the [MIT License](LICENSE).
The data keeps the terms of its sources, described in
[Data sources and attribution](docs/data-sources.md). The `.crp` saves in
`deliverables/` are Cities: Skylines save files of that data and need the game to open;
no game assemblies are redistributed.

Notices:

- **City of Mountain View.** The City's GIS layers (road centerlines, zoning districts and
  general-plan land use, copied into `data/planning/`) are provided by the City "as is" and
  without warranty. This project is unofficial and is not endorsed by the City.
- **Elevation.** United States 3DEP (formerly NED) and global GMTED2010 and SRTM terrain data
  courtesy of the U.S. Geological Survey, via Mapzen/AWS Terrain Tiles.
- **Game.** Cities: Skylines is a trademark of Paradox Interactive. This project is unofficial
  and is not affiliated with or endorsed by Paradox Interactive or Colossal Order.
