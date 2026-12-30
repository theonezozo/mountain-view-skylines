#!/usr/bin/env python3
"""Turn public OSM/SRTM geography into the native importer's bounded data format."""
import gzip
import argparse
import json
import math
import random
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from datetime import datetime, timezone
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from shapely import contains_xy
from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import polygonize, unary_union
from shapely.strtree import STRtree

from fetch_geography import CACHE, CENTER_LAT, CENTER_LON, METERS_LAT, METERS_LON, ROOT
from airport import flatten, plan_airport, unzoned
from city_sites import make_city_sites
from metro import build_tunnel, plan_alignment, read_segments, segments, write_xml as write_metro
from planning import Planning
from road_network import make_road_network

DATA = ROOT / "data"
DRIVABLE = {
    "motorway", "motorway_link", "trunk", "trunk_link", "primary", "primary_link",
    "secondary", "secondary_link", "tertiary", "tertiary_link", "residential",
    "unclassified", "living_street", "service", "pedestrian",
}
MAJOR = {"motorway", "motorway_link", "trunk", "trunk_link", "primary", "secondary", "tertiary"}
BOUND = box(-4750, -4750, 4750, 4750)


def project(lat, lon):
    return ((lon - CENTER_LON) * METERS_LON, (lat - CENTER_LAT) * METERS_LAT)


def load_osm():
    nodes, ways, relations, point_tags = {}, {}, {}, {}
    paths = sorted(CACHE.glob("osm-*.xml")) + [CACHE / "mountain-view-boundary.xml"]
    if len(paths) != 26:
        raise ValueError("All 25 OSM tiles and the complete city boundary are required")
    for path in paths:
        root = ET.parse(path).getroot()
        for node in root.findall("node"):
            nodes[node.attrib["id"]] = project(float(node.attrib["lat"]), float(node.attrib["lon"]))
            tags = {tag.attrib["k"]: tag.attrib["v"] for tag in node.findall("tag")}
            if tags:
                point_tags[node.attrib["id"]] = tags
        for way in root.findall("way"):
            ways[way.attrib["id"]] = (
                [node.attrib["ref"] for node in way.findall("nd")],
                {tag.attrib["k"]: tag.attrib["v"] for tag in way.findall("tag")},
            )
        for relation in root.findall("relation"):
            relations[relation.attrib["id"]] = relation
    edges = []
    for member in relations["1544956"].findall("member"):
        if member.attrib["type"] == "way" and member.attrib.get("role") == "outer":
            refs, _ = ways[member.attrib["ref"]]
            edges.append(LineString([nodes[ref] for ref in refs]))
    boundary = unary_union(list(polygonize(unary_union(edges))))
    if boundary.is_empty or not boundary.is_valid or boundary.area < 20_000_000:
        raise ValueError("Municipal boundary is incomplete or invalid")
    return nodes, ways, boundary, relations, point_tags


def get_polygons(nodes, ways, relations=None):
    polygons = []
    for osm_id, (refs, tags) in ways.items():
        if len(refs) < 4 or refs[0] != refs[-1] or any(ref not in nodes for ref in refs):
            continue
        polygon = Polygon([nodes[ref] for ref in refs])
        if not polygon.is_valid:
            polygon = polygon.buffer(0)
        if not polygon.is_empty and polygon.intersects(BOUND):
            polygons.append((osm_id, tags, polygon))
    for osm_id, relation in (relations or {}).items():
        tags = {tag.attrib["k"]: tag.attrib["v"] for tag in relation.findall("tag")}
        if tags.get("type") != "multipolygon" or not (
            tags.get("natural") == "water" or tags.get("landuse") or tags.get("leisure")
        ):
            continue
        rings = {"outer": [], "inner": []}
        complete = True
        for member in relation.findall("member"):
            role = member.attrib.get("role") or "outer"
            if member.attrib["type"] != "way" or role not in rings:
                continue
            refs = ways.get(member.attrib["ref"], ([], {}))[0]
            if not refs or any(ref not in nodes for ref in refs):
                complete = False
                break
            rings[role].append(LineString([nodes[ref] for ref in refs]))
        if not complete:
            print(f"Skipping incomplete surface relation {osm_id}: {tags.get('name', '')}", flush=True)
            continue
        outer = unary_union(list(polygonize(unary_union(rings["outer"]))))
        inner = unary_union(list(polygonize(unary_union(rings["inner"]))))
        polygon = outer.difference(inner)
        if not polygon.is_empty and polygon.intersects(BOUND):
            polygons.append((f"relation-{osm_id}", tags, polygon))
    return polygons


