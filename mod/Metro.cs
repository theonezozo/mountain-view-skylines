using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    // The VTA light rail as a native underground Metro: Metro Entrance stations on the streets beside the real
    // stations, joined by a Metro Track tunnel that follows the real alignment. CreateMetro builds the tunnel in
    // every build; the AddMetro steps put the stations, tunnel and line into a saved city for the fast "metro"
    // test. AuditMetro and SampleMetro only read the simulation: they record what the game built and how the
    // trains run.
    internal static partial class CityBuilder
    {
        private static bool IsMetroBuilding(global::Building building)
        {
            TransportStationAI station = building.Info == null ? null : building.Info.m_buildingAI as TransportStationAI;
            return (building.m_flags & global::Building.Flags.Created) != 0 && station != null &&
                station.m_transportInfo != null &&
                station.m_transportInfo.m_transportType == TransportInfo.TransportType.Metro;
        }

        // The two native ends of a station's Metro Station Track: the nodes with exactly one platform-track segment.
        // The tunnel links are not Untouchable, so they never change which nodes are the ends.
        private static List<ushort> MetroEnds(ushort building)
        {
            NetManager net = Singleton<NetManager>.instance;
            return StationTrackNodes(building, VehicleInfo.VehicleType.Metro).Where(id =>
                NodeSegments(id).Count(segment =>
                    Carries(net.m_segments.m_buffer[segment].Info, VehicleInfo.VehicleType.Metro) &&
                    (net.m_segments.m_buffer[segment].m_flags & NetSegment.Flags.Untouchable) != 0) == 1).ToList();
        }

        // Builds the tunnel between the stations: a Metro Track node at every planned point, below the surface by
        // the plan's depth, the segments between them, and a link from each station track end to its stub node.
        // A plan without a metro leaves the city untouched.
        internal static void CreateMetro()
        {
            XmlNode metro = Plan().SelectSingleNode("/city/metro");
            if (metro == null) return;
            NetManager net = Singleton<NetManager>.instance;
            NetInfo track = Net("Metro Track");
            float depth = Number(metro, "depth");
            Dictionary<int, ushort> tunnel = new Dictionary<int, ushort>();
            Dictionary<int, Vector3> headings = new Dictionary<int, Vector3>();
            foreach (XmlNode source in metro.SelectNodes("n"))
            {
                Vector3 position = Position(Number(source, "x"), Number(source, "z"));
                position.y -= depth;
                int id = Integer(source, "id");
                tunnel[id] = Node(track, position, false, -depth);
                headings[id] = new Vector3(Number(source, "dx"), 0, Number(source, "dz")).normalized;
            }
            int edges = 0;
            foreach (XmlNode edge in metro.SelectNodes("e"))
            {
                int a = Integer(edge, "a"), b = Integer(edge, "b");
                Segment(track, tunnel[a], tunnel[b], "", headings[a], -headings[b]);
                edges++;
            }
            int links = 0;
            foreach (XmlNode link in metro.SelectNodes("l"))
            {
                string name = link.Attributes["building"].Value;
                ushort building;
                if (!namedBuildings.TryGetValue(name, out building))
                    throw new InvalidOperationException("The metro plan names a station that was not built: " + name);
                float x = Number(link, "x"), z = Number(link, "z");
                ushort end = 0;
                float nearest = float.MaxValue;
                foreach (ushort candidate in MetroEnds(building))
                {
                    Vector3 point = net.m_nodes.m_buffer[candidate].m_position;
                    float distance = Mathf.Sqrt((point.x - x) * (point.x - x) + (point.z - z) * (point.z - z));
                    if (distance < nearest) { end = candidate; nearest = distance; }
                }
                if (end == 0 || nearest > 3f)
                    throw new InvalidOperationException("No native track end of " + name + " lies at the planned link (" +
                        x + ", " + z + "); the nearest is " + (end == 0 ? "missing" : nearest + " m away"));
                Vector3 along = new Vector3(Number(link, "dx"), 0, Number(link, "dz")).normalized;
                ushort stub = tunnel[Integer(link, "node")];
                if (link.Attributes["end"].Value == "front") Segment(track, end, stub, "", along, -along);
                else Segment(track, stub, end, "", along, -along);
                links++;
            }
            Bootstrap.Log("Built the metro tunnel: nodes=" + tunnel.Count + ", segments=" + edges + ", station links=" + links +
                ", depth=" + depth);
        }

        // The direction trains of the line travel through a station, from the plan's link records, which carry it.
        private static Vector3 MetroDirection(ushort building)
        {
            string name = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = building });
            foreach (XmlNode link in Plan().SelectNodes("/city/metro/l"))
                if (link.Attributes["building"].Value == name)
                    return new Vector3(Number(link, "dx"), 0, Number(link, "dz")).normalized;
            throw new InvalidOperationException("The metro plan has no track link for " + name);
        }

        // The platform a train of the line stops at. Trains keep to the lane their direction prefers, so the stop
        // is the platform beside that lane: found from the lanes themselves, not from how the building was turned.
        // The returning direction of the line stops at the platform across the track.
        private static Vector3 MetroStop(ushort building, bool reverse)
        {
            NetManager net = Singleton<NetManager>.instance;
            Vector3 center = Singleton<BuildingManager>.instance.m_buildings.m_buffer[building].m_position;
            Vector3 travel = MetroDirection(building);
            if (reverse) travel = -travel;
            uint bestLane = 0;
            float best = float.MaxValue;
            foreach (ushort node in StationTrackNodes(building, VehicleInfo.VehicleType.Metro))
                foreach (ushort segmentID in NodeSegments(node))
                {
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    NetInfo info = segment.Info;
                    if (!Carries(info, VehicleInfo.VehicleType.Metro) ||
                        (segment.m_flags & NetSegment.Flags.Untouchable) == 0) continue;
                    Vector3 course = net.m_nodes.m_buffer[segment.m_endNode].m_position -
                        net.m_nodes.m_buffer[segment.m_startNode].m_position;
                    course.y = 0;
                    // Lane positions and directions are written for the network's own start and end.
                    bool along = Vector3.Dot(course, travel) > 0;
                    if ((segment.m_flags & NetSegment.Flags.Invert) != 0) along = !along;
                    bool preferred = false, positive = false;
                    foreach (NetInfo.Lane lane in info.m_lanes)
                        if ((lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) != 0 &&
                            (lane.m_vehicleType & VehicleInfo.VehicleType.Metro) != 0 &&
                            lane.m_finalDirection == NetInfo.Direction.AvoidBackward)
                        { preferred = true; positive = lane.m_position > 0; }
                    bool wantPositive = preferred ? positive == along : reverse;
                    uint laneID = segment.m_lanes;
                    for (int index = 0; index < info.m_lanes.Length && laneID != 0; index++)
                    {
                        NetInfo.Lane lane = info.m_lanes[index];
                        if ((lane.m_laneType & NetInfo.LaneType.Pedestrian) != 0 &&
                            (lane.m_stopType & VehicleInfo.VehicleType.Metro) != 0 &&
                            (lane.m_position > 0) == wantPositive)
                        {
                            Vector3 position = net.m_lanes.m_buffer[laneID].CalculatePosition(0.5f);
                            float score = (position - center).sqrMagnitude;
                            if (score < best) { best = score; bestLane = laneID; }
                        }
                        laneID = net.m_lanes.m_buffer[laneID].m_nextLane;
                    }
                }
            if (bestLane == 0) throw new InvalidOperationException("The metro station has no usable native platform");
            return net.m_lanes.m_buffer[bestLane].CalculatePosition(0.5f);
        }

        // True when the city already has a metro station, as a delivered city does.
        public static bool HasMetro()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
                if (IsMetroBuilding(buildings.m_buildings.m_buffer[i])) return true;
            return false;
        }

        // The three steps that add the metro of the plan to a saved city built without it. They are separate so
        // the test can run them as the build does, each on the simulation thread with the network updated
        // between them: the station buildings, then CreateMetro for the tunnel and its links, then the line.
        public static void AddMetroStations()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to add a metro to an unrelated city");
            if (!CorrectedPlan) throw new InvalidOperationException("The city plan predates the metro");
            if (HasMetro()) throw new InvalidOperationException("The city already has a metro station");
            if (Plan().SelectSingleNode("/city/metro") == null)
                throw new InvalidOperationException("The city plan has no metro");
            List<XmlNode> stations = new List<XmlNode>();
            foreach (XmlNode station in Plan().SelectNodes("/city/buildings/b[@kind='metro_station']"))
                stations.Add(station);
            if (stations.Count == 0) throw new InvalidOperationException("The city plan has no metro station");
            CreateBuildings(stations, 0, stations.Count);
            ConnectPowerSupply(true);
            Bootstrap.Log("Added the metro stations: " + stations.Count);
        }

        public static void AddMetroLine()
        {
            CreateTransit(Plan(), false, "Metro");
            ConnectPowerSupply(true);
            FinalizeImportedConstruction();
            Bootstrap.Log("Added the metro line");
        }

        private static List<ushort> MetroLines()
        {
            TransportManager transport = Singleton<TransportManager>.instance;
            List<ushort> result = new List<ushort>();
            for (int i = 1; i < transport.m_lines.m_buffer.Length; i++)
            {
                TransportLine line = transport.m_lines.m_buffer[i];
                if ((line.m_flags & TransportLine.Flags.Created) != 0 && line.Info != null &&
                    line.Info.m_transportType == TransportInfo.TransportType.Metro) result.Add((ushort)i);
            }
            return result;
        }

        private static string LaneOf(NetNode node)
        {
            NetManager net = Singleton<NetManager>.instance;
            if (node.m_lane == 0) return "none";
            ushort segment = net.m_lanes.m_buffer[node.m_lane].m_segment;
            NetInfo info = net.m_segments.m_buffer[segment].Info;
            return segment + ":" + (info == null ? "none" : info.name) + ":lane" + node.m_lane;
        }

        // Writes the metro audit and returns the number of faults: a missing station, tunnel or line; a station
        // without power, water or road access or with a notice, or with a platform node the game still has disabled
        // (nobody can walk to such a platform); a flooded tunnel segment; a line that is incomplete,
        // has the wrong number of stops or a failed path, or, with requireTrains, no train. Notices at the two
        // ends of the line, where the tunnel stops, are expected of the game and are not faults.
        public static int AuditMetro(string filename, bool requireTrains)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            TransportManager transport = Singleton<TransportManager>.instance;
            InstanceManager instances = Singleton<InstanceManager>.instance;
            XmlNode plan = Plan().SelectSingleNode("/city/metro");
            int plannedStations = plan == null ? 0 : plan.SelectNodes("s").Count;
            int plannedNodes = plan == null ? 0 : plan.SelectNodes("n").Count;
            int plannedSegments = plan == null ? 0 : plan.SelectNodes("e").Count + plan.SelectNodes("l").Count;
            List<string> rows = new List<string> { "kind\tid\tname\tposition\tdetail" };
            int stations = 0, faults = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if (!IsMetroBuilding(building)) continue;
                stations++;
                TransportStationAI station = (TransportStationAI)building.Info.m_buildingAI;
                string name = instances.GetName(new InstanceID { Building = (ushort)i });
                bool powered, water, sewage;
                byte pollution;
                Singleton<ElectricityManager>.instance.CheckElectricity(building.m_position, out powered);
                Singleton<WaterManager>.instance.CheckWater(building.m_position, out water, out sewage, out pollution);
                int own = 0;
                ushort vehicle = building.m_ownVehicles;
                for (int guard = 0; vehicle != 0 && guard < 16384; guard++)
                {
                    own++;
                    vehicle = Singleton<VehicleManager>.instance.m_vehicles.m_buffer[vehicle].m_nextOwnVehicle;
                }
                NetInfo access = building.m_accessSegment == 0 ? null : net.m_segments.m_buffer[building.m_accessSegment].Info;
                rows.Add("station\t" + i + "\t" + name + "\t" + building.m_position + "\tmodel=" + building.Info.name +
                    ";flags=" + building.m_flags + ";problems=" + building.m_problems +
                    ";access=" + building.m_accessSegment + "(" + (access == null ? "none" : access.name) + ")" +
                    ";powered=" + powered + ";water=" + water + ";sewage=" + sewage +
                    ";electricityBuffer=" + building.m_electricityBuffer +
                    ";transport=" + station.m_transportInfo.name + ";ownVehicles=" + own +
                    ";ends=" + MetroEnds((ushort)i).Count);
                if (!powered || !water || !sewage || building.m_accessSegment == 0 || building.m_problems.IsNotNone ||
                    MetroEnds((ushort)i).Count != 2) faults++;
                Dictionary<string, int> kinds = new Dictionary<string, int>();
                int disabled = 0;
                ushort node = building.m_netNode;
                for (int guard = 0; node != 0 && guard < 256; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[node];
                    string info = data.Info == null ? "none" : data.Info.name;
                    int count;
                    kinds.TryGetValue(info, out count);
                    kinds[info] = count + 1;
                    if ((data.m_flags & NetNode.Flags.Disabled) != 0 && data.Info != null && data.Info.m_canDisable)
                        disabled++;
                    rows.Add("node\t" + node + "\t" + info + "\t" + data.m_position + "\tflags=" + data.m_flags +
                        ";segments=" + data.CountSegments() + ";elevation=" + data.m_elevation + ";lane=" + LaneOf(data) +
                        ";line=" + data.m_transportLine + ";problems=" + data.m_problems);
                    foreach (ushort segmentID in NodeSegments(node))
                    {
                        NetSegment segment = net.m_segments.m_buffer[segmentID];
                        if (segment.m_startNode != node) continue;
                        rows.Add("segment\t" + segmentID + "\t" + (segment.Info == null ? "none" : segment.Info.name) +
                            "\t" + data.m_position + "\tflags=" + segment.m_flags + ";to=" + segment.m_endNode +
                            ";toPosition=" + net.m_nodes.m_buffer[segment.m_endNode].m_position +
                            ";startDirection=" + segment.m_startDirection + ";endDirection=" + segment.m_endDirection);
                    }
                    node = data.m_nextBuildingNode;
                }
                List<string> summary = new List<string>();
                foreach (KeyValuePair<string, int> pair in kinds) summary.Add(pair.Key + "=" + pair.Value);
                summary.Add("disabled=" + disabled);
                rows.Add("nodes\t" + i + "\t" + name + "\t\t" + string.Join(";", summary.ToArray()));
                if (disabled != 0) faults++;
            }
            if (stations != plannedStations) faults++;
            NetInfo tunnelInfo = Net("Metro Track");
            int tunnelNodes = 0, tunnelSegments = 0, flooded = 0, aboveGround = 0;
            float shallowest = float.MaxValue, deepest = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || node.Info != tunnelInfo) continue;
                tunnelNodes++;
                float cover = Singleton<TerrainManager>.instance.SampleRawHeightSmooth(node.m_position) - node.m_position.y;
                shallowest = Mathf.Min(shallowest, cover);
                deepest = Mathf.Max(deepest, cover);
                if (cover < 1f) aboveGround++;
            }
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || segment.Info != tunnelInfo) continue;
                tunnelSegments++;
                if ((segment.m_flags & NetSegment.Flags.Flooded) != 0)
                {
                    flooded++;
                    if (flooded <= 20)
                        rows.Add("flooded\t" + i + "\tMetro Track\t" + segment.m_middlePosition + "\tflags=" + segment.m_flags);
                }
            }
            rows.Add("tunnel\t0\t\t\tnodes=" + tunnelNodes + "/" + plannedNodes + ";segments=" + tunnelSegments +
                " (stations and tunnel; plan " + plannedSegments + " plus the platforms);flooded=" + flooded +
                ";cover=" + shallowest.ToString("F1", Culture) + ".." + deepest.ToString("F1", Culture) +
                ";aboveGround=" + aboveGround);
            if (tunnelNodes < plannedNodes || tunnelSegments < plannedSegments || flooded != 0 || aboveGround != 0) faults++;
            int expectedStops = 2 * plannedStations - 2;
            List<ushort> lines = MetroLines();
            if (lines.Count != 1) faults++;
            foreach (ushort id in lines)
            {
                TransportLine line = transport.m_lines.m_buffer[id];
                string name = instances.GetName(new InstanceID { TransportLine = id });
                int stops = line.CountStops(id), vehicles = line.CountVehicles(id), failed = 0, pending = 0;
                ushort stop = line.m_stops;
                for (int guard = 0; stop != 0 && guard < 256; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[stop];
                    ushort segmentID = TransportLine.GetNextSegment(stop);
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    if ((segment.m_flags & NetSegment.Flags.PathFailed) != 0) failed++;
                    if ((segment.m_flags & NetSegment.Flags.WaitingPath) != 0) pending++;
                    rows.Add("stop\t" + stop + "\t" + name + "\t" + data.m_position + "\tflags=" + data.m_flags +
                        ";lane=" + LaneOf(data) + ";offset=" + data.m_laneOffset + ";nextSegment=" + segmentID +
                        ";pathFlags=" + (segmentID == 0 ? NetSegment.Flags.None : segment.m_flags &
                            (NetSegment.Flags.PathFailed | NetSegment.Flags.WaitingPath | NetSegment.Flags.PathLength)) +
                        ";pathLength=" + (segmentID == 0 ? 0f : segment.m_averageLength));
                    stop = TransportLine.GetNextStop(stop);
                    if (stop == line.m_stops) break;
                }
                rows.Add("line\t" + id + "\t" + name + "\t\tflags=" + line.m_flags + ";stops=" + stops + "/" + expectedStops +
                    ";vehicles=" + vehicles + ";failedPaths=" + failed + ";pendingPaths=" + pending +
                    ";target=" + line.CalculateTargetVehicleCount());
                if ((line.m_flags & (TransportLine.Flags.Complete | TransportLine.Flags.Invalid)) != TransportLine.Flags.Complete ||
                    stops != expectedStops || failed != 0 || pending != 0 || (requireTrains && vehicles == 0)) faults++;
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            Bootstrap.Log("Metro audit: stations=" + stations + ", tunnelNodes=" + tunnelNodes + ", tunnelSegments=" +
                tunnelSegments + ", flooded=" + flooded + ", lines=" + lines.Count + ", faults=" + faults);
            return faults;
        }

        // The middle of the first metro train as the game draws it now (the mean of its carriages' smoothed
        // positions), or nothing before any train has spawned. Read it on the simulation thread.
        public static Vector3? MetroTrainCentre()
        {
            global::Vehicle[] buffer = Singleton<VehicleManager>.instance.m_vehicles.m_buffer;
            for (int i = 1; i < buffer.Length; i++)
            {
                if ((buffer[i].m_flags & global::Vehicle.Flags.Created) == 0 ||
                    (buffer[i].m_flags & global::Vehicle.Flags.Spawned) == 0 || buffer[i].Info == null ||
                    buffer[i].Info.m_vehicleType != VehicleInfo.VehicleType.Metro || buffer[i].m_leadingVehicle != 0)
                    continue;
                Vector3 sum = Vector3.zero;
                int carriages = 0;
                for (int id = i; id != 0 && carriages < 16; id = buffer[id].m_trailingVehicle)
                {
                    sum += buffer[id].GetSmoothPosition((ushort)id);
                    carriages++;
                }
                return sum / carriages;
            }
            return null;
        }

        public static string MetroTimelineHeader()
        {
            return "frame\tkind\tid\tmodel\tposition\tflags\tsource\ttarget\tpath\ttargetPosition";
        }

        // The positions of the stops of the metro lines: where a passenger waits and a train loads.
        private static List<Vector3> MetroStopPositions()
        {
            NetManager net = Singleton<NetManager>.instance;
            TransportManager transport = Singleton<TransportManager>.instance;
            List<Vector3> positions = new List<Vector3>();
            foreach (ushort id in MetroLines())
            {
                ushort first = transport.m_lines.m_buffer[id].m_stops;
                ushort stop = first;
                for (int guard = 0; stop != 0 && guard < 256; guard++)
                {
                    positions.Add(net.m_nodes.m_buffer[stop].m_position);
                    stop = TransportLine.GetNextStop(stop);
                    if (stop == first) break;
                }
            }
            return positions;
        }

        // A summary row of the metro trains in the city, then one row for each of the first twenty. A train is its
        // leading carriage; the carriages behind it are counted but not listed. The summary ends with the counts
        // that move all the time, so a reader can drop everything from ";riders=" on to see only changes of state:
        // riders is the passengers aboard a metro train now, caltrainRiders the same for every other passenger
        // train (Caltrain's own and the intercity trains that arrive from the edge of the map, so the name is
        // narrower than the count), and passengersWaiting the citizens waiting within 64 m, the distance a train
        // loads from, of a metro stop.
        public static string SampleMetro(uint frame)
        {
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            List<string> rows = new List<string>();
            int trains = 0, carriages = 0, spawned = 0, stopped = 0, waiting = 0, underground = 0, riders = 0;
            int caltrainRiders = 0;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                global::Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & global::Vehicle.Flags.Created) == 0 || vehicle.Info == null) continue;
                if (vehicle.Info.m_vehicleType == VehicleInfo.VehicleType.Train &&
                    vehicle.Info.m_vehicleAI is PassengerTrainAI)
                    caltrainRiders += vehicle.m_transferSize;
                if (vehicle.Info.m_vehicleType != VehicleInfo.VehicleType.Metro) continue;
                carriages++;
                riders += vehicle.m_transferSize;
                if (vehicle.m_leadingVehicle != 0) continue;
                trains++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Spawned) != 0) spawned++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Stopped) != 0) stopped++;
                if ((vehicle.m_flags & (global::Vehicle.Flags.WaitingPath | global::Vehicle.Flags.WaitingSpace |
                    global::Vehicle.Flags.WaitingTarget)) != 0) waiting++;
                if ((vehicle.m_flags & global::Vehicle.Flags.Underground) != 0) underground++;
                if (trains <= 20)
                    rows.Add(frame + "\ttrain\t" + i + "\t" + vehicle.Info.name + "\t" + vehicle.GetLastFramePosition() +
                        "\t" + vehicle.m_flags + "\t" + vehicle.m_sourceBuilding + "\t" + vehicle.m_targetBuilding +
                        "\t" + vehicle.m_path + "\t" + vehicle.m_targetPos0);
            }
            int passengersWaiting = 0;
            List<Vector3> stops = MetroStopPositions();
            CitizenManager citizens = Singleton<CitizenManager>.instance;
            for (int i = 1; i < citizens.m_instances.m_buffer.Length; i++)
            {
                CitizenInstance instance = citizens.m_instances.m_buffer[i];
                if ((instance.m_flags & CitizenInstance.Flags.Created) == 0 ||
                    (instance.m_flags & CitizenInstance.Flags.WaitingTransport) == 0) continue;
                Vector3 target = instance.m_targetPos;
                for (int stop = 0; stop < stops.Count; stop++)
                {
                    if (Vector3.SqrMagnitude(target - stops[stop]) >= 4096f) continue;
                    passengersWaiting++;
                    break;
                }
            }
            rows.Insert(0, frame + "\tsummary\t0\t\t\ttrains=" + trains + ";carriages=" + carriages + ";spawned=" + spawned +
                ";stopped=" + stopped + ";waiting=" + waiting + ";underground=" + underground + ";riders=" + riders +
                ";caltrainRiders=" + caltrainRiders + ";passengersWaiting=" + passengersWaiting + "\t\t\t\t");
            return string.Join("\n", rows.ToArray());
        }
    }
}
