"""Prepare one connected, game-scale road representation, not individual traffic lanes."""
import heapq
import math
from collections import Counter, defaultdict, deque

from shapely.geometry import LineString, Point, Polygon
from shapely.ops import linemerge, substring, unary_union
from shapely.strtree import STRtree

from planning import features, local_geometry
from stations import STATIONS, plan_stations, water_union

ROAD_WIDTHS = {
    "street": 8, "collector": 8, "avenue": 16, "oneway": 8,
    "service": 5, "highway": 11, "ramp": 6, "rail": 5,
}
HIGHWAYS = {"motorway", "motorway_link", "trunk", "trunk_link"}
LOOP_HIGHWAYS = {"residential", "unclassified", "living_street", "service", "tertiary"}
PRIVATE_SERVICES = ("parking_aisle", "driveway", "drive-through")
# Two roads closer than this leave no depth between them for buildings.
NARROW_LOOP = 26
FREEWAY_KINDS = ("highway", "ramp")
# Divided roads that OSM maps as two carriageways. Their single GIS centerline
# would lie inside the carriageways and stack a Large Road into the freeway.
CARRIAGEWAY_ROADS = ("Central Expressway",)
# Overpass design, in meters. A deck clears the road below by CLEARANCE and
# neighboring roads descend from it at no more than one of DECK_SLOPES.
CLEARANCE = 7.0
DECK_SLOPES = (0.10, 0.14, 0.17, 0.20)
LOWEST_DECK = 1.5
HIGHEST_DECK = 40.0
# Edges that cross or nearly touch are joined into one junction when a node lies
# within JOIN_DISTANCE of the crossing; no joined piece is shorter than MIN_PIECE.
JOIN_DISTANCE = 14.0
MIN_PIECE = 8.0
TOUCH = 1.5
DEAD_END_REACH = 3.0
# A dead end heading at a road this close, within the cosine of 41 degrees, joins it.
DEAD_END_AHEAD = 16.0
DEAD_END_COS = 0.75
# Edges that meet at a junction never leave it closer together than this.
MIN_JUNCTION_ANGLE = math.radians(20)
# Where OpenStreetMap maps a railway=level_crossing within LEVEL_CROSSING_REACH of a
# road's crossing of the track, the road meets the track at grade (the genuine bridges
# are over 100 m from any). A track node within LEVEL_CROSSING_SLIDE of the crossing
# moves onto it rather than leave a stub of rail.
LEVEL_CROSSING_REACH = 30.0
LEVEL_CROSSING_SLIDE = 12.0
# A street bridge over a freeway-class road is one span with the bridges of the same
# street within SPAN_JOIN of it. Its deck is a straight chord of at least SPAN_MIN
# meters, and every vertex of the official centerline lies within SPAN_STRAIGHT of it.
BRIDGE_STREETS = ("primary", "secondary", "tertiary", "residential", "unclassified", "service")
SPAN_JOIN = 40.0
SPAN_MIN = 30.0
SPAN_STRAIGHT = 6.0
# Nodes at or beyond this distance from the center belong to the map edge.
BOUNDARY = 4700
# Vertices of different roads closer than this are one intersection.
WELD = 1.5
# Distance between neighboring map-edge connections on one side of the map.
EXIT_SPACING = 22.0
# Roads that carry traffic only from their first node to their last.
ONE_WAY = ("oneway", "highway", "ramp")
# A ramp the survey boundary cut short joins its carriageway no farther away than this.
RAMP_MERGE_REACH = 200.0
ABBREVIATIONS = {
    "N": "North", "S": "South", "E": "East", "W": "West", "St": "Street",
    "Ave": "Avenue", "Rd": "Road", "Blvd": "Boulevard", "Dr": "Drive",
    "Ct": "Court", "Ln": "Lane", "Pl": "Place", "Ter": "Terrace",
    "Cir": "Circle", "Wy": "Way", "Expy": "Expressway", "Pkwy": "Parkway",
    "Expwy": "Expressway", "Aly": "Alley",
}


def full_name(name):
    return " ".join(ABBREVIATIONS.get(part, part) for part in (name or "").split())


def parts(geometry):
    if geometry.geom_type == "LineString":
        return [geometry] if geometry.length > 0.1 else []
    return [part for item in getattr(geometry, "geoms", []) for part in parts(item)]


def components(nodes, roads, rail=False):
    adjacency = defaultdict(set)
    for road in roads:
        if (road["kind"] == "rail") != rail:
            continue
        adjacency[road["a"]].add(road["b"])
        adjacency[road["b"]].add(road["a"])
    unseen = set(adjacency)
    groups = []
    while unseen:
        group = {unseen.pop()}
        pending = list(group)
        while pending:
            for other in adjacency[pending.pop()]:
                if other in unseen:
                    unseen.remove(other)
                    group.add(other)
                    pending.append(other)
        groups.append(group)
    return sorted(groups, key=len, reverse=True)


def reachable_frontage(roads):
    forward, backward = defaultdict(set), defaultdict(set)
    for road in roads:
        if road["kind"] == "rail":
            continue
        a, b = road["a"], road["b"]
        forward[a].add(b)
        backward[b].add(a)
        if road["kind"] not in ONE_WAY:
            forward[b].add(a)
            backward[a].add(b)
    seed = max(forward, key=lambda n: len(forward[n]) + len(backward[n]))

    def visit(graph):
        found, pending = {seed}, [seed]
        while pending:
            for other in graph[pending.pop()]:
                if other not in found:
                    found.add(other)
                    pending.append(other)
        return found

    return visit(forward) & visit(backward)


def snap_surface_endpoints(records, tolerance=16):
    lines = [record["line"] for record in records]
    tree = STRtree(lines)
    adjusted = []
    for index, record in enumerate(records):
        coords = list(record["line"].coords)
        for end, neighbor in ((0, 1), (-1, -2)):
            point = Point(coords[end])
            choices = []
            dx, dz = coords[end][0] - coords[neighbor][0], coords[end][1] - coords[neighbor][1]
            length = math.hypot(dx, dz)
            for candidate in tree.query(point.buffer(tolerance)):
                candidate = int(candidate)
                if candidate == index:
                    continue
                line = lines[candidate]
                distance = point.distance(line)
                if distance < 0.02:
                    choices = [(0, point)]
                    break
                if distance > tolerance:
                    continue
                foot = line.interpolate(line.project(point))
                direction = (foot.x - point.x, foot.y - point.y)
                # Extend an approach into its intersection; do not jump sideways
                # into a neighboring parallel street.
                if length and (dx * direction[0] + dz * direction[1]) / (length * distance) < 0.4:
                    continue
                choices.append((distance, foot))
            if choices:
                _, foot = min(choices, key=lambda value: value[0])
                coords[end] = foot.coords[0]
        line = LineString(coords)
        if line.length > 0.1:
            adjusted.append({**record, "line": line})
    return adjusted


def can_weld(first, second, at_ends=True):
    """Whether two records may share a node.

    Roads at different levels do not connect where they merely cross. A freeway-class
    road never joins a surface road at another level, and two freeway-class roads at
    different levels join only where both end (OSM ways share their end nodes, so a
    stacked carriageway that passes through is a crossing rather than a junction).
    """
    freeway = (first["kind"] in FREEWAY_KINDS, second["kind"] in FREEWAY_KINDS)
    if (first.get("level") or 0) == (second.get("level") or 0) or not any(freeway):
        return True
    if freeway[0] != freeway[1]:
        return False
    return at_ends


