"""VTA's light rail through Mountain View as one underground native Metro line.

The game has no light-rail or tram assets, and its Metro is the only rail transit it offers for a line like this
one. A Metro Entrance is a 2 x 2 roadside lot whose own tunnel station track runs 144 m across the lot's width,
12 m below ground and 12 m behind the lot's centre, and Metro Track tunnels join those tracks. So each real
station becomes an entrance beside a street near it, and a tunnel follows the real alignment between them. At
grade the line would need 144 m long station lots on the railway corridor, which it has no room for: the
Downtown corridor is 31-38 m wide and the line crosses or runs beside roads for most of its length.
"""
import math
from collections import defaultdict
from xml.etree import ElementTree as ET

import numpy as np
from shapely.geometry import LineString, Point
from shapely.ops import substring

LINE_NAME = "VTA Orange Line - Downtown Mountain View / Lockheed Martin"
SERVICE = "VTA Orange Line (OSM relations 10561835 and 10561836)"
SUFFIX = " VTA Light Rail Station"
# VTA's light-rail stations inside the map, west to east: OSM node and exact OSM name.
STATIONS = (
    ("6644366979", "Downtown Mountain View"),
    ("6309492414", "Whisman"),
    ("6309492421", "Middlefield"),
    ("6309492409", "Bayshore/NASA"),
    ("6309491980", "Moffett Park"),
    ("6309492410", "Lockheed Martin"),
)
SIDE_TRACKS = ("siding", "crossover", "yard", "spur")
ACCESS_KINDS = ("street", "service", "oneway", "avenue", "collector")
STEP = 5.0                    # spacing of the samples that average the two real tracks into one alignment
HALF = 72.0                   # the native Metro Station Track runs this far either side of the lot's centre
BEHIND = 12.0                 # ... and lies this far behind the lot's centre, away from the street
DEPTH = 12.0                  # the station track's depth, which the whole tunnel keeps
STUB = 24.0                   # the straight run that joins the station track to the tunnel
SEARCH = 260.0                # how far from the real station an entrance may stand
SHIFTS = tuple(range(-200, 201, 8))   # positions tried along each street, in metres
ALIGN_WEIGHT = 150.0          # metres of rank penalty for a street at right angles to the line
MIN_PARALLEL = 0.9            # a street must run within about 26 degrees of the line
EDGE = 20.0                   # the station track stays this far inside the playable area
MERGE_MIN, MERGE_MAX = 48.0, 300.0    # where the tunnel merges from a station's offset track onto the alignment
CURVE_STEP = 30.0             # spacing of the points that make those merges smooth
SIMPLIFY = 1.0                # tolerance of the tunnel's own vertices against the real alignment
MAX_CHORD = 96.0              # the longest straight run between two tunnel vertices


def tracks(nodes, ways):
    """The two main-line light-rail tracks as west-to-east lines. Sidings and crossovers are left out."""
    links = defaultdict(set)
    for refs, tags in ways.values():
        if tags.get("railway") != "light_rail" or tags.get("service") in SIDE_TRACKS:
            continue
        for a, b in zip(refs, refs[1:]):
            if a in nodes and b in nodes:
                links[a].add(b)
                links[b].add(a)
    if any(len(other) > 2 for other in links.values()):
        raise ValueError("The VTA main line branches; expected two plain tracks")
    seen, lines = set(), []
    for start in sorted(links):
        if start in seen:
            continue
        component, stack = [], [start]
        seen.add(start)
        while stack:
            node = stack.pop()
            component.append(node)
            for other in links[node]:
                if other not in seen:
                    seen.add(other)
                    stack.append(other)
        ends = sorted((node for node in component if len(links[node]) == 1), key=lambda node: nodes[node][0])
        if len(ends) != 2:
            raise ValueError("A VTA main-line track is not a single open chain")
        order, previous = [ends[0]], None
        while order[-1] != ends[1]:
            following = [node for node in links[order[-1]] if node != previous]
            previous = order[-1]
            order.append(following[0])
        lines.append(LineString([nodes[node] for node in order]))
    if len(lines) != 2:
        raise ValueError(f"Expected two VTA main-line tracks, found {len(lines)}")
    return sorted(lines, key=lambda line: line.coords[0][0])


def midline(first, second):
    """The line half way between the two tracks, sampled every STEP metres along the first track."""
    points = []
    for distance in list(np.arange(0.0, first.length, STEP)) + [first.length]:
        a = first.interpolate(float(distance))
        b = second.interpolate(second.project(a))
        points.append(((a.x + b.x) / 2, (a.y + b.y) / 2))
    return LineString(points)


