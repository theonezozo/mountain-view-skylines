using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    internal static partial class CityBuilder
    {
        private static List<ushort> NodeSegments(ushort node)
        {
            NetManager net = Singleton<NetManager>.instance;
            List<ushort> result = new List<ushort>();
            for (int slot = 0; slot < 8; slot++)
            {
                ushort segment = net.m_nodes.m_buffer[node].GetSegment(slot);
                if (segment != 0 && (net.m_segments.m_buffer[segment].m_flags & NetSegment.Flags.Created) != 0)
                    result.Add(segment);
            }
            return result;
        }

        private static NetInfo.Direction CarDirections(NetInfo info)
        {
            NetInfo.Direction result = NetInfo.Direction.None;
            foreach (NetInfo.Lane lane in info.m_lanes)
                if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) != 0)
                    result |= lane.m_finalDirection & NetInfo.Direction.Both;
            return result;
        }

        private static NetInfo.Direction CarDirections(NetSegment segment, ushort origin)
        {
            NetInfo.Direction result = CarDirections(segment.Info);
            if (((segment.m_flags & NetSegment.Flags.Invert) != 0) != (segment.m_startNode != origin))
                result = NetInfo.InvertDirection(result);
            return result;
        }

        private static string RoadName(ushort id)
        {
            if ((Singleton<NetManager>.instance.m_segments.m_buffer[id].m_flags & NetSegment.Flags.CustomName) == 0)
                return "";
            return Singleton<InstanceManager>.instance.GetName(new InstanceID { NetSegment = id });
        }

        private static ushort ReplaceRoadLink(ushort id, ushort a, ushort b, NetInfo info, string name, bool invert)
        {
            NetManager net = Singleton<NetManager>.instance;
            net.ReleaseSegment(id, true);
            Vector3 direction = net.m_nodes.m_buffer[b].m_position - net.m_nodes.m_buffer[a].m_position;
            direction.y = 0;
            direction.Normalize();
            ushort created;
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (!net.CreateSegment(out created, ref random, info, a, b, direction, -direction,
                simulation.m_currentBuildIndex++, simulation.m_currentBuildIndex++, invert))
                throw new InvalidOperationException("Could not replace an overlapping native road");
            if (!string.IsNullOrEmpty(name)) net.SetSegmentNameImpl(created, name);
            return created;
        }

        private static bool NormalizeRoadOverlap(ushort origin)
        {
            NetManager net = Singleton<NetManager>.instance;
            List<ushort> roads = NodeSegments(origin).Where(id =>
            {
                NetSegment segment = net.m_segments.m_buffer[id];
                return segment.Info != null && segment.Info.m_class.m_service == ItemClass.Service.Road &&
                    (segment.m_flags & NetSegment.Flags.Untouchable) == 0 &&
                    CarDirections(segment.Info) != NetInfo.Direction.None;
            }).ToList();
            Vector3 position = net.m_nodes.m_buffer[origin].m_position;
            for (int i = 0; i < roads.Count; i++)
                for (int j = i + 1; j < roads.Count; j++)
                {
                    ushort nearID = roads[i], farID = roads[j];
                    NetSegment near = net.m_segments.m_buffer[nearID], far = net.m_segments.m_buffer[farID];
                    ushort nearNode = near.m_startNode == origin ? near.m_endNode : near.m_startNode;
                    ushort farNode = far.m_startNode == origin ? far.m_endNode : far.m_startNode;
                    Vector3 shortDelta = net.m_nodes.m_buffer[nearNode].m_position - position;
                    Vector3 longDelta = net.m_nodes.m_buffer[farNode].m_position - position;
                    shortDelta.y = longDelta.y = 0;
                    if (shortDelta.sqrMagnitude > longDelta.sqrMagnitude)
                    {
                        ushort swap = nearID; nearID = farID; farID = swap;
                        near = net.m_segments.m_buffer[nearID]; far = net.m_segments.m_buffer[farID];
                        swap = nearNode; nearNode = farNode; farNode = swap;
                        Vector3 delta = shortDelta; shortDelta = longDelta; longDelta = delta;
                    }
                    float fraction = Vector3.Dot(shortDelta, longDelta) / longDelta.sqrMagnitude;
                    if (fraction <= 0 || fraction > 1 || shortDelta.magnitude < 8 ||
                        (shortDelta - longDelta * fraction).magnitude > 0.05f) continue;
                    float expectedY = Mathf.Lerp(position.y, net.m_nodes.m_buffer[farNode].m_position.y, fraction);
                    if (Mathf.Abs(expectedY - net.m_nodes.m_buffer[nearNode].m_position.y) > 0.5f) continue;
                    if (nearNode != farNode && (longDelta - shortDelta).magnitude < 8) continue;
                    NetInfo.Direction allowed = CarDirections(near, origin) | CarDirections(far, origin);
                    NetInfo shared = new NetInfo[] { near.Info, far.Info }
                        .Where(info => CarDirections(info) == NetInfo.Direction.Both || allowed != NetInfo.Direction.Both)
                        .OrderByDescending(info => info.m_halfWidth).FirstOrDefault();
                    if (shared == null) shared = Net("Basic Road");
                    string nearName = RoadName(nearID), farName = RoadName(farID);
                    if (string.IsNullOrEmpty(nearName)) nearName = farName;
                    if (nearNode != farNode && NodeSegments(nearNode).Count == 8)
                        throw new InvalidOperationException("Overlapping road reaches a full native junction: " + nearNode);
                    if (near.Info != shared || CarDirections(near, origin) != allowed)
                    {
                        bool reverse = (allowed == NetInfo.Direction.Backward) !=
                            (CarDirections(shared) == NetInfo.Direction.Backward);
                        ReplaceRoadLink(nearID, reverse ? nearNode : origin, reverse ? origin : nearNode,
                            shared, nearName, false);
                    }
                    if (nearNode == farNode) net.ReleaseSegment(farID, true);
                    else
                        ReplaceRoadLink(farID, far.m_startNode == origin ? nearNode : far.m_startNode,
                            far.m_endNode == origin ? nearNode : far.m_endNode, far.Info, farName,
                            (far.m_flags & NetSegment.Flags.Invert) != 0);
                    return true;
                }
            return false;
        }

        private static void NormalizeRoadOverlaps()
        {
            NetManager net = Singleton<NetManager>.instance;
            int total = 0;
            for (int pass = 0; pass < 16; pass++)
            {
                int changes = 0;
                for (int node = 1; node < net.m_nodes.m_buffer.Length; node++)
                    if ((net.m_nodes.m_buffer[node].m_flags & NetNode.Flags.Created) != 0 &&
                        NormalizeRoadOverlap((ushort)node)) changes++;
                total += changes;
                if (changes == 0)
                {
                    Bootstrap.Log("Merged " + total + " overlapping native road sections without adding new streets");
                    return;
                }
            }
            throw new InvalidOperationException("Native road-overlap normalization did not converge");
        }

        private static Vector3 SwitchTangent(Vector3 direction, Vector3 branch)
        {
            direction.y = branch.y = 0;
            direction.Normalize();
            Vector3 lateral = branch - direction * Vector3.Dot(branch, direction);
            if (lateral.sqrMagnitude < 0.0001f) lateral = new Vector3(-direction.z, 0, direction.x);
            // Coincident fork tangents break the native cyclic left/right segment ordering.
            float angle = 8 * Mathf.Deg2Rad;
            return direction * Mathf.Cos(angle) + lateral.normalized * Mathf.Sin(angle);
        }

        private static void RepairRailJunctions()
        {
            NetManager net = Singleton<NetManager>.instance;
            int changed = 0;
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || !CarriesTrains(segment.Info) ||
                    RoadName((ushort)i) != "Caltrain station approach") continue;
                foreach (ushort node in new ushort[] { segment.m_startNode, segment.m_endNode })
                {
                    List<ushort> connected = NodeSegments(node).Where(id => CarriesTrains(net.m_segments.m_buffer[id].Info)).ToList();
                    if (connected.Count < 3) continue;
                    Vector3 direction = node == segment.m_startNode ? segment.m_startDirection : segment.m_endDirection;
                    direction.y = 0;
                    direction.Normalize();
                    if (!connected.Any(id => id != i && Vector3.Dot(direction,
                        (net.m_segments.m_buffer[id].m_startNode == node ?
                            net.m_segments.m_buffer[id].m_startDirection : net.m_segments.m_buffer[id].m_endDirection).normalized) > 0.999f))
                        continue;
                    ushort other = node == segment.m_startNode ? segment.m_endNode : segment.m_startNode;
                    Vector3 tangent = SwitchTangent(direction,
                        net.m_nodes.m_buffer[other].m_position - net.m_nodes.m_buffer[node].m_position);
                    if (node == segment.m_startNode) net.m_segments.m_buffer[i].m_startDirection = tangent;
                    else net.m_segments.m_buffer[i].m_endDirection = tangent;
                    net.UpdateNode(node);
                    net.UpdateSegment((ushort)i);
                    foreach (ushort id in connected)
                    {
                        net.m_segments.m_buffer[id].UpdateStartSegments(id);
                        net.m_segments.m_buffer[id].UpdateEndSegments(id);
                    }
                    changed++;
                }
            }
            Bootstrap.Log("Separated " + changed + " coincident native rail-switch tangents");
        }

        private static int AuditJunctionOrder()
        {
            NetManager net = Singleton<NetManager>.instance;
            List<string> failures = new List<string> { "node\tposition\tservice\tsegments\treached\tseed" };
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) == 0) continue;
                List<ushort> connected = NodeSegments((ushort)i);
                if (!connected.Any(id => net.m_segments.m_buffer[id].Info != null &&
                    (net.m_segments.m_buffer[id].Info.m_class.m_service == ItemClass.Service.Road ||
                     CarriesTrains(net.m_segments.m_buffer[id].Info)))) continue;
                foreach (IGrouping<ItemClass.Service, ushort> group in connected
                    .Where(id => net.m_segments.m_buffer[id].Info != null)
                    .GroupBy(id => net.m_segments.m_buffer[id].Info.GetConnectionClass().m_service))
                {
                    if (group.Key != ItemClass.Service.Road && group.Key != ItemClass.Service.PublicTransport) continue;
                    HashSet<ushort> expected = new HashSet<ushort>(group);
                    if (expected.Count < 2) continue;
                    foreach (ushort seed in expected)
                    {
                        HashSet<ushort> reached = new HashSet<ushort>();
                        ushort current = seed;
                        while (current != 0 && reached.Add(current) && reached.Count <= 8)
                            current = net.m_segments.m_buffer[current].GetRightSegment((ushort)i);
                        if (current == seed && reached.SetEquals(expected)) continue;
                        failures.Add(i + "\t" + net.m_nodes.m_buffer[i].m_position + "\t" + group.Key +
                            "\t" + expected.Count + "\t" + reached.Count + "\t" + seed);
                        break;
                    }
                }
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-junctions.tsv"), failures.ToArray());
            return failures.Count - 1;
        }

        // Every planned place where a road meets the railway must come out of the native simulation as a level
        // crossing, nothing else may join road and rail, and Shoreline Boulevard, which passes over Central
        // Expressway, must share no node with it.
        private static int AuditLevelCrossings(out int native, out int planned)
        {
            NetManager net = Singleton<NetManager>.instance;
            HashSet<string> railNodes = new HashSet<string>(), roadNodes = new HashSet<string>();
            foreach (XmlNode road in Plan().SelectNodes("/city/roads/r"))
            {
                HashSet<string> target = road.Attributes["kind"].Value == "rail" ? railNodes : roadNodes;
                target.Add(road.Attributes["a"].Value);
                target.Add(road.Attributes["b"].Value);
            }
            railNodes.IntersectWith(roadNodes);
            planned = railNodes.Count;
            native = 0;
            int failures = 0;
            List<string> rows = new List<string> { "node\tposition\troadSegments\trailSegments\tlevelCrossing\troads" };
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) == 0) continue;
                int roads = 0, rails = 0;
                HashSet<string> names = new HashSet<string>();
                foreach (ushort id in NodeSegments((ushort)i))
                {
                    NetInfo info = net.m_segments.m_buffer[id].Info;
                    if (info == null) continue;
                    if (CarriesTrains(info)) rails++;
                    else if (info.m_class.m_service == ItemClass.Service.Road) { roads++; names.Add(RoadName(id)); }
                }
                if (names.Contains("Central Expressway") && names.Any(name => name.Contains("Shoreline Boulevard")))
                {
                    rows.Add(i + "\t" + net.m_nodes.m_buffer[i].m_position + "\t" + roads + "\t" + rails +
                        "\tShoreline meets Central Expressway\t" + string.Join("/", names.ToArray()));
                    failures++;
                }
                bool crossing = (net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.LevelCrossing) != 0;
                if (!crossing && (roads == 0 || rails == 0)) continue;
                rows.Add(i + "\t" + net.m_nodes.m_buffer[i].m_position + "\t" + roads + "\t" + rails +
                    "\t" + crossing + "\t" + string.Join("/", names.ToArray()));
                if (crossing) native++;
                if (!crossing) failures++;
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-crossings.tsv"), rows.ToArray());
            return failures + Math.Abs(native - planned);
        }
    }
}
