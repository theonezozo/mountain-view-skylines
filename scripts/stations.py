"""Passenger stations built inline on the railway corridor.

Caltrain stations sit on the track, not beside a street. Each station lot is searched along
the corridor close to the real station for a straight stretch whose footprint is clear of
roads and has a street in front of it. A road that cannot be avoided is tolerated only when
it clips the lot's margin, which is larger than the building itself. The corridor edges inside
the station are tagged so the native importer replaces them with the station's own platform
tracks and connects those to the corridor beyond.

Everything here works on the planar road graph before crossings are resolved. It does not
import ``road_network`` (which imports this module); the road widths are passed in.
"""
import math
from collections import defaultdict

import numpy as np
from shapely.geometry import LineString, Point, Polygon
from shapely.ops import unary_union
from shapely.strtree import STRtree

STATIONS = (
    ("30236493", "San Antonio Caltrain Station"),
    ("30236612", "Downtown Mountain View Caltrain Station"),
    ("647651427", "Sunnyvale Caltrain Station"),
)

HALF = 72.0          # platform reach either side of the platform midpoint
FRONT = 32.0         # lot depth between the platform line and the street in front
BACK = 16.0          # lot depth behind the platform line
STEP = 16.0
TOLERANCE = 10.0     # deepest clip accepted from a highway, ramp, avenue or collector
SOFT_TOLERANCE = 16.0  # deepest clip accepted from a street in the front margin
FRONT_REACH = 30.0   # a street must pass this close to the middle of the lot's front edge
INTERIOR = 120.0     # corridor edges this close to the platform midpoint belong to the station
LIMITS = (450.0, 900.0, 1500.0)  # how far from the real station a site is looked for
EDGE_MARGIN = 300.0
HARD = ("highway", "ramp", "avenue", "collector")
ACCESS = ("street", "service", "oneway", "avenue", "collector")


def cross(a, b):
    return a[0] * b[1] - a[1] * b[0]


def water_union(polygons):
    shapes = [geometry for _, tags, geometry in polygons
              if tags.get("natural") == "water" or tags.get("water") in ("lake", "pond", "reservoir")]
    return unary_union(shapes) if shapes else None


class Corridor:
    """The unbranched passenger track as an ordered chain of nodes."""

    def __init__(self, nodes, roads):
        links = defaultdict(list)
        for index, road in enumerate(roads):
            if road["kind"] == "rail":
                links[road["a"]].append((road["b"], index))
                links[road["b"]].append((road["a"], index))
        ends = sorted((node for node, around in links.items() if len(around) == 1),
                      key=lambda node: nodes[node][:2])
        if len(ends) != 2 or any(len(around) > 2 for around in links.values()):
            raise ValueError("The passenger railway must be one unbranched track")
        self.order, self.edges = [ends[0]], []
        previous = None
        while self.order[-1] != ends[1]:
            options = [(node, index) for node, index in links[self.order[-1]] if index != previous]
            if len(options) != 1 or len(self.order) > len(links):
                raise ValueError("The passenger railway is not a single chain")
            node, previous = options[0]
            self.order.append(node)
            self.edges.append(previous)
        self.points = np.array([nodes[node][:2] for node in self.order], dtype=float)
        self.line = LineString(self.points)
        steps = np.hypot(*np.diff(self.points, axis=0).T)
        self.cumulative = np.concatenate(([0.0], np.cumsum(steps)))
        self.length = float(self.cumulative[-1])

    def at(self, s):
        return np.array(self.line.interpolate(float(s)).coords[0])

    def interior(self, s):
        """Corridor edge indices replaced by a station whose platform midpoint is at s."""
        first = int(np.searchsorted(self.cumulative, s - INTERIOR, side="right")) - 1
        last = int(np.searchsorted(self.cumulative, s + INTERIOR, side="left"))
        return self.edges[max(first, 0):min(last, len(self.edges))]


class Frame:
    """Station coordinates: t along the corridor, v toward the back of the building."""

    def __init__(self, origin, along, side):
        self.origin = origin
        self.u = along
        self.n = side * np.array([-along[1], along[0]])

    def world(self, t, v):
        return self.origin + t * self.u + v * self.n

    def local(self, points):
        offset = np.asarray(points, dtype=float) - self.origin
        return offset @ self.u, offset @ self.n

    def clearance(self, points):
        """Signed distance from points to the lot rectangle (negative inside)."""
        t, v = self.local(points)
        beyond_t = np.abs(t) - HALF
        beyond_v = np.maximum(v - BACK, -FRONT - v)
        inside = np.maximum(beyond_t, beyond_v)
        outside = np.hypot(np.maximum(beyond_t, 0.0), np.maximum(beyond_v, 0.0))
        return np.where(inside <= 0.0, inside, outside)

    def polygon(self, grow=0.0):
        return Polygon([self.world(-HALF - grow, -FRONT - grow), self.world(HALF + grow, -FRONT - grow),
                        self.world(HALF + grow, BACK + grow), self.world(-HALF - grow, BACK + grow)])


class Site:
    """A candidate station position and the dead-end streets it replaces."""

    def __init__(self, s, frame, displacement, clip, removed, removed_length):
        self.s = s
        self.frame = frame
        self.displacement = displacement
        self.clip = clip
        self.removed = removed
        self.removed_length = removed_length

    @property
    def cost(self):
        return self.displacement + 10.0 * self.clip + 3.0 * self.removed_length


