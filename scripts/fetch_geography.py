#!/usr/bin/env python3
"""Download bounded, cached public geography; never send local game data."""
import argparse
import gzip
import json
import math
import time
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CACHE = ROOT / "data" / "cache"
CENTER_LAT = 37.399
CENTER_LON = -122.079
METERS_LAT = 111_320.0
METERS_LON = METERS_LAT * math.cos(math.radians(CENTER_LAT))
CITY_GIS = "https://maps.mountainview.gov/arcgis/rest/services/Public/"
PLANNING_LAYERS = {
    "zoning": (
        "ZoningDistrict/FeatureServer/0",
        "OBJECTID,ZONECLASS,ZONEDESC,SUFFIX,OVERLAY_H,OVERLAY_SD,OVERLAY_OTH,"
        "PRECPLAN,ZONELABEL,PRECPL_SUB,PRECISEPLANLINK,LASTUPDATE",
    ),
    "general-plan": ("GPLU/MapServer/0", "OBJECTID,LANDUSECODE,LANDUSEDESC,LASTUPDATE"),
    "street-centerlines": (
        "RoadCenterline/MapServer/0",
        "OBJECTID,CENTERLINEID,FULLNAME,ONEWAYDIR,ROADLEVEL,ROADCLASS,CENTERLINETYPE,"
        "OWNEDBY,MAINTBY,MUNILEFT,MUNIRIGHT,STREETTYPOLOGY,cStatus,FeatureRepresented,Lanes",
    ),
}


def download(url, destination):
    if destination.exists():
        print(f"Cached: {destination.name}", flush=True)
        return
    request = urllib.request.Request(
        url, headers={"User-Agent": "MountainViewCityRecreation/1.0 (personal map project)"}
    )
    for attempt in range(3):
        try:
            with urllib.request.urlopen(request, timeout=180) as response:
                content = response.read()
            temporary = destination.with_suffix(destination.suffix + ".part")
            temporary.write_bytes(content)
            temporary.replace(destination)
            print(f"Downloaded: {destination.name} ({len(content):,} bytes)", flush=True)
            return
        except urllib.error.HTTPError as error:
            if error.code not in (429, 502, 503, 504) or attempt == 2:
                raise
            print(f"HTTP {error.code}; waiting before retry", flush=True)
            time.sleep(15 * (attempt + 1))
        except (TimeoutError, urllib.error.URLError):
            if attempt == 2:
                raise
            print("Network interruption; waiting before retry", flush=True)
            time.sleep(10 * (attempt + 1))


def fetch_planning():
    folder = ROOT / "data" / "planning"
    folder.mkdir(exist_ok=True)
    sources = {}
    for name, (layer, fields) in PLANNING_LAYERS.items():
        destination = folder / f"{name}.geojson"
        params = {
            "where": "1=1", "outFields": fields, "outSR": "4326",
            "returnGeometry": "true", "returnZ": "false", "returnM": "false",
        }
        if name == "street-centerlines":
            params.update({
                "geometry": json.dumps({
                    "xmin": CENTER_LON - 4800 / METERS_LON,
                    "ymin": CENTER_LAT - 4800 / METERS_LAT,
                    "xmax": CENTER_LON + 4800 / METERS_LON,
                    "ymax": CENTER_LAT + 4800 / METERS_LAT,
                    "spatialReference": {"wkid": 4326},
                }),
                "geometryType": "esriGeometryEnvelope", "inSR": "4326",
                "spatialRel": "esriSpatialRelIntersects",
            })
        endpoint = CITY_GIS + layer + "/query"
        count_url = endpoint + "?" + urllib.parse.urlencode({
            **params, "f": "json", "returnCountOnly": "true",
        })
        with urllib.request.urlopen(count_url, timeout=90) as response:
            count = json.load(response)
        if "error" in count or count.get("count", 0) == 0:
            raise ValueError(f"Cannot count official {name}: {count}")
        expected = count["count"]
        features = []
        while len(features) < expected:
            url = endpoint + "?" + urllib.parse.urlencode({
                **params, "f": "geojson", "orderByFields": "OBJECTID",
                "resultOffset": len(features), "resultRecordCount": 1000,
            })
            with urllib.request.urlopen(url, timeout=90) as response:
                page = json.load(response)
            if "error" in page or not page.get("features"):
                raise ValueError(f"Incomplete official {name} download: {page.get('error', page.get('type'))}")
            features.extend(page["features"])
        identifiers = {feature["properties"]["OBJECTID"] for feature in features}
        if len(features) != expected or len(identifiers) != expected:
            raise ValueError(f"Official {name} pagination changed; expected {expected} unique features")
        temporary = destination.with_suffix(".part")
        temporary.write_text(json.dumps({"type": "FeatureCollection", "features": features}) + "\n")
        temporary.replace(destination)
        sources[name] = {
            "url": CITY_GIS + layer,
            "query": params,
            "features": expected,
            "attribution": "City of Mountain View, California",
        }
        print(f"Official {name}: {expected} features", flush=True)
    from datetime import datetime, timezone
    (folder / "sources.json").write_text(json.dumps({
        "retrieved_at_utc": datetime.now(timezone.utc).isoformat(),
        "zoning_reference": "https://developmentpermits.mountainview.gov/about-permits/zoning",
        "layers": sources,
    }, indent=2) + "\n")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--terrain-only", action="store_true")
    parser.add_argument("--planning-only", action="store_true")
    args = parser.parse_args()
    if args.planning_only:
        fetch_planning()
        return
    CACHE.mkdir(parents=True, exist_ok=True)
    for tile in ("N37W123", "N37W122"):
        target = CACHE / f"{tile}.hgt.gz"
        download(f"https://s3.amazonaws.com/elevation-tiles-prod/skadi/N37/{tile}.hgt.gz", target)
        with gzip.open(target, "rb") as stream:
            if len(stream.read()) != 3601 * 3601 * 2:
                raise ValueError(f"Unexpected elevation tile size: {tile}")
    if args.terrain_only:
        return
    sources = []
    for row in range(5):
        for col in range(5):
            x0, x1 = -4800 + col * 1920, -4800 + (col + 1) * 1920
            z0, z1 = -4800 + row * 1920, -4800 + (row + 1) * 1920
            bbox = (
                CENTER_LON + x0 / METERS_LON,
                CENTER_LAT + z0 / METERS_LAT,
                CENTER_LON + x1 / METERS_LON,
                CENTER_LAT + z1 / METERS_LAT,
            )
            url = "https://api.openstreetmap.org/api/0.6/map?bbox=" + ",".join(
                f"{value:.7f}" for value in bbox
            )
            target = CACHE / f"osm-{row}-{col}.xml"
            download(url, target)
            root = ET.parse(target).getroot()
            if root.tag != "osm" or not root.findall("node"):
                raise ValueError(f"Invalid OSM response in {target}")
            sources.append({"file": target.name, "url": url, "bbox": bbox})
            time.sleep(1)
    (ROOT / "data" / "sources.json").write_text(
        json.dumps({
            "center": [CENTER_LAT, CENTER_LON],
            "scale": "1 game metre = 1 geographic metre (local equirectangular projection)",
            "osm_attribution": "OpenStreetMap contributors",
            "osm_license": "https://www.openstreetmap.org/copyright",
            "elevation": "https://registry.opendata.aws/terrain-tiles/",
            "osm_downloads": sources,
        }, indent=2) + "\n"
    )
    fetch_planning()


if __name__ == "__main__":
    main()
