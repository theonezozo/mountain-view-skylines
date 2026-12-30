"""Fit mapped places to real road frontage and functional, installed game assets."""
import json
import math
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict

import numpy as np
from shapely.geometry import LineString, Point, Polygon
from shapely.strtree import STRtree

from fetch_geography import ROOT
from metro import LINE_NAME, register_entrances
from planning import Planning
from road_network import ROAD_WIDTHS

ASSETS = {
    "fire": ("Fire Station", "FireStationAI"),
    "police": ("Police Headquarters", "PoliceStationAI"),
    "library": ("Library 01", "LibraryAI"),
    "research_library": ("Research Library 01", "LibraryAI"),
    "elementary": ("Elementary School", "SchoolAI"),
    "highschool": ("High School", "SchoolAI"),
    "university": ("University", "SchoolAI"),
    "hospital": ("Hospital", "HospitalAI"),
    "clinic": ("Medical Clinic", "HospitalAI"),
    "park": ("Regular Park", "ParkAI"),
    "small_park": ("JapaneseGarden", "ParkAI"),
    "playground": ("Regular Playground", "ParkAI"),
    "plaza": ("Regular Plaza", "ParkAI"),
    "dog_park": ("dog-park-fence", "ParkAI"),
    "basketball": ("Basketball Court", "ParkAI"),
    "garden": ("Botanical garden", "ParkAI"),
    "cemetery": ("Cemetery", "CemeteryAI"),
    "crematory": ("Crematory", "CemeteryAI"),
    "mortuary": ("Crematory", "CemeteryAI"),
    "garbage": ("Combustion Plant", "LandfillSiteAI"),
    "train_station": ("Train Station", "TransportStationAI"),
    "airport": ("Airport", "TransportStationAI"),
    "metro_station": ("Metro Entrance", "TransportStationAI"),
    "bus_depot": ("Bus Depot", "DepotAI"),
    "townhall": ("City Hall", "MonumentAI"),
    "theatre": ("Theater of Wonders", "MonumentAI"),
    "museum": ("ScienceCenter", "MonumentAI"),
    "courthouse": ("Court House", "MonumentAI"),
    "power": ("Nuclear Power Plant", "PowerPlantAI"),
    "water": ("Water Tower", "WaterFacilityAI"),
    "sewage": ("Water Treatment Plant", "WaterFacilityAI"),
}
GROWABLES = {
    "residential", "residential_high", "commercial", "commercial_high", "office", "industry",
}
PARK_KINDS = {"park", "small_park", "playground", "plaza", "dog_park", "basketball", "garden"}
# VTA's North Division bus yard on La Avenida in North Bayshore, and the coach terminal building inside it
# where the buses are parked and serviced. The city's one bus depot belongs here.
VTA_BUS_YARD, VTA_BUS_GARAGE = "39535727", "38082897"
# Extra Police Headquarters for the game's crime model, which only clears crime when a patrol car reaches a
# building. The first twenty points are a citizen-weighted p-median over the homes of the settled city, keeping
# the original stations fixed and every site at least 450 m from the others; the last one covers the northern
# office campuses (Google, Intuit, Wisk), which are over 1.4 km from every other station. Offices, shops and
# factories accumulate crime from their workers just like homes. Each is fitted to real road frontage below.
PATROL_POLICE = [
    (437, -2798), (1281, -668), (-995, 1435), (665, -3984), (-1206, -345), (646, -113), (1428, -2049),
    (1586, 403), (-972, -2784), (374, -1126), (-985, 681), (2008, -815), (535, 2011), (-216, 389),
    (-1567, 2170), (1274, -2925), (-217, -1863), (-1123, -1134), (-2773, 836), (-2008, 105),
    (-1690, 3740),
]