def split_at_endpoints(records, tolerance=0.15):
    endpoints = [(Point(point), owner) for owner, record in enumerate(records) for point in (
        record["line"].coords[0], record["line"].coords[-1],
    )]
    tree = STRtree([point for point, _ in endpoints])
    result = []
    for record in records:
        line = record["line"]
        cuts = {0.0, line.length}
        for index in tree.query(line.buffer(tolerance)):
            point, owner = endpoints[int(index)]
            if line.distance(point) < tolerance and can_weld(record, records[owner], at_ends=False):
                cuts.add(line.project(point))
        cuts = sorted(cuts)
        for start, end in zip(cuts, cuts[1:]):
            if end - start > 0.15:
                result.append({**record, "line": substring(line, start, end)})
    return result


def simplify_graph(nodes, roads):
    adjacency = defaultdict(list)
    for index, road in enumerate(roads):
        adjacency[road["a"]].append(index)
        adjacency[road["b"]].append(index)

    def compatible(first, second):
        return all(first.get(key) == second.get(key) for key in ("kind", "name", "level"))

    def can_continue(node):
        edges = adjacency[node]
        if len(edges) != 2:
            return False
        first, second = (roads[i] for i in edges)
        if not compatible(first, second):
            return False
        if first["kind"] in ("oneway", "highway", "ramp"):
            return (first["a"] == node) != (second["a"] == node)
        return True

    consumed, result = set(), []
    for index, road in enumerate(roads):
        if index in consumed:
            continue
        chain = [road["a"], road["b"]]
        consumed.add(index)
        for reverse in (False, True):
            if reverse:
                chain.reverse()
            while can_continue(chain[-1]):
                candidates = [i for i in adjacency[chain[-1]] if i not in consumed]
                if not candidates:
                    break
                nxt = roads[candidates[0]]
                other = nxt["b"] if nxt["a"] == chain[-1] else nxt["a"]
                if other == chain[0]:
                    break
                chain.append(other)
                consumed.add(candidates[0])
        chain.reverse()
        line = LineString([nodes[node][:2] for node in chain]).simplify(3.5)
        original_start = nodes[road["a"]][:2]
        original_end = nodes[road["b"]][:2]
        if road["kind"] in ("oneway", "highway", "ramp") and line.project(Point(original_start)) > line.project(Point(original_end)):
            line = LineString(list(line.coords)[::-1])
        result.append({**road, "line": line})
    return result


def contract_junctions(nodes, roads, minimum=18):
    parent = {node: node for node in nodes}
    bounds = {node: (position[0], position[1], position[0], position[1]) for node, position in nodes.items()}
    members = {node: [node] for node in nodes}
    neighbors = defaultdict(set)
    for road in roads:
        neighbors[road["a"]].add(road["b"])
        neighbors[road["b"]].add(road["a"])

    def find(node):
        while parent[node] != node:
            parent[node] = parent[parent[node]]
            node = parent[node]
        return node

    for road in sorted(roads, key=lambda r: math.dist(nodes[r["a"]][:2], nodes[r["b"]][:2])):
        if road["kind"] in ("highway", "ramp", "rail"):
            continue
        a, b = find(road["a"]), find(road["b"])
        if a == b or math.dist(nodes[road["a"]][:2], nodes[road["b"]][:2]) >= minimum:
            continue
        merged = (
            min(bounds[a][0], bounds[b][0]), min(bounds[a][1], bounds[b][1]),
            max(bounds[a][2], bounds[b][2]), max(bounds[a][3], bounds[b][3]),
        )
        if math.hypot(merged[2] - merged[0], merged[3] - merged[1]) > 28:
            continue
        external = {find(other) for node in members[a] + members[b] for other in neighbors[node]} - {a, b}
        if len(external) > 8:
            continue
        parent[b] = a
        bounds[a] = merged
        members[a].extend(members.pop(b))
    output = {}
    for node, group in members.items():
        output[node] = [
            round(sum(nodes[n][0] for n in group) / len(group), 2),
            round(sum(nodes[n][1] for n in group) / len(group), 2),
            max(nodes[n][2] for n in group),
        ]
    result, seen = [], set()
    for road in roads:
        a, b = find(road["a"]), find(road["b"])
        if a == b:
            continue
        key = (min(a, b), max(a, b), road["kind"])
        if key in seen:
            continue
        seen.add(key)
        result.append({**road, "a": a, "b": b})
    return output, result


def loop_axis(polygon):
    """Width, length and centerline of the loop's minimum bounding rectangle."""
    corners = list(polygon.minimum_rotated_rectangle.exterior.coords)[:4]
    first, second = math.dist(corners[0], corners[1]), math.dist(corners[1], corners[2])
    ends = ((corners[1], corners[2]), (corners[3], corners[0])) if first >= second else (
        (corners[0], corners[1]), (corners[2], corners[3]))
    centers = [((a[0] + b[0]) / 2, (a[1] + b[1]) / 2) for a, b in ends]
    return min(first, second), max(first, second), LineString(centers)


def attach_to(point, lines, tree, tolerance=16):
    """Move an endpoint onto the nearest official centerline within tolerance."""
    point = Point(point)
    nearest = None
    for index in tree.query(point.buffer(tolerance)):
        distance = lines[int(index)].distance(point)
        if distance <= tolerance and (nearest is None or distance < nearest[0]):
            nearest = (distance, lines[int(index)])
    if nearest is None:
        return point.coords[0]
    return nearest[1].interpolate(nearest[1].project(point)).coords[0]


def touches(point, lines, tolerance=1):
    return any(line.distance(Point(point)) <= tolerance for line in lines)


