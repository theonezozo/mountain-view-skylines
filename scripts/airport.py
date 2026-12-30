"""Moffett Federal Airfield (KNUQ) as one native Airport with its access road and flight path.

The game's Airport is a fixed 128 x 64 m roadside lot whose runway, taxiway and stands lie behind it in the lot's
own frame. Its 480 m runway is laid over the middle of the real runway 14L/32R, the lot sits on the road side of
that runway, and a straight chain of flight-path segments runs from the runway's south-east end to the map edge,
where an airplane outside connection supplies the intercity flights.
"""
import math

import numpy as np
from shapely import contains_xy
from shapely.geometry import LineString, Point, Polygon
from shapely.strtree import STRtree

NAME = "Moffett Federal Airfield (KNUQ)"
RUNWAY_WAY = "4338473"        # OSM runway 14L/32R, the longer of Moffett's two parallel runways
RUNWAY_MIDDLE = 1420.0        # metres from the real runway's south-east end to the native runway's middle
RUNWAY_SETBACK = 124.0        # the native runway's axis lies this far in front of the lot's centre
RUNWAY_END = 240.0            # the native runway's end nodes lie this far either side of the lot's centre
LOT_FRONT, LOT_BACK = -32.0, 142.0   # the airfield strip along the lot's forward axis (lot edge to runway edge)
STRIP_HALF = 252.0            # half the strip's length, across the lot
ACCESS_END = -40.0            # the access road ends this far behind the lot's centre, 8 m from its road edge
ACCESS_NAME = "Airfield Access Road"
ACCESS_KINDS = ("street", "service", "collector", "avenue")
APPROACH_GAP = 40.0           # the flight path starts this far beyond the runway's south-east end node
PATH_STEP = 350.0             # longest flight-path segment
# The game puts a connection's stop at the middle of the last segment and only finds a segment with an end node
# within 96 m of the stop, so the last segment must be much shorter than 192 m.
CONNECTION_STEP = 120.0
MAP_EDGE = 8640.0
FLAT_HEIGHT = 44.0            # dry-land datum the importer uses under every building lot
LOT_WIDTH, LOT_DEPTH = 16, 8  # cells of the native Airport lot


def axes(angle):
    """The lot's across and forward unit vectors in plan metres (x east, z north)."""
    return np.array([math.cos(angle), math.sin(angle)]), np.array([math.sin(angle), -math.cos(angle)])


def to_plan(center, angle, across, forward):
    side, ahead = axes(angle)
    return np.asarray(center, dtype=float) + side * across + ahead * forward


def strip_polygon(center, angle, margin=0.0):
    corners = ((-1, LOT_FRONT - margin), (1, LOT_FRONT - margin), (1, LOT_BACK + margin), (-1, LOT_BACK + margin))
    return Polygon([tuple(to_plan(center, angle, side * (STRIP_HALF + margin), forward)) for side, forward in corners])


def strip_of(building):
    """The airfield strip of a planned airport building (its attributes may still be strings)."""
    return strip_polygon((float(building["x"]), float(building["z"])), float(building["angle"]))


def unzoned(strip):
    """Land where no zone may be painted: the strip and a margin that keeps its approaches clear."""
    return strip.buffer(8)