def place_kind(tags):
    amenity = set(tags.get("amenity", "").split(";"))
    name = tags.get("name", "").lower()
    for key, kind in (
        ("fire_station", "fire"), ("police", "police"), ("library", "library"),
        ("hospital", "hospital"), ("clinic", "clinic"), ("doctors", "clinic"),
        ("townhall", "townhall"), ("theatre", "theatre"), ("arts_centre", "theatre"), ("courthouse", "courthouse"),
        ("crematorium", "crematory"), ("crematory", "crematory"),
        ("mortuary", "mortuary"),
        ("grave_yard", "cemetery"), ("university", "university"), ("college", "university"),
    ):
        if key in amenity:
            return kind
    if tags.get("shop") == "funeral_directors":
        return "mortuary"
    if "school" in amenity:
        return "highschool" if any(word in name for word in ("high school", "middle school")) else "elementary"
    if "recycling" in amenity and tags.get("recycling_type") != "container":
        return "garbage"
    if tags.get("landuse") == "cemetery":
        return "cemetery"
    if tags.get("tourism") == "museum":
        return "museum"
    if "city hall" in name and (tags.get("office") == "government" or tags.get("building")):
        return "townhall"
    if name == "rengstorff house":
        return "museum"
    leisure = tags.get("leisure")
    if leisure in ("park", "playground", "dog_park", "garden"):
        return leisure
    if leisure == "pitch" and tags.get("sport") == "basketball":
        return "basketball"
    if tags.get("place") == "square":
        return "plaza"
    return None


def private_kind(tags, point, landuses):
    building = tags.get("building", "")
    if tags.get("shop") or tags.get("amenity") in ("restaurant", "cafe", "fast_food", "bank", "pharmacy"):
        return "commercial"
    if tags.get("office") or building in ("office", "commercial"):
        return "office"
    if building in ("retail", "supermarket", "hotel"):
        return "commercial"
    if building in ("industrial", "warehouse", "hangar"):
        return "industry"
    if building in ("apartments", "dormitory"):
        return "residential_high"
    for polygon, use in landuses:
        if polygon.covers(point):
            if use == "industrial":
                return "industry"
            if use in ("commercial", "retail"):
                return "office" if use == "commercial" else "commercial"
    return "residential"