def apply_surface_masks(terrain, polygons, xs, zs):
    dry_landuses = {
        "residential", "commercial", "industrial", "retail", "military", "construction",
        "grass", "forest", "farmland", "farmyard", "cemetery", "brownfield", "greenfield",
    }
    dry_leisure = {"park", "golf_course", "garden", "pitch", "recreation_ground"}
    for _, tags, polygon in polygons:
        if (tags.get("landuse") in dry_landuses or tags.get("leisure") in dry_leisure or
                tags.get("aeroway") in {"aerodrome", "runway", "taxiway", "apron"}):
            mask = contains_xy(polygon, xs, zs)
            terrain[mask] = np.maximum(terrain[mask], 44)
    water = []
    for _, tags, polygon in polygons:
        if tags.get("natural") == "water" or tags.get("water") in ("lake", "pond", "reservoir"):
            if polygon.area < 1500:
                continue
            terrain[contains_xy(polygon, xs, zs)] = 32
            point = polygon.representative_point()
            water.append((point.x, point.y))
    return water


def make_terrain(polygons):
    axis = np.linspace(-8640, 8640, 1081)
    xs, zs = np.meshgrid(axis, axis)
    lats = CENTER_LAT + zs / METERS_LAT
    lons = CENTER_LON + xs / METERS_LON
    heights = np.zeros(xs.shape)
    for west in (-123, -122):
        path = CACHE / f"N37W{abs(west):03d}.hgt.gz"
        with gzip.open(path, "rb") as stream:
            raster = np.frombuffer(stream.read(), dtype=">i2").reshape((3601, 3601)).astype(float)
        rows = np.clip((38 - lats) * 3600, 0, 3599.999)
        cols = np.clip((lons - west) * 3600, 0, 3599.999)
        r, c = rows.astype(int), cols.astype(int)
        fr, fc = rows - r, cols - c
        interpolated = (
            raster[r, c] * (1 - fr) * (1 - fc) +
            raster[r + 1, c] * fr * (1 - fc) +
            raster[r, c + 1] * (1 - fr) * fc +
            raster[r + 1, c + 1] * fr * fc
        )
        mask = (lons >= west) & (lons < west + 1)
        if np.any(interpolated[mask] < -1000):
            raise ValueError(f"Unfilled elevation void inside the requested area of {path.name}")
        heights[mask] = interpolated[mask]
    # SRTM records treetops and roofs. Smooth those without exaggerating the foothills.
    smooth = heights.copy()
    for _ in range(4):
        padded = np.pad(smooth, 1, mode="edge")
        smooth = (
            padded[1:-1, 1:-1] * 4 + padded[:-2, 1:-1] +
            padded[2:, 1:-1] + padded[1:-1, :-2] + padded[1:-1, 2:]
        ) / 8
    ocean = (heights < 0.6) & (zs > 2200)
    terrain = np.maximum(smooth, 4.0) + 40.0
    terrain[ocean] = 28.0
    # Reclaimed coastal land can be below SRTM's sea threshold; mapped land use
    # takes precedence, followed by explicit water polygons (including park lakes).
    water = apply_surface_masks(terrain, polygons, xs, zs)
    raw = np.rint(np.clip(terrain, 0, 1023.98) * 64).astype("<u2")
    raw.tofile(DATA / "terrain.raw")
    Image.fromarray(np.flipud(raw)).save(DATA / "heightmap.png")
    return terrain, water