def direction_at(line, distance):
    ahead, behind = line.interpolate(min(line.length, distance + 5.0)), line.interpolate(max(0.0, distance - 5.0))
    vector = np.array([ahead.x - behind.x, ahead.y - behind.y])
    return vector / np.linalg.norm(vector)


def plan_alignment(nodes, ways, point_tags):
    """The real alignment and where each real station lies along it, west to east."""
    line = midline(*tracks(nodes, ways))
    stations, previous = [], -1e9
    for osm, name in STATIONS:
        if osm not in nodes or (point_tags.get(osm) or {}).get("name") != name:
            raise ValueError(f"OSM node {osm} is not the VTA station {name}")
        x, z = nodes[osm]
        along = line.project(Point(x, z))
        if along < previous + 400:
            raise ValueError(f"The VTA stations are not west to east along the line at {name}")
        stations.append({"osm": osm, "name": name, "x": float(x), "z": float(z), "along": along,
                         "direction": direction_at(line, along)})
        previous = along
    return {"line": line, "stations": stations}


def entrance_name(station):
    return station["name"] + SUFFIX


def frame(entrance):
    """A lot's centre, its across axis (the native track's axis) and its backward axis, from the plan's own numbers."""
    angle = float(entrance["angle"])
    return (np.array([float(entrance["x"]), float(entrance["z"])]),
            np.array([math.cos(angle), math.sin(angle)]), np.array([math.sin(angle), -math.cos(angle)]))


def ranker(station, bound):
    """Scores a lot beside a street: the station track must pass near the real station and run along the line."""
    inside = bound.buffer(-EDGE)
    node = np.array([station["x"], station["z"]])
    along = station["direction"]

    def rank(center, nx, nz, road):
        if road["kind"] not in ACCESS_KINDS:
            return None
        across = np.array([-nz, nx])
        parallel = abs(float(across @ along))
        track = np.array([center.x + nx * BEHIND, center.y + nz * BEHIND])
        if parallel < MIN_PARALLEL or not inside.contains(LineString([track - across * HALF, track + across * HALF])):
            return None
        return float(np.linalg.norm(track - node)) + (1.0 - parallel) * ALIGN_WEIGHT
    return rank


def register_entrances(sites, alignment):
    """Place the six Metro Entrances; this must come before any growable building takes their frontage."""
    placed = []
    for station in alignment["stations"]:
        entrance = sites.place(Point(station["x"], station["z"]), "metro_station", entrance_name(station),
                               station["osm"], distance=SEARCH, shifts=SHIFTS,
                               rank=ranker(station, sites.bound), mandatory=True)
        sites.mapping[-1]["placement"] = ("underground station: the lot's own 144 m tunnel track lies 12 m behind it "
                                          "and joins the Metro Track tunnel that follows the real alignment")
        placed.append(entrance)
    return placed


def subdivide(points, longest):
    result = [points[0]]
    for a, b in zip(points, points[1:]):
        count = max(1, math.ceil(float(np.linalg.norm(b - a)) / longest))
        result.extend(a + (b - a) * k / count for k in range(1, count + 1))
    return result


def curve(start, start_direction, end, end_direction):
    """The points strictly between two ends of a cubic Hermite curve that leaves and arrives along the given directions."""
    chord = float(np.linalg.norm(end - start))
    count = max(2, math.ceil(chord / CURVE_STEP))
    leave, arrive = start_direction * chord, end_direction * chord
    points = []
    for step in range(1, count):
        s = step / count
        points.append((2 * s**3 - 3 * s**2 + 1) * start + (s**3 - 2 * s**2 + s) * leave
                      + (-2 * s**3 + 3 * s**2) * end + (s**3 - s**2) * arrive)
    return points


def leg(line, start, start_direction, end, end_direction):
    """Vertices from one station's stub to the next: merge onto the alignment, follow it, then merge off it."""
    first, last = line.project(Point(start)), line.project(Point(end))
    merge = [min(MERGE_MAX, max(MERGE_MIN, 3 * Point(point).distance(line.interpolate(along))))
             for point, along in ((start, first), (end, last))]
    room = 0.9 * (last - first)
    if room < 4 * MERGE_MIN:
        raise ValueError("Two metro stations are too close along the line")
    if sum(merge) > room:
        merge = [value * room / sum(merge) for value in merge]
    join = (first + merge[0], last - merge[1])
    spine = subdivide([np.array(c) for c in substring(line, *join).simplify(SIMPLIFY).coords], MAX_CHORD)
    return ([start] + curve(start, start_direction, spine[0], direction_at(line, join[0])) + spine
            + curve(spine[-1], direction_at(line, join[1]), end, end_direction) + [end])