class Sites:
    def __init__(self, boundary, bound, nodes, roads, polygons, terrain=None):
        self.boundary, self.bound = boundary, bound
        self.terrain = terrain
        self.planning = Planning()
        self.catalog = {
            node.get("name"): dict(node.attrib)
            for node in ET.parse(ROOT / "data/native-catalog.xml").getroot().find("buildings")
        }
        for name, ai in ASSETS.values():
            if name not in self.catalog or self.catalog[name]["ai"] != ai:
                raise ValueError(f"Required functional native asset is missing: {name} / {ai}")
        # The flight path is a guide for aircraft, not a road: nothing is built beside it or avoids it.
        self.roads = [
            (LineString([nodes[r["a"]][:2], nodes[r["b"]][:2]]), r) for r in roads
            if r["osm"] != "synthetic-outside-connection" and r["kind"] != "airpath"
        ]
        self.road_tree = STRtree([line for line, _ in self.roads])
        self.frontage = [
            (line, road) for line, road in self.roads
            if road["frontage"] and max(nodes[road["a"]][2], nodes[road["b"]][2]) < 0.01
        ]
        self.front_tree = STRtree([line for line, _ in self.frontage])
        self.reserved = [
            geom for _, tags, geom in polygons
            if place_kind(tags) or tags.get("natural") == "water"
            or tags.get("leisure") in ("pitch", "golf_course", "nature_reserve")
        ]
        self.reserve_tree = STRtree(self.reserved)
        self.waters = [geom for _, tags, geom in polygons
                       if tags.get("natural") == "water" or tags.get("water") in ("lake", "pond", "reservoir")]
        self.water_tree = STRtree(self.waters)
        self.occupied = defaultdict(list)
        self.buildings, self.mapping, self.skips = [], [], Counter()
        self.zone_changes = []

    def place(self, point, kind, name="", osm="", width=4, depth=4, distance=110,
              site=None, outside=False, supplemental=False, mandatory=False, shifts=None, rank=None):
        """Fit a lot to real road frontage near a point.

        shifts are the positions tried along each road edge (an asset's default is a few near the foot of the point).
        rank(center, nx, nz, road) replaces the distance score of a lot, or returns None to reject it.
        """
        original_kind = kind
        source_point = point
        if kind in GROWABLES:
            kind, _ = self.planning.classify(kind, point)
            if kind is None:
                self.skips["official_public_or_protected_land"] += 1
                return None
        asset = self.catalog[ASSETS[kind][0]] if kind in ASSETS else None
        if asset:
            width, depth = int(asset["width"]), int(asset["depth"])
        if shifts is None:
            shifts = (0, -16, 16, -32, 32, -64, 64) if asset else (0,)
        search_area = site.buffer(80) if site is not None and site.area > 4000 else point.buffer(distance)
        candidates = []
        for index in self.front_tree.query(search_area):
            line, road = self.frontage[int(index)]
            if line.distance(point) > distance and (site is None or line.distance(site) > 80):
                continue
            along = line.project(point)
            for shift in shifts:
                foot = line.interpolate(max(0, min(line.length, along + shift)))
                a, b = line.coords[0], line.coords[-1]
                tx, tz = (b[0] - a[0]) / line.length, (b[1] - a[1]) / line.length
                for side in (1, -1):
                    nx, nz = -tz * side, tx * side
                    setback = ROAD_WIDTHS[road["kind"]] + depth * 4
                    center = Point(foot.x + nx * setback, foot.y + nz * setback)
                    if center.distance(source_point) > distance and (site is None or not site.covers(center)):
                        continue
                    if outside and self.boundary.intersects(center.buffer(max(width, depth) * 4)):
                        continue
                    if site is not None and not site.buffer(40).covers(center):
                        continue
                    score = center.distance(point) + abs(shift) * 0.05
                    if rank is not None:
                        score = rank(center, nx, nz, road)
                        if score is None:
                            continue
                    candidates.append((score, center, nx, nz, road, foot))
        rejected = Counter()
        for _, center, nx, nz, road, foot in sorted(candidates, key=lambda value: value[0]):
            if kind == "sewage":
                if self.terrain is None:
                    raise ValueError("Shoreline treatment siting requires the prepared terrain")
                def height(x, z):
                    return self.terrain[round((z + 8640) / 16), round((x + 8640) / 16)]
                outlet_x = center.x - nz * float(asset["waterOffsetX"]) + nx * float(asset["waterOffsetZ"])
                outlet_z = center.y + nx * float(asset["waterOffsetX"]) + nz * float(asset["waterOffsetZ"])
                ix, iz = round((outlet_x + 8640) / 16), round((outlet_z + 8640) / 16)
                water = np.argwhere(self.terrain[iz-2:iz+3, ix-2:ix+3] < 39)
                water = [(ix + col - 2, iz + row - 2) for row, col in water]
                receiving = min(water, key=lambda p: math.hypot(p[0] * 16 - 8640 - outlet_x,
                                                               p[1] * 16 - 8640 - outlet_z), default=None)
                if height(center.x, center.y) < 44 or receiving is None or math.hypot(
                    receiving[0] * 16 - 8640 - outlet_x, receiving[1] * 16 - 8640 - outlet_z
                ) > float(asset["m_maxWaterDistance"]) - 0.1:
                    rejected["no_nearby_outfall_water"] += 1
                    continue
            metadata = {}
            if kind in GROWABLES:
                permitted, metadata = self.planning.classify(kind, center)
                if permitted != kind:
                    continue
            tangent = (-nz, nx)
            footprint = Polygon([
                (center.x + tangent[0] * width * 4 * sx + nx * depth * 4 * sz,
                 center.y + tangent[1] * width * 4 * sx + nz * depth * 4 * sz)
                for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))
            ])
            if not self.bound.contains(footprint):
                continue
            if any(footprint.intersects(self.waters[int(i)]) for i in self.water_tree.query(footprint)):
                continue
            if (kind in GROWABLES or supplemental) and any(
                footprint.intersects(self.reserved[int(i)])
                for i in self.reserve_tree.query(footprint)
            ):
                continue
            overlap = False
            for index in self.road_tree.query(footprint.buffer(16)):
                line, other = self.roads[int(index)]
                if footprint.distance(line) < ROAD_WIDTHS[other["kind"]] - 0.2:
                    rejected["road_overlap:" + other["name"]] += 1
                    overlap = True
                    break
            if overlap:
                continue
            minx, minz, maxx, maxz = footprint.bounds
            cells = [(x, z) for x in range(math.floor(minx / 64), math.floor(maxx / 64) + 1)
                     for z in range(math.floor(minz / 64), math.floor(maxz / 64) + 1)]
            if any(footprint.intersects(existing) for cell in cells for existing in self.occupied[cell]):
                continue
            for cell in cells:
                self.occupied[cell].append(footprint)
            result = {
                "x": round(center.x, 2), "z": round(center.y, 2),
                "angle": round(math.atan2(nx, -nz), 6), "width": width, "depth": depth,
                "kind": kind, "name": name, "osm": osm, "road": road["name"],
                "sourceX": round(source_point.x, 2), "sourceZ": round(source_point.y, 2),
                **metadata,
            }
            if asset:
                result.update(prefab=asset["name"], ai=asset["ai"], supplemental=int(supplemental))
                if kind == "sewage":
                    result.update(outfallX=round(outlet_x, 2), outfallZ=round(outlet_z, 2),
                                  receivingWaterX=int(receiving[0] * 16 - 8640),
                                  receivingWaterZ=int(receiving[1] * 16 - 8640))
                self.mapping.append({
                    **result, "displacement_m": round(center.distance(source_point), 1),
                    "inside_city": self.boundary.contains(center), "status": "placed",
                    **({"approximation": "Native deathcare proxy; no funeral-home asset is loaded"}
                       if kind == "mortuary" else {}),
                })
            if kind in GROWABLES and kind != original_kind:
                self.zone_changes.append({"osm": osm, "old": original_kind, "new": kind, **metadata})
            self.buildings.append(result)
            return result
        self.skips["no_collision_free_frontage"] += 1
        if asset:
            self.mapping.append({
                "osm": osm, "name": name, "kind": kind, "prefab": asset["name"],
                "status": "unplaced", "reason": "No fitting connected roadside footprint within the source site",
            })
        if mandatory:
            raise ValueError(f"Essential place has no fitting real road frontage: {name} ({kind}); "
                             f"candidates={len(candidates)}, conflicts={rejected.most_common(6)}")
        return None

    def register_station(self, station):
        """Record a passenger station that was planned on the railway corridor itself."""
        asset = self.catalog[ASSETS["train_station"][0]]
        width, depth = int(asset["width"]), int(asset["depth"])
        if (width, depth) != (station["width"], station["depth"]):
            raise ValueError("The planned station lot does not match the native Train Station footprint")
        center = Point(station["x"], station["z"])
        nx, nz = math.sin(station["angle"]), -math.cos(station["angle"])
        tangent = (-nz, nx)
        footprint = Polygon([
            (center.x + tangent[0] * width * 4 * sx + nx * depth * 4 * sz,
             center.y + tangent[1] * width * 4 * sx + nz * depth * 4 * sz)
            for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))
        ])
        if not self.bound.contains(footprint) or any(
                footprint.intersects(self.waters[int(i)]) for i in self.water_tree.query(footprint)):
            raise ValueError("The planned station lot is outside the city bounds or on water: " + station["name"])
        minx, minz, maxx, maxz = footprint.bounds
        for x in range(math.floor(minx / 64), math.floor(maxx / 64) + 1):
            for z in range(math.floor(minz / 64), math.floor(maxz / 64) + 1):
                self.occupied[(x, z)].append(footprint.buffer(12))
        road = self.frontage[int(self.front_tree.nearest(self.front_of(station)))][1]
        result = {
            "x": station["x"], "z": station["z"], "angle": station["angle"], "width": width, "depth": depth,
            "kind": "train_station", "name": station["name"], "osm": station["osm"], "road": road["name"],
            "sourceX": station["sourceX"], "sourceZ": station["sourceZ"],
            "prefab": asset["name"], "ai": asset["ai"], "supplemental": 0,
        }
        self.mapping.append({
            **result, "displacement_m": station["displacement_m"], "inside_city": self.boundary.contains(center),
            "status": "placed", "placement": "inline on the railway; the track inside the lot is the station's own",
        })
        self.buildings.append(result)
        return result

    def register_airport(self, airport):
        """Record the airfield lot and keep every growable building off the runway, taxiway and stands behind it."""
        asset = self.catalog[ASSETS["airport"][0]]
        width, depth = int(asset["width"]), int(asset["depth"])
        if (width, depth) != (airport["width"], airport["depth"]):
            raise ValueError("The planned airfield lot does not match the native Airport footprint")
        strip = airport["strip"]
        if not self.bound.contains(strip) or any(
                strip.intersects(self.waters[int(i)]) for i in self.water_tree.query(strip)):
            raise ValueError("The airfield strip is outside the city bounds or on water")
        keep = strip.buffer(12)
        minx, minz, maxx, maxz = keep.bounds
        for x in range(math.floor(minx / 64), math.floor(maxx / 64) + 1):
            for z in range(math.floor(minz / 64), math.floor(maxz / 64) + 1):
                self.occupied[(x, z)].append(keep)
        result = {
            "x": airport["x"], "z": airport["z"], "angle": airport["angle"], "width": width, "depth": depth,
            "kind": "airport", "name": airport["name"], "osm": airport["osm"], "road": airport["road"],
            "sourceX": airport["sourceX"], "sourceZ": airport["sourceZ"],
            "prefab": asset["name"], "ai": asset["ai"], "supplemental": 0,
        }
        self.mapping.append({
            **result, "displacement_m": airport["displacement_m"],
            "inside_city": self.boundary.contains(Point(airport["x"], airport["z"])), "status": "placed",
            "placement": "one native Airport over the middle of runway 14L/32R; its own runway, taxiway and "
                         "stands are the airfield's, and a flight path runs from the runway to the map edge",
        })
        self.buildings.append(result)
        return result

    @staticmethod
    def front_of(building):
        """The middle of the lot edge that faces the street."""
        reach = building["depth"] * 4
        return Point(building["x"] - math.sin(building["angle"]) * reach,
                     building["z"] + math.cos(building["angle"]) * reach)

    def bus_stop(self, point, name):
        index = int(self.front_tree.nearest(point))
        line, road = self.frontage[index]
        foot = line.interpolate(max(10, min(line.length - 10, line.project(point))))
        a, b = line.coords[0], line.coords[-1]
        dx, dz = (b[0] - a[0]) / line.length, (b[1] - a[1]) / line.length
        offset = ROAD_WIDTHS[road["kind"]] - 2
        return {"x": round(foot.x - dz * offset, 2), "z": round(foot.y + dx * offset, 2), "name": name}