class Planner:
    def __init__(self, nodes, roads, corridor, widths, inner, waters):
        self.nodes, self.roads, self.corridor, self.widths = nodes, roads, corridor, widths
        self.inner, self.waters = inner, waters
        self.reach = max(widths.values()) + 1.0
        self.edges = [index for index, road in enumerate(roads) if road["kind"] != "rail"]
        self.position = {index: place for place, index in enumerate(self.edges)}
        self.chords = [LineString([nodes[roads[index]["a"]][:2], nodes[roads[index]["b"]][:2]])
                       for index in self.edges]
        self.tree = STRtree(self.chords)
        self.degree = defaultdict(int)
        for road in roads:
            self.degree[road["a"]] += 1
            self.degree[road["b"]] += 1

    def sample(self, index):
        road = self.roads[index]
        a, b = np.array(self.nodes[road["a"]][:2]), np.array(self.nodes[road["b"]][:2])
        count = max(2, math.ceil(np.linalg.norm(b - a)) + 1)
        return a + (b - a) * np.linspace(0.0, 1.0, count)[:, None]

    def faces_street(self, frame, removed):
        front = Point(*frame.world(0.0, -FRONT))
        for position in self.tree.query(front.buffer(FRONT_REACH)):
            index = self.edges[int(position)]
            road = self.roads[index]
            if index not in removed and road["kind"] in ACCESS and road.get("level") in (None, 0) \
                    and self.chords[int(position)].distance(front) <= FRONT_REACH:
                return True
        return False

    def dead_ends(self, deep):
        """The overlapped streets, if every one of them can go without cutting the network."""
        degree = dict(self.degree)
        left, removed = set(deep), []
        progressed = True
        while left and progressed:
            progressed = False
            for index in sorted(left):
                road = self.roads[index]
                if degree[road["a"]] == 1 or degree[road["b"]] == 1:
                    degree[road["a"]] -= 1
                    degree[road["b"]] -= 1
                    left.discard(index)
                    removed.append(index)
                    progressed = True
        return None if left else removed

    def survey(self, s, side, origin, limit):
        corridor = self.corridor
        a, p, b = corridor.at(s - HALF), corridor.at(s), corridor.at(s + HALF)
        along = (b - a) / np.linalg.norm(b - a)
        if abs(cross(p - a, along)) > 1.5:
            return None
        samples = np.array([corridor.at(s + d) for d in range(-140, 141, 10)])
        if max(abs(cross(point - p, along)) for point in samples) > 4.0:
            return None
        frame = Frame(p, along, side)
        displacement = float(np.linalg.norm(frame.world(0.0, -8.0) - origin))
        if displacement > limit:
            return None
        lot = frame.polygon()
        if not self.inner.contains(lot) or (self.waters is not None and lot.buffer(2).intersects(self.waters)):
            return None
        stretch = LineString([corridor.at(s + d) for d in range(-100, 101, 10)]).buffer(12)
        if len(self.tree.query(stretch, predicate="intersects")):
            return None
        clip, deep = 0.0, []
        for position in self.tree.query(frame.polygon(self.reach)):
            index = self.edges[int(position)]
            road = self.roads[index]
            depth = self.widths[road["kind"]] - 0.2 - float(frame.clearance(self.sample(index)).min())
            if depth <= 0.0:
                continue
            if road.get("level") not in (None, 0):
                return None
            if depth <= (TOLERANCE if road["kind"] in HARD else SOFT_TOLERANCE):
                clip = max(clip, depth)
            elif road["kind"] in HARD:
                return None
            else:
                deep.append(index)
        removed = self.dead_ends(deep)
        if removed is None or not self.faces_street(frame, removed):
            return None
        length = sum(float(self.chords[self.position[index]].length) for index in removed)
        return Site(s, frame, displacement, clip, removed, length)

    def scan(self, origin, limit):
        corridor = self.corridor
        found = []
        centre = float(corridor.line.project(Point(*origin)))
        low = max(centre - limit, 160.0)
        high = min(centre + limit, corridor.length - 160.0)
        for side in (1, -1):
            for s in np.arange(low, high + 1e-9, STEP):
                site = self.survey(float(s), side, origin, limit)
                if site is not None:
                    found.append(site)
        return found

    def best(self, origin):
        for limit in LIMITS:
            found = self.scan(origin, limit)
            if found:
                return min(found, key=lambda site: site.cost)
        return None


def plan_stations(nodes, roads, widths, bound, waters, origins):
    """Tag the corridor edges inside each station and describe the station buildings.

    origins maps an OSM node id to its (x, z) position. Returns the new road list and the
    station records in STATIONS order.
    """
    corridor = Corridor(nodes, roads)
    planner = Planner(nodes, roads, corridor, widths, bound.buffer(-EDGE_MARGIN), waters)
    roads = list(roads)
    dropped, stations = set(), []
    for osm, name in STATIONS:
        origin = np.array(origins[osm], dtype=float)
        site = planner.best(origin)
        if site is None:
            raise ValueError("No inline site for " + name)
        frame = site.frame
        interior = corridor.interior(site.s)
        for index in interior:
            roads[index] = {**roads[index], "station": name}
        dropped.update(site.removed)
        centre = frame.world(0.0, -8.0)
        stations.append({
            "name": name, "osm": "node-" + osm,
            "x": round(float(centre[0]), 3), "z": round(float(centre[1]), 3),
            "angle": round(math.atan2(frame.n[0], -frame.n[1]), 6),
            "width": 16, "depth": 6, "kind": "train_station",
            "sourceX": round(float(origin[0]), 3), "sourceZ": round(float(origin[1]), 3),
            "displacement_m": round(site.displacement, 1), "clip_m": round(site.clip, 1),
            "removed_streets": len(site.removed), "interior_edges": len(interior), "s": round(site.s, 1),
            "platform": [[round(float(x), 3) for x in frame.world(end * HALF, 0.0)] for end in (-1, 1)],
        })
    return [road for index, road in enumerate(roads) if index not in dropped], stations