def named_loops(osm_nodes, ways, bound, surface):
    """Add the named cul-de-sac loops that the municipal centerlines flatten into one chord or omit.

    A ring wide enough to build around keeps its circle and the way that reaches it. A loop only a
    few metres wide becomes one dead-end centerline, because two parallel roads that close
    together leave nothing to build between them."""
    rings = {}
    for osm_id, (refs, tags) in ways.items():
        if (len(refs) < 5 or refs[0] != refs[-1] or not tags.get("name") or
                tags.get("highway") not in LOOP_HIGHWAYS or tags.get("junction") == "roundabout" or
                tags.get("service") in PRIVATE_SERVICES or tags.get("access") == "no" or
                any(ref not in osm_nodes for ref in refs)):
            continue
        polygon = Polygon([osm_nodes[ref] for ref in refs])
        if polygon.is_valid and 90 <= polygon.exterior.length <= 420 and bound.contains(polygon):
            rings[osm_id] = polygon
    if not rings:
        return surface
    ring_nodes = defaultdict(list)
    for osm_id in rings:
        for ref in set(ways[osm_id][0]):
            ring_nodes[ref].append(osm_id)
    reaching = defaultdict(list)
    for osm_id, (refs, tags) in ways.items():
        if (osm_id in rings or refs[0] == refs[-1] or tags.get("highway") not in LOOP_HIGHWAYS or
                tags.get("service") in PRIVATE_SERVICES or tags.get("access") == "no" or
                not all(ref in osm_nodes for ref in refs)):
            continue
        for ref in (refs[0], refs[-1]):
            for ring_id in ring_nodes.get(ref, ()):
                # Unnamed stubs on a ring are parking and driveway aprons, not the street.
                if full_name(tags.get("name")) == full_name(ways[ring_id][1]["name"]):
                    reaching[ring_id].append((osm_id, ref))
    lines = [record["line"] for record in surface]
    tree = STRtree(lines)
    dropped, added = set(), []
    for osm_id, polygon in rings.items():
        name = full_name(ways[osm_id][1]["name"])
        kind = "service" if ways[osm_id][1]["highway"] == "service" else "street"
        boundary = polygon.exterior
        width, length, axis = loop_axis(polygon)
        entries = reaching.get(osm_id, [])
        access = [LineString([osm_nodes[ref] for ref in ways[way][0]]) for way, _ in entries]
        nearby = [int(i) for i in tree.query(unary_union([boundary, *access]).buffer(16))]
        # The municipal GIS draws a one-way loop as two parallel same-named lines.
        own = {
            i for i in nearby if surface[i]["name"] == name and
            lines[i].intersection(boundary.buffer(10)).length >= 0.75 * lines[i].length
        }
        foreign = [lines[i] for i in nearby if i not in own and lines[i].distance(boundary) < 8]
        if foreign and boundary.intersection(unary_union([line.buffer(8) for line in foreign])).length > 0.6 * boundary.length:
            continue
        if width < NARROW_LOOP:
            if length < 36:
                continue
            gone = dropped | own
            others = [lines[i] for i in nearby if i not in gone]
            if not others:
                continue
            others_tree = STRtree(others)
            coords = [attach_to(point, others, others_tree) for point in axis.coords]
            if LineString(coords).length < 30 or not any(touches(end, others) for end in (coords[0], coords[-1])):
                continue
            dropped |= own
            added.append({"line": LineString(coords), "kind": kind, "name": name, "osm": osm_id})
            continue
        # A wide one-way ring is already a working one-way loop in the official or OSM network.
        if not entries or ways[osm_id][1].get("oneway") not in (None, "no"):
            continue
        count = int(min(16, max(4, boundary.length // 24)))
        start = boundary.project(Point(osm_nodes[entries[0][1]]))
        points = [boundary.interpolate((start + boundary.length * i / count) % boundary.length).coords[0]
                  for i in range(count)]
        ring = LineString(points + [points[0]])
        # A same-named chord that ends inside the ring is the municipal shorthand for this circle.
        chords = {
            i for i in nearby
            if surface[i]["name"] == name and i not in own and lines[i].length < 400 and any(
                polygon.buffer(4).contains(Point(end)) for end in (lines[i].coords[0], lines[i].coords[-1]))
        }
        remaining = [lines[i] for i in nearby if i not in dropped | chords | own]
        if not remaining:
            continue
        remaining_tree = STRtree(remaining)
        covered = unary_union([line.buffer(5) for line in remaining])
        approaches = []
        for (way_id, _), way in zip(entries, access):
            for piece in parts(way.intersection(bound).difference(covered)):
                if piece.length < 8:
                    continue
                coords = list(piece.coords)
                for end in (0, -1):
                    if Point(coords[end]).distance(boundary) < 6:
                        coords[end] = ring.interpolate(ring.project(Point(coords[end]))).coords[0]
                    else:
                        coords[end] = attach_to(coords[end], remaining, remaining_tree)
                approaches.append({
                    "line": LineString(coords), "kind": kind,
                    "name": full_name(ways[way_id][1].get("name")), "osm": way_id,
                })
        if not any(touches(end, remaining) for item in approaches
                   for end in (item["line"].coords[0], item["line"].coords[-1])):
            continue
        dropped |= chords | own
        added.append({"line": ring, "kind": kind, "name": name, "osm": osm_id})
        added.extend(approaches)
    return [record for index, record in enumerate(surface) if index not in dropped] + added


def way_level(tags):
    """Vertical level of an OSM way: bridges and viaducts above ground, tunnels below."""
    level = 0
    for token in str(tags.get("layer", "")).replace(",", ";").split(";"):
        try:
            value = int(float(token))
        except ValueError:
            continue
        if abs(value) > abs(level):
            level = value
    if level == 0 and tags.get("bridge") not in (None, "no"):
        level = 1
    if level == 0 and tags.get("tunnel") not in (None, "no"):
        level = -1
    return level


def bridge_zones(osm_nodes, ways):
    """Named OSM street bridges; the official centerline of the same name is a bridge there."""
    shapes = defaultdict(list)
    for refs, tags in ways.values():
        if tags.get("highway") not in BRIDGE_STREETS:
            continue
        if tags.get("bridge") in (None, "no") or len(refs) < 2 or any(ref not in osm_nodes for ref in refs):
            continue
        shapes[full_name(tags.get("name"))].append(LineString([osm_nodes[ref] for ref in refs]).buffer(12))
    return {name: unary_union(items) for name, items in shapes.items()}


def street_key(name):
    """A street's name without its compass prefix: North and South Shoreline Boulevard are one street."""
    words = full_name(name).split()
    while len(words) > 1 and words[0] in ("North", "South", "East", "West"):
        words = words[1:]
    return " ".join(words)


def near_groups(lines, reach):
    """Indices of the lines, grouped into chains of lines no more than reach apart."""
    owner = list(range(len(lines)))

    def find(index):
        while owner[index] != index:
            owner[index] = owner[owner[index]]
            index = owner[index]
        return index

    for first in range(len(lines)):
        for second in range(first + 1, len(lines)):
            if lines[first].distance(lines[second]) <= reach:
                owner[find(second)] = find(first)
    groups = defaultdict(list)
    for index in range(len(lines)):
        groups[find(index)].append(index)
    return list(groups.values())


def bridge_spans(osm_nodes, ways):
    """Zones, by street, where an OSM street bridge passes over a freeway-class road.

    OpenStreetMap maps such a bridge as one way per carriageway, and the official
    centerline runs between them. Drawn flat it would meet the carriageways it passes
    over, so span_decks replaces it there with a deck at its own level.
    """
    freeways, streets = [], defaultdict(list)
    for refs, tags in ways.values():
        if len(refs) < 2 or any(ref not in osm_nodes for ref in refs):
            continue
        if tags.get("highway") in HIGHWAYS and way_level(tags) == 0:
            freeways.append(LineString([osm_nodes[ref] for ref in refs]))
        elif tags.get("highway") in BRIDGE_STREETS and tags.get("bridge") not in (None, "no") and street_key(tags.get("name")):
            streets[street_key(tags["name"])].append(LineString([osm_nodes[ref] for ref in refs]))
    freeway = unary_union(freeways)
    spans = defaultdict(list)
    for key, lines in streets.items():
        for group in near_groups(lines, SPAN_JOIN):
            members = [lines[index] for index in group]
            if any(line.crosses(freeway) for line in members):
                spans[key].append(unary_union([line.buffer(12, cap_style="flat") for line in members]))
    return spans


def span_decks(records, spans):
    """Draw the official centerline across each bridge span as one straight deck at level 1.

    Only a two-way street whose centerline runs as one straight line through the span is
    replaced. Returns the records and, for each replaced span, its street and length.
    """
    by_street = defaultdict(list)
    for index, record in enumerate(records):
        if record.get("level") is None and record["kind"] not in ONE_WAY and street_key(record["name"]):
            by_street[street_key(record["name"])].append(index)
    replaced, decks, applied = {}, [], []
    for key, zones in spans.items():
        for zone in zones:
            members = [index for index in by_street[key] if index not in replaced and records[index]["line"].intersects(zone)]
            runs = parts(linemerge([piece for index in members for piece in parts(records[index]["line"].intersection(zone))]))
            if len(runs) != 1:
                continue
            chord = LineString([runs[0].coords[0], runs[0].coords[-1]])
            if chord.length < SPAN_MIN or any(Point(point).distance(chord) > SPAN_STRAIGHT for point in runs[0].coords):
                continue
            main = max(members, key=lambda index: records[index]["line"].intersection(zone).length)
            for index in members:
                replaced[index] = [{**records[index], "line": piece} for piece in parts(records[index]["line"].difference(zone))]
            decks.append({
                "line": chord, "name": records[main]["name"], "osm": records[main]["osm"], "level": 1,
                "kind": max((records[index]["kind"] for index in members), key=lambda kind: SURFACE_RANK[kind]),
            })
            applied.append({"street": key, "length_m": round(chord.length)})
    kept = [piece for index, record in enumerate(records) for piece in replaced.get(index, [record])]
    return kept + decks, applied


def level_at(road, point, zones):
    if road.get("level") is not None:
        return road["level"]
    zone = zones.get(road["name"])
    return 1 if zone is not None and zone.distance(Point(point)) < 0.5 else 0


def edge_crossings(nodes, roads):
    """Crossings and touches between the chords of edges that share no node.

    A crossing is a touch when an end node of either edge lies within TOUCH of the
    meeting point, and dead when every such end node is a dead end.
    """
    chords = [LineString([nodes[road["a"]][:2], nodes[road["b"]][:2]]) for road in roads]
    degree = Counter(node for road in roads for node in (road["a"], road["b"]))
    tree = STRtree(chords)
    found = []
    for first_index, first in enumerate(chords):
        if first.length == 0:
            continue
        for second_index in sorted(int(item) for item in tree.query(first)):
            second = chords[second_index]
            if second_index <= first_index or second.length == 0:
                continue
            a, b = roads[first_index], roads[second_index]
            if {a["a"], a["b"]} & {b["a"], b["b"]}:
                continue
            hit = first.intersection(second)
            if hit.is_empty:
                continue
            point = hit if hit.geom_type == "Point" else hit.centroid
            (ax, az), (bx, bz) = first.coords[0], first.coords[-1]
            (cx, cz), (dx, dz) = second.coords[0], second.coords[-1]
            near = [node for node in (a["a"], a["b"], b["a"], b["b"])
                    if math.dist(nodes[node][:2], (point.x, point.y)) < TOUCH]
            found.append({
                "first": first_index, "second": second_index, "point": (point.x, point.y),
                "sine": abs((bx - ax) * (dz - cz) - (bz - az) * (dx - cx)) / (first.length * second.length),
                "t1": first.project(point) / first.length, "t2": second.project(point) / second.length,
                "touch": bool(near), "dead": bool(near) and all(degree[node] == 1 for node in near),
            })
    return found


def classify(roads, crossing, zones):
    """How two edges that meet without a shared node are resolved.

    Returns "join" for an intersection, "ignore" when nothing should change, and
    (upper, lower, clearance) when one edge has to pass over the other.
    """
    i, j, point = crossing["first"], crossing["second"], crossing["point"]
    a, b = roads[i], roads[j]
    clearance = CLEARANCE + (3.0 if crossing["sine"] < 0.5 else 0.0)
    if "rail" in (a["kind"], b["kind"]):
        if a["kind"] == b["kind"] or crossing["dead"]:
            return "ignore"
        return (j, i, clearance) if a["kind"] == "rail" else (i, j, clearance)
    freeway = (a["kind"] in FREEWAY_KINDS, b["kind"] in FREEWAY_KINDS)
    same = bool(a["name"]) and a["name"] == b["name"]
    level_a, level_b = level_at(a, point, zones), level_at(b, point, zones)
    if level_a != level_b:
        return (i, j, clearance) if level_a > level_b else (j, i, clearance)
    if crossing["touch"]:
        if not any(freeway) or all(freeway) or same or "ramp" in (a["kind"], b["kind"]):
            return "join"
        return "ignore"
    if not any(freeway) or same:
        return "join"
    if freeway[0] != freeway[1]:
        if "ramp" in (a["kind"], b["kind"]):
            return "join"
        return (j, i, clearance) if freeway[0] else (i, j, clearance)
    if a["kind"] != b["kind"]:
        return (i, j, clearance) if a["kind"] == "ramp" else (j, i, clearance)
    return (i, j, clearance) if str(a["osm"]) <= str(b["osm"]) else (j, i, clearance)


SURFACE_RANK = {"avenue": 5, "collector": 4, "street": 3, "service": 1}


def join_edges(nodes, roads, requests, moved=None):
    """Apply independent joins: ("cross", crossing), ("attach", node, edge) or ("reach", ...).

    A reach that moves a dead end records where it was in moved, so that the
    move can be undone if the road it reached is pruned later.
    """
    removed, added, remap, touched = set(), [], {}, set()
    degree = Counter(node for road in roads for node in (road["a"], road["b"]))
    spare = [max(nodes) + 1]

    def root(node):
        while node in remap:
            node = remap[node]
        return node

    def merge(first, second, involved):
        small, large = (first, second) if degree[first] <= degree[second] else (second, first)
        if degree[small] + degree[large] > 8:
            return False
        remap[small] = large
        degree[large] += degree[small]
        touched.update(involved)
        touched.update((small, large))
        return True

    def attach(hub, index):
        hub = root(hub)
        c, d = roads[index]["a"], roads[index]["b"]
        if hub in (c, d):
            return False
        here = nodes[hub][:2]
        first, second = math.dist(nodes[c][:2], here), math.dist(here, nodes[d][:2])
        if min(first, second) < MIN_PIECE:
            return merge(hub, c if first <= second else d, {hub, c, d})
        if degree[hub] + 2 > 8:
            return False
        removed.add(index)
        added.append({**roads[index], "a": c, "b": hub})
        added.append({**roads[index], "a": hub, "b": d})
        degree[hub] += 2
        touched.update((hub, c, d))
        return True

    def reach(hub, index, end, spot):
        """Join a dead end that points at a road: merge into its junction, or move onto the road."""
        hub = root(hub)
        c, d = roads[index]["a"], roads[index]["b"]
        if hub in (c, d):
            return False
        if end is not None:
            return merge(hub, end, {hub, c, d})
        if degree[hub] + 2 > 8:
            return False
        if moved is not None:
            moved.setdefault(hub, tuple(nodes[hub][:2]))
        nodes[hub][0], nodes[hub][1] = spot
        removed.add(index)
        added.append({**roads[index], "a": c, "b": hub})
        added.append({**roads[index], "a": hub, "b": d})
        degree[hub] += 2
        touched.update((hub, c, d))
        return True

    applied = 0
    for request in requests:
        if request[0] in ("attach", "reach"):
            hub, index = request[1], request[2]
            ends = {hub, roads[index]["a"], roads[index]["b"]}
            if index in removed or ends & touched:
                continue
            applied += attach(hub, index) if request[0] == "attach" else reach(hub, index, *request[3:])
            continue
        crossing = request[1]
        i, j = crossing["first"], crossing["second"]
        ends = {roads[i]["a"], roads[i]["b"], roads[j]["a"], roads[j]["b"]}
        if i in removed or j in removed or ends & touched:
            continue
        point = crossing["point"]
        hub = min(ends, key=lambda node: math.dist(nodes[node][:2], point))
        if math.dist(nodes[hub][:2], point) <= JOIN_DISTANCE:
            owner = i if hub in (roads[i]["a"], roads[i]["b"]) else j
            applied += attach(hub, j if owner == i else i)
            continue
        junction = spare[0]
        spare[0] += 1
        nodes[junction] = [round(point[0], 2), round(point[1], 2), 0.0]
        degree[junction] = 0
        applied += bool(attach(junction, i) and attach(junction, j))

    output, slot = [], {}
    for road in [road for index, road in enumerate(roads) if index not in removed] + added:
        a, b = root(road["a"]), root(road["b"])
        if a == b:
            continue
        surface = road["kind"] in SURFACE_RANK
        key = (min(a, b), max(a, b), "surface") if surface else (a, b, road["kind"])
        if key in slot:
            if surface and SURFACE_RANK[road["kind"]] > SURFACE_RANK[output[slot[key]]["kind"]]:
                output[slot[key]] = {**road, "a": a, "b": b}
            continue
        slot[key] = len(output)
        output.append({**road, "a": a, "b": b})
    return output, applied


def dead_end_requests(nodes, roads):
    """Dead ends that stop at, or point straight at, another road without joining it.

    A dead end within DEAD_END_REACH of a road joins it wherever it is. One further
    away, up to DEAD_END_AHEAD, joins only when it heads at the road: a carriageway
    that stops a few meters short of its junction is a gap; a side street that
    ends beside a parallel road is not. Streets and alleys do not reach across to
    a ramp; only freeway-class dead ends do.
    """
    chords = [LineString([nodes[road["a"]][:2], nodes[road["b"]][:2]]) for road in roads]
    tree = STRtree(chords)
    incident = defaultdict(list)
    for index, road in enumerate(roads):
        incident[road["a"]].append(index)
        incident[road["b"]].append(index)

    def crowded(end, back):
        """Whether an edge from end to back would lie along one already leaving end."""
        bearing = math.atan2(nodes[back][1] - nodes[end][1], nodes[back][0] - nodes[end][0])
        for other in incident[end]:
            far = roads[other]["b"] if roads[other]["a"] == end else roads[other]["a"]
            there = math.atan2(nodes[far][1] - nodes[end][1], nodes[far][0] - nodes[end][0])
            if abs((bearing - there + math.pi) % (2 * math.pi) - math.pi) < MIN_JUNCTION_ANGLE:
                return True
        return False

    requests = []
    for node, edges in incident.items():
        x, z, _ = nodes[node]
        own = roads[edges[0]]
        if len(edges) != 1 or max(abs(x), abs(z)) >= BOUNDARY or own["kind"] == "rail":
            continue
        back = own["b"] if own["a"] == node else own["a"]
        heading = math.atan2(z - nodes[back][1], x - nodes[back][0])
        point = Point(x, z)
        best = None
        for index in tree.query(point.buffer(DEAD_END_AHEAD)):
            index = int(index)
            other = roads[index]
            if node in (other["a"], other["b"]) or other["kind"] in ("rail", "highway"):
                continue
            distance = point.distance(chords[index])
            if distance <= DEAD_END_REACH and own["kind"] != "highway":
                if best is None or distance < best[0]:
                    best = (distance, ("attach", node, index))
                continue
            if other["kind"] == "ramp" and own["kind"] not in FREEWAY_KINDS:
                continue
            if (own.get("level") or 0) != (other.get("level") or 0):
                continue
            foot = chords[index].interpolate(chords[index].project(point))
            c, d = other["a"], other["b"]
            first, second = foot.distance(Point(nodes[c][:2])), foot.distance(Point(nodes[d][:2]))
            end = c if first <= second else d
            if min(first, second) < MIN_PIECE:
                target = Point(nodes[end][:2])
                if end == back or crowded(end, back):
                    continue
            else:
                end, target = None, foot
            gap = point.distance(target)
            ahead = ((target.x - x) * math.cos(heading) + (target.y - z) * math.sin(heading)) / gap if gap else 0
            if gap > DEAD_END_AHEAD or ahead < DEAD_END_COS or (best is not None and gap >= best[0]):
                continue
            best = (gap, ("reach", node, index, end, (round(target.x, 2), round(target.y, 2))))
        if best:
            requests.append(best[1])
    return requests


def drop_loose_ramps(nodes, roads):
    """Remove ramps that lead nowhere, back to the junction they leave from.

    Streets that met a ramp are pruned when they have no return route or lie beyond
    the clipped map. That leaves the ramp stopping at nothing, or a one-way ramp that
    traffic can enter but never leave (or leave but never enter). Such a ramp serves
    no road and no building, so it goes. Ramps that leave the map are untouched.
    """
    dropped = []
    while True:
        entering, leaving = Counter(), Counter()
        for road in roads:
            if road["kind"] == "rail":
                continue
            leaving[road["a"]] += 1
            entering[road["b"]] += 1
            if road["kind"] not in ONE_WAY:
                leaving[road["b"]] += 1
                entering[road["a"]] += 1
        loose = [
            road for road in roads if road["kind"] == "ramp" and any(
                not (entering[node] and leaving[node]) and max(abs(nodes[node][0]), abs(nodes[node][1])) < BOUNDARY
                for node in (road["a"], road["b"]))
        ]
        if not loose:
            return roads, dropped
        gone = {id(road) for road in loose}
        roads = [road for road in roads if id(road) not in gone]
        dropped.extend(loose)


def restore_dead_ends(nodes, roads, moved):
    """Put a dead end that moved onto a road back where it stood once that road is gone.

    Pruning can remove the road a dead end reached, leaving it displaced toward nothing.
    """
    degree = Counter(node for road in roads for node in (road["a"], road["b"]))
    for hub, home in moved.items():
        if degree[hub] == 1:
            nodes[hub][0], nodes[hub][1] = home


def connect_crossings(nodes, roads, zones):
    """Join flat crossings and loose dead ends; decks for separated crossings come later.

    Also returns where each dead end that moved onto a road stood before.
    """
    joined, moved = 0, {}
    for _ in range(16):
        requests = [
            ("cross", crossing) for crossing in edge_crossings(nodes, roads)
            if classify(roads, crossing, zones) == "join"
        ] + dead_end_requests(nodes, roads)
        roads, applied = join_edges(nodes, roads, requests, moved)
        joined += applied
        if not applied:
            break
    return roads, joined, moved


def level_crossings(nodes, roads, marks, zones):
    """Meet the railway at grade wherever OpenStreetMap maps a level crossing.

    The road and the track then share one node, which the game turns into a level
    crossing with barriers. A road over or under the railway stays a deck, and so does
    one that would cross a station's track. Returns the roads, how many crossings were
    made, and where a crossing was left as a deck.
    """
    made, declined, left = 0, set(), []
    for _ in range(64):
        found = None
        for crossing in edge_crossings(nodes, roads):
            first, second = crossing["first"], crossing["second"]
            if (roads[first]["kind"] == "rail") == (roads[second]["kind"] == "rail"):
                continue
            track, road = (first, second) if roads[first]["kind"] == "rail" else (second, first)
            point = crossing["point"]
            spot = (round(point[0]), round(point[1]))
            if spot in declined or roads[road]["kind"] in FREEWAY_KINDS or level_at(roads[road], point, zones) != 0:
                continue
            if min((math.dist(point, mark) for mark in marks), default=math.inf) > LEVEL_CROSSING_REACH:
                continue
            found = (track, road, point, spot)
            break
        if found is None:
            break
        track, road, point, spot = found
        rail, street = roads[track], roads[road]
        if rail.get("station"):
            declined.add(spot)
            left.append(list(spot))
            continue
        slid = None
        for end in sorted((rail["a"], rail["b"]), key=lambda node: math.dist(nodes[node][:2], point)):
            along = [edge for edge in roads if end in (edge["a"], edge["b"])]
            if (math.dist(nodes[end][:2], point) <= LEVEL_CROSSING_SLIDE and len(along) == 2 and
                    all(edge["kind"] == "rail" and not edge.get("station") for edge in along)):
                slid = end
                break
        replacement = {}
        if slid is None:
            slid = max(nodes) + 1
            nodes[slid] = [round(point[0], 2), round(point[1], 2), 0.0]
            replacement[track] = [{**rail, "b": slid}, {**rail, "a": slid}]
        else:
            nodes[slid][0], nodes[slid][1] = round(point[0], 2), round(point[1], 2)
        replacement[road] = [{**street, "b": slid}, {**street, "a": slid}]
        roads = [piece for index, edge in enumerate(roads) for piece in replacement.get(index, [edge])]
        made += 1
    return roads, made, left


def raise_overpasses(nodes, roads, zones):
    """Raise the span of the upper road at each separated crossing so it clears the lower one.

    The game bends an edge from one end node to the other with level tangents,
    so the deck height at fraction t is h0 * (1 - E) + h1 * E with
    E = 3t^2 - 2t^3. Only the ends of the upper edge are lifted; nodes are never
    placed over the road below, and roads beside the span descend at a bounded slope.
    """
    pinned = {node for road in roads if road["kind"] == "rail" for node in (road["a"], road["b"])}
    pinned |= {node for node, (x, z, _) in nodes.items() if max(abs(x), abs(z)) >= BOUNDARY}
    constraints = []
    for crossing in edge_crossings(nodes, roads):
        result = classify(roads, crossing, zones)
        if not isinstance(result, tuple):
            continue
        upper, lower, clearance = result
        first = upper == crossing["first"]
        constraints.append((upper, lower, crossing["t1"] if first else crossing["t2"],
                            crossing["t2"] if first else crossing["t1"], clearance, crossing["point"]))
    neighbors = defaultdict(list)
    for road in roads:
        if road["kind"] != "rail":
            length = math.dist(nodes[road["a"]][:2], nodes[road["b"]][:2])
            neighbors[road["a"]].append((road["b"], length))
            neighbors[road["b"]].append((road["a"], length))

    why = [""]

    def solve(slope, active):
        heights = defaultdict(float)
        touching = defaultdict(list)
        for k in active:
            for edge in constraints[k][:2]:
                for node in (roads[edge]["a"], roads[edge]["b"]):
                    touching[node].append(k)

        def at(edge, t):
            blend = t * t * (3 - 2 * t)
            return heights[roads[edge]["a"]] * (1 - blend) + heights[roads[edge]["b"]] * blend

        def lift(node, value):
            changed, stack = set(), [(node, value)]
            while stack:
                current, wanted = stack.pop()
                if wanted <= heights[current] + 1e-9:
                    continue
                if current in pinned or wanted > HIGHEST_DECK:
                    why[0] = "pinned" if current in pinned else "height"
                    return None
                heights[current] = wanted
                changed.add(current)
                for other, length in neighbors[current]:
                    stack.append((other, wanted - slope * length))
            return changed

        queue, queued, steps = deque(active), set(active), 0
        while queue:
            k = queue.popleft()
            queued.discard(k)
            steps += 1
            if steps > 200000:
                why[0] = "steps"
                return None, k
            upper, lower, t, t_lower, clearance, _ = constraints[k]
            deficit = at(lower, t_lower) + clearance - at(upper, t)
            if deficit <= 0.01:
                continue
            a, b = roads[upper]["a"], roads[upper]["b"]
            blend = t * t * (3 - 2 * t)
            if t <= 0.2 or (b in pinned and a not in pinned):
                targets = [(a, heights[a] + deficit / max(1 - blend, 0.05))]
            elif t >= 0.8 or (a in pinned and b not in pinned):
                targets = [(b, heights[b] + deficit / max(blend, 0.05))]
            else:
                targets = [(a, heights[a] + deficit), (b, heights[b] + deficit)]
            for node, wanted in targets:
                changed = lift(node, wanted)
                if changed is None:
                    return None, k
                for moved in changed:
                    for other in touching[moved]:
                        if other not in queued:
                            queued.add(other)
                            queue.append(other)
        return heights, None

    skipped, reasons = set(), {}
    heights = None
    for slope in DECK_SLOPES:
        heights, culprit = solve(slope, list(range(len(constraints))))
        if heights is not None:
            break
    else:
        while True:
            heights, culprit = solve(DECK_SLOPES[-1], [k for k in range(len(constraints)) if k not in skipped])
            if heights is not None:
                break
            skipped.add(culprit)
            reasons[culprit] = why[0]
    for node in nodes:
        height = heights.get(node, 0.0)
        nodes[node][2] = 0.0 if height < LOWEST_DECK else round(height, 2)

    def deck(edge, t):
        blend = t * t * (3 - 2 * t)
        return nodes[roads[edge]["a"]][2] * (1 - blend) + nodes[roads[edge]["b"]][2] * blend

    short = [k for k, (upper, lower, t, t_lower, clearance, _) in enumerate(constraints)
             if deck(upper, t) - deck(lower, t_lower) < clearance - 1.0]
    return {
        "overpass_crossings": len(constraints),
        "overpass_slope": slope,
        "overpass_unresolved": len(short),
        "overpass_unresolved_at": [
            [round(constraints[k][5][0]), round(constraints[k][5][1]), reasons.get(k, "short")] for k in short[:24]
        ],
        "overpass_nodes": sum(1 for position in nodes.values() if position[2] > 0),
        "overpass_max_height": max((position[2] for position in nodes.values()), default=0),
    }


def lift_decks(nodes, roads, zones):
    """Raise the overpasses, dropping any road that would then end above the ground.

    A road that crosses over another and stops just past it is lifted at its dead
    end, which would hang in the air with nothing to land on. Such a span reaches
    nothing, so it goes and the decks are solved again without it.
    """
    dropped = []
    while True:
        report = raise_overpasses(nodes, roads, zones)
        degree = Counter(node for road in roads for node in (road["a"], road["b"]))
        hanging = [
            road for road in roads if any(
                degree[node] == 1 and nodes[node][2] > 0 and max(abs(nodes[node][0]), abs(nodes[node][1])) < BOUNDARY
                for node in (road["a"], road["b"]))
        ]
        if not hanging:
            return roads, report, dropped
        gone = {id(road) for road in hanging}
        roads = [road for road in roads if id(road) not in gone]
        dropped.extend(hanging)


def cap_lengths(nodes, roads, longest=96):
    """Split edges longer than the game's comfortable segment length into equal pieces."""
    bounded = []
    for road in roads:
        a, b = nodes[road["a"]], nodes[road["b"]]
        count = max(1, math.ceil(math.dist(a[:2], b[:2]) / longest))
        previous = road["a"]
        for step in range(1, count + 1):
            current = road["b"] if step == count else max(nodes) + 1
            if step != count:
                nodes[current] = [round(a[i] + (b[i] - a[i]) * step / count, 2) for i in range(3)]
            bounded.append({**road, "a": previous, "b": current})
            previous = current
    return bounded


def edge_side(x, z):
    """The map edge, as an (axis, sign) pair, that a position near the border belongs to."""
    return (0, math.copysign(1, x)) if abs(x) > abs(z) else (1, math.copysign(1, z))


def make_road_network(osm_nodes, ways, boundary, bound, polygons, level_marks=()):
    zones = bridge_zones(osm_nodes, ways)
    spans = bridge_spans(osm_nodes, ways)
    surface = []
    for feature in features("street-centerlines"):
        tags = feature["properties"]
        if tags.get("FeatureRepresented") == "Direction" or tags.get("CENTERLINETYPE") == "Separated":
            continue
        road_class = tags.get("ROADCLASS")
        name = full_name(tags.get("FULLNAME"))
        if road_class in ("Highway", "Freeway", "Ramp", "Walkway") and name != "Foothill Expressway":
            continue
        if name in CARRIAGEWAY_ROADS:
            continue
        line = local_geometry(feature["geometry"]).intersection(bound)
        kind = "avenue" if road_class in ("Major Arterial", "Highway") else "collector" if road_class in ("Minor Arterial", "Collector") else "service" if road_class in ("Other", "Alley", "Service") else "street"
        if tags.get("ONEWAYDIR") in ("From-To", "To-From"):
            kind = "oneway"
        for piece in parts(line):
            if piece.is_ring and piece.length < 120:
                continue
            if tags.get("ONEWAYDIR") == "To-From":
                piece = LineString(list(piece.coords)[::-1])
            surface.append({
                "line": piece.simplify(2), "kind": kind,
                "name": name, "osm": "city-street-" + str(tags["OBJECTID"]),
            })
    surface = named_loops(osm_nodes, ways, bound, surface)
    official_tree = STRtree([record["line"] for record in surface])
    neighboring = []
    for osm_id, (refs, tags) in ways.items():
        highway = tags.get("highway")
        if highway not in ("primary", "primary_link", "secondary", "secondary_link", "tertiary",
                           "tertiary_link", "residential", "unclassified", "living_street", "service", "track"):
            continue
        if tags.get("service") in ("parking_aisle", "driveway", "drive-through") or tags.get("access") == "no":
            continue
        if len(refs) < 2 or any(ref not in osm_nodes for ref in refs):
            continue
        if tags.get("oneway") == "-1":
            refs = refs[::-1]
        line = LineString([osm_nodes[ref] for ref in refs]).intersection(bound)
        if line.is_empty:
            continue
        name = full_name(tags.get("name"))
        nearby = [surface[int(i)] for i in official_tree.query(line.buffer(40))]
        coverage = unary_union([
            record["line"].buffer(35 if name and name == record["name"] else 14)
            for record in nearby
        ])
        kind = "avenue" if highway in ("primary", "primary_link") else (
            "collector" if highway.startswith("secondary") else "service" if highway in ("service", "track") else "street")
        if tags.get("oneway") in ("yes", "1", "-1") or tags.get("junction") == "roundabout":
            kind = "oneway"
        for piece in parts(line.difference(coverage)):
            if piece.length < 28:
                continue
            coords = list(piece.coords)
            for end in (0, -1):
                point = Point(coords[end])
                connections = []
                for record in nearby:
                    if name and name == record["name"] and point.distance(record["line"]) <= 35.1:
                        foot = record["line"].interpolate(record["line"].project(point))
                        connections.append((point.distance(foot), foot))
                if connections:
                    coords[end] = min(connections, key=lambda value: value[0])[1].coords[0]
            neighboring.append({
                "line": LineString(coords), "kind": kind, "name": name, "osm": osm_id,
                "level": way_level(tags),
            })
    # The municipal GIS does not cover every neighboring town. Use actual OSM
    # streets only where there is no corresponding official representation.
    surface.extend(neighboring)
    surface, decks = span_decks(snap_surface_endpoints(surface), spans)
    surface = split_at_endpoints(surface, WELD)
    surface_tree = STRtree([record["line"] for record in surface])
    highway_records, rail_records = [], []
    highway_refs, rail_refs = Counter(), Counter()
    for refs, tags in ways.values():
        if tags.get("highway") in HIGHWAYS:
            highway_refs.update(set(refs))
        if tags.get("railway") == "rail" and tags.get("service") not in ("siding", "spur", "yard"):
            rail_refs.update(set(refs))
    for osm_id, (refs, tags) in ways.items():
        if len(refs) < 2 or any(ref not in osm_nodes for ref in refs):
            continue
        highway, railway = tags.get("highway"), tags.get("railway")
        if highway not in HIGHWAYS and not (railway == "rail" and tags.get("service") not in ("siding", "spur", "yard")):
            continue
        if tags.get("oneway") == "-1":
            refs = refs[::-1]
        kind = "rail" if railway == "rail" else "ramp" if highway.endswith("_link") else "highway"
        usage = rail_refs if kind == "rail" else highway_refs
        anchors = [0] + [i for i in range(1, len(refs) - 1) if usage[refs[i]] > 1] + [len(refs) - 1]
        for start, finish in zip(anchors, anchors[1:]):
            line = LineString([osm_nodes[n] for n in refs[start:finish + 1]]).intersection(bound)
            for piece in parts(line):
                coords = list(piece.simplify(2.5).coords)
                if kind == "ramp":
                    for end, ref in ((0, refs[start]), (-1, refs[finish])):
                        if highway_refs[ref] != 1:
                            continue
                        point = Point(coords[end])
                        nearest = surface[int(surface_tree.nearest(point))]["line"]
                        if nearest.distance(point) < 60:
                            coords[end] = nearest.interpolate(nearest.project(point)).coords[0]
                record = {
                    "line": LineString(coords), "kind": kind,
                    "name": tags.get("name", tags.get("ref", "")), "osm": osm_id,
                    "level": 0 if kind == "rail" else way_level(tags),
                }
                (rail_records if kind == "rail" else highway_records).append(record)
    # The first vertex placed at an intersection fixes its position. Freeways go
    # first so that surface streets weld onto them; the other order lets a street
    # drag one carriageway end out of reach of its twin and leaves a gap.
    records = sorted(split_at_endpoints(surface + highway_records, WELD),
                     key=lambda record: record["kind"] not in FREEWAY_KINDS) + rail_records
    nodes, roads, cells, members = {}, [], defaultdict(list), defaultdict(list)

    def vertex(point, record, end):
        """One node per intersection: vertices within WELD of an existing node share it."""
        rail = record["kind"] == "rail"
        cx, cz = int(point[0] // 2), int(point[1] // 2)
        best = None
        for gx in (cx - 1, cx, cx + 1):
            for gz in (cz - 1, cz, cz + 1):
                for identifier in cells[(gx, gz, rail)]:
                    distance = math.dist(point, nodes[identifier][:2])
                    if distance <= WELD and (best is None or distance < best[0]) and all(
                        can_weld(record, other, end and other_end) for other, other_end in members[identifier]
                    ):
                        best = (distance, identifier)
        if best:
            members[best[1]].append((record, end))
            return best[1]
        identifier = len(nodes) + 1
        nodes[identifier] = [round(point[0], 2), round(point[1], 2), 0.0]
        cells[(cx, cz, rail)].append(identifier)
        members[identifier].append((record, end))
        return identifier

    for record in records:
        coords = list(record["line"].coords)
        for position, (a, b) in enumerate(zip(coords, coords[1:])):
            if math.dist(a, b) < 0.15:
                continue
            ia = vertex(a, record, position == 0)
            ib = vertex(b, record, position == len(coords) - 2)
            if ia != ib:
                roads.append({key: record.get(key) for key in ("kind", "name", "osm", "level")} | {"a": ia, "b": ib})

    # The native Train Track already carries both directions. Select one
    # continuous surveyed alignment instead of importing both physical rails.
    rail_groups = components(nodes, roads, rail=True)
    if not rail_groups:
        raise ValueError("The surveyed Caltrain corridor is missing")
    rail_group = rail_groups[0]
    west = min(rail_group, key=lambda node: nodes[node][0])
    east = max(rail_group, key=lambda node: nodes[node][0])
    rail_edges = defaultdict(list)
    for road in roads:
        if road["kind"] != "rail":
            continue
        for a, b in ((road["a"], road["b"]), (road["b"], road["a"])):
            rail_edges[a].append((b, math.dist(nodes[a][:2], nodes[b][:2]), road))
    distance, previous, pending = {west: 0}, {}, [(0, west)]
    while pending:
        cost, node = heapq.heappop(pending)
        if cost != distance[node]:
            continue
        if node == east:
            break
        for other, length, road in rail_edges[node]:
            value = cost + length
            if value < distance.get(other, math.inf):
                distance[other] = value
                previous[other] = (node, road)
                heapq.heappush(pending, (value, other))
    route = []
    current = east
    while current != west:
        before, road = previous[current]
        route.append({**road, "a": before, "b": current})
        current = before
    roads = [road for road in roads if road["kind"] != "rail"] + route
    chains = simplify_graph(nodes, roads)
    rebuilt_nodes, rebuilt_roads, rebuilt_lookup = {}, [], {}
    for record in chains:
        line = record["line"]
        chain = []
        coords = list(line.coords)
        for a, b in zip(coords, coords[1:]):
            count = max(1, math.ceil(math.dist(a, b) / 88))
            for step in range(count + 1):
                point = (a[0] + (b[0] - a[0]) * step / count, a[1] + (b[1] - a[1]) * step / count)
                key = (round(point[0], 2), round(point[1], 2), record["kind"] == "rail")
                if key not in rebuilt_lookup:
                    identifier = len(rebuilt_lookup) + 1
                    rebuilt_lookup[key] = identifier
                    rebuilt_nodes[identifier] = [key[0], key[1], 0.0]
                identifier = rebuilt_lookup[key]
                if chain and chain[-1] != identifier:
                    rebuilt_roads.append({key: record.get(key) for key in ("kind", "name", "osm", "level")} | {"a": chain[-1], "b": identifier})
                chain.append(identifier)
    nodes, roads = contract_junctions(rebuilt_nodes, rebuilt_roads)
    roads = cap_lengths(nodes, roads)
    roads, stations = plan_stations(nodes, roads, ROAD_WIDTHS, bound, water_union(polygons),
                                    {osm: osm_nodes[osm] for osm, _ in STATIONS})
    roads, planarized, moved = connect_crossings(nodes, roads, zones)
    roads = cap_lengths(nodes, roads)
    roads, crossed, unjoined = level_crossings(nodes, roads, level_marks, zones)
    roads = cap_lengths(nodes, roads)
    groups = components(nodes, roads)
    retained = groups[0]
    omitted = [road for road in roads if road["kind"] != "rail" and road["a"] not in retained]
    roads = [road for road in roads if road["kind"] == "rail" or road["a"] in retained]
    reachable = reachable_frontage(roads)
    stranded = [
        road for road in roads if road["kind"] not in ("rail", "highway", "ramp") and
        (road["a"] not in reachable or road["b"] not in reachable)
    ]
    roads = [
        road for road in roads if road["kind"] in ("rail", "highway", "ramp") or
        (road["a"] in reachable and road["b"] in reachable)
    ]
    connected = components(nodes, roads)[0]
    isolated_highways = [
        road for road in roads if road["kind"] != "rail" and road["a"] not in connected
    ]
    roads = [road for road in roads if road["kind"] == "rail" or road["a"] in connected]
    roads, loose_ramps = drop_loose_ramps(nodes, roads)
    restore_dead_ends(nodes, roads, moved)
    for road in roads:
        road["frontage"] = int(road["kind"] not in ("rail", "highway", "ramp") and
                               road["a"] in reachable and road["b"] in reachable)
    roads, overpasses, overhangs = lift_decks(nodes, roads, zones)
    degree = Counter(node for road in roads for node in (road["a"], road["b"]))
    exits = []
    for road in list(roads):
        if road["kind"] not in ("highway", "rail"):
            continue
        for endpoint, before in ((road["a"], True), (road["b"], False)):
            x, z, _ = nodes[endpoint]
            if degree[endpoint] != 1 or max(abs(x), abs(z)) < 4740:
                continue
            side = edge_side(x, z)
            exits.append({"road": road, "node": endpoint, "before": before, "side": side,
                          "lateral": z if side[0] == 0 else x})
    # The survey boundary can cut a ramp off short of the carriageway it joins.
    stubs = [
        {"road": road, "node": endpoint, "outbound": endpoint == road["b"], "side": edge_side(*nodes[endpoint][:2])}
        for road in roads if road["kind"] == "ramp"
        for endpoint in (road["a"], road["b"])
        if degree[endpoint] == 1 and max(abs(nodes[endpoint][0]), abs(nodes[endpoint][1])) >= 4740
    ]
    # Two map-edge connections closer together than their buildings are wide
    # leave one of the carriageways without a connection building.
    for side in {item["side"] for item in exits}:
        last = None
        for item in sorted((item for item in exits if item["side"] == side), key=lambda item: item["lateral"]):
            if last is not None and item["lateral"] - last < EXIT_SPACING:
                item["lateral"] = last + EXIT_SPACING
            last = item["lateral"]
    connectors = []
    for item in exits:
        road, endpoint, before, side = item["road"], item["node"], item["before"], item["side"]
        x, z, _ = nodes[endpoint]
        target = (math.copysign(8640, x), item["lateral"]) if side[0] == 0 else (item["lateral"], math.copysign(8640, z))
        count = math.ceil(math.dist((x, z), target) / 88)
        previous = endpoint
        for step in range(1, count + 1):
            identifier = max(nodes) + 1
            fraction = step / count
            nodes[identifier] = [round(x + (target[0] - x) * fraction, 2), round(z + (target[1] - z) * fraction, 2), 0]
            a, b = (identifier, previous) if before else (previous, identifier)
            roads.append({**road, "a": a, "b": b, "frontage": 0, "osm": "synthetic-outside-connection"})
            if step == 1:
                item["first"] = identifier
            previous = identifier
        connectors.append(previous)
    # An on-ramp flows out to the carriageway that leaves the map; an off-ramp starts from the one that arrives.
    for stub in stubs:
        x, z, _ = nodes[stub["node"]]
        reach, nearest = min(
            ((math.dist((x, z), nodes[item["first"]][:2]), item) for item in exits
             if item["road"]["kind"] == "highway" and item["side"] == stub["side"] and item["before"] != stub["outbound"]),
            key=lambda choice: choice[0], default=(math.inf, None))
        if reach > RAMP_MERGE_REACH:
            raise ValueError(f"Ramp cut off by the survey boundary at ({x:.0f}, {z:.0f}) has no highway to join")
        a, b = (stub["node"], nearest["first"]) if stub["outbound"] else (nearest["first"], stub["node"])
        roads.extend(cap_lengths(nodes, [{**stub["road"], "a": a, "b": b, "frontage": 0,
                                          "osm": "synthetic-outside-connection"}]))
    used = {node for road in roads for node in (road["a"], road["b"])}
    nodes = {node: position for node, position in nodes.items() if node in used}
    degree = Counter(node for road in roads for node in (road["a"], road["b"]))
    if max(degree.values()) > 8:
        raise ValueError(f"Native road junction exceeds eight connections: {degree.most_common(5)}")
    report = {
        "surface_source": "City GIS Road representation; OSM fills neighboring streets and unmapped gaps",
        "supplementary_osm_street_parts": len(neighboring),
        "highway_rail_source": "OpenStreetMap",
        "components_before_pruning": len(groups),
        "omitted_disconnected_segments": len(omitted),
        "omitted_disconnected_names": sorted({road["name"] for road in omitted if road["name"]}),
        "omitted_local_segments_without_return_routes": len(stranded),
        "omitted_nonreturning_names": sorted({road["name"] for road in stranded if road["name"]}),
        "omitted_isolated_highway_segments": len(isolated_highways),
        "omitted_loose_ramp_segments": len(loose_ramps),
        "ramps_merged_at_survey_edge": len(stubs),
        "omitted_overhang_segments": len(overhangs),
        "road_components": len(components(nodes, roads)),
        "rail_components": len(components(nodes, roads, rail=True)),
        "usable_frontage_segments": sum(road["frontage"] for road in roads),
        "planarized_crossings": planarized,
        "level_crossings": crossed,
        "level_crossings_left_as_decks": unjoined,
        "bridge_span_decks": decks,
        "nodes": len(nodes), "segments": len(roads), "outside_connections": len(connectors),
        "inline_stations": [
            {key: station[key] for key in ("name", "displacement_m", "clip_m", "removed_streets", "interior_edges")}
            for station in stations
        ],
    } | overpasses
    return nodes, roads, connectors, report, stations