def make_city_sites(nodes, point_tags, polygons, boundary, bound, road_nodes, roads, terrain, stations, airport=None,
                    metro=None):
    sites = Sites(boundary, bound, road_nodes, roads, polygons, terrain)
    points = [(f"node-{osm}", tags, Point(nodes[osm])) for osm, tags in point_tags.items()
              if osm in nodes and bound.contains(Point(nodes[osm]))]
    features = polygons + points
    placed_stations = [sites.register_station(station) for station in stations]
    if airport:
        sites.register_airport(airport)
    geometry = {osm: geom for osm, _, geom in polygons}
    if VTA_BUS_YARD not in geometry or VTA_BUS_GARAGE not in geometry:
        raise ValueError("The VTA North Division bus yard is missing from the downloaded OSM data")
    sites.place(geometry[VTA_BUS_GARAGE].representative_point(), "bus_depot", "VTA North Division - Bus Operations",
                VTA_BUS_YARD, site=geometry[VTA_BUS_YARD], distance=120, mandatory=True)
    entrances = register_entrances(sites, metro) if metro else []

    candidates = []
    for osm, tags, geom in features:
        kind = place_kind(tags)
        if not kind:
            continue
        point = geom.representative_point()
        if not bound.contains(point):
            continue
        name = tags.get("name") or (kind.replace("_", " ").title() + " " + osm)
        if kind == "library" and ("NASA" in name or "Ames" in name):
            kind = "research_library"
        candidates.append((osm, tags, geom, kind, name))
    priority = {"townhall": 0, "library": 0, "police": 0, "hospital": 0, "fire": 1,
                "cemetery": 2, "crematory": 2, "mortuary": 2, "garbage": 2, "museum": 3, "theatre": 3}
    candidates.sort(key=lambda value: (priority.get(value[3], 4), not bool(value[1].get("name")), -value[2].area))
    mapped = []
    for osm, tags, geom, kind, name in candidates:
        point = geom.representative_point()
        duplicate = next((item for item in mapped if item[0] == kind and (
            (min(item[1].area, geom.area) == 0 and item[1].distance(geom) < 1) or
            (min(item[1].area, geom.area) > 0 and
             item[1].intersection(geom).area > min(item[1].area, geom.area) * 0.6) or
            (item[2].casefold() == name.casefold() and item[1].distance(geom) < 350)
        )), None)
        if duplicate:
            sites.mapping.append({"osm": osm, "name": name, "status": "deduplicated", "same_place_as": duplicate[3]})
            continue
        site = geom if geom.area else None
        essential = name in ("Mountain View Public Library", "Mountain View Police Department", "El Camino Hospital",
                             "Computer History Museum", "Mountain View City Hall")
        result = sites.place(point, kind, name, osm, site=site, distance=250 if kind in PARK_KINDS else 180)
        if result is None and kind in ("museum", "theatre", "townhall"):
            attempted = sites.mapping[-1]
            result = sites.place(point, kind, name, osm, distance=450)
            if result:
                attempted["status"] = "replaced_by_nearby_native_footprint"
        if result is None and kind in ("park", "garden"):
            attempted = sites.mapping[-1]
            result = sites.place(point, "small_park", name, osm, site=site, distance=250)
            if result:
                attempted["status"] = "replaced_by_smaller_native_park"
        if result is None and essential:
            raise ValueError(f"Essential mapped service could not be placed: {name}")
        if result:
            mapped.append((kind, geom, name, osm))

    regional = [
        ("Palo Alto", (-3600, 2200)),
        ("Sunnyvale North", (3500, 1150)),
        ("Sunnyvale Central", (3650, -1900)),
        ("Sunnyvale South", (3000, -3200)),
        ("Los Altos", (-3300, -1500)),
        ("Los Altos South", (-1600, -4000)),
    ]
    for name, (x, z) in regional:
        if name != "Sunnyvale South":
            sites.place(Point(x, z - 100), "police",
                        f"{name} Regional Police Headquarters (supplemental)",
                        outside=True, supplemental=True, distance=1100, mandatory=True)
        for index in range(2):
            sites.place(Point(x + index * 80, z), "crematory",
                        f"{name} Regional Cremation {index + 1} (supplemental)",
                        outside=True, supplemental=True, distance=1100, mandatory=True)
        if name in ("Palo Alto", "Sunnyvale North", "Sunnyvale Central"):
            for index in range(4):
                sites.place(Point(x, z + 180 + index * 100), "garbage",
                            f"{name} Regional Waste Recovery {index + 1} (supplemental)",
                            outside=True, supplemental=True, distance=1100, mandatory=True)
        else:
            sites.place(Point(x, z + 180), "garbage",
                        f"{name} Regional Waste Recovery (supplemental)",
                        outside=True, supplemental=True, distance=1100, mandatory=True)
    for name, (x, z) in (("Sunnyvale West", (2100, 100)), ("Los Altos North", (-2500, -600))):
        if name == "Los Altos North":
            sites.place(Point(x, z - 100), "police",
                        f"{name} Regional Police Headquarters (supplemental)",
                        outside=True, supplemental=True, distance=900, mandatory=True)
        for index in range(3):
            sites.place(Point(x + index * 64, z), "crematory",
                            f"{name} Regional Cremation {index + 1} (supplemental)",
                            outside=True, supplemental=True, distance=900, mandatory=True)
    for name, point in (
        ("Mountain View West", (-1600, 1000)),
        ("Mountain View North", (-800, 2000)),
        ("Mountain View Central", (800, 1000)),
    ):
        sites.place(Point(*point), "police", f"{name} Police Headquarters (supplemental)",
                    supplemental=True, distance=650, mandatory=True)
    for index, point in enumerate(PATROL_POLICE, 1):
        sites.place(Point(*point), "police", f"Mountain View Police Headquarters {index} (supplemental)",
                    supplemental=True, distance=650, mandatory=True)
    for name, point in (
        ("Mountain View West", (-1100, -300)),
        ("Mountain View South", (-250, -1900)),
        ("Mountain View East", (1250, -500)),
        ("Mountain View Northwest", (-700, 1850)),
        ("Mountain View Southeast", (1200, -3800)),
        ("Mountain View South-West", (-500, -1600)),
        ("Mountain View South-Central", (400, -2200)),
        ("Mountain View East-North", (1860, 650)),
    ):
        sites.place(Point(*point), "garbage", f"{name} Waste Recovery (supplemental)",
                    supplemental=True, distance=650, mandatory=True)
    for name, point in (
        ("Los Altos West", (-4400, 500)),
        ("Moffett North", (-1700, 4500)),
        ("Los Altos Northwest", (-2600, -300)),
        ("Sunnyvale West", (3200, -550)),
        ("Sunnyvale Southwest", (500, -4550)),
        ("Los Altos Southeast", (-300, -4000)),
        ("Los Altos South-West", (-1600, -4300)),
        ("Palo Alto Northwest", (-3000, 1700)),
    ):
        sites.place(Point(*point), "garbage", f"{name} Regional Waste Recovery (supplemental)",
                    outside=True, supplemental=True, distance=1100, mandatory=True)
    sites.place(Point(2200, -600), "garbage",
                "Mountain View East-Northeast Waste Recovery (supplemental)",
                supplemental=True, distance=650, mandatory=True)
    for index, point in enumerate((Point(-3700, 2200), Point(3700, 1100), Point(3300, 1650))):
        sites.place(point, "power", f"Regional Grid Supply {index + 1} (game approximation)",
                    outside=True, supplemental=True, distance=1100, mandatory=True)
    for group, (name, (x, z)) in enumerate(regional):
        for index in range(6):
            sites.place(Point(x + 90 * index, z - 170), "water",
                        f"{name} Regional Water Supply {index + 1} (supplemental)",
                        outside=True, supplemental=True, distance=1100, mandatory=True)
    # Few roads reach tidal water, so later plants may search farther along the shore.
    treatment_sites = [("Sunnyvale Bay", index + 1, (3600 + index * 40, 3300), 1400) for index in range(5)]
    treatment_sites += [
        ("Moffett Bay", 1, (2500, 3800), 2500),
        ("Moffett Bay", 2, (2500, 3300), 2500),
        ("Moffett Bay", 3, (2500, 2800), 2500),
        ("Sunnyvale Bay", 6, (3500, 2800), 2500),
    ]
    for region, index, point, distance in treatment_sites:
        sites.place(Point(*point), "sewage",
                    f"{region} Regional Wastewater Treatment {index} (supplemental)",
                    outside=True, supplemental=True, distance=distance, mandatory=True)

    uses = [(geom, tags["landuse"]) for _, tags, geom in polygons
            if tags.get("landuse") in ("industrial", "commercial", "retail")]
    use_tree = STRtree([geom for geom, _ in uses])
    business_points = [(geom, tags) for _, tags, geom in points
                       if tags.get("shop") or tags.get("office") or tags.get("amenity") in
                       ("restaurant", "cafe", "fast_food", "bank", "pharmacy")]
    business_tree = STRtree([point for point, _ in business_points])
    private = [(osm, tags, geom) for osm, tags, geom in polygons
               if tags.get("building") not in (None, "no", "garage", "garages", "shed", "roof", "carport")
               and not place_kind(tags) and geom.area >= 40 and boundary.covers(geom.centroid)]
    for osm, tags, geom in sorted(private, key=lambda value: value[2].area, reverse=True):
        point = geom.centroid
        if not bound.contains(point):
            continue
        tags = dict(tags)
        for i in business_tree.query(geom):
            location, business = business_points[int(i)]
            if geom.covers(location):
                tags.update({key: value for key, value in business.items() if key in ("shop", "office", "amenity", "name")})
                break
        kind = private_kind(tags, point, [uses[int(i)] for i in use_tree.query(point)])
        width = min(4, max(2, round(math.sqrt(geom.area) / 8)))
        depth = min(4, max(2, math.ceil(geom.area / (width * 64))))
        sites.place(point, kind, tags.get("name", ""), osm, width, depth)

    for name, point, kind in (
        ("Googleplex", Point(-451, 2560), "office"),
        ("Hangar One / Moffett Federal Airfield", Point(2733, 1436), "industry"),
    ):
        if not any(building["name"] == name for building in sites.buildings):
            nearby = [building for building in sites.buildings if building["kind"] == kind and
                      Point(building["x"], building["z"]).distance(point) < 400]
            if nearby:
                min(nearby, key=lambda building: Point(building["x"], building["z"]).distance(point))["name"] = name
            else:
                sites.place(point, kind, name, distance=400)

    central = placed_stations[1]
    terminal = sites.bus_stop(Sites.front_of(central), "Downtown Mountain View Transit Center")
    north = [
        terminal,
        sites.bus_stop(Point(-234, -377), "Police Headquarters"),
        sites.bus_stop(Point(-1500, 350), "Rengstorff Park"),
        sites.bus_stop(Sites.front_of(placed_stations[0]), "San Antonio Caltrain"),
        sites.bus_stop(Point(-237, 2422), "Googleplex Transit Center"),
        sites.bus_stop(Point(120, 1630), "Computer History Museum"),
    ]
    south = [
        terminal, sites.bus_stop(Point(-390, -970), "Library and Civic Center"),
        sites.bus_stop(Point(-100, -2400), "El Camino Real"),
        sites.bus_stop(Point(-35, -3220), "El Camino Hospital"),
        sites.bus_stop(Point(950, -4400), "Mountain View High School"),
        sites.bus_stop(Point(1280, -1780), "Sylvan Park"),
    ]
    transit = [
        {"type": "Train", "name": "Caltrain - San Antonio / Mountain View / Sunnyvale",
         "stations": [station["name"] for station in placed_stations]},
        {"type": "Bus", "name": "Mountain View Transit Center - North Bayshore", "stops": north},
        {"type": "Bus", "name": "Mountain View Transit Center - Civic Center and South", "stops": south},
    ]
    if entrances:
        transit.append({"type": "Metro", "name": LINE_NAME, "stations": [entrance["name"] for entrance in entrances]})
    selected = {item["prefab"] for item in sites.mapping if item["status"] == "placed"}
    report = {
        "catalog_buildings_reviewed": len(sites.catalog),
        "native_assets": [
            {"name": name, "ai": item["ai"], "status": "mapped" if name in selected else
             "growable_variant" if item["ai"] in ("ResidentialBuildingAI", "CommercialBuildingAI",
                                                "OfficeBuildingAI", "IndustrialBuildingAI") else
             "no_matching_functional_site_selected"}
            for name, item in sites.catalog.items()
        ],
        "places": sites.mapping, "transit": transit,
        "limitations": [
            "No combined train/bus terminal is loaded. The interchange uses a passenger train station, bus stops and routes; "
            "the bus depot is a separate native asset at the VTA North Division yard in North Bayshore.",
            "No tram or light-rail assets are loaded. VTA's light-rail Orange Line is one underground native Metro "
            "line: each real station is a Metro Entrance on the nearest street that runs along the line, and a Metro "
            "Track tunnel follows the real alignment between them. The real service is at grade, so its trains are "
            "metro trains, and entrances stand where a street allows rather than on the platforms (see the metro "
            "section of preparation-report.json for each distance).",
            "Regional supplemental services and power supply are gameplay approximations, explicitly named as such.",
            "The native Combustion Plant is the available waste-processing proxy, not a custom recycling-center model.",
            "Mapped mortuaries and funeral directors use native Crematory deathcare; their architecture and on-site cremation are not reproduced.",
            "Moffett Federal Airfield (KNUQ) is one native Airport: its 480 m runway lies over the middle of runway 14L/32R, "
            "not the two 2.5-2.8 km runways; the second runway, aprons and hangars are not reproduced.",
        ],
    }
    (ROOT / "data/asset-mapping.json").write_text(json.dumps(report, indent=2) + "\n")
    (ROOT / "data/planning/zoning-changes.json").write_text(json.dumps({
        "changes": sites.zone_changes,
        "counts": dict(Counter(f"{item['old']} -> {item['new']}" for item in sites.zone_changes)),
        "limitation": "Native-zone crosswalk, not a legal parcel-conformance determination. Precise-plan subareas and general-plan context are retained.",
    }, indent=2) + "\n")
    return sites.buildings, sites.skips, sites.frontage, transit