def road_kind(tags):
    if tags.get("railway") == "rail":
        return "rail"
    highway = tags.get("highway", "")
    if highway in ("motorway", "trunk"):
        return "highway"
    if highway in ("motorway_link", "trunk_link"):
        return "ramp"
    if tags.get("oneway") in ("yes", "1", "-1") or tags.get("junction") == "roundabout":
        return "oneway"
    if highway in ("primary", "primary_link"):
        return "avenue"
    if highway in ("secondary", "secondary_link"):
        return "collector"
    return "street"


def make_roads(nodes, ways, boundary):
    candidates = []
    city_context = boundary.buffer(180)
    moffett = box(1100, 700, 4000, 3800)
    for osm_id, (refs, tags) in sorted(ways.items()):
        highway, railway = tags.get("highway"), tags.get("railway")
        if highway not in DRIVABLE and railway != "rail":
            continue
        if tags.get("service") in ("parking_aisle", "driveway", "drive-through"):
            continue
        if railway == "rail" and tags.get("service") in ("siding", "spur", "yard"):
            continue
        if len(refs) < 2 or any(ref not in nodes for ref in refs):
            continue
        coords = [nodes[ref] for ref in refs]
        line = LineString(coords)
        if not line.intersects(BOUND):
            continue
        if highway not in MAJOR and railway != "rail" and not line.intersects(city_context) and not line.intersects(moffett):
            continue
        if tags.get("oneway") == "-1":
            refs = refs[::-1]
        candidates.append((osm_id, refs, tags))
    usage = Counter(ref for _, refs, _ in candidates for ref in set(refs))
    output_nodes, segments = {}, []
    lookup = {}

    def vertex(x, z, height, rail=False):
        key = (round(x, 2), round(z, 2), rail)
        if key not in lookup:
            index = len(lookup) + 1
            lookup[key] = index
            output_nodes[index] = [key[0], key[1], height]
        index = lookup[key]
        output_nodes[index][2] = max(output_nodes[index][2], height)
        return index

    for osm_id, refs, tags in candidates:
        anchors = [0] + [i for i in range(1, len(refs) - 1) if usage[refs[i]] > 1] + [len(refs) - 1]
        height = 12.0 if tags.get("bridge") not in (None, "no") else 0.0
        kind = road_kind(tags)
        for start, end in zip(anchors, anchors[1:]):
            line = LineString([nodes[ref] for ref in refs[start:end + 1]]).simplify(2.5)
            clipped = line.intersection(BOUND)
            pieces = [clipped] if clipped.geom_type == "LineString" else getattr(clipped, "geoms", [])
            for piece in pieces:
                if piece.is_empty or piece.geom_type != "LineString":
                    continue
                coords = list(piece.coords)
                for a, b in zip(coords, coords[1:]):
                    length = math.dist(a, b)
                    if length < 1.0:
                        continue
                    count = max(1, math.ceil(length / 96))
                    prev = vertex(*a, height, kind == "rail")
                    for index in range(1, count + 1):
                        t = index / count
                        current = vertex(a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, height, kind == "rail")
                        if prev != current:
                            segments.append({
                                "a": prev, "b": current, "kind": kind,
                                "name": tags.get("name", tags.get("ref", "")), "osm": osm_id,
                            })
                        prev = current
    # Continue only main intercity corridors from the survey edge to the game edge.
    degree = Counter(node for segment in segments for node in (segment["a"], segment["b"]))
    connectors = []
    for segment in list(segments):
        if segment["kind"] not in ("highway", "rail"):
            continue
        for endpoint, other, before in (
            (segment["a"], segment["b"], True), (segment["b"], segment["a"], False)
        ):
            x, z, _ = output_nodes[endpoint]
            if degree[endpoint] != 1 or max(abs(x), abs(z)) < 4740:
                continue
            target = (math.copysign(8640, x), z) if abs(x) > abs(z) else (x, math.copysign(8640, z))
            count = math.ceil(math.dist((x, z), target) / 96)
            previous = endpoint
            for step in range(1, count + 1):
                t = step / count
                current = vertex(x + (target[0] - x) * t, z + (target[1] - z) * t, 0, segment["kind"] == "rail")
                a, b = (current, previous) if before else (previous, current)
                segments.append({**segment, "a": a, "b": b, "osm": "synthetic-outside-connection"})
                previous = current
            connectors.append(previous)
    if len(output_nodes) > 24_000 or len(segments) > 26_000:
        raise ValueError("Street graph would leave insufficient native capacity for city utilities")
    return output_nodes, segments, connectors


