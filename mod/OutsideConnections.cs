using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    internal static partial class CityBuilder
    {
        private static readonly string[] OutsidePrefabs = {
            "Highway", "Highway Elevated", "HighwayRamp", "HighwayRampElevated",
            "Highway Connection", "Highway Connection Elevated",
            "Train Track", "Train Track Elevated", "Train Connection Track", "Train Connection Track Elevated",
            "Airplane Path", "Airplane Connection Path",
            "Large Road", "Small 4 Lane Road", "Basic Road", "Gravel Road", "Oneway Road"
        };

        private static string OutsideBuildingOf(NetInfo info)
        {
            RoadBaseAI road = info.m_netAI as RoadBaseAI;
            TrainTrackBaseAI track = info.m_netAI as TrainTrackBaseAI;
            FlightPathAI flight = info.m_netAI as FlightPathAI;
            BuildingInfo building = road != null ? road.m_outsideConnection :
                track != null ? track.m_outsideConnection :
                flight != null ? flight.m_outsideConnection : null;
            return building == null ? "none" : building.name;
        }

        // A station's intercity link is a pair of public-transport nodes that belong to no transport line.
        private static bool IsConnectionNode(NetNode data)
        {
            return (data.m_flags & NetNode.Flags.Created) != 0 && data.Info != null &&
                data.Info.m_class.m_layer == ItemClass.Layer.PublicTransport && data.m_transportLine == 0;
        }

        private static bool IsStationOf(ushort buildingID, TransportInfo.TransportType type, out TransportStationAI station)
        {
            global::Building building = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID];
            station = null;
            if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null) return false;
            station = building.Info.m_buildingAI as TransportStationAI;
            return station != null && station.m_transportLineInfo != null && station.m_transportInfo != null &&
                station.m_transportInfo.m_transportType == type;
        }

        private static bool IsTrainStation(ushort buildingID, out TransportStationAI station)
        {
            return IsStationOf(buildingID, TransportInfo.TransportType.Train, out station);
        }

        private static bool IsAirport(ushort buildingID, out TransportStationAI station)
        {
            return IsStationOf(buildingID, TransportInfo.TransportType.Airplane, out station);
        }

        // Train stations and the airport are linked to their outside connections by the same native machinery.
        private static bool IsConnectedStation(ushort buildingID, out TransportStationAI station)
        {
            return IsTrainStation(buildingID, out station) || IsAirport(buildingID, out station);
        }

        private static List<ushort> StationConnectionSegments(ushort buildingID, out int nodeCount, out int waitingNodes)
        {
            NetManager net = Singleton<NetManager>.instance;
            List<ushort> segments = new List<ushort>();
            nodeCount = 0;
            waitingNodes = 0;
            ushort node = Singleton<BuildingManager>.instance.m_buildings.m_buffer[buildingID].m_netNode;
            for (int guard = 0; node != 0 && guard < 32768; guard++)
            {
                NetNode data = net.m_nodes.m_buffer[node];
                if (IsConnectionNode(data))
                {
                    nodeCount++;
                    if (data.m_maxWaitTime == byte.MaxValue) waitingNodes++;
                    for (int i = 0; i < 8; i++)
                    {
                        ushort segment = data.GetSegment(i);
                        if (segment != 0 && !segments.Contains(segment)) segments.Add(segment);
                    }
                }
                node = data.m_nextBuildingNode;
            }
            return segments;
        }

        private static int StationConnectionNodes(ushort buildingID, out int failedSegments, out int waitingNodes)
        {
            NetManager net = Singleton<NetManager>.instance;
            int count;
            failedSegments = 0;
            foreach (ushort segment in StationConnectionSegments(buildingID, out count, out waitingNodes))
                if ((net.m_segments.m_buffer[segment].m_flags & NetSegment.Flags.PathFailed) != 0) failedSegments++;
            return count;
        }

        // Vehicles that serve no line but start or end at a station are its intercity arrivals and departures.
        private static int IntercityVehicles(ushort buildingID, VehicleInfo.VehicleType type)
        {
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            int count = 0;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                global::Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & global::Vehicle.Flags.Created) == 0 || vehicle.Info == null ||
                    vehicle.Info.m_vehicleType != type || vehicle.m_transportLine != 0) continue;
                if (vehicle.m_sourceBuilding == buildingID || vehicle.m_targetBuilding == buildingID) count++;
            }
            return count;
        }

        private static int IntercityTrains(ushort buildingID)
        {
            return IntercityVehicles(buildingID, VehicleInfo.VehicleType.Train);
        }

        // Connection lines are only built when a station is created or reopened, so reopen each train station
        // and the airport once their outside connection buildings exist and carry their incoming and outgoing flags.
        // The native network update sets those flags, so this must run in a later tick than the nodes it needs.
        public static void RefreshStationConnections()
        {
            RefreshStationConnections(false);
        }

        public static void RefreshStationConnections(bool airportsOnly)
        {
            if (!CorrectedPlan) return;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            int stations = 0, linkNodes = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                TransportStationAI station;
                if (airportsOnly ? !IsAirport((ushort)i, out station) : !IsConnectedStation((ushort)i, out station))
                    continue;
                station.SetEmptying((ushort)i, ref buildings.m_buildings.m_buffer[i], true);
                station.SetEmptying((ushort)i, ref buildings.m_buildings.m_buffer[i], false);
                stations++;
                // A waiting passenger lets the first intercity train or plane spawn once its path is found.
                ushort node = buildings.m_buildings.m_buffer[i].m_netNode;
                for (int guard = 0; node != 0 && guard < 32768; guard++)
                {
                    if (IsConnectionNode(net.m_nodes.m_buffer[node]))
                    {
                        net.m_nodes.m_buffer[node].m_maxWaitTime = byte.MaxValue;
                        linkNodes++;
                    }
                    node = net.m_nodes.m_buffer[node].m_nextBuildingNode;
                }
            }
            Bootstrap.Log("Refreshed the outside connection lines of " + stations + " stations (" +
                linkNodes + " connection nodes)");
        }

        // Connection segments are not part of any transport line, so settle them with their own net AI.
        public static void SettleConnectionPaths()
        {
            if (!CorrectedPlan) return;
            PathManager paths = Singleton<PathManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            List<ushort> segments = new List<ushort>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                TransportStationAI station;
                int nodes, waiting;
                if (!IsConnectedStation((ushort)i, out station)) continue;
                foreach (ushort segment in StationConnectionSegments((ushort)i, out nodes, out waiting))
                    if (!segments.Contains(segment)) segments.Add(segment);
            }
            for (int pass = 0; pass < 3; pass++)
            {
                paths.WaitForAllPaths();
                foreach (ushort segment in segments)
                {
                    NetSegment data = net.m_segments.m_buffer[segment];
                    TransportLineAI line = data.Info == null ? null : data.Info.m_netAI as TransportLineAI;
                    if ((data.m_flags & NetSegment.Flags.Created) == 0 || line == null) continue;
                    if (pass == 0 && (data.m_flags & NetSegment.Flags.PathFailed) != 0 &&
                        (data.m_flags & NetSegment.Flags.WaitingPath) == 0)
                        TransportLineAI.StartPathFind(segment, ref net.m_segments.m_buffer[segment],
                            line.m_netService, line.m_secondaryNetService, line.m_vehicleType,
                            VehicleInfo.VehicleCategory.All, true);
                    else if ((data.m_flags & NetSegment.Flags.WaitingPath) != 0 ||
                             (data.m_flags & NetSegment.Flags.PathLength) == 0)
                        TransportLineAI.UpdatePath(segment, ref net.m_segments.m_buffer[segment],
                            line.m_netService, line.m_secondaryNetService, line.m_vehicleType,
                            VehicleInfo.VehicleCategory.All, true);
                }
            }
            paths.WaitForAllPaths();
            Bootstrap.Log("Native intercity connection paths settled: segments=" + segments.Count);
        }

        private static void AuditOutsideConnections(string filename)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            List<string> rows = new List<string> { "kind\tid\tname\tposition\tdetail" };
            foreach (string name in OutsidePrefabs)
            {
                NetInfo info = PrefabCollection<NetInfo>.FindLoaded(name);
                rows.Add("prefab\t0\t" + name + "\t\toutsideConnection=" +
                    (info == null ? "missing" : OutsideBuildingOf(info)));
            }
            int outsideNodes = 0, outsideNodesWithBuilding = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || (node.m_flags & NetNode.Flags.Outside) == 0) continue;
                outsideNodes++;
                BuildingInfo attached = node.m_building == 0 ? null : buildings.m_buildings.m_buffer[node.m_building].Info;
                if (attached != null) outsideNodesWithBuilding++;
                rows.Add("outside-node\t" + i + "\t" + node.Info.name + "\t" + node.m_position +
                    "\tbuilding=" + (attached == null ? "none" : attached.name) + ";flags=" + node.m_flags +
                    ";segments=" + node.CountSegments());
            }
            FastList<ushort> connections = buildings.GetOutsideConnections();
            int trainConnections = 0, trainConnectionsWithFlow = 0, planeConnections = 0, planeConnectionsWithFlow = 0;
            for (int i = 0; i < connections.m_size; i++)
            {
                ushort id = connections.m_buffer[i];
                global::Building building = buildings.m_buildings.m_buffer[id];
                BuildingInfo info = building.Info;
                if (info == null) continue;
                bool incoming = (building.m_flags & global::Building.Flags.Incoming) != 0;
                bool outgoing = (building.m_flags & global::Building.Flags.Outgoing) != 0;
                if (info.m_class.m_subService == ItemClass.SubService.PublicTransportTrain)
                {
                    trainConnections++;
                    if (incoming && outgoing) trainConnectionsWithFlow++;
                }
                else if (info.m_class.m_subService == ItemClass.SubService.PublicTransportPlane)
                {
                    planeConnections++;
                    if (incoming && outgoing) planeConnectionsWithFlow++;
                }
                rows.Add("connection\t" + id + "\t" + info.name + "\t" + building.m_position + "\t" +
                    info.m_class.m_service + "/" + info.m_class.m_subService + ";incoming=" + incoming +
                    ";outgoing=" + outgoing + ";flags=" + building.m_flags);
            }
            for (int stationID = 1; stationID < buildings.m_buildings.m_buffer.Length; stationID++)
            {
                global::Building building = buildings.m_buildings.m_buffer[stationID];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is TransportStationAI)) continue;
                string stationName = Singleton<InstanceManager>.instance.GetName(
                    new InstanceID { Building = (ushort)stationID });
                int failed, waiting;
                int links = StationConnectionNodes((ushort)stationID, out failed, out waiting);
                TransportStationAI stationAI = (TransportStationAI)building.Info.m_buildingAI;
                int own = 0;
                ushort vehicle = building.m_ownVehicles;
                for (int guard = 0; vehicle != 0 && guard < 16384; guard++)
                {
                    own++;
                    vehicle = vehicles.m_vehicles.m_buffer[vehicle].m_nextOwnVehicle;
                }
                rows.Add("station\t" + stationID + "\t" + stationName + "\t" + building.m_position +
                    "\tmodel=" + building.Info.name + ";lineInfo=" +
                    (stationAI.m_transportLineInfo == null ? "none" : stationAI.m_transportLineInfo.name) +
                    ";transport=" + (stationAI.m_transportInfo == null ? "none" : stationAI.m_transportInfo.name) +
                    ";connectionNodes=" + links + ";waitingNodes=" + waiting + ";failedSegments=" + failed +
                    ";ownVehicles=" + own + ";intercityTrains=" + IntercityTrains((ushort)stationID) +
                    ";intercityPlanes=" + IntercityVehicles((ushort)stationID, VehicleInfo.VehicleType.Plane) +
                    ";productionRate=" + building.m_productionRate + ";flags=" + building.m_flags);
            }
            int moving = 0, flying = 0;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                global::Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & global::Vehicle.Flags.Created) == 0 || vehicle.Info == null) continue;
                if (vehicle.Info.m_vehicleType == VehicleInfo.VehicleType.Plane)
                {
                    flying++;
                    if (flying <= 60)
                        rows.Add("plane\t" + i + "\t" + vehicle.Info.name + "\t" + vehicle.GetLastFramePosition() +
                            "\tflags=" + vehicle.m_flags + ";line=" + vehicle.m_transportLine +
                            ";source=" + vehicle.m_sourceBuilding + ";target=" + vehicle.m_targetBuilding +
                            ";path=" + vehicle.m_path);
                    continue;
                }
                if (vehicle.Info.m_vehicleType != VehicleInfo.VehicleType.Train) continue;
                moving++;
                if (moving <= 120)
                    rows.Add("train\t" + i + "\t" + vehicle.Info.name + "\t" + vehicle.GetLastFramePosition() +
                        "\tflags=" + vehicle.m_flags + ";line=" + vehicle.m_transportLine +
                        ";source=" + vehicle.m_sourceBuilding + ";target=" + vehicle.m_targetBuilding);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            Bootstrap.Log("Outside connections: nodes=" + outsideNodes + ", withBuilding=" + outsideNodesWithBuilding +
                ", buildings=" + connections.m_size + ", trainConnections=" + trainConnections +
                " (with both directions=" + trainConnectionsWithFlow + "), trains=" + moving +
                ", planeConnections=" + planeConnections + " (with both directions=" + planeConnectionsWithFlow +
                "), planes=" + flying);
        }

        // Every outside node needs its native connection building, every Train and Airplane Connection must flow
        // both ways, and every train station and the airport must be linked to them by connection paths that were found.
        private static int VerifyOutsideConnections()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            List<string> rows = new List<string> { "check\tid\tname\tposition\tdetail" };
            int failures = 0, outsideNodes = 0, trainTargets = 0, planeTargets = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || (node.m_flags & NetNode.Flags.Outside) == 0) continue;
                outsideNodes++;
                bool rail = node.Info != null && node.Info.m_netAI is TrainTrackBaseAI;
                bool air = node.Info != null && node.Info.m_netAI is FlightPathAI;
                global::Building building = buildings.m_buildings.m_buffer[node.m_building];
                BuildingInfo attached = node.m_building == 0 ? null : building.Info;
                string problem = "ok";
                if (attached == null) problem = "no outside connection building";
                else if (rail)
                {
                    if (attached.m_class.m_subService != ItemClass.SubService.PublicTransportTrain)
                        problem = "rail node has a building that is not a train connection";
                    else if ((building.m_flags & global::Building.Flags.IncomingOutgoing) !=
                             global::Building.Flags.IncomingOutgoing)
                        problem = "train connection lacks incoming or outgoing flow";
                    else trainTargets++;
                }
                else if (air)
                {
                    if (attached.m_class.m_subService != ItemClass.SubService.PublicTransportPlane)
                        problem = "flight-path node has a building that is not an airplane connection";
                    else if ((building.m_flags & global::Building.Flags.IncomingOutgoing) !=
                             global::Building.Flags.IncomingOutgoing)
                        problem = "airplane connection lacks incoming or outgoing flow";
                    else planeTargets++;
                }
                if (problem != "ok") failures++;
                rows.Add("outside-node\t" + i + "\t" + (node.Info == null ? "none" : node.Info.name) + "\t" +
                    node.m_position + "\tbuilding=" + (attached == null ? "none" : attached.name) + ";" + problem);
            }
            int plannedNodes = 0, plannedRailNodes = 0, plannedAirNodes = 0;
            HashSet<string> plannedOutside = new HashSet<string>();
            foreach (XmlNode source in Plan().SelectNodes("/city/nodes/n[@outside='1']"))
            {
                plannedNodes++;
                plannedOutside.Add(source.Attributes["id"].Value);
            }
            HashSet<string> plannedRail = new HashSet<string>();
            foreach (XmlNode source in Plan().SelectNodes("/city/roads/r[@kind='rail']"))
            {
                if (plannedOutside.Contains(source.Attributes["a"].Value)) plannedRail.Add(source.Attributes["a"].Value);
                if (plannedOutside.Contains(source.Attributes["b"].Value)) plannedRail.Add(source.Attributes["b"].Value);
            }
            plannedRailNodes = plannedRail.Count;
            HashSet<string> plannedAir = new HashSet<string>();
            foreach (XmlNode source in Plan().SelectNodes("/city/roads/r[@kind='airpath']"))
            {
                if (plannedOutside.Contains(source.Attributes["a"].Value)) plannedAir.Add(source.Attributes["a"].Value);
                if (plannedOutside.Contains(source.Attributes["b"].Value)) plannedAir.Add(source.Attributes["b"].Value);
            }
            plannedAirNodes = plannedAir.Count;
            int plannedStations = Plan().SelectNodes("/city/buildings/b[@kind='train_station']").Count;
            int plannedAirports = Plan().SelectNodes("/city/buildings/b[@kind='airport']").Count;
            if (outsideNodes != plannedNodes || trainTargets != plannedRailNodes || planeTargets != plannedAirNodes)
            {
                failures++;
                rows.Add("summary\t0\toutside-nodes\t\tcreated=" + outsideNodes + ";planned=" + plannedNodes +
                    ";trainConnections=" + trainTargets + ";plannedTrainConnections=" + plannedRailNodes +
                    ";airplaneConnections=" + planeTargets + ";plannedAirplaneConnections=" + plannedAirNodes);
            }
            int stations = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                TransportStationAI station;
                if (!IsTrainStation((ushort)i, out station)) continue;
                stations++;
                int failed, waiting;
                int links = StationConnectionNodes((ushort)i, out failed, out waiting);
                string problem = "ok";
                if (links < 2 * trainTargets) problem = "station is not linked to every train connection";
                else if (failed != 0) problem = "intercity connection paths failed";
                if (problem != "ok") failures++;
                rows.Add("station\t" + i + "\t" + Singleton<InstanceManager>.instance.GetName(
                    new InstanceID { Building = (ushort)i }) + "\t" + buildings.m_buildings.m_buffer[i].m_position +
                    "\tconnectionNodes=" + links + ";expected=" + 2 * trainTargets + ";waitingNodes=" + waiting +
                    ";failedSegments=" + failed + ";intercityTrains=" + IntercityTrains((ushort)i) + ";" + problem);
            }
            if (stations != plannedStations)
            {
                failures++;
                rows.Add("summary\t0\ttrain-stations\t\tcreated=" + stations + ";planned=" + plannedStations);
            }
            int airports = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                TransportStationAI airport;
                if (!IsAirport((ushort)i, out airport)) continue;
                airports++;
                global::Building building = buildings.m_buildings.m_buffer[i];
                global::Building apron = buildings.m_buildings.m_buffer[building.m_subBuilding];
                int failed, waiting;
                int links = StationConnectionNodes((ushort)i, out failed, out waiting);
                string problem = "ok";
                if (links < 2 * planeTargets) problem = "airport is not linked to every airplane connection";
                else if (failed != 0) problem = "airplane connection paths failed";
                else if (building.m_subBuilding == 0 || apron.Info == null || apron.m_parentBuilding != i ||
                         apron.Info.name != "Airport Apron") problem = "airport has no apron";
                else if ((building.m_flags & global::Building.Flags.Completed) == 0 ||
                         (building.m_flags & (global::Building.Flags.Abandoned | global::Building.Flags.BurnedDown)) != 0)
                    problem = "airport is not an operating building";
                if (problem != "ok") failures++;
                rows.Add("airport\t" + i + "\t" + Singleton<InstanceManager>.instance.GetName(
                    new InstanceID { Building = (ushort)i }) + "\t" + building.m_position +
                    "\tconnectionNodes=" + links + ";expected=" + 2 * planeTargets + ";waitingNodes=" + waiting +
                    ";failedSegments=" + failed + ";apron=" + building.m_subBuilding +
                    ";intercityPlanes=" + IntercityVehicles((ushort)i, VehicleInfo.VehicleType.Plane) +
                    ";flags=" + building.m_flags + ";" + problem);
            }
            if (airports != plannedAirports)
            {
                failures++;
                rows.Add("summary\t0\tairports\t\tcreated=" + airports + ";planned=" + plannedAirports);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-outside.tsv"), rows.ToArray());
            Bootstrap.Log("Outside connection verification: outsideNodes=" + outsideNodes + ", trainConnections=" +
                trainTargets + ", trainStations=" + stations + ", airplaneConnections=" + planeTargets +
                ", airports=" + airports + ", failures=" + failures);
            return failures;
        }
    }
}
