"""Official city zoning, with general-plan context for planned communities."""
import json
import numpy as np
from shapely import contains_xy
from shapely.geometry import shape
from shapely.ops import transform
from shapely.strtree import STRtree

from fetch_geography import CENTER_LAT, CENTER_LON, METERS_LAT, METERS_LON, ROOT


def local_geometry(geometry):
    return transform(
        lambda x, y: (
            (np.asarray(x) - CENTER_LON) * METERS_LON,
            (np.asarray(y) - CENTER_LAT) * METERS_LAT,
        ),
        shape(geometry),
    )


def features(name):
    path = ROOT / "data" / "planning" / f"{name}.geojson"
    if not path.exists():
        raise FileNotFoundError(f"{path}: run scripts/fetch_geography.py --planning-only")
    return json.loads(path.read_text())["features"]


def permitted_kind(current, zoning, general_plan):
    zone = zoning.get("ZONECLASS", "")
    subarea = (zoning.get("PRECPL_SUB") or "").lower()
    plan = general_plan.get("LANDUSECODE", "")
    if zone in ("R1", "R2", "RMH"):
        return "residential"
    if zone in ("R3", "R4"):
        return "residential_high"
    if zone == "CO":
        return "office"
    if zone in ("CN", "CS"):
        return "commercial"
    if zone == "MM":
        return "industry"
    if zone == "ML":
        return "industry" if current == "industry" and plan in ("OI-GI", "C-I/RC") else "office"
    if zone in ("A", "F", "PF"):
        return None
    if zone == "CRA":
        return current if current != "industry" else "commercial"
    if zone == "P":
        if "residential-only" in subarea:
            return "residential_high"
        if "employment character" in subarea:
            return "office"
        if plan in ("P-I", "P-N", "P-R"):
            return None
        if plan in ("R-1LD", "R-2MLD", "R-MBL"):
            return "residential"
        if plan.startswith("R-"):
            return "residential_high"
        if plan in ("OI-1", "OI-2"):
            return "office"
        if plan == "OI-GI":
            return "industry"
        if plan in ("C-G", "C-N"):
            return "commercial"
        if plan == "C-I/RC":
            return current if current in ("industry", "commercial") else "commercial"
        if plan.startswith("MU-"):
            return "office" if current == "industry" else current
    return current


# ItemClass.Zone values of the native zone types, in the order the game declares them.
ZONE_VALUES = {"residential": 2, "residential_high": 3, "commercial": 4,
               "commercial_high": 5, "industry": 6, "office": 7}


def open_land_kind(zoning, general_plan):
    """What unbuilt land in an official zone may grow into; None keeps it unzoned."""
    zone = zoning.get("ZONECLASS", "")
    plan = general_plan.get("LANDUSECODE", "")
    subarea = (zoning.get("PRECPL_SUB") or "").lower()
    if zone == "ML":
        return "industry" if plan in ("OI-GI", "C-I/RC") else "office"
    if zone == "CRA":
        return "commercial"
    if zone == "P" and plan.startswith("MU-") and not (
            "residential-only" in subarea or "employment character" in subarea):
        return "commercial"
    return permitted_kind(None, zoning, general_plan)


class Planning:
    def __init__(self):
        self.layers = {}
        for name in ("zoning", "general-plan"):
            records = features(name)
            geometries = [local_geometry(record["geometry"]).buffer(0) for record in records]
            self.layers[name] = (records, geometries, STRtree(geometries))

    def at(self, name, point):
        records, geometries, tree = self.layers[name]
        matches = [int(i) for i in tree.query(point) if geometries[int(i)].covers(point)]
        if not matches:
            return {}
        index = min(matches, key=lambda i: geometries[i].area)
        return records[index]["properties"]

    def classify(self, current, point):
        zoning = self.at("zoning", point)
        general = self.at("general-plan", point)
        kind = permitted_kind(current, zoning, general)
        return kind, {
            "zoneCode": zoning.get("ZONELABEL") or zoning.get("ZONECLASS") or "",
            "zoneClass": zoning.get("ZONECLASS") or "",
            "zoneId": str(zoning.get("OBJECTID", "")),
            "planSubarea": zoning.get("PRECPL_SUB") or "",
            "generalPlan": general.get("LANDUSECODE") or "",
        }

    def write_native_grid(self, path, target_path, unzoned=()):
        """Write the two 1200 x 1200 native zoning rasters (8 m cells, one byte each, row-major).

        path holds the zone types the official map allows, as bits of ItemClass.Zone values.
        target_path holds the zone type unbuilt land should get, or 0 to leave it unzoned.
        unzoned lists geometries (such as an airfield) where no zone is allowed whatever the official map says.
        Returns the number of target cells per zone type.
        """
        kinds = ZONE_VALUES
        grid = np.full((1200, 1200), sum(1 << value for value in kinds.values()), dtype=np.uint8)
        target = np.zeros(grid.shape, dtype=np.uint8)
        general = np.full(grid.shape, "", dtype="<U32")

        def window(geometry):
            minx, minz, maxx, maxz = geometry.bounds
            x0, z0 = max(0, int((minx + 4800) // 8)), max(0, int((minz + 4800) // 8))
            x1, z1 = min(1200, int((maxx + 4800) // 8) + 1), min(1200, int((maxz + 4800) // 8) + 1)
            xs, zs = np.meshgrid(-4796 + np.arange(x0, x1) * 8, -4796 + np.arange(z0, z1) * 8)
            return (slice(z0, z1), slice(x0, x1)), contains_xy(geometry, xs, zs)

        for layer in ("general-plan", "zoning"):
            records, geometries, _ = self.layers[layer]
            for index in sorted(range(len(records)), key=lambda i: geometries[i].area, reverse=True):
                geometry, properties = geometries[index], records[index]["properties"]
                area, mask = window(geometry)
                if not mask.any():
                    continue
                if layer == "general-plan":
                    general[area][mask] = properties.get("LANDUSECODE") or ""
                    continue
                for code in np.unique(general[area][mask]):
                    plan = {"LANDUSECODE": str(code)}
                    allowed = sum(1 << value for kind, value in kinds.items()
                                  if permitted_kind(kind, properties, plan) == kind)
                    here = mask & (general[area] == code)
                    grid[area][here] = allowed
                    target[area][here] = kinds.get(open_land_kind(properties, plan), 0)
        for geometry in unzoned:
            area, mask = window(geometry)
            grid[area][mask] = 0
            target[area][mask] = 0
        grid.tofile(path)
        target.tofile(target_path)
        return {kind: int((target == value).sum()) for kind, value in kinds.items()}
