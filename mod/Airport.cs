using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    // The airport at Moffett Federal Airfield. AddAirport puts the plan's access road, flight path and native
    // Airport into a saved city for the fast "airport" test; a full build creates the same plan elements in its
    // ordinary road and building batches. AuditAirport and SampleAirport only read the simulation: they record
    // what the game built from the plan and which planes serve it.
    internal static partial class CityBuilder
    {
        private static bool IsAirportBuilding(global::Building building)
        {
            TransportStationAI station = building.Info == null ? null : building.Info.m_buildingAI as TransportStationAI;
            return (building.m_flags & global::Building.Flags.Created) != 0 && station != null &&
                station.m_transportInfo != null &&
                station.m_transportInfo.m_transportType == TransportInfo.TransportType.Airplane;
        }

        // The saved city's own node at a planned junction; creating a second one would leave the roads unconnected.
        private static ushort ExistingRoadNode(float x, float z)
        {
            NetManager net = Singleton<NetManager>.instance;
            ushort found = 0;
            float nearest = 9f;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || node.Info == null ||
                    !(node.Info.m_netAI is RoadBaseAI)) continue;
                float dx = node.m_position.x - x, dz = node.m_position.z - z;
                float distance = dx * dx + dz * dz;
                if (distance >= nearest) continue;
                found = (ushort)i;
                nearest = distance;
            }
            if (found == 0) throw new InvalidOperationException("The city has no road node at " + x + ", " + z);
            return found;
        }

        // Adds the airport of the plan to a saved city that was built without it: the roads first, so the
        // runway finds the flight path when the Airport is placed, then the Airport with its Apron and a power
        // line from the grid. Its link to the outside connection needs a later tick (RefreshStationConnections).
        public static void AddAirport()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to add an airport to an unrelated city");
            if (!CorrectedPlan) throw new InvalidOperationException("The city plan predates the airport");
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
                if (IsAirportBuilding(buildings.m_buildings.m_buffer[i]))
                    throw new InvalidOperationException("The city already has an airport");
            XmlDocument document = Plan();
            Dictionary<int, XmlNode> sourceNodes = new Dictionary<int, XmlNode>();
            foreach (XmlNode node in document.SelectNodes("/city/nodes/n")) sourceNodes[Integer(node, "id")] = node;
            List<XmlNode> roads = new List<XmlNode>();
            foreach (XmlNode road in document.SelectNodes(
                "/city/roads/r[@kind='airpath' or @osm='synthetic-airport-access']")) roads.Add(road);
            List<XmlNode> airports = new List<XmlNode>();
            foreach (XmlNode airport in document.SelectNodes("/city/buildings/b[@kind='airport']")) airports.Add(airport);
            if (roads.Count == 0 || airports.Count == 0)
                throw new InvalidOperationException("The city plan has no airport");
            HashSet<XmlNode> airportRoads = new HashSet<XmlNode>(roads);
            HashSet<int> airportNodes = new HashSet<int>();
            foreach (XmlNode road in roads)
            {
                airportNodes.Add(Integer(road, "a"));
                airportNodes.Add(Integer(road, "b"));
            }
            // Junctions with the existing street network already exist in the saved city.
            HashSet<int> shared = new HashSet<int>();
            foreach (XmlNode road in document.SelectNodes("/city/roads/r[not(@station)]"))
            {
                if (airportRoads.Contains(road)) continue;
                int a = Integer(road, "a"), b = Integer(road, "b");
                if (airportNodes.Contains(a)) shared.Add(a);
                if (airportNodes.Contains(b)) shared.Add(b);
            }
            foreach (int id in airportNodes)
                if (!shared.Contains(id) && nodes.ContainsKey(id))
                    throw new InvalidOperationException("Airport node " + id + " was already created");
            foreach (int id in shared)
                nodes[id] = ExistingRoadNode(Number(sourceNodes[id], "x"), Number(sourceNodes[id], "z"));
            CreateRoads(roads, sourceNodes, 0, roads.Count);
            CreateBuildings(airports, 0, airports.Count);
            ConnectPowerSupply(true);
            FinalizeImportedConstruction();
            Bootstrap.Log("Added the airport: roads=" + roads.Count + ", sharedJunctions=" + shared.Count +
                ", buildings=" + airports.Count);
        }

        // Writes airport-audit.tsv (and the outside-connection report beside it) and returns the number of
        // faults: no airport or Apron, a notice on either, no power, water or road access, or a connection
        // whose path was not found.
        public static int AuditAirport(string filename, string outsideFilename)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            InstanceManager instances = Singleton<InstanceManager>.instance;
            List<string> rows = new List<string> { "kind\tid\tname\tposition\tdetail" };
            int airports = 0, faults = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if (!IsAirportBuilding(building)) continue;
                airports++;
                TransportStationAI station = (TransportStationAI)building.Info.m_buildingAI;
                string name = instances.GetName(new InstanceID { Building = (ushort)i });
                bool powered, water, sewage;
                byte pollution;
                Singleton<ElectricityManager>.instance.CheckElectricity(building.m_position, out powered);
                Singleton<WaterManager>.instance.CheckWater(building.m_position, out water, out sewage, out pollution);
                int failed, waiting;
                int links = StationConnectionNodes((ushort)i, out failed, out waiting);
                int own = 0;
                ushort vehicle = building.m_ownVehicles;
                for (int guard = 0; vehicle != 0 && guard < 16384; guard++)
                {
                    own++;
                    vehicle = Singleton<VehicleManager>.instance.m_vehicles.m_buffer[vehicle].m_nextOwnVehicle;
                }
                NetInfo access = building.m_accessSegment == 0 ? null : net.m_segments.m_buffer[building.m_accessSegment].Info;
                rows.Add("airport\t" + i + "\t" + name + "\t" + building.m_position + "\tmodel=" + building.Info.name +
                    ";flags=" + building.m_flags + ";problems=" + building.m_problems +
                    ";access=" + building.m_accessSegment + "(" + (access == null ? "none" : access.name) + ")" +
                    ";powered=" + powered + ";water=" + water + ";sewage=" + sewage +
                    ";electricityBuffer=" + building.m_electricityBuffer + ";waterBuffer=" + building.m_waterBuffer +
                    ";sewageBuffer=" + building.m_sewageBuffer + ";productionRate=" + building.m_productionRate +
                    ";lineInfo=" + (station.m_transportLineInfo == null ? "none" : station.m_transportLineInfo.name) +
                    ";transport=" + station.m_transportInfo.name + ";connectionNodes=" + links +
                    ";waitingNodes=" + waiting + ";failedSegments=" + failed + ";ownVehicles=" + own +
                    ";intercityPlanes=" + IntercityVehicles((ushort)i, VehicleInfo.VehicleType.Plane));
                if (!powered || !water || !sewage || building.m_accessSegment == 0 || building.m_problems.IsNotNone ||
                    station.m_transportLineInfo == null || links == 0 || failed != 0) faults++;
                int aprons = 0;
                ushort apron = building.m_subBuilding;
                for (int guard = 0; apron != 0 && guard < 8; guard++)
                {
                    global::Building sub = buildings.m_buildings.m_buffer[apron];
                    aprons++;
                    rows.Add("apron\t" + apron + "\t" + (sub.Info == null ? "none" : sub.Info.name) + "\t" + sub.m_position +
                        "\tparent=" + sub.m_parentBuilding + ";flags=" + sub.m_flags + ";problems=" + sub.m_problems);
                    if ((sub.m_flags & global::Building.Flags.Completed) == 0 ||
                        (sub.m_flags & (global::Building.Flags.Abandoned | global::Building.Flags.BurnedDown)) != 0 ||
                        sub.m_parentBuilding != i || sub.m_problems.IsNotNone) faults++;
                    apron = sub.m_subBuilding;
                }
                if (aprons == 0) faults++;
                Dictionary<string, int> kinds = new Dictionary<string, int>();
                ushort node = building.m_netNode;
                for (int guard = 0; node != 0 && guard < 32768; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[node];
                    string info = data.Info == null ? "none" : data.Info.name;
                    int count;
                    kinds.TryGetValue(info, out count);
                    kinds[info] = count + 1;
                    bool runway = data.Info != null && data.Info.m_netAI is RunwayAI;
                    if (runway || IsConnectionNode(data))
                    {
                        string lane = "none";
                        if (data.m_lane != 0)
                        {
                            ushort segment = net.m_lanes.m_buffer[data.m_lane].m_segment;
                            NetInfo laneInfo = net.m_segments.m_buffer[segment].Info;
                            lane = segment + ":" + (laneInfo == null ? "none" : laneInfo.name);
                        }
                        rows.Add("node\t" + node + "\t" + info + "\t" + data.m_position + "\tflags=" + data.m_flags +
                            ";segments=" + data.CountSegments() + ";lane=" + lane + ";laneOffset=" + data.m_laneOffset +
                            ";line=" + data.m_transportLine + ";maxWait=" + data.m_maxWaitTime +
                            ";problems=" + data.m_problems);
                    }
                    node = data.m_nextBuildingNode;
                }
                List<string> summary = new List<string>();
                foreach (KeyValuePair<string, int> pair in kinds) summary.Add(pair.Key + "=" + pair.Value);
                rows.Add("nodes\t" + i + "\t" + name + "\t\t" + string.Join(";", summary.ToArray()));
            }
            int pathNodes = 0, pathSegments = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) != 0 &&
                    net.m_nodes.m_buffer[i].Info != null && net.m_nodes.m_buffer[i].Info.m_netAI is FlightPathAI) pathNodes++;
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
                if ((net.m_segments.m_buffer[i].m_flags & NetSegment.Flags.Created) != 0 &&
                    net.m_segments.m_buffer[i].Info != null && net.m_segments.m_buffer[i].Info.m_netAI is FlightPathAI)
                    pathSegments++;
            rows.Add("flight-path\t0\t\t\tnodes=" + pathNodes + ";segments=" + pathSegments);
            if (airports == 0) faults++;
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            AuditOutsideConnections(outsideFilename);
            Bootstrap.Log("Airport audit: airports=" + airports + ", flightPathNodes=" + pathNodes +
                ", flightPathSegments=" + pathSegments + ", faults=" + faults);
            return faults;
        }

        public static string AirportTimelineHeader()
        {
            return "frame\tkind\tid\tmodel\tposition\tflags\tsource\ttarget\tpath\ttargetPosition";
        }

        // A summary row of the planes in the city, then one row for each of the first forty.
        public static string SampleAirport(uint frame)
        {
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            List<string> rows = new List<string>();
            int planes = 0, flying = 0, landing = 0, takingOff = 0, stopped = 0, waiting = 0;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                global::Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & global::Vehicle.Flags.Created) == 0 || vehicle.Info == null ||
                    vehicle.Info.m_vehicleType != VehicleInfo.VehicleType.Plane) continue;
                planes++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Flying) != 0) flying++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Landing) != 0) landing++;
                if ((vehicle.m_flags & global::Vehicle.Flags.TakingOff) != 0) takingOff++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Stopped) != 0) stopped++;
                if ((vehicle.m_flags & (global::Vehicle.Flags.WaitingPath | global::Vehicle.Flags.WaitingSpace |
                    global::Vehicle.Flags.WaitingTarget)) != 0) waiting++;
                if (planes <= 40)
                    rows.Add(frame + "\tplane\t" + i + "\t" + vehicle.Info.name + "\t" + vehicle.GetLastFramePosition() +
                        "\t" + vehicle.m_flags + "\t" + vehicle.m_sourceBuilding + "\t" + vehicle.m_targetBuilding +
                        "\t" + vehicle.m_path + "\t" + vehicle.m_targetPos0);
            }
            rows.Insert(0, frame + "\tsummary\t0\t\t\tplanes=" + planes + ";flying=" + flying + ";landing=" + landing +
                ";takingOff=" + takingOff + ";stopped=" + stopped + ";waiting=" + waiting + "\t\t\t\t");
            return string.Join("\n", rows.ToArray());
        }

        // Test only. A natural incoming flight needs tourists waiting at the outside stop, which a city this
        // young may not have, so a plane would wait there until the game releases it. This sends the first such
        // plane to the airport stop, as a plane that had loaded passengers would go, to see it land. Returns
        // null while no plane waits at the outside stop, and a description of the plane otherwise.
        public static string RedirectIncomingPlane()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            ushort inner = 0, outer = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                if (!IsAirportBuilding(buildings.m_buildings.m_buffer[i])) continue;
                ushort node = buildings.m_buildings.m_buffer[i].m_netNode;
                for (int guard = 0; node != 0 && guard < 32768; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[node];
                    if (IsConnectionNode(data))
                    {
                        if (Mathf.Max(Mathf.Abs(data.m_position.x), Mathf.Abs(data.m_position.z)) > 4800f) outer = node;
                        else inner = node;
                    }
                    node = data.m_nextBuildingNode;
                }
            }
            if (inner == 0 || outer == 0) return "no airport stops: city=" + inner + ", outside=" + outer;
            global::Vehicle.Flags waiting = global::Vehicle.Flags.Created | global::Vehicle.Flags.WaitingLoading;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                global::Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & waiting) != waiting || vehicle.Info == null ||
                    vehicle.Info.m_vehicleType != VehicleInfo.VehicleType.Plane || vehicle.m_targetBuilding != outer) continue;
                vehicles.m_vehicles.m_buffer[i].m_flags &= ~global::Vehicle.Flags.WaitingLoading;
                vehicle.Info.m_vehicleAI.SetTarget((ushort)i, ref vehicles.m_vehicles.m_buffer[i], inner);
                global::Vehicle after = vehicles.m_vehicles.m_buffer[i];
                return "plane " + i + " at " + vehicle.GetLastFramePosition() + " sent to the airport stop " + inner +
                    ": flags " + vehicle.m_flags + " -> " + after.m_flags + ", path " + after.m_path;
            }
            return null;
        }
    }
}
