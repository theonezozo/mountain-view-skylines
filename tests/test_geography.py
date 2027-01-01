import contextlib
import io
import math
import struct
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from collections import Counter, defaultdict
from pathlib import Path
from unittest.mock import Mock, patch

import numpy as np
from shapely import contains_xy
from shapely.geometry import LineString, Point, Polygon, box
from shapely.ops import linemerge
from shapely.strtree import STRtree

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "scripts"))
from airport import APPROACH_GAP, LOT_FRONT, RUNWAY_END, RUNWAY_SETBACK, access_node, axes, plan_airport, strip_of, to_plan, unzoned
from fetch_geography import CENTER_LAT, CENTER_LON
from install_mod import enable_mod, main as install, mono_hash, read_string, write_string
from prepare_geography import apply_surface_masks, prepare_foundations, project
from planning import ZONE_VALUES, Planning, open_land_kind, permitted_kind
from road_network import (
    CARRIAGEWAY_ROADS, ONE_WAY, ROAD_WIDTHS, bridge_spans, components, dead_end_requests, drop_loose_ramps, join_edges,
    level_crossings, lift_decks, named_loops, reachable_frontage, restore_dead_ends, span_decks)
from city_sites import ASSETS, place_kind
from metro import (
    BEHIND, DEPTH, HALF, LINE_NAME, MAX_CHORD, SEARCH, STATIONS, STUB, build_tunnel, entrance_name, leg,
    plan_alignment, read_segments, segments, tracks, write_xml as write_metro)


def lot(building):
    """A plan building's footprint: its lot's corners from the centre, the backward axis and the lot's size."""
    angle = float(building.get("angle"))
    nx, nz = math.sin(angle), -math.cos(angle)
    half_width, half_depth = int(building.get("width")) * 4, int(building.get("depth")) * 4
    return Polygon([(float(building.get("x")) - nz * half_width * sx + nx * half_depth * sz,
                     float(building.get("z")) + nx * half_width * sx + nz * half_depth * sz)
                    for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))])


def frontage_gap(city, nodes, building):
    """How far a lot is from standing exactly one road half-width plus its depth from some buildable road."""
    centre = Point(float(building.get("x")), float(building.get("z")))
    gaps = []
    for road in city.find("roads"):
        if road.get("frontage") == "1":
            line = LineString([(float(nodes[int(road.get(key))]["x"]), float(nodes[int(road.get(key))]["z"]))
                               for key in ("a", "b")])
            gaps.append(abs(centre.distance(line) - ROAD_WIDTHS[road.get("kind")] - int(building.get("depth")) * 4))
    return min(gaps)


def closed_loops(roads):
    """The street and service ways whose edges all close into a ring, by OSM id."""
    ways = defaultdict(list)
    for road in roads:
        if road["kind"] in ("street", "service"):
            ways[road["osm"]].append(road)
    return {osm: edges for osm, edges in ways.items() if len(edges) >= 4 and all(
        count == 2 for count in Counter(node for edge in edges for node in (edge["a"], edge["b"])).values())}


class GeographyTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.city = ET.parse(ROOT / "data/city.xml").getroot()
        cls.nodes = {int(n.attrib["id"]): n.attrib for n in cls.city.find("nodes")}
        # The airport's flight path is a chain of airplane lanes, not a road.
        cls.ground = [road for road in cls.city.find("roads") if road.attrib["kind"] != "airpath"]

    def test_projection_is_one_to_one_and_north_up(self):
        self.assertEqual(project(CENTER_LAT, CENTER_LON), (0.0, 0.0))
        self.assertGreater(project(37.422, -122.0841)[1], 2500)
        self.assertLess(project(37.422, -122.0841)[0], 0)
        self.assertAlmostEqual(project(CENTER_LAT + 1 / 111320, CENTER_LON)[1], 1, places=6)

    def test_mapped_coastal_land_and_park_lakes_override_elevation(self):
        axis = np.arange(-200, 201, 10)
        xs, zs = np.meshgrid(axis, axis)
        terrain = np.full(xs.shape, 28.0)
        polygons = [
            ("park", {"leisure": "park"}, box(-150, -150, 150, 150)),
            ("lake", {"natural": "water"}, box(-50, -50, 50, 50)),
        ]
        sources = apply_surface_masks(terrain, polygons, xs, zs)
        self.assertEqual(terrain[20, 30], 44)
        self.assertEqual(terrain[20, 20], 32)
        self.assertEqual(terrain[0, 0], 28)
        self.assertEqual(len(sources), 1)

    def test_native_graph_limits_and_rail_meets_roads_only_at_level_crossings(self):
        degree, kinds = Counter(), defaultdict(Counter)
        for road in self.city.find("roads"):
            a, b = int(road.attrib["a"]), int(road.attrib["b"])
            self.assertNotEqual(a, b)
            for index in (a, b):
                self.assertIn(index, self.nodes)
                degree[index] += 1
                kinds[index]["rail" if road.attrib["kind"] == "rail" else "road"] += 1
            pa, pb = self.nodes[a], self.nodes[b]
            length = math.hypot(float(pa["x"]) - float(pb["x"]), float(pa["z"]) - float(pb["z"]))
            if road.attrib["kind"] != "airpath":
                self.assertLessEqual(length, 96.03)
        self.assertLessEqual(max(degree.values()), 8)
        # The game makes a level crossing of a ground node where two road and two rail segments meet.
        for index, kind in kinds.items():
            if len(kind) > 1:
                self.assertEqual((sorted(kind.items()), float(self.nodes[index].get("elevation", 0))),
                                 ([("rail", 2), ("road", 2)], 0.0),
                                 "road meets the railway at (%.0f, %.0f) other than as a level crossing" % self.point(index))
        self.assertLess(len(self.nodes) + 59**2 + 30**2 + 500, 32768)
        self.assertLess(len(self.city.find("roads")) + 2*59*58 + 2*30*29 + 500, 36864)

    def test_terrain_and_building_foundations(self):
        heights = np.fromfile(ROOT / "data/terrain.raw", dtype="<u2").reshape(1081, 1081) / 64
        self.assertGreater(heights.max(), 100)
        self.assertLess(heights.min(), 40)
        for building in self.city.find("buildings"):
            x, z = float(building.attrib["x"]), float(building.attrib["z"])
            self.assertLess(abs(x), 4800)
            self.assertLess(abs(z), 4800)
            self.assertGreaterEqual(heights[round((z+8640)/16), round((x+8640)/16)], 44)

    def test_shoreline_park_land_and_lake_are_preserved(self):
        heights = np.fromfile(ROOT / "data/terrain.raw", dtype="<u2").reshape(1081, 1081) / 64
        self.assertGreaterEqual(heights[(3120+8640)//16, (-1216+8640)//16], 44)
        self.assertLess(heights[(3728+8640)//16, (-1104+8640)//16], 40)

    def test_recognizable_city_and_external_connections(self):
        names = {road.attrib["name"] for road in self.city.find("roads")}
        self.assertIn("Castro Street", names)
        self.assertIn("West El Camino Real", names)
        self.assertIn("East El Camino Real", names)
        self.assertGreater(len(self.city.find("buildings")), 10000)
        landmarks = {building.attrib["name"] for building in self.city.find("buildings")}
        self.assertIn("Googleplex", landmarks)
        self.assertIn("Computer History Museum", landmarks)
        self.assertIn("Hangar One / Moffett Federal Airfield", landmarks)
        self.assertTrue(any(node["outside"] == "1" for node in self.nodes.values()))

    def test_streets_are_connected_and_buildable_frontage_has_return_routes(self):
        roads = [{**node.attrib, "a": int(node.get("a")), "b": int(node.get("b"))} for node in self.ground]
        self.assertEqual(len(components(self.nodes, roads)), 1)
        self.assertEqual(len(components(self.nodes, roads, rail=True)), 1)
        reachable = reachable_frontage(roads)
        for road in roads:
            if road["kind"] not in ("rail", "highway", "ramp"):
                self.assertIn(road["a"], reachable)
                self.assertIn(road["b"], reachable)
        edges = [(min(r["a"], r["b"]), max(r["a"], r["b"]), r["kind"]) for r in roads]
        self.assertEqual(len(edges), len(set(edges)))

    def test_services_use_functional_assets_and_real_dimensions(self):
        catalog = {b.get("name"): b for b in ET.parse(ROOT / "data/native-catalog.xml").getroot().find("buildings")}
        for building in self.city.find("buildings"):
            prefab = building.get("prefab")
            if not prefab:
                continue
            asset = catalog[prefab]
            self.assertEqual(building.get("ai"), asset.get("ai"))
            self.assertEqual((building.get("width"), building.get("depth")), (asset.get("width"), asset.get("depth")))
            kind = building.get("kind")
            if kind == "fire":
                self.assertGreaterEqual(int(asset.get("m_fireTruckCount")), 25)
            elif kind == "police":
                self.assertGreaterEqual(int(asset.get("m_policeCarCount")), 25)
            elif kind in ("library", "research_library"):
                self.assertEqual(asset.get("ai"), "LibraryAI")
            elif kind in ("park", "small_park", "playground", "dog_park", "garden", "basketball", "plaza"):
                self.assertEqual(asset.get("ai"), "ParkAI")

    def test_police_headquarters_are_spread_so_patrol_cars_reach_every_building(self):
        stations = [b for b in self.city.find("buildings") if b.get("kind") == "police"]
        points = [(float(b.get("x")), float(b.get("z"))) for b in stations]
        self.assertGreaterEqual(len(stations), 30)
        self.assertEqual(len({b.get("name") for b in stations}), len(stations))
        self.assertEqual({b.get("prefab") for b in stations}, {"Police Headquarters"})
        # The game clears crime only when a patrol car reaches a building: stations must not crowd each other,
        # every home needs one nearby, workplaces must be reachable and none may be the nearest for a large share
        # of the people. These bounds mirror the police gate in CityBuilder.Verify.
        self.assertGreaterEqual(min(math.dist(a, b) for i, a in enumerate(points) for b in points[i + 1:]), 450)
        beyond_near, beyond_far, private, nearest = [], [], 0, Counter()
        for building in self.city.find("buildings"):
            kind = building.get("kind")
            if kind not in ("residential", "residential_high", "commercial", "industry", "office"):
                continue
            private += 1
            distance, index = min((math.hypot(float(building.get("x")) - px, float(building.get("z")) - pz), i)
                                  for i, (px, pz) in enumerate(points))
            spot = (kind, building.get("x"), building.get("z"))
            if distance > 1000:
                beyond_near.append(spot)
            if distance > 1500:
                beyond_far.append(spot)
            if kind in ("residential", "residential_high"):
                nearest[index] += 14 if kind == "residential_high" else 3
        self.assertEqual(beyond_far, [])
        self.assertLessEqual(len(beyond_near), private / 100)
        self.assertFalse([spot for spot in beyond_near if spot[0] in ("residential", "residential_high")])
        self.assertLessEqual(max(nearest.values()), 0.12 * sum(nearest.values()))

    def test_funeral_places_have_deathcare_instead_of_generic_commercial_zoning(self):
        cases = [
            ({"amenity": "mortuary"}, "mortuary"),
            ({"shop": "funeral_directors"}, "mortuary"),
            ({"amenity": "mortuary;crematory", "shop": "funeral_directors"}, "crematory"),
            ({"shop": "florist"}, None),
        ]
        for tags, expected in cases:
            with self.subTest(tags=tags):
                self.assertEqual(place_kind(tags), expected)
                if expected:
                    self.assertEqual(ASSETS[expected][1], "CemeteryAI")

    def test_regional_services_have_real_connected_road_frontage(self):
        roads = [r for r in self.city.find("roads") if r.get("frontage") == "1"]
        lines = [LineString([(float(self.nodes[int(r.get(key))]["x"]),
                              float(self.nodes[int(r.get(key))]["z"])) for key in ("a", "b")]) for r in roads]
        tree = STRtree(lines)
        for building in self.city.find("buildings"):
            if building.get("supplemental") != "1":
                continue
            point = Point(float(building.get("x")), float(building.get("z")))
            distance = min(
                abs(point.distance(lines[int(i)]) - ROAD_WIDTHS[roads[int(i)].get("kind")] - int(building.get("depth")) * 4)
                for i in tree.query(point.buffer(80))
            )
            self.assertLess(distance, 0.1, building.get("name"))

    def test_outer_edge_waste_gaps_have_neighboring_roadside_recovery_sites(self):
        expected = {
            "Los Altos West Regional Waste Recovery (supplemental)",
            "Moffett North Regional Waste Recovery (supplemental)",
            "Los Altos Northwest Regional Waste Recovery (supplemental)",
            "Sunnyvale West Regional Waste Recovery (supplemental)",
            "Sunnyvale Southwest Regional Waste Recovery (supplemental)",
            "Mountain View East Waste Recovery (supplemental)",
            "Mountain View Northwest Waste Recovery (supplemental)",
            "Mountain View Southeast Waste Recovery (supplemental)",
            "Mountain View South-West Waste Recovery (supplemental)",
            "Mountain View South-Central Waste Recovery (supplemental)",
            "Mountain View East-North Waste Recovery (supplemental)",
            "Los Altos Southeast Regional Waste Recovery (supplemental)",
            "Los Altos South-West Regional Waste Recovery (supplemental)",
            "Mountain View East-Northeast Waste Recovery (supplemental)",
            "Palo Alto Northwest Regional Waste Recovery (supplemental)",
        }
        facilities = {b.get("name"): b for b in self.city.findall("./buildings/b[@kind='garbage']")}
        self.assertTrue(expected.issubset(facilities))
        for name in expected:
            with self.subTest(name=name):
                self.assertEqual(facilities[name].get("prefab"), "Combustion Plant")
                self.assertEqual(facilities[name].get("ai"), "LandfillSiteAI")

    def test_downtown_interchange_has_passenger_rail_and_bus_routes(self):
        station = next(b for b in self.city.find("buildings") if b.get("name") == "Downtown Mountain View Caltrain Station")
        self.assertEqual(station.get("prefab"), "Train Station")
        trains = self.city.findall("./transit/line[@type='Train']")
        buses = self.city.findall("./transit/line[@type='Bus']")
        self.assertTrue(any(s.get("name") == station.get("name") for line in trains for s in line.findall("station")))
        self.assertTrue(buses)
        for line in buses:
            self.assertGreaterEqual(len(line.findall("stop")), 2)
            self.assertEqual(line.find("stop").get("name"), "Downtown Mountain View Transit Center")

    def test_the_bus_depot_is_the_vta_north_division_yard_on_a_connected_road_without_overlapping_anything(self):
        depots = self.city.findall("./buildings/b[@kind='bus_depot']")
        self.assertEqual([d.get("name") for d in depots], ["VTA North Division - Bus Operations"])
        depot = depots[0]
        self.assertEqual((depot.get("prefab"), depot.get("ai")), ("Bus Depot", "DepotAI"))
        x, z = float(depot.get("x")), float(depot.get("z"))
        # The yard is OSM way 39535727 at 1235 La Avenida, north of US-101; the old depot stood 2 km south of it.
        self.assertTrue(108 <= x <= 485 and 1305 <= z <= 1624, (x, z))
        footprint = lot(depot)
        neighbours = [b for b in self.city.find("buildings")
                      if b is not depot and math.hypot(float(b.get("x")) - x, float(b.get("z")) - z) < 100]
        self.assertFalse([b.attrib for b in neighbours if footprint.intersection(lot(b)).area > 1])
        self.assertLess(frontage_gap(self.city, self.nodes, depot), 0.1)

    def point(self, index):
        return float(self.nodes[index]["x"]), float(self.nodes[index]["z"])

    def test_train_stations_sit_inline_on_the_caltrain_corridor(self):
        tagged = defaultdict(list)
        built = []
        for road in self.city.find("roads"):
            if road.get("station"):
                self.assertEqual(road.get("kind"), "rail")
                tagged[road.get("station")].append(road)
            elif road.get("kind") == "rail":
                built.append(road)
        stations = self.city.findall("./buildings/b[@kind='train_station']")
        self.assertEqual({s.get("name") for s in stations}, set(tagged))
        self.assertEqual(len(stations), 3)
        built_lines = [LineString([self.point(int(r.get("a"))), self.point(int(r.get("b")))]) for r in built]
        built_nodes = {self.point(int(r.get(key))) for r in built for key in ("a", "b")}
        for station in stations:
            name = station.get("name")
            self.assertEqual(station.get("prefab"), "Train Station", name)
            self.assertEqual(len(tagged[name]), 4, name)
            angle = float(station.get("angle"))
            cx, cz = float(station.get("x")), float(station.get("z"))
            along, across = (math.cos(angle), math.sin(angle)), (math.sin(angle), -math.cos(angle))
            middle = (cx + 8 * across[0], cz + 8 * across[1])
            track = linemerge([LineString([self.point(int(r.get("a"))), self.point(int(r.get("b")))])
                               for r in tagged[name]])
            self.assertEqual(track.geom_type, "LineString", name)
            self.assertLess(track.distance(Point(middle)), 0.5, name)
            ends = [(middle[0] + side * 72 * along[0], middle[1] + side * 72 * along[1]) for side in (-1, 1)]
            for end in ends:
                self.assertLess(track.distance(Point(end)), 1.5, name)
            lot = Polygon([(cx + sx * 72 * along[0] + sz * 24 * across[0],
                            cz + sx * 72 * along[1] + sz * 24 * across[1])
                           for sx, sz in ((-1, -1), (1, -1), (1, 1), (-1, 1))]).buffer(-1)
            self.assertFalse(any(line.intersects(lot) for line in built_lines), name)
            for side, end in zip((-1, 1), ends):
                outward = (side * along[0], side * along[1])
                connections = []
                for x, z in built_nodes:
                    dx, dz = x - end[0], z - end[1]
                    distance = math.hypot(dx, dz)
                    forward = dx * outward[0] + dz * outward[1]
                    if 0 < distance < 900 and forward >= 48 and forward / distance >= 0.6:
                        connections.append((x, z))
                self.assertTrue(connections, f"{name}: platform end {side}")

    def test_map_edge_connections_are_separated_and_rail_continues_as_connection_track(self):
        outside = {i: self.point(i) for i, n in self.nodes.items() if n["outside"] == "1"}
        # Sixteen road and rail connections, and the airport's airplane connection.
        self.assertEqual(len(outside), 17)
        for index, (x, z) in outside.items():
            self.assertEqual(max(abs(x), abs(z)), 8640)
            nearest = min(math.hypot(x - ox, z - oz) for other, (ox, oz) in outside.items() if other != index)
            self.assertGreaterEqual(nearest, 20.0, index)
        rail_exits = set()
        for road in self.city.find("roads"):
            ends = {int(road.get("a")), int(road.get("b"))} & set(outside)
            if road.get("kind") == "rail" and ends:
                rail_exits |= ends
                self.assertEqual(road.get("osm"), "synthetic-outside-connection")
        self.assertEqual(len(rail_exits), 2)

    def test_every_closed_loop_street_is_one_ring_entered_from_the_network_with_no_chord_across_it(self):
        roads = [{**road.attrib, "a": int(road.get("a")), "b": int(road.get("b"))} for road in self.ground]
        loops = closed_loops(roads)
        # Circles, cul-de-sac loops and service loops: fewer means a ring was flattened into a chord.
        self.assertGreaterEqual(len(loops), 19)
        for osm, edges in loops.items():
            ring = {node for edge in edges for node in (edge["a"], edge["b"])}
            others = [road for road in roads if road["osm"] != osm]
            with self.subTest(osm=osm):
                self.assertEqual(len(components(self.nodes, edges)), 1)
                self.assertTrue(any(road["a"] in ring or road["b"] in ring for road in others), "nothing enters it")
                self.assertEqual([road for road in others if road["a"] in ring and road["b"] in ring], [], "chord")

    def test_separated_crossings_clear_the_road_below_and_grades_stay_bounded(self):
        roads = list(self.ground)
        height = {i: float(n.get("elevation", 0)) for i, n in self.nodes.items()}
        lines = [LineString([self.point(int(r.get("a"))), self.point(int(r.get("b")))]) for r in roads]

        def deck(index, at):
            a, b = int(roads[index].get("a")), int(roads[index].get("b"))
            t = lines[index].project(at) / lines[index].length
            # The game bends every segment between its end nodes with level tangents.
            return height[a] + (height[b] - height[a]) * t * t * (3 - 2 * t)

        for line, road in zip(lines, roads):
            rise = abs(height[int(road.get("a"))] - height[int(road.get("b"))])
            self.assertLessEqual(rise / line.length, 0.25, road.get("name"))
        tree = STRtree(lines)
        crossings = 0
        for i, j in zip(*tree.query(lines, predicate="intersects")):
            if i >= j or {int(roads[i].get("a")), int(roads[i].get("b"))} & {int(roads[j].get("a")), int(roads[j].get("b"))}:
                continue
            self.assertTrue(lines[i].crosses(lines[j]), (roads[i].get("name"), roads[j].get("name")))
            at = lines[i].intersection(lines[j])
            crossings += 1
            self.assertGreaterEqual(abs(deck(int(i), at) - deck(int(j), at)), 6.0,
                                    (roads[i].get("name"), roads[j].get("name"), at.wkt))
        self.assertGreater(crossings, 50)

    def height_at(self, road, at):
        a, b = int(road.get("a")), int(road.get("b"))
        line = LineString([self.point(a), self.point(b)])
        t = line.project(at) / line.length
        low, high = (float(self.nodes[index].get("elevation", 0)) for index in (a, b))
        return low + (high - low) * t * t * (3 - 2 * t)

    def test_roads_meet_the_railway_at_grade_exactly_where_level_crossings_are_mapped(self):
        incident = defaultdict(list)
        for road in self.city.find("roads"):
            for end in (int(road.get("a")), int(road.get("b"))):
                incident[end].append(road)
        shared = [index for index, edges in incident.items() if {edge.get("kind") == "rail" for edge in edges} == {True, False}]
        mapped = {
            "South Rengstorff Avenue": [(-1637, 447)], "Castro Street": [(86, -414)],
            "North Mary Avenue": [(3031, -1752), (3048, -1758)], "North Sunnyvale Avenue": [(4477, -2357), (4471, -2354)],
            "West Charleston Road": [(-3504, 1740)], "West Meadow Drive": [(-3920, 2070)],
        }
        self.assertEqual(len(shared), sum(len(sites) for sites in mapped.values()))
        for name, sites in mapped.items():
            for site in sites:
                with self.subTest(name=name, site=site):
                    here = [index for index in shared if math.dist(self.point(index), site) < 3]
                    self.assertEqual(len(here), 1)
                    edges = incident[here[0]]
                    self.assertEqual(sorted(edge.get("kind") == "rail" for edge in edges), [False, False, True, True])
                    self.assertEqual({edge.get("name") for edge in edges if edge.get("kind") != "rail"}, {name})
                    x, z = self.point(here[0])
                    for rail in (True, False):
                        ends = [self.point(int(edge.get("b")) if int(edge.get("a")) == here[0] else int(edge.get("a")))
                                for edge in edges if (edge.get("kind") == "rail") == rail]
                        # The road and the track each run through the node, and neither stops there.
                        self.assertLess((ends[0][0] - x) * (ends[1][0] - x) + (ends[0][1] - z) * (ends[1][1] - z), 0)
                    for index, node in self.nodes.items():
                        if math.dist(self.point(index), site) < 100:
                            self.assertEqual(float(node.get("elevation", 0)), 0, "ground is raised at %s" % (self.point(index),))

    def test_shoreline_passes_over_central_expressway_and_joins_it_only_by_ramps(self):
        roads = list(self.city.find("roads"))
        incident = defaultdict(list)
        for road in roads:
            for end in (int(road.get("a")), int(road.get("b"))):
                incident[end].append(road)
        spot = (-271, -215)
        shoreline = ("North Shoreline Boulevard", "South Shoreline Boulevard")
        for index, edges in incident.items():
            if math.dist(self.point(index), spot) < 250:
                names = {road.get("name") for road in edges}
                self.assertFalse("Central Expressway" in names and names & set(shoreline),
                                 "Shoreline meets Central Expressway at %s" % (self.point(index),))
        deck = [road for road in roads if road.get("level") == "1" and road.get("name") in shoreline
                and all(math.dist(self.point(int(road.get(end))), spot) < 100 for end in ("a", "b"))]
        self.assertEqual(len(deck), 2)
        deck_nodes = {int(road.get(end)) for road in deck for end in ("a", "b")}
        for index in deck_nodes:
            self.assertNotIn("highway", {road.get("kind") for road in incident[index]})
            self.assertNotIn("ramp", {road.get("kind") for road in incident[index]})
        carriageways = set()
        for upper in deck:
            line = LineString([self.point(int(upper.get("a"))), self.point(int(upper.get("b")))])
            for lower in roads:
                if lower.get("name") != "Central Expressway" or lower.get("kind") != "highway":
                    continue
                under = LineString([self.point(int(lower.get("a"))), self.point(int(lower.get("b")))])
                if line.crosses(under):
                    at = line.intersection(under)
                    self.assertGreaterEqual(self.height_at(upper, at) - self.height_at(lower, at), 6.0)
                    carriageways.add((int(lower.get("a")), int(lower.get("b"))))
        # Each carriageway of the expressway passes under on its own, not merged into one road.
        self.assertGreaterEqual(len(carriageways), 2)
        self.assertEqual(len({node for edge in carriageways for node in edge}), 2 * len(carriageways))
        joints = [index for index, edges in incident.items() if math.dist(self.point(index), spot) < 150
                  and {"ramp", "avenue"} <= {road.get("kind") for road in edges}]
        self.assertTrue(joints)
        for index in joints:
            self.assertEqual(float(self.nodes[index].get("elevation", 0)), 0)
            self.assertNotIn(index, deck_nodes)

    def test_no_road_ends_above_the_ground_and_divided_roads_are_not_doubled(self):
        degree, kinds = Counter(), defaultdict(set)
        for road in self.city.find("roads"):
            for end in (int(road.get("a")), int(road.get("b"))):
                degree[end] += 1
            kinds[road.get("name")].add(road.get("kind"))
        for index, count in degree.items():
            x, z = self.point(index)
            if count == 1 and max(abs(x), abs(z)) < 4700:
                self.assertEqual(float(self.nodes[index].get("elevation", 0)), 0, "dead end hangs at (%.0f, %.0f)" % (x, z))
        for name in CARRIAGEWAY_ROADS:
            self.assertEqual(kinds[name], {"highway"}, name)

    def test_freeway_carriageways_meet_instead_of_stopping_short_of_each_other(self):
        incident = defaultdict(list)
        for road in self.city.find("roads"):
            for end in (int(road.get("a")), int(road.get("b"))):
                incident[end].append(road)
        freeway = sorted(i for i, edges in incident.items()
                         if any(r.get("kind") in ("highway", "ramp") for r in edges))
        for index in freeway:
            x, z = self.point(index)
            if len(incident[index]) == 1:
                self.assertEqual(self.nodes[index]["outside"], "1",
                                 "freeway dead end that is not a map-edge connection at (%.0f, %.0f)" % (x, z))
        joined = {frozenset((int(r.get("a")), int(r.get("b")))) for r in self.city.find("roads")}
        points = [Point(self.point(i)) for i in freeway]
        for i, j in zip(*STRtree(points).query(points, predicate="dwithin", distance=3.0)):
            if i < j:
                self.assertIn(frozenset((freeway[i], freeway[j])), joined,
                              "freeway ends %.1f m apart at %s" % (points[i].distance(points[j]), points[i].wkt))

    def test_every_road_can_be_entered_from_the_map_edge_and_left_again_in_its_direction_of_travel(self):
        outside = {i for i, n in self.nodes.items() if n["outside"] == "1"}
        roads = [r for r in self.ground if r.get("kind") != "rail"]
        forward, backward = defaultdict(set), defaultdict(set)
        for road in roads:
            a, b = (-1 if int(road.get(end)) in outside else int(road.get(end)) for end in ("a", "b"))
            forward[a].add(b)
            backward[b].add(a)
            if road.get("kind") not in ONE_WAY:
                forward[b].add(a)
                backward[a].add(b)

        def reach(graph):
            seen, pending = {-1}, [-1]
            while pending:
                for other in graph[pending.pop()]:
                    if other not in seen:
                        seen.add(other)
                        pending.append(other)
            return seen

        served = reach(forward) & reach(backward)
        stranded = [
            "%s %s at (%.0f, %.0f)" % (road.get("kind"), road.get("name") or road.get("osm"), *self.point(int(road.get("a"))))
            for road in roads if any(int(road.get(end)) not in served | outside for end in ("a", "b"))
        ]
        self.assertEqual(stranded, [])

    def test_dead_ends_that_head_at_a_road_close_by_join_it(self):
        roads = list(self.ground)
        lines = [LineString([self.point(int(r.get("a"))), self.point(int(r.get("b")))]) for r in roads]
        tree, incident = STRtree(lines), defaultdict(list)
        for index, road in enumerate(roads):
            for end in (int(road.get("a")), int(road.get("b"))):
                incident[end].append(index)

        def level(road):
            return 0 if road.get("level") in (None, "", "None") else int(road.get("level"))

        for node, edges in incident.items():
            x, z = self.point(node)
            own = roads[edges[0]]
            if len(edges) != 1 or max(abs(x), abs(z)) >= 4700 or own.get("kind") in ("rail", "highway", "ramp"):
                continue
            back = int(own.get("b")) if int(own.get("a")) == node else int(own.get("a"))
            heading = math.atan2(z - self.point(back)[1], x - self.point(back)[0])
            point = Point(x, z)
            for index in tree.query(point.buffer(12.0)):
                other = roads[int(index)]
                if node in (int(other.get("a")), int(other.get("b"))) or level(other) != level(own) \
                        or other.get("kind") in ("rail", "highway", "ramp"):
                    continue
                foot = lines[int(index)].interpolate(lines[int(index)].project(point))
                gap = point.distance(foot)
                if 0.01 < gap <= 12.0:
                    ahead = ((foot.x - x) * math.cos(heading) + (foot.y - z) * math.sin(heading)) / gap
                    self.assertLess(ahead, math.cos(math.radians(35)),
                                    "%s ends %.1f m short of %s at (%.0f, %.0f)" % (
                                        own.get("name"), gap, other.get("name"), x, z))

    def test_treatment_outlets_reach_water_after_foundation_grading(self):
        heights = np.fromfile(ROOT / "data/terrain.raw", dtype="<u2").reshape(1081, 1081) / 64
        catalog = {b.get("name"): b for b in ET.parse(ROOT / "data/native-catalog.xml").getroot().find("buildings")}
        for building in self.city.findall("./buildings/b[@kind='sewage']"):
            asset = catalog[building.get("prefab")]
            angle = float(building.get("angle"))
            x = float(building.get("x")) + math.cos(angle) * float(asset.get("waterOffsetX")) + math.sin(angle) * float(asset.get("waterOffsetZ"))
            z = float(building.get("z")) + math.sin(angle) * float(asset.get("waterOffsetX")) - math.cos(angle) * float(asset.get("waterOffsetZ"))
            wx, wz = float(building.get("receivingWaterX")), float(building.get("receivingWaterZ"))
            ix, iz = round((wx + 8640) / 16), round((wz + 8640) / 16)
            self.assertLess(heights[iz, ix], 40, building.get("name"))
            self.assertLessEqual(math.hypot(wx - x, wz - z),
                                 float(asset.get("m_maxWaterDistance")), building.get("name"))

    def test_treatment_foundation_preserves_receiving_water_with_xml_values(self):
        terrain = np.full((1081, 1081), 44.0)
        terrain[537, 540] = 32
        building = {
            "x": 0.0, "z": 0.0, "angle": "0", "width": 8, "depth": 9,
            "kind": "sewage", "receivingWaterX": "0", "receivingWaterZ": "-48",
        }
        with tempfile.TemporaryDirectory() as directory, patch("prepare_geography.DATA", Path(directory)):
            prepare_foundations(terrain, {}, [], [building])
        self.assertEqual(terrain[537, 540], 32)
        self.assertEqual(terrain[540, 540], 44)


class AirportTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.city = ET.parse(ROOT / "data/city.xml").getroot()
        cls.nodes = {int(n.attrib["id"]): n.attrib for n in cls.city.find("nodes")}
        cls.roads = list(cls.city.find("roads"))
        cls.airport = cls.city.find("./buildings/b[@kind='airport']")
        cls.center = (float(cls.airport.get("x")), float(cls.airport.get("z")))
        cls.angle = float(cls.airport.get("angle"))
        cls.strip = strip_of(cls.airport.attrib)

    def point(self, index):
        return float(self.nodes[index]["x"]), float(self.nodes[index]["z"])

    def test_the_airport_is_the_native_lot_beside_the_runway_and_its_strip_is_level_unzoned_and_empty(self):
        catalog = {b.get("name"): b for b in ET.parse(ROOT / "data/native-catalog.xml").getroot().find("buildings")}
        self.assertEqual(len(self.city.findall("./buildings/b[@kind='airport']")), 1)
        self.assertEqual((self.airport.get("prefab"), self.airport.get("ai")), ("Airport", "TransportStationAI"))
        self.assertEqual((self.airport.get("width"), self.airport.get("depth")),
                         (catalog["Airport"].get("width"), catalog["Airport"].get("depth")))
        self.assertEqual(self.airport.get("road"), "Airfield Access Road")
        for road in self.ground_roads():
            line = LineString([self.point(int(road.get("a"))), self.point(int(road.get("b")))])
            self.assertFalse(line.intersects(self.strip.buffer(6)), road.get("name"))
        for building in self.city.find("buildings"):
            if building is not self.airport:
                self.assertFalse(self.strip.buffer(12).contains(Point(float(building.get("x")), float(building.get("z")))),
                                 building.get("name"))
        for tree in self.city.find("trees"):
            self.assertFalse(self.strip.buffer(12).contains(Point(float(tree.get("x")), float(tree.get("z")))))
        heights = np.fromfile(ROOT / "data/terrain.raw", dtype="<u2").reshape(1081, 1081) / 64
        xs, zs = np.meshgrid(np.arange(1081) * 16 - 8640, np.arange(1081) * 16 - 8640)
        level = contains_xy(self.strip.buffer(16), xs, zs)
        self.assertGreater(level.sum(), 400)
        self.assertEqual(set(np.unique(heights[level])), {44.0})
        xs, zs = np.meshgrid(-4796 + np.arange(1200) * 8, -4796 + np.arange(1200) * 8)
        hole = contains_xy(unzoned(self.strip), xs, zs)
        for raster in ("zoning", "zone-target"):
            cells = np.fromfile(ROOT / f"data/{raster}.raw", dtype=np.uint8).reshape(1200, 1200)
            self.assertFalse(cells[hole].any(), raster)

    def ground_roads(self):
        return [road for road in self.roads if road.get("kind") != "airpath"]

    def test_an_access_road_joins_the_street_network_and_ends_one_road_width_from_the_lot(self):
        access = [road for road in self.roads if road.get("osm") == "synthetic-airport-access"]
        self.assertEqual(len(access), 1)
        end = np.array(self.point(int(access[0].get("b")))) - self.center
        side, ahead = axes(self.angle)
        self.assertEqual(access[0].get("name"), "Airfield Access Road")
        self.assertAlmostEqual(float(end @ side), 0, delta=0.1)
        self.assertAlmostEqual(float(end @ ahead), LOT_FRONT - ROAD_WIDTHS["street"], delta=0.1)
        roads = [{**road.attrib, "a": int(road.get("a")), "b": int(road.get("b"))} for road in self.ground_roads()]
        self.assertEqual(len(components(self.nodes, roads)), 1)

    def test_one_straight_flight_path_runs_from_beyond_the_runway_end_to_the_airplane_connection_at_the_map_edge(self):
        path = [road for road in self.roads if road.get("kind") == "airpath"]
        following = {int(road.get("a")): int(road.get("b")) for road in path}
        self.assertEqual(len(following), len(path))
        first = set(following) - set(following.values())
        self.assertEqual(len(first), 1)
        chain = [first.pop()]
        while chain[-1] in following:
            chain.append(following[chain[-1]])
        self.assertEqual(len(chain), len(path) + 1)
        self.assertEqual([self.nodes[index]["outside"] for index in chain], ["0"] * (len(chain) - 1) + ["1"])
        self.assertEqual(max(abs(value) for value in self.point(chain[-1])), 8640)
        self.assertEqual([road.get("osm") for road in path],
                         ["synthetic-airport-path"] * (len(path) - 1) + ["synthetic-airport-connection"])
        points = [np.array(self.point(index)) for index in chain]
        runway_end = to_plan(self.center, self.angle, RUNWAY_END, RUNWAY_SETBACK)
        self.assertAlmostEqual(float(np.linalg.norm(points[0] - runway_end)), APPROACH_GAP, delta=0.1)
        for a, b in zip(points, points[1:]):
            self.assertGreater(float((b - a) @ axes(self.angle)[0] / np.linalg.norm(b - a)), 0.99999)
        # The game puts the connection's stop at the middle of the last segment and only finds a segment with an
        # end node within 96 m of the stop along each axis.
        self.assertLess(float(np.abs(points[-1] - points[-2]).max()) / 2, 96)
        roads = {int(road.get(end)) for road in self.ground_roads() for end in ("a", "b")}
        self.assertFalse(roads & set(chain))


class AirportPlanTests(unittest.TestCase):
    """A 3 km north-south runway: the lot lies east of it, facing a street 40-50 m beyond the lot."""
    ways = {"4338473": ([1, 2], {})}
    nodes = {1: (0.0, 0.0), 2: (0.0, 3000.0)}

    @staticmethod
    def street(a, b, kind="street"):
        return {"kind": kind, "name": "Beside", "osm": "1", "level": "0", "a": a, "b": b, "frontage": 1}

    def test_an_access_node_is_never_chosen_across_another_road(self):
        road_nodes = {10: [200.0, 1425.0, 0], 11: [200.0, 1500.0, 0], 12: [172.0, 1330.0, 0], 13: [172.0, 1200.0, 0],
                      14: [180.0, 900.0, 0], 15: [180.0, 1900.0, 0]}
        roads = [self.street(10, 11), self.street(12, 13), self.street(14, 15, "rail")]
        lines = [LineString([road_nodes[r["a"]][:2], road_nodes[r["b"]][:2]]) for r in roads]
        end = (164.0, 1420.0)
        # Node 10 is the nearest but the railway lies between it and the road's end.
        self.assertEqual(access_node(road_nodes, roads, lines, STRtree(lines), end), 12)

    def test_the_access_road_and_flight_path_are_added_to_the_network(self):
        road_nodes = {10: [200.0, 1450.0, 0], 11: [200.0, 2000.0, 0]}
        roads, connectors = [self.street(10, 11)], []
        airport = plan_airport(self.nodes, self.ways, road_nodes, roads, connectors, box(-4000, -9000, 4000, 4000))
        self.assertEqual((airport["x"], airport["z"]), (124.0, 1420.0))
        access, *path = roads[1:]
        self.assertEqual((access["a"], road_nodes[access["b"]][:2]), (10, [164.0, 1420.0]))
        self.assertTrue(all(road["kind"] == "airpath" for road in path))
        self.assertEqual(path[-1]["osm"], "synthetic-airport-connection")
        self.assertEqual(connectors, [path[-1]["b"]])
        self.assertEqual(road_nodes[connectors[0]][:2], [0.0, -8640.0])
        self.assertEqual(road_nodes[path[0]["a"]][:2], [0.0, 1140.0])

    def test_no_airport_is_planned_where_a_road_crosses_its_strip(self):
        road_nodes = {10: [200.0, 1450.0, 0], 11: [200.0, 2000.0, 0], 12: [-100.0, 1300.0, 0], 13: [100.0, 1300.0, 0]}
        roads = [self.street(10, 11), self.street(12, 13)]
        with self.assertRaisesRegex(ValueError, "Roads cross the airfield strip: Beside"):
            plan_airport(self.nodes, self.ways, road_nodes, roads, [], box(-4000, -9000, 4000, 4000))


class MetroTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.city = ET.parse(ROOT / "data/city.xml").getroot()
        cls.nodes = {int(n.attrib["id"]): n.attrib for n in cls.city.find("nodes")}
        cls.entrances = [b for b in cls.city.find("buildings") if b.get("kind") == "metro_station"]
        cls.metro = cls.city.find("metro")

    @staticmethod
    def axes(entrance):
        """The lot's centre, its across axis (the station track's) and its backward axis, away from the street."""
        angle = float(entrance.get("angle"))
        return (np.array([float(entrance.get("x")), float(entrance.get("z"))]),
                np.array([math.cos(angle), math.sin(angle)]), np.array([math.sin(angle), -math.cos(angle)]))

    def test_each_vta_station_is_a_native_metro_entrance_on_connected_road_frontage_beside_the_real_station(self):
        catalog = {b.get("name"): b for b in ET.parse(ROOT / "data/native-catalog.xml").getroot().find("buildings")}
        self.assertEqual([b.get("name") for b in self.entrances], [entrance_name({"name": name}) for _, name in STATIONS])
        self.assertEqual([b.get("osm") for b in self.entrances], [osm for osm, _ in STATIONS])
        others = [b for b in self.city.find("buildings") if b.get("kind") != "metro_station"]
        footprints = [lot(b) for b in others]
        index = STRtree(footprints)
        for entrance in self.entrances:
            name = entrance.get("name")
            self.assertEqual((entrance.get("prefab"), entrance.get("ai")), ("Metro Entrance", "TransportStationAI"))
            self.assertEqual((entrance.get("width"), entrance.get("depth")),
                             (catalog["Metro Entrance"].get("width"), catalog["Metro Entrance"].get("depth")))
            self.assertLess(frontage_gap(self.city, self.nodes, entrance), 0.1, name)
            centre, _, backward = self.axes(entrance)
            source = np.array([float(entrance.get("sourceX")), float(entrance.get("sourceZ"))])
            # The lot's own tunnel track, not the lot, has to lie near the real station.
            self.assertLess(float(np.linalg.norm(centre + BEHIND * backward - source)), SEARCH + BEHIND, name)
            footprint = lot(entrance)
            self.assertFalse([others[i].get("name") for i in index.query(footprint)
                              if footprint.intersection(footprints[i]).area > 0.01], name)

    def test_the_orange_line_is_one_metro_line_through_the_six_stations_from_west_to_east(self):
        lines = self.city.findall("./transit/line[@type='Metro']")
        self.assertEqual([line.get("name") for line in lines], [LINE_NAME])
        self.assertEqual([s.get("name") for s in lines[0].findall("station")], [b.get("name") for b in self.entrances])
        west_to_east = [float(b.get("sourceX")) for b in self.entrances]
        self.assertEqual(west_to_east, sorted(west_to_east))

    def test_the_tunnel_is_one_underground_chain_that_meets_each_station_track_end_and_stays_inside_the_map(self):
        metro = self.metro
        self.assertEqual(float(metro.get("depth")), DEPTH)
        sides = {s.get("building"): int(s.get("side")) for s in metro.findall("s")}
        self.assertEqual(list(sides), [b.get("name") for b in self.entrances])
        points = {n.get("id"): np.array([float(n.get("x")), float(n.get("z"))]) for n in metro.findall("n")}
        self.assertEqual(len(points), len(metro.findall("n")))
        self.assertFalse({int(i) for i in points} & set(self.nodes))
        self.assertLess(max(abs(value) for point in points.values() for value in point), 4800)
        edges = [{"a": e.get("a"), "b": e.get("b"), "kind": "tunnel"} for e in metro.findall("e")]
        neighbours = defaultdict(list)
        for edge in edges:
            neighbours[edge["a"]].append(edge["b"])
            neighbours[edge["b"]].append(edge["a"])
        self.assertLessEqual(max(len(other) for other in neighbours.values()), 2)
        bends = []
        for node, (before, after) in ((n, o) for n, o in neighbours.items() if len(o) == 2):
            u, v = points[node] - points[before], points[after] - points[node]
            bends.append(math.degrees(math.acos(np.clip(u @ v / (np.linalg.norm(u) * np.linalg.norm(v)), -1, 1))))
        self.assertLess(max(bends), 45)

        links = metro.findall("l")
        last = len(self.entrances) - 1
        self.assertEqual(Counter((link.get("building"), link.get("end")) for link in links), Counter(
            [(b.get("name"), "front") for i, b in enumerate(self.entrances) if i < last]
            + [(b.get("name"), "back") for i, b in enumerate(self.entrances) if i > 0]))
        stations = {b.get("name"): b for b in self.entrances}
        for link in links:
            centre, across, backward = self.axes(stations[link.get("building")])
            along = sides[link.get("building")] * across
            sign = 1 if link.get("end") == "front" else -1
            end = centre + sign * HALF * along + BEHIND * backward
            self.assertLess(float(np.linalg.norm(end - [float(link.get("x")), float(link.get("z"))])), 0.02)
            self.assertLess(float(np.linalg.norm(points[link.get("node")] - (end + sign * STUB * along))), 0.02)
            self.assertLess(float(np.linalg.norm([float(link.get("dx")), float(link.get("dz"))] - along)), 1e-4)
        joined = edges + [{"a": link.get("building"), "b": link.get("node"), "kind": "tunnel"} for link in links]
        self.assertEqual(len(components(None, joined)), 1)


class MetroPlanTests(unittest.TestCase):
    """Two main tracks 10 m apart from x=0 to x=7000, a siding and a crossover beside them, and the six stations."""
    nodes = {"a1": (0.0, 0.0), "a2": (3500.0, 0.0), "a3": (7000.0, 0.0),
             "b1": (0.0, 10.0), "b2": (3500.0, 10.0), "b3": (7000.0, 10.0), "s1": (1000.0, 20.0), "s2": (1500.0, 20.0)}
    ways = {"1": (["a1", "a2", "a3"], {"railway": "light_rail"}),
            "2": (["b1", "b2", "b3"], {"railway": "light_rail"}),
            "3": (["s1", "s2"], {"railway": "light_rail", "service": "siding"}),
            "4": (["a2", "b2"], {"railway": "light_rail", "service": "crossover"}),
            "5": (["a1", "b1"], {"railway": "rail"})}

    def world(self):
        nodes, point_tags = dict(self.nodes), {}
        for index, (osm, name) in enumerate(STATIONS):
            nodes[osm] = (700.0 + 1100.0 * index, 5.0)
            point_tags[osm] = {"name": name}
        return nodes, point_tags

    def entrances(self):
        """Lots south of the line; the odd ones face the other way, so their across axis runs against the line."""
        return [{"name": entrance_name({"name": name}), "osm": osm, "road": "Street", "x": 700.0 + 1100.0 * index,
                 "z": -40.0, "angle": 0.0 if index % 2 == 0 else math.pi} for index, (osm, name) in enumerate(STATIONS)]

    def test_only_the_two_main_tracks_count_and_a_branching_line_is_refused(self):
        first, second = tracks(self.nodes, self.ways)
        self.assertEqual(list(first.coords), [(0, 0), (3500, 0), (7000, 0)])
        self.assertEqual(list(second.coords), [(0, 10), (3500, 10), (7000, 10)])
        with self.assertRaisesRegex(ValueError, "branches"):
            tracks(self.nodes, {**self.ways, "6": (["a2", "s1"], {"railway": "light_rail"})})

    def test_the_alignment_runs_between_the_tracks_and_the_stations_must_be_named_and_spaced_along_it(self):
        nodes, point_tags = self.world()
        alignment = plan_alignment(nodes, self.ways, point_tags)
        self.assertAlmostEqual(alignment["line"].length, 7000, delta=0.01)
        self.assertEqual({round(z, 6) for _, z in alignment["line"].coords}, {5.0})
        self.assertEqual([s["osm"] for s in alignment["stations"]], [osm for osm, _ in STATIONS])
        self.assertAlmostEqual(alignment["stations"][2]["along"], 2900, delta=0.01)
        for station in alignment["stations"]:
            self.assertAlmostEqual(float(station["direction"] @ [1, 0]), 1, places=9)
        with self.assertRaisesRegex(ValueError, "is not the VTA station Whisman"):
            plan_alignment(nodes, self.ways, {**point_tags, STATIONS[1][0]: {"name": "Elsewhere"}})
        crowded = {**nodes, STATIONS[1][0]: (nodes[STATIONS[0][0]][0] + 300.0, 5.0)}
        with self.assertRaisesRegex(ValueError, "not west to east"):
            plan_alignment(crowded, self.ways, point_tags)

    def test_a_leg_merges_onto_the_alignment_and_off_it_in_short_smooth_chords(self):
        line = LineString([(0, 0), (2000, 0)])
        ahead = np.array([1.0, 0.0])
        start, end = np.array([100.0, 40.0]), np.array([1900.0, 40.0])
        points = leg(line, start, ahead, end, ahead)
        self.assertEqual((list(points[0]), list(points[-1])), (list(start), list(end)))
        chords = [b - a for a, b in zip(points, points[1:])]
        self.assertLessEqual(max(float(np.linalg.norm(chord)) for chord in chords), MAX_CHORD)
        self.assertTrue(all(chord[0] > 0 for chord in chords))
        self.assertGreater(sum(abs(point[1]) < 1e-9 for point in points), 10)
        bends = [math.degrees(math.acos(np.clip(u @ v / (np.linalg.norm(u) * np.linalg.norm(v)), -1, 1)))
                 for u, v in zip(chords, chords[1:])]
        self.assertLess(max(bends), 15)
        # The merges leave and arrive along the given direction, so the first and last chords head almost straight on.
        for chord in (chords[0], chords[-1]):
            self.assertLess(abs(float(chord[1])) / float(np.linalg.norm(chord)), 0.2)
        with self.assertRaisesRegex(ValueError, "too close"):
            leg(line, start, ahead, np.array([300.0, 40.0]), ahead)

    def test_the_tunnel_ties_each_station_track_to_the_next_and_the_plan_element_has_what_the_importer_reads(self):
        nodes, point_tags = self.world()
        alignment = plan_alignment(nodes, self.ways, point_tags)
        entrances = self.entrances()
        tunnel = build_tunnel(alignment, entrances, 1000)
        self.assertEqual([item["side"] for item in tunnel["stations"]], [1, -1, 1, -1, 1, -1])
        self.assertEqual([item["id"] for item in tunnel["nodes"]], list(range(1000, 1000 + len(tunnel["nodes"]))))
        self.assertEqual(len(tunnel["links"]), 2 * len(STATIONS) - 2)
        first = tunnel["links"][0]
        # West station: lot centre (700, -40) facing along the line; its track runs 72 m either side of it, 12 m behind.
        self.assertEqual((first["building"], first["end"]), (entrances[0]["name"], "front"))
        self.assertEqual((first["x"], first["z"]), (772.0, -52.0))
        self.assertEqual([item for item in tunnel["nodes"] if item["id"] == first["node"]][0]["x"], 796.0)
        self.assertEqual(sum(1 for item in tunnel["links"] if item["end"] == "back"), len(STATIONS) - 1)
        starts = {a for a, _ in tunnel["edges"]} - {b for _, b in tunnel["edges"]}
        self.assertEqual(len(starts), len(STATIONS) - 1)
        with self.assertRaisesRegex(ValueError, "needs its entrance"):
            build_tunnel(alignment, entrances[:-1], 1000)

        parent = ET.Element("city")
        write_metro(parent, tunnel)
        element = parent.find("metro")
        self.assertEqual(element.attrib, {"name": LINE_NAME, "depth": str(DEPTH)})
        self.assertEqual([s.attrib for s in element.findall("s")],
                         [{"building": e["name"], "side": str(i)} for e, i in zip(entrances, [1, -1, 1, -1, 1, -1])])
        self.assertEqual({tuple(sorted(n.attrib)) for n in element.findall("n")}, {("dx", "dz", "id", "x", "z")})
        self.assertEqual({tuple(sorted(e.attrib)) for e in element.findall("e")}, {("a", "b")})
        self.assertEqual({tuple(sorted(link.attrib)) for link in element.findall("l")},
                         {("building", "dx", "dz", "end", "node", "x", "z")})
        self.assertEqual(read_segments(element), segments(tunnel))


class RoadRepairTests(unittest.TestCase):
    @staticmethod
    def graph(points, edges):
        nodes = {i: [float(x), float(z), 0.0] for i, (x, z) in points.items()}
        return nodes, [{"a": a, "b": b, "kind": kind, "level": None} for a, b, kind in edges]

    def test_a_street_reaches_the_road_it_points_at_but_never_across_to_a_ramp(self):
        points = {1: (0, 0), 2: (200, 0), 3: (100, 10), 4: (100, 60), 5: (100, 120)}
        for target, source, expected in (("avenue", "street", 1), ("ramp", "street", 0), ("ramp", "ramp", 1)):
            nodes, roads = self.graph(points, [(1, 2, target), (3, 4, source), (4, 5, source)])
            with self.subTest(target=target, source=source):
                self.assertEqual([request[:2] for request in dead_end_requests(nodes, roads)],
                                 [("reach", 3)] * expected)
        # Touching a road is a junction whatever the road is.
        nodes, roads = self.graph({**points, 3: (100, 2)}, [(1, 2, "ramp"), (3, 4, "street"), (4, 5, "street")])
        self.assertEqual(dead_end_requests(nodes, roads), [("attach", 3, 0)])

    def test_reaching_a_road_moves_the_dead_end_onto_it_and_remembers_where_it_stood(self):
        nodes, roads = self.graph({1: (0, 0), 2: (200, 0), 3: (100, 10), 4: (100, 60), 5: (100, 120)},
                                  [(1, 2, "avenue"), (3, 4, "street"), (4, 5, "street")])
        moved = {}
        joined, applied = join_edges(nodes, roads, dead_end_requests(nodes, roads), moved)
        self.assertEqual((applied, moved, nodes[3][:2]), (1, {3: (100.0, 10.0)}, [100.0, 0.0]))
        self.assertEqual(len([road for road in joined if 3 in (road["a"], road["b"])]), 3)
        # With the avenue gone, the street is a dead end again and goes home.
        restore_dead_ends(nodes, [road for road in joined if road["kind"] == "street"], moved)
        self.assertEqual(nodes[3][:2], [100.0, 10.0])

    def test_ramps_that_end_in_the_open_are_dropped_back_to_their_junction(self):
        nodes, roads = self.graph({1: (0, 0), 2: (300, 0), 3: (100, 20), 4: (150, 60), 5: (4800, 0)},
                                  [(1, 2, "highway"), (1, 3, "ramp"), (3, 4, "ramp"), (2, 5, "ramp")])
        kept, dropped = drop_loose_ramps(nodes, roads)
        self.assertEqual(sorted((road["a"], road["b"]) for road in kept), [(1, 2), (2, 5)])
        self.assertEqual(sorted((road["a"], road["b"]) for road in dropped), [(1, 3), (3, 4)])

    def test_ramps_that_can_only_be_entered_or_only_be_left_are_dropped_but_ramps_onto_streets_stay(self):
        points = {0: (-300, 0), 1: (0, 0), 2: (300, 0), 3: (100, 20), 4: (150, 60), 5: (200, 20), 6: (100, 90),
                  7: (600, 0)}
        through = [(0, 1, "highway"), (1, 2, "highway"), (2, 7, "highway")]
        for reverse in (False, True):
            ramps = [(1, 3), (3, 4), (2, 5), (5, 4)]
            nodes, roads = self.graph(points, through + [(b, a, "ramp") if reverse else (a, b, "ramp") for a, b in ramps])
            with self.subTest(reverse=reverse):
                # Two ramps meet where nothing leaves (or nothing arrives): neither ever reaches a road.
                kept, dropped = drop_loose_ramps(nodes, roads)
                self.assertEqual({road["kind"] for road in kept}, {"highway"})
                self.assertEqual(len(dropped), 4)
        nodes, roads = self.graph(points, through + [(1, 3, "ramp"), (3, 6, "street"), (2, 4, "ramp")])
        kept, dropped = drop_loose_ramps(nodes, roads)
        self.assertEqual(sorted((road["a"], road["b"]) for road in kept),
                         [(0, 1), (1, 2), (1, 3), (2, 7), (3, 6)])
        self.assertEqual([(road["a"], road["b"]) for road in dropped], [(2, 4)])

    def test_a_span_that_stops_just_past_the_road_it_crosses_is_dropped_not_left_hanging(self):
        points = {1: (0, 0), 2: (300, 0), 3: (150, 100), 4: (150, -8), 5: (150, 200), 6: (150, -100)}
        for onward in (False, True):
            nodes, roads = self.graph(points, [(1, 2, "highway"), (5, 3, "street"), (3, 4, "street")]
                                      + [(4, 6, "street")] * onward)
            roads = [{**road, "name": "", "osm": index} for index, road in enumerate(roads)]
            with self.subTest(onward=onward):
                kept, _, dropped = lift_decks(nodes, roads, {})
                self.assertEqual((len(kept), len(dropped)), (4, 0) if onward else (2, 1))
                self.assertEqual(max(position[2] for position in nodes.values()) > 6, onward)

    @staticmethod
    def named(roads):
        return [{**road, "name": "", "osm": index} for index, road in enumerate(roads)]

    def test_a_road_meets_the_track_at_grade_only_where_a_level_crossing_is_mapped(self):
        points = {1: (0, 0), 2: (200, 0), 3: (100, -50), 4: (100, 50)}
        near, far = [(110, 5)], [(100, 45)]
        for marks, kind, level, expected in (
                (near, "street", None, True), (near, "street", 0, True), (far, "street", None, False),
                ([], "street", None, False), (near, "highway", None, False), (near, "ramp", None, False),
                (near, "street", 1, False)):
            nodes, roads = self.graph(points, [(1, 2, "rail"), (3, 4, kind)])
            roads = self.named(roads)
            roads[1]["level"] = level
            with self.subTest(marks=marks, kind=kind, level=level):
                joined, made, left = level_crossings(nodes, roads, marks, {})
                degree = Counter(end for road in joined for end in (road["a"], road["b"]))
                self.assertEqual((made, left, len(joined), max(degree.values())), (1, [], 4, 4) if expected else (0, [], 2, 1))
                if expected:
                    self.assertEqual(nodes[5], [100.0, 0.0, 0.0])
                    self.assertEqual(sorted(road["kind"] for road in joined), sorted(["rail", "rail", kind, kind]))

    def test_a_track_node_beside_the_crossing_slides_onto_it_but_a_station_track_stays_a_deck(self):
        points = {1: (0, 0), 2: (104, 0), 5: (200, 0), 3: (100, -50), 4: (100, 50)}
        edges = [(1, 2, "rail"), (2, 5, "rail"), (3, 4, "street")]
        nodes, roads = self.graph(points, edges)
        joined, made, left = level_crossings(nodes, self.named(roads), [(100, 0)], {})
        degree = Counter(end for road in joined for end in (road["a"], road["b"]))
        self.assertEqual((made, left, len(nodes), nodes[2][:2], degree[2]), (1, [], 5, [100.0, 0.0], 4))
        # The track either side of the crossing keeps its own nodes.
        nodes, roads = self.graph(points, edges)
        roads = self.named(roads)
        roads[0]["station"] = "Mountain View"
        joined, made, left = level_crossings(nodes, roads, [(100, 0)], {})
        self.assertEqual((made, left, joined, nodes[2][:2]), (0, [[100, 0]], roads, [104.0, 0.0]))

    def test_a_street_bridge_over_a_freeway_becomes_one_straight_deck_of_the_official_centerline(self):
        osm = {1: (-200, 0), 2: (200, 0), 3: (-8, -60), 4: (-8, 60), 5: (8, 60), 6: (8, -60),
               7: (-200, 300), 8: (200, 300), 9: (-8, 240), 10: (-8, 360)}
        ways = {
            20: ([1, 2], {"highway": "motorway"}),
            21: ([3, 4], {"highway": "primary", "bridge": "yes", "name": "S Foo Rd"}),
            22: ([5, 6], {"highway": "primary", "bridge": "yes", "name": "S Foo Rd"}),
            23: ([7, 8], {"highway": "residential"}),
            24: ([9, 10], {"highway": "residential", "bridge": "yes", "name": "Bar St"}),
        }
        spans = bridge_spans(osm, ways)
        # Only the street that passes over a freeway-class road is a span; a bridge over a street is not.
        self.assertEqual(list(spans), ["Foo Road"])
        self.assertEqual(len(spans["Foo Road"]), 1)
        street = {"line": LineString([(0, -150), (0, 150)]), "name": "Foo Road", "osm": "city-street-1",
                  "kind": "avenue", "level": None}
        kept, applied = span_decks([street], spans)
        self.assertEqual(applied, [{"street": "Foo Road", "length_m": 120}])
        decks = [record for record in kept if record["level"] == 1]
        self.assertEqual([{tuple(round(value) for value in point) for point in record["line"].coords} for record in decks],
                         [{(0, -60), (0, 60)}])
        self.assertEqual(sorted(round(record["line"].length) for record in kept if record["level"] is None), [90, 90])
        # One that bends within the span, a one-way road, and another street's centerline stay as drawn.
        bent = {**street, "line": LineString([(0, -150), (0, -20), (9, 0), (0, 20), (0, 150)])}
        for record in (bent, {**street, "kind": "oneway"}, {**street, "name": "Bar Road"}):
            with self.subTest(record=record["name"], kind=record["kind"], vertices=len(record["line"].coords)):
                self.assertEqual(span_decks([record], spans), ([record], []))
        # North and South Foo Road are one street, and the deck takes the highest rank of the pieces it replaces.
        halves = [{**street, "name": "North Foo Road", "kind": "collector", "line": LineString([(0, 150), (0, 0)])},
                  {**street, "name": "South Foo Road", "kind": "street", "line": LineString([(0, 0), (0, -150)])}]
        kept, applied = span_decks(halves, spans)
        self.assertEqual((len(kept), applied), (3, [{"street": "Foo Road", "length_m": 120}]))
        self.assertEqual([record["kind"] for record in kept if record["level"] == 1], ["collector"])

    @staticmethod
    def loops(osm, ways, surface):
        """The official surface after named_loops, by OSM id, inside a 400 m square."""
        records = [{"line": LineString(points), "kind": kind, "name": name, "osm": osm_id}
                   for points, kind, name, osm_id in surface]
        return {record["osm"]: record for record in named_loops(osm, ways, box(-200, -200, 200, 200), records)}

    def test_a_wide_named_loop_becomes_its_ring_with_the_way_that_reaches_it_and_loses_the_flattened_chord(self):
        # A 24 m circle of 16 nodes, its southern node starting the way that reaches the cross street.
        osm = {100 + i: (24 * math.cos(math.radians(270 + 22.5 * i)), 24 * math.sin(math.radians(270 + 22.5 * i)))
               for i in range(16)}
        ring_refs = list(osm) + [100]
        osm[200] = (0, -60)
        # OSM abbreviates the circle's name where the official centerlines spell it out; they still join.
        ways = {1: (ring_refs, {"highway": "residential", "name": "Foo Cir"}),
                2: ([100, 200], {"highway": "residential", "name": "Foo Circle"})}
        result = self.loops(osm, ways, [([(-80, -60), (80, -60)], "street", "Bar Street", "city-street-1"),
                                        ([(0, -60), (0, 24)], "street", "Foo Circle", "city-street-2")])
        self.assertEqual(set(result), {"city-street-1", 1, 2})
        ring, approach, cross = result[1]["line"], result[2]["line"], result["city-street-1"]["line"]
        self.assertEqual((ring.is_ring, result[1]["name"], result[1]["kind"]), (True, "Foo Circle", "street"))
        self.assertLess(approach.distance(ring), 1)
        self.assertLess(approach.distance(cross), 1)

    def test_a_loop_too_thin_to_build_around_becomes_one_dead_end_street_that_meets_the_road_beside_it(self):
        osm = {1: (-35, -6), 2: (0, -6), 3: (35, -6), 4: (35, 6), 5: (0, 6), 6: (-35, 6)}
        ways = {7: ([1, 2, 3, 4, 5, 6, 1], {"highway": "service", "name": "Baz Lane"})}
        result = self.loops(osm, ways, [([(45, -80), (45, 80)], "street", "Bar Street", "city-street-1"),
                                        ([(-35, 0), (35, 0)], "service", "Baz Lane", "city-street-2")])
        self.assertEqual(set(result), {"city-street-1", 7})
        self.assertFalse(result[7]["line"].is_ring)
        self.assertLess(result[7]["line"].distance(result["city-street-1"]["line"]), 1)


class PlanningTests(unittest.TestCase):
    def test_zoning_overrides_incompatible_osm_building_uses(self):
        cases = [
            ("office", "R1", "residential"), ("residential", "R3", "residential_high"),
            ("industry", "CO", "office"), ("residential", "PF", None),
            ("residential", "F", None), ("office", "MM", "industry"),
        ]
        for current, district, expected in cases:
            with self.subTest(current=current, district=district):
                self.assertEqual(permitted_kind(current, {"ZONECLASS": district}, {}), expected)

    def test_precise_plan_subareas_take_precedence_over_mixed_use_context(self):
        general = {"LANDUSECODE": "MU-1"}
        self.assertEqual(permitted_kind("office", {"ZONECLASS": "P", "PRECPL_SUB": "Residential-only Area"}, general),
                         "residential_high")
        self.assertEqual(permitted_kind("residential", {"ZONECLASS": "P", "PRECPL_SUB": "Employment Character Area"}, general),
                         "office")
        self.assertEqual(permitted_kind("commercial", {"ZONECLASS": "P"}, general), "commercial")
        self.assertEqual(permitted_kind("industry", {"ZONECLASS": "P"}, general), "office")

    def test_open_land_takes_the_official_use_even_when_no_building_decides_it(self):
        cases = [
            ({"ZONECLASS": "R1"}, {}, "residential"), ({"ZONECLASS": "R3"}, {}, "residential_high"),
            ({"ZONECLASS": "CO"}, {}, "office"), ({"ZONECLASS": "CN"}, {}, "commercial"),
            ({"ZONECLASS": "MM"}, {}, "industry"), ({"ZONECLASS": "CRA"}, {}, "commercial"),
            ({"ZONECLASS": "ML"}, {"LANDUSECODE": "OI-GI"}, "industry"),
            ({"ZONECLASS": "ML"}, {"LANDUSECODE": "OI-1"}, "office"),
            ({"ZONECLASS": "P"}, {"LANDUSECODE": "MU-N"}, "commercial"),
            ({"ZONECLASS": "P", "PRECPL_SUB": "Residential-only Area"}, {"LANDUSECODE": "MU-1"}, "residential_high"),
            ({"ZONECLASS": "P", "PRECPL_SUB": "Employment Character Area"}, {"LANDUSECODE": "MU-1"}, "office"),
            ({"ZONECLASS": "PF"}, {}, None), ({"ZONECLASS": "A"}, {}, None), ({}, {}, None),
        ]
        for zoning, plan, expected in cases:
            with self.subTest(zoning=zoning, plan=plan):
                self.assertEqual(open_land_kind(zoning, plan), expected)


class ZoneTargetTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.planning = Planning()
        cls.allowed = np.fromfile(ROOT / "data/zoning.raw", dtype=np.uint8)
        cls.target = np.fromfile(ROOT / "data/zone-target.raw", dtype=np.uint8)

    def test_rasters_are_reproduced_from_the_official_layers(self):
        self.assertEqual((self.allowed.size, self.target.size), (1200 * 1200, 1200 * 1200))
        airfield = unzoned(strip_of(ET.parse(ROOT / "data/city.xml").getroot().find("./buildings/b[@kind='airport']").attrib))
        with tempfile.TemporaryDirectory() as directory:
            allowed, target = Path(directory) / "zoning.raw", Path(directory) / "zone-target.raw"
            counts = self.planning.write_native_grid(allowed, target, unzoned=[airfield])
            self.assertTrue(np.array_equal(np.fromfile(allowed, dtype=np.uint8), self.allowed))
            self.assertTrue(np.array_equal(np.fromfile(target, dtype=np.uint8), self.target))
        self.assertEqual(sum(counts.values()), int((self.target != 0).sum()))

    def test_every_target_is_a_use_the_official_zone_allows(self):
        for kind, value in ZONE_VALUES.items():
            cells = self.target == value
            with self.subTest(kind=kind):
                self.assertTrue(np.all((self.allowed[cells] >> value) & 1 == 1))
        self.assertTrue(set(np.unique(self.target)) <= {0, *ZONE_VALUES.values()})

    def test_targets_match_a_direct_lookup_of_the_zoning_map(self):
        target = self.target.reshape(1200, 1200)
        rng = np.random.default_rng(7)
        seen = set()
        for z, x in rng.integers(0, 1200, size=(500, 2)):
            at = Point(-4796 + x * 8, -4796 + z * 8)
            expected = ZONE_VALUES.get(open_land_kind(self.planning.at("zoning", at),
                                                      self.planning.at("general-plan", at)), 0)
            self.assertEqual(target[z, x], expected, (int(x), int(z)))
            seen.add(expected)
        self.assertTrue({0, ZONE_VALUES["residential"], ZONE_VALUES["residential_high"]} <= seen)


class SettingsTests(unittest.TestCase):
    def test_enable_mod_preserves_all_unrelated_binary_sections(self):
        prefix = b"CGSF\x04\x00" + struct.pack("<i", 1) + write_string("existingInt") + struct.pack("<i", 93)
        suffix = struct.pack("<i", 1) + write_string("existingFloat") + struct.pack("<f", 1.25)
        suffix += struct.pack("<i", 1) + write_string("existingString") + write_string("unchanged")
        suffix += struct.pack("<ii", 0, 0)
        original = prefix + struct.pack("<i", 1) + write_string("existingMod.enabled") + b"\x00" + suffix
        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "settings.cgs"
            path.write_bytes(original)
            mod = Path(directory) / "MountainViewRecreation"
            enable_mod(path, mod)
            data = path.read_bytes()
            self.assertTrue(data.startswith(prefix))
            self.assertTrue(data.endswith(suffix))
            stream = io.BytesIO(data[len(prefix):])
            self.assertEqual(struct.unpack("<i", stream.read(4))[0], 2)
            self.assertEqual(read_string(stream), "existingMod.enabled")
            self.assertEqual(stream.read(1), b"\x00")
            self.assertEqual(read_string(stream), f"MountainViewRecreation{mono_hash(str(mod))}.enabled")
            self.assertEqual(stream.read(1), b"\x01")
            enable_mod(path, mod)
            self.assertEqual(path.read_bytes(), data)

    def test_enable_mod_creates_the_backup_folder_in_a_fresh_checkout(self):
        original = b"CGSF\x04\x00" + struct.pack("<ii", 0, 0)
        with tempfile.TemporaryDirectory() as directory, patch("install_mod.ROOT", Path(directory)):
            path = Path(directory) / "settings.cgs"
            path.write_bytes(original)
            enable_mod(path, Path(directory) / "MountainViewRecreation")
            backups = list((Path(directory) / "build").glob("userGameState-*.cgs"))
            self.assertEqual([backup.read_bytes() for backup in backups], [original])


class InstallerTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root, self.data = Path(directory.name) / "repo", Path(directory.name) / "game"
        (self.root / "build").mkdir(parents=True)
        (self.root / "build/MountainViewRecreation.dll").write_bytes(b"dll")
        (self.root / "data").mkdir()
        (self.root / "data/city.xml").write_text("<city/>")
        self.settings = b"CGSF\x04\x00" + struct.pack("<ii", 0, 0)
        self.data.mkdir()
        (self.data / "userGameState.cgs").write_bytes(self.settings)
        self.mod = self.data / "Addons/Mods/MountainViewRecreation"
        for name, value in (("ROOT", self.root), ("DATA", self.data), ("MOD", self.mod)):
            patcher = patch(f"install_mod.{name}", value)
            patcher.start()
            self.addCleanup(patcher.stop)
        patcher = patch("install_mod.subprocess.run", return_value=Mock(returncode=1))  # the game is not running
        patcher.start()
        self.addCleanup(patcher.stop)

    def install(self, *arguments):
        with patch("sys.argv", ["install_mod.py", *arguments]), contextlib.redirect_stdout(io.StringIO()):
            install()

    def test_a_waiting_request_is_refused_before_anything_is_copied_or_enabled(self):
        self.mod.mkdir(parents=True)
        (self.mod / "request.txt").write_text("build\n")
        for arguments in (("--request", "verify"), ()):
            with self.subTest(arguments=arguments), self.assertRaisesRegex(RuntimeError, "already pending"):
                self.install(*arguments)
            self.assertEqual([path.name for path in self.mod.iterdir()], ["request.txt"])
            self.assertEqual((self.mod / "request.txt").read_text(), "build\n")
            self.assertEqual((self.data / "userGameState.cgs").read_bytes(), self.settings)
            self.assertEqual(list((self.root / "build").glob("userGameState-*.cgs")), [])

    def test_a_request_is_queued_after_the_files_are_installed_and_the_mod_enabled(self):
        self.install("--request", "verify")
        self.assertEqual((self.mod / "request.txt").read_text(), "verify\n")
        self.assertEqual((self.mod / "MountainViewRecreation.dll").read_bytes(), b"dll")
        self.assertEqual((self.mod / "city.xml").read_text(), "<city/>")
        self.assertNotEqual((self.data / "userGameState.cgs").read_bytes(), self.settings)

    def test_soak_lengths_are_accepted_exactly_where_the_importer_accepts_them(self):
        for frames in ("4096", "4294967295"):
            with self.subTest(frames=frames):
                self.install("--request", "crime", "--frames", frames)
                self.assertEqual((self.mod / "request.txt").read_text(), f"crime:{frames}\n")
                (self.mod / "request.txt").unlink()
        for frames in ("0", "4095", "-1", "4294967296"):
            with self.subTest(frames=frames), contextlib.redirect_stderr(io.StringIO()):
                with self.assertRaises(SystemExit):
                    self.install("--request", "crime", "--frames", frames)
                self.assertFalse((self.mod / "request.txt").exists())

    def test_a_soak_length_without_a_soak_is_an_error(self):
        with contextlib.redirect_stderr(io.StringIO()), self.assertRaises(SystemExit):
            self.install("--request", "verify", "--frames", "4096")
        self.assertFalse(self.mod.exists())


if __name__ == "__main__":
    unittest.main()