def classify(tags, point, landuses):
    building = tags.get("building", "")
    if tags.get("office") or building in ("office", "commercial"):
        return "office"
    if tags.get("shop") or building in ("retail", "supermarket"):
        return "commercial"
    if building in ("industrial", "warehouse", "hangar"):
        return "industry"
    if building in ("apartments", "dormitory"):
        return "residential_high"
    for polygon, use in landuses:
        if polygon.contains(point):
            if use == "industrial":
                return "industry"
            if use in ("commercial", "retail"):
                return "office" if use == "commercial" else "commercial"
    return "residential"


def make_buildings(polygons, boundary, road_nodes, roads):
    frontage = [
        (LineString([road_nodes[s["a"]][:2], road_nodes[s["b"]][:2]]), s)
        for s in roads if s["kind"] in ("street", "oneway", "collector", "avenue")
        and max(road_nodes[s["a"]][2], road_nodes[s["b"]][2]) == 0
    ]
    tree = STRtree([line for line, _ in frontage])
    landuses = [
        (poly, tags["landuse"]) for _, tags, poly in polygons
        if tags.get("landuse") in ("industrial", "commercial", "retail")
    ]
    landuse_shapes = STRtree([poly for poly, _ in landuses])
    buildings, occupied = [], defaultdict(list)
    skips = Counter()

    def place(point, width, depth, kind, name="", osm="", max_distance=100, attempt=0):
        if kind == "monument":
            width, depth = (8, 6) if "City Hall" in name else (11, 14) if "Computer" in name else (12, 13)
        elif kind in ("library", "park", "elementary", "highschool", "hospital", "clinic", "fire", "police"):
            width, depth = {
                "library": (10, 8), "park": (5, 5), "elementary": (6, 4),
                "highschool": (6, 5), "hospital": (10, 8), "clinic": (4, 4),
                "fire": (4, 3), "police": (4, 3),
            }[kind]
        index = int(tree.nearest(point))
        line, road = frontage[index]
        if point.distance(line) > max_distance:
            skips["far_from_road"] += 1
            return
        foot = line.interpolate(line.project(point))
        vector = np.asarray(point.coords[0]) - np.asarray(foot.coords[0])
        norm = np.linalg.norm(vector)
        if norm < 0.1:
            a, b = np.asarray(line.coords[0]), np.asarray(line.coords[-1])
            vector = np.asarray([-(b - a)[1], (b - a)[0]])
            norm = np.linalg.norm(vector)
        normal = vector / norm
        half_road = 16 if road["kind"] in ("collector", "avenue") else 8
        center = np.asarray(foot.coords[0]) + normal * (half_road + depth * 4 + 1)
        tangent = np.asarray([-normal[1], normal[0]])
        # The local +Z axis faces the road; the game's clockwise angle rotates it.
        angle = math.atan2(normal[0], -normal[1])
        corners = [
            center + tangent * width * 4 * sx + normal * depth * 4 * sz
            for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))
        ]
        footprint = Polygon(corners)
        if not BOUND.contains(footprint):
            skips["map_edge"] += 1
            return
        for candidate in tree.query(footprint.buffer(1)):
            other, other_road = frontage[int(candidate)]
            clearance = 15 if other_road["kind"] in ("avenue", "collector") else 7
            if footprint.distance(other) < clearance:
                if not osm and attempt < 8:
                    shifted = np.asarray(point.coords[0]) + tangent * (16 * (attempt + 1) * (-1 if attempt % 2 else 1))
                    return place(Point(shifted), width, depth, kind, name, osm, max_distance, attempt + 1)
                skips["road_overlap"] += 1
                return
        minx, minz, maxx, maxz = footprint.bounds
        cells = [
            (x, z) for x in range(math.floor(minx / 64), math.floor(maxx / 64) + 1)
            for z in range(math.floor(minz / 64), math.floor(maxz / 64) + 1)
        ]
        if any(footprint.intersects(existing) for cell in cells for existing in occupied[cell]):
            if not osm and attempt < 8:
                shifted = np.asarray(point.coords[0]) + tangent * (16 * (attempt + 1) * (-1 if attempt % 2 else 1))
                return place(Point(shifted), width, depth, kind, name, osm, max_distance, attempt + 1)
            skips["building_overlap"] += 1
            return
        for cell in cells:
            occupied[cell].append(footprint)
        buildings.append({
            "x": round(center[0], 2), "z": round(center[1], 2), "angle": round(angle, 6),
            "width": width, "depth": depth, "kind": kind, "name": name, "osm": osm,
        })

    # Reserve recognizable civic sites before filling their surrounding blocks.
    landmarks = [
        ("Mountain View City Hall", 37.3909, -122.0819, "monument", 4, 4),
        ("Mountain View Public Library", 37.3901, -122.0832, "library", 4, 4),
        ("Mountain View Center for the Performing Arts", 37.3902, -122.0817, "monument", 4, 4),
        ("Computer History Museum", 37.4143, -122.0774, "monument", 4, 4),
        ("Googleplex", 37.4220, -122.0841, "office", 4, 4),
        ("Shoreline Amphitheatre", 37.4268, -122.0809, "park", 4, 4),
        ("Rengstorff House", 37.4308, -122.0865, "park", 4, 4),
        ("Hangar One / Moffett Federal Airfield", 37.4119, -122.0481, "industry", 4, 4),
        ("El Camino Hospital", 37.3696, -122.0794, "hospital", 4, 4),
        ("Mountain View Police Department", 37.3951, -122.0781, "police", 4, 4),
        ("Mountain View Fire Station 1", 37.3916, -122.0758, "fire", 4, 4),
        ("Mountain View High School", 37.3581, -122.0678, "highschool", 4, 4),
        ("Rengstorff Park", 37.4021, -122.0966, "park", 4, 4),
        ("Cuesta Park", 37.3717, -122.0830, "park", 4, 4),
        ("Pioneer Memorial Park", 37.3893, -122.0829, "park", 4, 4),
    ]
    for name, lat, lon, kind, width, depth in landmarks:
        place(Point(project(lat, lon)), width, depth, kind, name, max_distance=450)
    amenities = {
        "school": "elementary", "fire_station": "fire", "police": "police",
        "hospital": "hospital", "clinic": "clinic", "library": "library",
    }
    buildings_source = []
    for osm_id, tags, polygon in polygons:
        point = polygon.centroid
        if not boundary.contains(point) or not BOUND.contains(point):
            continue
        if tags.get("amenity") in amenities and polygon.area > 300:
            place(point, 4, 4, amenities[tags["amenity"]], tags.get("name", ""), osm_id, 150)
        elif tags.get("building") not in (None, "no", "garage", "garages", "shed", "roof", "carport"):
            buildings_source.append((osm_id, tags, polygon))
    for osm_id, tags, polygon in sorted(buildings_source, key=lambda value: value[2].area, reverse=True):
        point = polygon.centroid
        uses = [landuses[int(i)] for i in landuse_shapes.query(point)]
        kind = classify(tags, point, uses)
        if polygon.area < 40:
            continue
        width = min(4, max(2, round(math.sqrt(polygon.area) / 8)))
        depth = min(4, max(2, math.ceil(polygon.area / (width * 64))))
        place(point, width, depth, kind, tags.get("name", ""), osm_id)
    return buildings, skips, frontage


