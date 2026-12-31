# Rebuilding

The macOS tooling expects the standard Steam installation. Keep Steam signed
in and **fully quit Cities: Skylines before installation**. Install a .NET 8
SDK into `.tools/dotnet` if that local toolchain is absent.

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

Keep Steam running while the command launches the game. For an unattended run, prefix the launch with
`caffeinate -dimsu`: a Mac sleep trips the driver's 600-second per-step real-time deadline and aborts the run. The
one-shot request is consumed before generation, so a failed or interrupted run is never silently retried.

The first build request only saves a uniquely named empty **Mountain View Initialization** seed and exits, so that
the next process initializes the native simulation caches without holding two loaded cities in memory. When
`run.log` reports `INITIALIZATION READY`, repeat `install_mod.py --request build` and the launch command. Later
builds reuse the unchanged seed after checking its recorded instance identifier and that it is empty. The builder
then imports the streets and buildings in spatially grouped batches, populates the city, advances the simulation,
saves under a unique timestamp and exits; this can take several minutes. Do not load another city meanwhile. The
session's autosave timer is stopped, without changing your saved autosave preference, which protects the existing
automatic save.

The build is one of the importer's one-shot requests. [Importer requests](mod-requests.md) describes the others:
verification, repairs, the integration checkpoints and the soak tests.

## Importer diagnostics

The importer writes its log and its reports into its mod folder. [Importer requests](mod-requests.md) says which
request writes which report, and [Keeping logs small](logs.md) how the logs are archived.

```text
~/Library/Application Support/Colossal Order/Cities_Skylines/Addons/Mods/MountainViewRecreation/
  run.log
  logs/                      # Earlier launches' run.log files, gzipped (newest 20 kept)
  error.txt                  # Present if an earlier run encountered an error
  save-name.txt              # The most recent generated save name
  initialization-save.txt    # Empty seed name and instance identifier
  integration-save-name.txt  # Failed integration checkpoint, never a delivered city
  verification.txt  verification-connections.txt  verified-asset-mapping.tsv
  verification-{buildings,road-access,transit,transit-paths,rail,junctions}.tsv
  verification-{deathcare,hearses,service-coverage,service-facilities,service-vehicles,road-traffic}.tsv
  verification-crossings.tsv # Native level crossings and Shoreline / Central joins
  verification-outside.tsv   # Outside connections, train-station connection nodes and the airport
  verification-zoning.tsv    # Open cells whose zone differs from the official target
  verification-power.tsv     # Power poles flagged as not connected
  verification-police.tsv    # Each police headquarters and the citizens nearest to it
  verification-metro.tsv     # Metro stations, tunnel, line and trains (every build and verify run)
  verification-nodes.tsv     # Disabled network nodes on active buildings (header only when none)
  crime-timeline.tsv         # Crime and patrol-car samples written by --request crime
  crime-{start,end}-{stations,buildings}.tsv   # Per-station and per-building detail from --request crime
  airport-audit.tsv airport-outside.tsv        # Airport, apron, connection nodes and flight path before the soak
  airport-audit-end.tsv airport-outside-end.tsv   # The same after the soak (--request airport)
  airport-paths.tsv          # Path diagnostic of the airport's connection lines (--request airport)
  airport-timeline.tsv       # Plane samples written by --request airport
  metro-audit.tsv metro-audit-end.tsv   # Metro stations, tunnel, line and trains before and after the soak (--request metro)
  metro-nodes.tsv            # Census of disabled network nodes at the start of --request metro (header only when none)
  metro-timeline.tsv         # Train and passenger samples written by --request metro
  diagnostic-outside*.tsv    # Outside-connection audit from --request diagnose
  overview.png downtown.png shoreline.png   # Native screenshots written by settle/verify
  interchange-*.png overpass-*.png downtown-station.png   # Close-ups
  rengstorff-crossing.png shoreline-over-central.png moffett-airfield.png vta-bus-depot.png   # Close-ups of rounds 4–6
  vta-metro-{downtown,moffett-park,underground,train}.png   # Close-ups of the seventh correction round
  metro-{downtown,moffett-park,underground,train}.png       # The same views, taken by --request metro
  airport-{start,landing,boarding,1,2,3}.png   # Photos taken by --request airport
```

## Tests

```bash
mkdir -p build
.venv/bin/python -m unittest discover -s tests -v
```

`build/` is not in the repository. One test writes a settings backup there, as the installer does, and fails if the
folder is missing; `scripts/build_mod.py` creates it too.

## What the installer changes

The installer only adds and enables its own mod entry, preserves every other settings entry and backs up the original
settings file in `build/`. No proprietary game assemblies are included: compilation references your installed copy.
