using System;
using System.Collections.Generic;
using System.IO;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    // Explains an airport connection whose path the game could not find. It records the lane definitions of the
    // airplane networks, the lookups TransportLineAI.StartPathFind makes at both ends of each connection segment,
    // and the result of searching the flight path with the arguments the game uses and with a larger length
    // limit. Read-only apart from short-lived path units, which are released.
    internal static partial class CityBuilder
    {
        private static readonly string[] AirplaneNetworks = {
            "Airplane Line", "Airplane Stop", "Airplane Taxiway", "Airplane Runway", "Airplane Path",
            "Airplane Connection Path"
        };

        private static PathUnit.Position LanePosition(uint laneID, byte offset)
        {
            NetManager net = Singleton<NetManager>.instance;
            PathUnit.Position position = default(PathUnit.Position);
            if (laneID == 0) return position;
            ushort segment = net.m_lanes.m_buffer[laneID].m_segment;
            uint lane = net.m_segments.m_buffer[segment].m_lanes;
            for (int index = 0; lane != 0 && index < 32; index++)
            {
                if (lane == laneID)
                {
                    position.m_segment = segment;
                    position.m_lane = (byte)index;
                    position.m_offset = offset;
                    return position;
                }
                lane = net.m_lanes.m_buffer[lane].m_nextLane;
            }
            return position;
        }

        private static string Describe(PathUnit.Position position)
        {
            if (position.m_segment == 0) return "none";
            NetInfo info = Singleton<NetManager>.instance.m_segments.m_buffer[position.m_segment].Info;
            string lane = "?";
            if (info != null && position.m_lane < info.m_lanes.Length)
            {
                NetInfo.Lane definition = info.m_lanes[position.m_lane];
                lane = definition.m_laneType + "/" + definition.m_vehicleType + "/" + definition.m_stopType;
            }
            return position.m_segment + ":" + position.m_lane + "@" + position.m_offset + "(" +
                (info == null ? "none" : info.name) + " " + lane + ")";
        }

        // Segments within reach of a point that the lookup of a connection did not accept, with the class that
        // the lookup filters on, so that a mismatch between the line and the net it must reach is visible.
        private static void NearbySegments(List<string> rows, string label, Vector3 position, float radius)
        {
            NetManager net = Singleton<NetManager>.instance;
            int listed = 0;
            for (int i = 1; i < net.m_segments.m_buffer.Length && listed < 24; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || segment.Info == null) continue;
                if (segment.m_bounds.SqrDistance(position) > radius * radius) continue;
                listed++;
                rows.Add("near\t" + label + "\t" + i + " " + segment.Info.name + ";service=" +
                    segment.Info.m_class.m_service + ";subService=" + segment.Info.m_class.m_subService +
                    ";layer=" + segment.Info.m_class.m_layer + ";flags=" + segment.m_flags);
            }
        }

        // The lookup StartPathFind makes at one end of a connection segment: the nearest pedestrian lane that
        // serves the line's vehicles, then the vehicle lane beside it, which is where a path starts or ends.
        private static PathUnit.Position StopLaneAt(List<string> rows, string label, Vector3 position, TransportLineAI line)
        {
            NetManager net = Singleton<NetManager>.instance;
            PathUnit.Position first, second;
            float firstDistance, secondDistance;
            bool found = PathManager.FindPathPosition(position, line.m_netService, line.m_secondaryNetService,
                NetInfo.LaneType.Pedestrian, VehicleInfo.VehicleType.None, VehicleInfo.VehicleCategory.None,
                line.m_vehicleType, true, false, 32f, false, true,
                out first, out second, out firstDistance, out secondDistance);
            rows.Add("lookup\t" + label + "\tfound=" + found + ";at=" + position + ";first=" + Describe(first) +
                ";distance=" + (found ? Math.Sqrt(firstDistance).ToString("0.0", Culture) : "none") +
                ";second=" + Describe(second));
            PathUnit.Position stop = default(PathUnit.Position);
            if (!found)
            {
                NearbySegments(rows, label, position, 48f);
                return stop;
            }
            foreach (VehicleInfo.VehicleCategory category in new VehicleInfo.VehicleCategory[] {
                VehicleInfo.VehicleCategory.All, VehicleInfo.VehicleCategory.None })
            {
                int laneIndex;
                uint laneID;
                bool vehicleLane = net.m_segments.m_buffer[first.m_segment].GetClosestLane(first.m_lane,
                    NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle, line.m_vehicleType, category,
                    out laneIndex, out laneID);
                rows.Add("stop-lane\t" + label + "\tcategory=" + category + ";found=" + vehicleLane +
                    ";lane=" + laneIndex);
                if (category == VehicleInfo.VehicleCategory.All && vehicleLane)
                {
                    stop = first;
                    stop.m_lane = (byte)laneIndex;
                    stop.m_offset = 128;
                }
            }
            return stop;
        }

        // Searches the flight path as StartPathFind does, and again with other limits, and records the outcome.
        private static void TestPath(List<string> rows, string label, PathUnit.Position start, PathUnit.Position end,
            float maxLength, VehicleInfo.VehicleCategory category)
        {
            PathManager paths = Singleton<PathManager>.instance;
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (start.m_segment == 0 || end.m_segment == 0)
            {
                rows.Add("path\t" + label + "\tskipped;start=" + Describe(start) + ";end=" + Describe(end));
                return;
            }
            uint unit;
            if (!paths.CreatePath(out unit, ref simulation.m_randomizer, simulation.m_currentBuildIndex, start,
                default(PathUnit.Position), end, default(PathUnit.Position),
                NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle, VehicleInfo.VehicleType.Plane,
                category, maxLength, false, true, true, true))
            {
                rows.Add("path\t" + label + "\tallocation failed");
                return;
            }
            try
            {
                paths.WaitForAllPaths();
                PathUnit path = paths.m_pathUnits.m_buffer[unit];
                rows.Add("path\t" + label + "\tmaxLength=" + maxLength.ToString(Culture) + ";category=" + category +
                    ";flags=" + path.m_pathFindFlags + ";found=" + ((path.m_pathFindFlags & PathUnit.FLAG_READY) != 0) +
                    ";length=" + path.m_length.ToString(Culture) + ";positions=" + path.m_positionCount +
                    ";start=" + Describe(start) + ";end=" + Describe(end));
            }
            finally
            {
                paths.ReleasePath(unit);
            }
        }

        public static void DiagnoseAirportPaths(string filename)
        {
            NetManager net = Singleton<NetManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            PathManager paths = Singleton<PathManager>.instance;
            List<string> rows = new List<string> { "kind\tid\tdetail" };
            foreach (string name in AirplaneNetworks)
            {
                NetInfo info = PrefabCollection<NetInfo>.FindLoaded(name);
                if (info == null) { rows.Add("net\t" + name + "\tmissing"); continue; }
                TransportLineAI line = info.m_netAI as TransportLineAI;
                rows.Add("net\t" + name + "\tai=" + info.m_netAI.GetType().Name + ";service=" + info.m_class.m_service +
                    ";subService=" + info.m_class.m_subService + ";level=" + info.m_class.m_level +
                    ";layer=" + info.m_class.m_layer + ";vehicleTypes=" + info.m_vehicleTypes +
                    (line == null ? string.Empty : ";netService=" + line.m_netService + ";secondaryNetService=" +
                        line.m_secondaryNetService + ";lineVehicleType=" + line.m_vehicleType));
                for (int i = 0; i < info.m_lanes.Length; i++)
                {
                    NetInfo.Lane lane = info.m_lanes[i];
                    rows.Add("lane\t" + name + "#" + i + "\ttype=" + lane.m_laneType + ";vehicle=" + lane.m_vehicleType +
                        ";category=" + lane.vehicleCategory + ";stop=" + lane.m_stopType +
                        ";direction=" + lane.m_finalDirection + ";speed=" + lane.m_speedLimit.ToString(Culture) +
                        ";allowConnect=" + lane.m_allowConnect + ";position=" + lane.m_position.ToString(Culture));
                }
            }
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                TransportStationAI station;
                if (!IsAirport((ushort)i, out station)) continue;
                global::Building building = buildings.m_buildings.m_buffer[i];
                TransportLineAI lineAI = station.m_transportLineInfo.m_netAI as TransportLineAI;
                if (lineAI == null) continue;
                int count, waiting;
                PathUnit.Position airportStop = default(PathUnit.Position);
                PathUnit.Position outsideStop = default(PathUnit.Position);
                foreach (ushort segmentID in StationConnectionSegments((ushort)i, out count, out waiting))
                {
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    NetNode start = net.m_nodes.m_buffer[segment.m_startNode];
                    NetNode end = net.m_nodes.m_buffer[segment.m_endNode];
                    byte pathFlags = segment.m_path == 0 ? (byte)0 : paths.m_pathUnits.m_buffer[segment.m_path].m_pathFindFlags;
                    rows.Add("segment\t" + segmentID + "\tflags=" + segment.m_flags + ";path=" + segment.m_path +
                        ";pathFindFlags=" + pathFlags + ";averageLength=" + segment.m_averageLength.ToString(Culture) +
                        ";start=" + segment.m_startNode + "@" + start.m_position + "(" + start.m_flags + ")" +
                        ";end=" + segment.m_endNode + "@" + end.m_position + "(" + end.m_flags + ")");
                    PathUnit.Position from = StopLaneAt(rows, segmentID + "/start", start.m_position, lineAI);
                    PathUnit.Position to = StopLaneAt(rows, segmentID + "/end", end.m_position, lineAI);
                    TestPath(rows, "segment " + segmentID + " as the game asks", from, to, 20000f,
                        VehicleInfo.VehicleCategory.All);
                    TestPath(rows, "segment " + segmentID + " with a longer limit", from, to, 1000000f,
                        VehicleInfo.VehicleCategory.All);
                    TestPath(rows, "segment " + segmentID + " without a category", from, to, 1000000f,
                        VehicleInfo.VehicleCategory.None);
                    float toAirport = (start.m_position - building.m_position).sqrMagnitude;
                    float toOutside = (end.m_position - building.m_position).sqrMagnitude;
                    if (toAirport < toOutside) { airportStop = from; outsideStop = to; }
                    else { airportStop = to; outsideStop = from; }
                }
                // The stretches of the journey, from the stop to each runway end and from there to the outside.
                ushort node = building.m_netNode;
                for (int guard = 0; node != 0 && guard < 32768; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[node];
                    if (data.Info != null && data.Info.m_netAI is RunwayAI && (data.m_flags & NetNode.Flags.End) != 0)
                    {
                        PathUnit.Position runwayEnd = LanePosition(data.m_lane, data.m_laneOffset);
                        string label = "runway end " + node;
                        TestPath(rows, label + " from the stop", airportStop, runwayEnd, 20000f, VehicleInfo.VehicleCategory.All);
                        TestPath(rows, label + " to the stop", runwayEnd, airportStop, 20000f, VehicleInfo.VehicleCategory.All);
                        TestPath(rows, label + " to the outside", runwayEnd, outsideStop, 20000f, VehicleInfo.VehicleCategory.All);
                        TestPath(rows, label + " from the outside", outsideStop, runwayEnd, 20000f, VehicleInfo.VehicleCategory.All);
                    }
                    node = data.m_nextBuildingNode;
                }
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            Bootstrap.Log("Airport path diagnostics: rows=" + rows.Count);
        }
    }
}