def prepare_foundations(terrain, nodes, roads, buildings):
    mask = Image.new("L", (1081, 1081))
    draw = ImageDraw.Draw(mask)
    def pixel(x, z):
        return ((x + 8640) / 16, (z + 8640) / 16)
    for road in roads:
        # Outside connections and the flight path lie beyond the city, or in the air, not on graded ground.
        if road["osm"] == "synthetic-outside-connection" or road["kind"] == "airpath":
            continue
        a, b = nodes[road["a"]], nodes[road["b"]]
        if a[2] == 0 and b[2] == 0:
            draw.line([pixel(*a[:2]), pixel(*b[:2])], fill=255, width=3)
    for building in buildings:
        x, z = pixel(building["x"], building["z"])
        if building["kind"] == "sewage":
            angle = float(building["angle"])
            across = np.array([math.cos(angle), math.sin(angle)]) * building["width"] / 4
            depth = np.array([math.sin(angle), -math.cos(angle)]) * building["depth"] / 4
            draw.polygon([tuple(np.array([x, z]) + across * sx + depth * sz)
                          for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))], fill=255)
        else:
            radius = max(building["width"], building["depth"]) / 2 + 2
            draw.rectangle((x-radius, z-radius, x+radius, z+radius), fill=255)
    # Known roads and buildings establish dry ground where coastal SRTM cells are void/sea.
    selected = np.asarray(mask) > 0
    for building in buildings:
        if building["kind"] != "sewage":
            continue
        x, z = pixel(float(building["receivingWaterX"]), float(building["receivingWaterZ"]))
        ix, iz = round(x), round(z)
        # Do not fill the existing receiving water when grading a shoreline plant.
        selected[iz-1:iz+2, ix-1:ix+2] &= terrain[iz-1:iz+2, ix-1:ix+2] >= 40
    terrain[selected] = np.maximum(terrain[selected], 44)
    for building in buildings:
        if building["kind"] == "airport":
            flatten(terrain, building)
    raw = np.rint(np.clip(terrain, 0, 1023.98) * 64).astype("<u2")
    raw.tofile(DATA / "terrain.raw")
    Image.fromarray(np.flipud(raw)).save(DATA / "heightmap.png")


