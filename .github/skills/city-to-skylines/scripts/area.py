#!/usr/bin/env python3
"""Place a real city on the generator's fixed grid and list the public data it needs.

    area.py --lat 37.399 --lon -122.079           # download boxes, elevation tiles, constants to edit
    area.py --lat 37.399 --lon -122.079 --json    # the same, machine readable
    area.py --lat 48.8566 --lon 2.3522 --split 2  # smaller OSM boxes for dense cities
    area.py --lookup "Mountain View, California"  # find a centre and the OSM boundary relation

Everything is offline except --lookup, which asks OpenStreetMap's Nominatim service. The geometry
matches scripts/fetch_geography.py and scripts/prepare_geography.py, which hard-code Mountain View.
"""
import argparse
import json
import math
import sys
import urllib.parse
import urllib.request

METERS_LAT = 111_320.0  # one degree of latitude; the generator uses a flat local projection
TILE = 1920  # one game tile, metres
GRID = 5  # 5 x 5 tiles are playable
PLAY_HALF = GRID * TILE // 2
MAP_HALF = 9 * TILE // 2  # terrain covers the whole 9 x 9 tile map
OSM_NODE_LIMIT = 50_000
USER_AGENT = "city-to-skylines-skill/0.1 (+https://github.com/theonezozo/mountain-view-skylines)"


def meters_per_degree_lon(lat):
    return METERS_LAT * math.cos(math.radians(lat))


def tile_name(lat0, lon0):
    """Skadi names a tile by its south-west corner: N37W123 covers 37..38 N, 123..122 W."""
    return "{}{:02d}{}{:03d}".format("N" if lat0 >= 0 else "S", abs(lat0), "E" if lon0 >= 0 else "W", abs(lon0))


def osm_tiles(lat, lon, split=1):
    """The OSM map-call boxes over the play area, in the generator's osm-<row>-<col> order."""
    meters_lon = meters_per_degree_lon(lat)
    size = GRID * split
    step = TILE / split
    tiles = []
    for row in range(size):
        for col in range(size):
            x0, z0 = -PLAY_HALF + col * step, -PLAY_HALF + row * step
            bbox = (
                lon + x0 / meters_lon, lat + z0 / METERS_LAT,
                lon + (x0 + step) / meters_lon, lat + (z0 + step) / METERS_LAT,
            )
            query = ",".join(f"{value:.7f}" for value in bbox)
            tiles.append({
                "file": f"osm-{row}-{col}.xml", "bbox": list(bbox),
                "url": "https://api.openstreetmap.org/api/0.6/map?bbox=" + query,
            })
    return tiles


def skadi_tiles(lat, lon):
    """The 1-degree elevation tiles that cover the whole map, not only the play area."""
    meters_lon = meters_per_degree_lon(lat)
    south, north = lat - MAP_HALF / METERS_LAT, lat + MAP_HALF / METERS_LAT
    west, east = lon - MAP_HALF / meters_lon, lon + MAP_HALF / meters_lon
    tiles = []
    for lat0 in range(math.floor(south), math.floor(north) + 1):
        for lon0 in range(math.floor(west), math.floor(east) + 1):
            name = tile_name(lat0, lon0)
            tiles.append({
                "name": name, "lat0": lat0, "lon0": lon0,
                "url": f"https://s3.amazonaws.com/elevation-tiles-prod/skadi/{name[:3]}/{name}.hgt.gz",
            })
    return tiles


def plan(lat, lon, split=1):
    if not -85 <= lat <= 85 or not -180 <= lon <= 180:
        raise ValueError("Latitude must be within 85 degrees and longitude within 180 degrees")
    meters_lon = meters_per_degree_lon(lat)
    if abs(lon) + MAP_HALF / meters_lon > 180:
        raise ValueError("The map would cross the 180th meridian, which the flat local projection cannot represent")
    warnings = []
    if abs(lat) > 59:
        warnings.append("SRTM elevation ends near 60 degrees; inspect the heightmap before building")
    if split == 1:
        warnings.append(
            f"The OSM API refuses a box with more than {OSM_NODE_LIMIT:,} nodes (HTTP 400): "
            "dense city centres need --split 2 or more")
    else:
        warnings.append(
            f"--split {split} writes {(GRID * split) ** 2} OSM files: update the file-count check in "
            "load_osm() in scripts/prepare_geography.py, and declare OSM_SPLIT = "
            f"{split} beside CENTER_LAT in scripts/fetch_geography.py so that preflight can check the cache against it")
    return {
        "center": {"lat": lat, "lon": lon},
        "meters_per_degree": {"lat": METERS_LAT, "lon": meters_lon},
        "play_area_m": GRID * TILE,
        "map_extent_m": 2 * MAP_HALF,
        "osm_tiles": osm_tiles(lat, lon, split),
        "skadi_tiles": skadi_tiles(lat, lon),
        "warnings": warnings,
    }