def build_tunnel(alignment, entrances, first_id):
    """The tunnel's nodes and edges, the links from its stubs to each entrance's own station track, and a report."""
    line, stations = alignment["line"], alignment["stations"]
    if len(entrances) != len(stations) or any(
            entrance["name"] != entrance_name(station) for station, entrance in zip(stations, entrances)):
        raise ValueError("Every metro station needs its entrance, in order from west to east")
    ends = []
    for station, entrance in zip(stations, entrances):
        center, across, backward = frame(entrance)
        side = 1 if float(across @ station["direction"]) >= 0 else -1
        along = side * across
        ends.append({"back": center - HALF * along + BEHIND * backward, "front": center + HALF * along + BEHIND * backward,
                     "along": along, "side": side, "track": center + BEHIND * backward})
    nodes, edges, links = [], [], []

    def node(point, direction):
        nodes.append({"id": first_id + len(nodes), "x": round(float(point[0]), 2), "z": round(float(point[1]), 2),
                      "dx": round(float(direction[0]), 5), "dz": round(float(direction[1]), 5)})
        return nodes[-1]["id"]

    # Between neighbouring stations the tunnel runs from one station's front stub to the next one's back stub; the
    # first station has no back stub and the last no front stub, so those two track ends are dead ends.
    joined = {}
    length, deviation = 0.0, []
    for index in range(len(ends) - 1):
        start_direction, finish_direction = ends[index]["along"], ends[index + 1]["along"]
        start = ends[index]["front"] + STUB * start_direction
        finish = ends[index + 1]["back"] - STUB * finish_direction
        points = leg(line, start, start_direction, finish, finish_direction)
        directions = [start_direction] + [
            (points[k + 1] - points[k - 1]) / np.linalg.norm(points[k + 1] - points[k - 1])
            for k in range(1, len(points) - 1)] + [finish_direction]
        ids = [node(point, direction) for point, direction in zip(points, directions)]
        edges.extend(zip(ids, ids[1:]))
        joined[index, "front"], joined[index + 1, "back"] = ids[0], ids[-1]
        length += sum(float(np.linalg.norm(b - a)) for a, b in zip(points, points[1:]))
        deviation.extend(line.distance(Point(point)) for point in points)

    for index, (entrance, end) in enumerate(zip(entrances, ends)):
        for name in ("back", "front"):
            if (index, name) in joined:
                links.append({"building": entrance["name"], "end": name, "node": joined[index, name],
                              "x": round(float(end[name][0]), 2), "z": round(float(end[name][1]), 2),
                              "dx": round(float(end["along"][0]), 5), "dz": round(float(end["along"][1]), 5)})
    report = {
        "line": LINE_NAME, "service": SERVICE, "depth_m": DEPTH,
        "stations": [{
            "name": station["name"], "osm": station["osm"], "street": entrance["road"],
            "lot": {"x": entrance["x"], "z": entrance["z"], "angle": entrance["angle"]},
            "track_from_real_station_m": round(float(np.linalg.norm(end["track"] - [station["x"], station["z"]])), 1),
            "track_from_alignment_m": round(line.distance(Point(end["track"])), 1),
        } for station, entrance, end in zip(stations, entrances, ends)],
        "nodes": len(nodes), "segments": len(edges) + len(links),
        "tunnel_m": round(length, 1), "alignment_m": round(line.length, 1),
        "furthest_from_alignment_m": round(max(deviation), 1),
    }
    return {"nodes": nodes, "edges": edges, "links": links,
            "stations": [{"name": entrance["name"], "side": end["side"]} for entrance, end in zip(entrances, ends)],
            "line": line, "report": report}


def write_xml(parent, tunnel):
    """Add the tunnel to the plan as its own element, so the road audits never see it."""
    element = ET.SubElement(parent, "metro", {"name": LINE_NAME, "depth": str(DEPTH)})
    for item in tunnel["stations"]:
        ET.SubElement(element, "s", {"building": item["name"], "side": str(item["side"])})
    for item in tunnel["nodes"]:
        ET.SubElement(element, "n", {key: str(value) for key, value in item.items()})
    for a, b in tunnel["edges"]:
        ET.SubElement(element, "e", {"a": str(a), "b": str(b)})
    for item in tunnel["links"]:
        ET.SubElement(element, "l", {key: str(value) for key, value in item.items()})


def segments(tunnel):
    """The tunnel's segments as pairs of plan points, for drawing."""
    points = {item["id"]: (item["x"], item["z"]) for item in tunnel["nodes"]}
    return [(points[a], points[b]) for a, b in tunnel["edges"]]


def read_segments(element):
    """The same pairs, read back from a plan's <metro> element."""
    points = {item.get("id"): (float(item.get("x")), float(item.get("z"))) for item in element.iter("n")}
    return [(points[item.get("a")], points[item.get("b")]) for item in element.iter("e")]