def make_trees(polygons, boundary, frontage, buildings, avoid=()):
    rng = random.Random(1544956)
    streets = STRtree([line for line, _ in frontage])
    occupied = STRtree([Point(item["x"], item["z"]).buffer(27) for item in buildings] + list(avoid))
    result = []
    for _, tags, polygon in polygons:
        if tags.get("leisure") not in ("park", "golf_course", "nature_reserve") and tags.get("natural") not in ("wood", "scrub"):
            continue
        polygon = polygon.intersection(BOUND).intersection(boundary)
        if polygon.is_empty:
            continue
        minx, minz, maxx, maxz = polygon.bounds
        for _ in range(min(2400, int(polygon.area / 350))):
            point = Point(rng.uniform(minx, maxx), rng.uniform(minz, maxz))
            if not polygon.contains(point):
                continue
            road_index = int(streets.nearest(point))
            if point.distance(frontage[road_index][0]) < 22:
                continue
            if len(occupied.query(point, predicate="intersects")):
                continue
            result.append((point.x, point.y))
    return result


def write_xml(road_nodes, roads, connectors, buildings, trees, water, boundary, transit, metro=None):
    root = ET.Element("city", {
        "name": "Mountain View, California", "version": "2",
        "centerLat": str(CENTER_LAT), "centerLon": str(CENTER_LON),
        "seaLevel": "40", "attribution": "OpenStreetMap contributors (ODbL); AWS Terrain Tiles; City of Mountain View GIS",
    })
    collection = ET.SubElement(root, "nodes")
    for index, (x, z, elevation) in road_nodes.items():
        ET.SubElement(collection, "n", {
            "id": str(index), "x": str(x), "z": str(z), "elevation": str(elevation),
            "outside": "1" if index in connectors else "0",
        })
    collection = ET.SubElement(root, "roads")
    for road in roads:
        ET.SubElement(collection, "r", {key: str(value) for key, value in road.items()})
    collection = ET.SubElement(root, "buildings")
    for building in buildings:
        ET.SubElement(collection, "b", {key: str(value) for key, value in building.items()})
    collection = ET.SubElement(root, "transit")
    for line in transit:
        element = ET.SubElement(collection, "line", {"name": line["name"], "type": line["type"]})
        for name in line.get("stations", []):
            ET.SubElement(element, "station", {"name": name})
        for stop in line.get("stops", []):
            ET.SubElement(element, "stop", {key: str(value) for key, value in stop.items()})
    if metro:
        write_metro(root, metro)
    collection = ET.SubElement(root, "trees")
    for x, z in trees:
        ET.SubElement(collection, "t", {"x": f"{x:.2f}", "z": f"{z:.2f}"})
    collection = ET.SubElement(root, "water")
    for x, z in water:
        ET.SubElement(collection, "w", {"x": f"{x:.2f}", "z": f"{z:.2f}"})
    districts = [
        ("Downtown / Old Mountain View", 37.389, -122.078, 800),
        ("Shoreline / North Bayshore", 37.423, -122.085, 1700),
        ("Moffett / NASA Ames", 37.410, -122.052, 1300),
        ("Rengstorff / San Antonio", 37.401, -122.102, 1050),
        ("Monta Loma", 37.411, -122.098, 850),
        ("Shoreline West", 37.394, -122.091, 700),
        ("Whisman / Google", 37.401, -122.060, 950),
        ("Sylvan Park", 37.383, -122.063, 800),
        ("Cuesta Park", 37.375, -122.080, 850),
        ("Blossom Valley", 37.365, -122.075, 950),
        ("Waverly Park", 37.363, -122.064, 750),
    ]
    collection = ET.SubElement(root, "districts")
    for name, lat, lon, radius in districts:
        x, z = project(lat, lon)
        ET.SubElement(collection, "d", {"name": name, "x": f"{x:.2f}", "z": f"{z:.2f}", "radius": str(radius)})
    ET.indent(root)
    ET.ElementTree(root).write(DATA / "city.xml", encoding="utf-8", xml_declaration=True)