def flatten(terrain, building):
    """Level the strip and a 16 m margin to the building datum so the runway, taxiway and stands sit on flat ground."""
    area = strip_of(building).buffer(16)
    minx, minz, maxx, maxz = area.bounds
    x0, z0 = int((minx + MAP_EDGE) // 16), int((minz + MAP_EDGE) // 16)
    x1, z1 = int((maxx + MAP_EDGE) // 16) + 2, int((maxz + MAP_EDGE) // 16) + 2
    xs, zs = np.meshgrid(np.arange(x0, x1) * 16 - MAP_EDGE, np.arange(z0, z1) * 16 - MAP_EDGE)
    terrain[z0:z1, x0:x1][contains_xy(area, xs, zs)] = FLAT_HEIGHT


def site(nodes, ways):
    """The lot centre, its heading and the real runway's midpoint for the native runway."""
    refs, _ = ways[RUNWAY_WAY]
    start, end = np.array(nodes[refs[0]]), np.array(nodes[refs[-1]])
    if end[1] < start[1]:
        start, end = end, start
    along = (end - start) / np.linalg.norm(end - start)
    # The native runway's local +x runs towards the south-east end, so the lot's across axis is -along.
    angle = math.atan2(-along[1], -along[0])
    middle = start + along * RUNWAY_MIDDLE
    center = middle - axes(angle)[1] * RUNWAY_SETBACK
    return np.round(center, 2), round(angle, 6), middle


def access_node(road_nodes, roads, lines, tree, end):
    """The nearest ground-level street node whose straight run to the road's end crosses no other road."""
    reach = {}
    for road in roads:
        if road["kind"] in ACCESS_KINDS and road["osm"] != "synthetic-outside-connection":
            for node in (road["a"], road["b"]):
                if road_nodes[node][2] == 0:
                    reach[node] = math.dist(road_nodes[node][:2], end)
    for node in sorted(reach, key=reach.get):
        if reach[node] > 400:
            break
        run = LineString([road_nodes[node][:2], end])
        if all(lines[int(i)].intersection(run).distance(Point(road_nodes[node][:2])) < 0.5
               for i in tree.query(run, predicate="intersects")):
            return node
    raise ValueError("No road within 400 m can serve the airfield")


def map_edge(point, direction):
    reach = min((math.copysign(MAP_EDGE, d) - p) / d for p, d in zip(point, direction) if abs(d) > 1e-9)
    return reach


def plan_airport(nodes, ways, road_nodes, roads, connectors, bound):
    """Add the access road, the flight path and its map-edge connection, and describe the Airport lot.

    road_nodes, roads and connectors are the road network's own structures and are extended in place.
    """
    center, angle, middle = site(nodes, ways)
    strip = strip_polygon(center, angle)
    if not bound.contains(strip.buffer(60)):
        raise ValueError("The airfield strip is not inside the playable area")
    lines = [LineString([road_nodes[road["a"]][:2], road_nodes[road["b"]][:2]]) for road in roads]
    tree = STRtree(lines)
    crossing = [roads[int(i)] for i in tree.query(strip.buffer(6), predicate="intersects")]
    if crossing:
        raise ValueError("Roads cross the airfield strip: " + ", ".join(sorted({road["name"] or road["osm"] for road in crossing})))

    end = tuple(np.round(to_plan(center, angle, 0, ACCESS_END), 2))
    joint = access_node(road_nodes, roads, lines, tree, end)
    identifier = max(road_nodes) + 1
    road_nodes[identifier] = [float(end[0]), float(end[1]), 0]
    roads.append({"kind": "street", "name": ACCESS_NAME, "osm": "synthetic-airport-access", "level": "0",
                  "a": joint, "b": identifier, "frontage": 0})
    access_length = math.dist(road_nodes[joint][:2], end)

    side = axes(angle)[0]
    start = to_plan(center, angle, RUNWAY_END, RUNWAY_SETBACK) + side * APPROACH_GAP
    reach = map_edge(start, side)
    far = start + side * reach
    if max(abs(far[0]), abs(far[1])) > MAP_EDGE + 0.01 or min(abs(far[0]), abs(far[1])) > MAP_EDGE - 1:
        raise ValueError("The flight path does not meet the map edge away from a corner")
    body = reach - CONNECTION_STEP
    count = math.ceil(body / PATH_STEP)
    distances = [body * step / count for step in range(count + 1)] + [reach]
    previous = None
    for step, distance in enumerate(distances):
        point = np.round(start + side * distance, 2)
        identifier = max(road_nodes) + 1
        road_nodes[identifier] = [float(point[0]), float(point[1]), 0]
        if previous is not None:
            roads.append({
                "kind": "airpath", "name": "",
                "osm": "synthetic-airport-connection" if step == len(distances) - 1 else "synthetic-airport-path",
                "level": "0", "a": previous, "b": identifier, "frontage": 0,
            })
        previous = identifier
    count = len(distances) - 1
    connectors.append(previous)
    return {
        "x": float(center[0]), "z": float(center[1]), "angle": angle, "width": LOT_WIDTH, "depth": LOT_DEPTH,
        "name": NAME, "osm": RUNWAY_WAY, "road": ACCESS_NAME,
        "sourceX": round(float(middle[0]), 2), "sourceZ": round(float(middle[1]), 2),
        "displacement_m": round(float(np.linalg.norm(center - middle)), 1),
        "strip": strip,
        "access": LineString([road_nodes[joint][:2], end]),
        "report": {
            "name": NAME, "runway": "14L/32R (OSM way " + RUNWAY_WAY + ")",
            "lot": {"x": float(center[0]), "z": float(center[1]), "angle": angle},
            "native_runway_m": 2 * RUNWAY_END, "strip_m": [2 * STRIP_HALF, LOT_BACK - LOT_FRONT],
            "access_road_m": round(access_length, 1), "access_joins_node": joint,
            "flight_path_segments": count, "flight_path_m": round(float(reach), 1),
            "outside_node": previous,
        },
    }