def lookup(query, fetch=None):
    """Candidate places for a name, with the OSM boundary relation and how much of the play area they fill."""
    url = "https://nominatim.openstreetmap.org/search?" + urllib.parse.urlencode(
        {"q": query, "format": "jsonv2", "limit": 5})
    if fetch is None:
        def fetch(address):
            request = urllib.request.Request(address, headers={"User-Agent": USER_AGENT})
            with urllib.request.urlopen(request, timeout=30) as response:
                return json.load(response)
    results = []
    for row in fetch(url):
        south, north, west, east = (float(value) for value in row["boundingbox"])
        lat, lon = float(row["lat"]), float(row["lon"])
        results.append({
            "name": row["display_name"], "osm_type": row["osm_type"], "osm_id": row["osm_id"],
            "lat": lat, "lon": lon,
            "width_km": round((east - west) * meters_per_degree_lon(lat) / 1000, 1),
            "height_km": round((north - south) * METERS_LAT / 1000, 1),
        })
    return results


def show_plan(result):
    centre, scale = result["center"], result["meters_per_degree"]
    print(f"Centre      {centre['lat']}, {centre['lon']}")
    print(f"Scale       1 degree = {scale['lat']:,.0f} m north-south, {scale['lon']:,.0f} m east-west here")
    print(f"Play area   {result['play_area_m'] / 1000:g} km square; the terrain covers {result['map_extent_m'] / 1000:g} km")
    print(f"\nOpenStreetMap map calls ({len(result['osm_tiles'])}), saved as data/cache/<file>:")
    for tile in result["osm_tiles"]:
        print("  {}  {}".format(tile["file"], ",".join(f"{value:.7f}" for value in tile["bbox"])))
    print(f"\nElevation tiles ({len(result['skadi_tiles'])}), saved as data/cache/<name>.hgt.gz:")
    for tile in result["skadi_tiles"]:
        print(f"  {tile['name']}  {tile['url']}")
    print("\nGenerator constants this replaces:")
    print("  scripts/fetch_geography.py   CENTER_LAT, CENTER_LON and the two elevation tile names")
    print("  scripts/prepare_geography.py make_terrain(): the N37 / (-123, -122) tile loop and the 38 - lats row formula")
    for warning in result["warnings"]:
        print(f"\nWARNING: {warning}")


def show_lookup(results, query):
    if not results:
        print(f"Nothing found for {query!r}")
        return
    limit = GRID * TILE / 1000
    for number, place in enumerate(results, 1):
        fits = "fits" if max(place["width_km"], place["height_km"]) <= limit else "is larger than"
        print(f"{number}. {place['name']}")
        print(f"   OSM {place['osm_type']} {place['osm_id']}   centre {place['lat']}, {place['lon']}   "
              f"extent {place['width_km']} x {place['height_km']} km, which {fits} the {limit:g} km play area")


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--lat", type=float)
    parser.add_argument("--lon", type=float)
    parser.add_argument("--split", type=int, default=1, help="cut each 1,920 m OSM box into split x split boxes")
    parser.add_argument("--json", action="store_true")
    parser.add_argument("--lookup", metavar="NAME", help="search Nominatim for a place (needs network)")
    args = parser.parse_args(argv)
    if args.lookup:
        try:
            results = lookup(args.lookup)
        except OSError as error:
            sys.exit(f"Lookup failed: {error}")
        if args.json:
            print(json.dumps(results, indent=2))
        else:
            show_lookup(results, args.lookup)
        return 0
    if args.lat is None or args.lon is None or args.split < 1:
        parser.error("give --lat and --lon (and --split of at least 1), or use --lookup")
    try:
        result = plan(args.lat, args.lon, args.split)
    except ValueError as error:
        sys.exit(str(error))
    if args.json:
        print(json.dumps(result, indent=2))
    else:
        show_plan(result)
    return 0


if __name__ == "__main__":
    sys.exit(main())