def preview(terrain, nodes, roads, buildings, tunnel=()):
    image = Image.new("RGB", (1400, 1400), "#e9e4d4")
    draw = ImageDraw.Draw(image)
    def pixel(x, z):
        return ((x + 5000) * 0.14, (5000 - z) * 0.14)
    for road in roads:
        if road["kind"] == "airpath":
            continue
        color = "#db9c35" if road["kind"] in ("highway", "ramp") else "#7d807b"
        if road["kind"] == "rail":
            color = "#af554b"
        draw.line([pixel(*nodes[road["a"]][:2]), pixel(*nodes[road["b"]][:2])], fill=color, width=2)
    for a, b in tunnel:
        draw.line([pixel(*a), pixel(*b)], fill="#f79729", width=3)
    colors = {"office": "#8b73b1", "commercial": "#4b8caa", "industry": "#b79c5b"}
    for building in buildings:
        x, y = pixel(building["x"], building["z"])
        draw.rectangle((x-2, y-2, x+2, y+2), fill=colors.get(building["kind"], "#7b9b66"))
    draw.rectangle((12, 12, 620, 67), fill="#fffaf0")
    draw.text((25, 22), "MOUNTAIN VIEW | Cities: Skylines native city import", fill="#333333")
    draw.text((25, 43), "City GIS streets and zoning | OSM places | north up | 1:1 scale", fill="#555555")
    draw.text((18, 1375), "Geography: OpenStreetMap contributors, ODbL. Building models are approximations.", fill="#333333")
    image.save(DATA / "layout-preview.png")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--terrain-only", action="store_true",
                        help="Update terrain and water without changing the imported streets or building sites")
    args = parser.parse_args()
    nodes, ways, boundary, relations, point_tags = load_osm()
    print(f"Loaded {len(nodes):,} OSM nodes, {len(ways):,} ways; city area {boundary.area/1e6:.2f} km2", flush=True)
    polygons = get_polygons(nodes, ways, relations)
    terrain, water = make_terrain(polygons)
    if args.terrain_only:
        tree = ET.parse(DATA / "city.xml")
        city = tree.getroot()
        road_nodes = {
            int(node.attrib["id"]): [float(node.attrib[key]) for key in ("x", "z", "elevation")]
            for node in city.find("nodes")
        }
        roads = [{**node.attrib, "a": int(node.attrib["a"]), "b": int(node.attrib["b"])}
                 for node in city.find("roads")]
        buildings = [
            {**node.attrib, "x": float(node.attrib["x"]), "z": float(node.attrib["z"]),
             "width": int(node.attrib["width"]), "depth": int(node.attrib["depth"])}
            for node in city.find("buildings")
        ]
        prepare_foundations(terrain, road_nodes, roads, buildings)
        collection = city.find("water")
        collection.clear()
        for x, z in water:
            ET.SubElement(collection, "w", {"x": f"{x:.2f}", "z": f"{z:.2f}"})
        tree.write(DATA / "city.xml", encoding="utf-8", xml_declaration=True)
        preview(terrain, road_nodes, roads, buildings, read_segments(city.find("metro")) if city.find("metro") is not None else ())
        report = json.loads((DATA / "preparation-report.json").read_text())
        report["water_bodies"] = len(water)
        report["terrain_updated_at_utc"] = datetime.now(timezone.utc).isoformat()
        (DATA / "preparation-report.json").write_text(json.dumps(report, indent=2) + "\n")
        print(f"Updated terrain and {len(water)} water bodies; streets and building sites preserved", flush=True)
        return
    level_marks = [nodes[osm_id] for osm_id, tags in point_tags.items()
                   if tags.get("railway") == "level_crossing" and osm_id in nodes]
    road_nodes, roads, connectors, network_report, stations = make_road_network(
        nodes, ways, boundary, BOUND, polygons, level_marks)
    print(f"Road graph: {len(road_nodes):,} nodes; {len(roads):,} segments", flush=True)
    airport = plan_airport(nodes, ways, road_nodes, roads, connectors, BOUND)
    network_report.update(nodes=len(road_nodes), segments=len(roads), outside_connections=len(connectors),
                          airport=airport["report"])
    print(f"Airport: {airport['name']}; {airport['report']['flight_path_segments']} flight-path segments; "
          f"{len(road_nodes):,} nodes; {len(roads):,} segments", flush=True)
    alignment = plan_alignment(nodes, ways, point_tags)
    buildings, skipped, frontage, transit = make_city_sites(
        nodes, point_tags, polygons, boundary, BOUND, road_nodes, roads, terrain, stations, airport, alignment)
    tunnel = build_tunnel(alignment, [item for item in buildings if item["kind"] == "metro_station"],
                          max(road_nodes) + 1)
    print(f"Metro: {len(tunnel['stations'])} stations; {tunnel['report']['nodes']} tunnel nodes; "
          f"{tunnel['report']['tunnel_m']:.0f} m of tunnel", flush=True)
    zone_targets = Planning().write_native_grid(
        DATA / "zoning.raw", DATA / "zone-target.raw", unzoned=[unzoned(airport["strip"])])
    prepare_foundations(terrain, road_nodes, roads, buildings)
    trees = make_trees(polygons, boundary, frontage, buildings,
                       avoid=[airport["strip"].buffer(12), airport["access"].buffer(22)])
    write_xml(road_nodes, roads, connectors, buildings, trees, water, boundary, transit, tunnel)
    preview(terrain, road_nodes, roads, buildings, segments(tunnel))
    report = {
        "prepared_at_utc": datetime.now(timezone.utc).isoformat(),
        "geographic_scale": 1, "map_width_m": 17280, "buildable_width_m": 9600,
        "road_nodes": len(road_nodes), "road_segments": len(roads),
        "network": network_report,
        "metro": tunnel["report"],
        "outside_nodes": len(connectors),
        "official_zone_target_cells": zone_targets,
        "buildings": len(buildings), "building_categories": dict(Counter(item["kind"] for item in buildings)),
        "trees": len(trees), "water_bodies": len(water), "skipped_buildings": dict(skipped),
        "landmarks_placed": [item["name"] for item in buildings if item["name"] and not item["osm"]],
        "limitations": [
            "Vanilla building models approximate actual architecture; no exact custom landmark models.",
            "Imported building footprints are adapted to native roadside lot sizes and collision constraints.",
            "Outer highway/rail extensions (and the ramps that join them) are synthetic connections beyond the surveyed city area.",
            "Terrain uses smoothed SRTM surface heights, a 40m game datum, and simplified tidal water.",
        ],
    }
    (DATA / "preparation-report.json").write_text(json.dumps(report, indent=2) + "\n")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    main()
