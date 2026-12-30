using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using ColossalFramework;
using ColossalFramework.Math;
using UnityEngine;

namespace MountainView
{
    internal static partial class CityBuilder
    {
        private static readonly CultureInfo Culture = CultureInfo.InvariantCulture;
        private static Randomizer random = new Randomizer(1544956);
        private static readonly Dictionary<int, ushort> nodes = new Dictionary<int, ushort>();
        private static readonly Dictionary<string, NetInfo> networks = new Dictionary<string, NetInfo>();
        private static readonly Dictionary<string, List<BuildingInfo>> models = new Dictionary<string, List<BuildingInfo>>();
        private static readonly List<ushort> homes = new List<ushort>();
        private static readonly List<uint> jobs = new List<uint>();
        private static readonly List<Lot> lots = new List<Lot>();
        private static readonly Dictionary<int, List<Lot>> lotGrid = new Dictionary<int, List<Lot>>();
        private static readonly Dictionary<string, ushort> namedBuildings = new Dictionary<string, ushort>();
        private static XmlDocument cityPlan;
        private static byte[] officialZones;
        private static byte[] zoneTargets;
        private static int openCellsAssigned;
        private static int buildingsCreated;
        private static int residentsCreated;

        private static XmlDocument Plan()
        {
            if (cityPlan == null)
            {
                cityPlan = new XmlDocument();
                cityPlan.XmlResolver = null;
                cityPlan.Load(Path.Combine(Bootstrap.Root, "city.xml"));
            }
            return cityPlan;
        }

        private static bool CorrectedPlan
        {
            get { return Plan().DocumentElement.GetAttribute("version") == "2"; }
        }

        private static bool ZonePermitted(ItemClass.Zone zone, Vector3 position)
        {
            if (!CorrectedPlan) return true;
            if (officialZones == null)
            {
                officialZones = File.ReadAllBytes(Path.Combine(Bootstrap.Root, "zoning.raw"));
                if (officialZones.Length != 1200 * 1200)
                    throw new InvalidDataException("The official zoning grid has incorrect dimensions");
            }
            int x = Mathf.FloorToInt((position.x + 4800) / 8);
            int z = Mathf.FloorToInt((position.z + 4800) / 8);
            return x >= 0 && x < 1200 && z >= 0 && z < 1200 &&
                (officialZones[z * 1200 + x] & (1 << (int)zone)) != 0;
        }

        // The zone type the official map gives unbuilt land at this position; Unzoned outside Mountain View.
        private static ItemClass.Zone ZoneTarget(Vector3 position)
        {
            if (!CorrectedPlan) return ItemClass.Zone.Unzoned;
            if (zoneTargets == null)
            {
                zoneTargets = File.ReadAllBytes(Path.Combine(Bootstrap.Root, "zone-target.raw"));
                if (zoneTargets.Length != 1200 * 1200)
                    throw new InvalidDataException("The official zone target grid has incorrect dimensions");
            }
            int x = Mathf.FloorToInt((position.x + 4800) / 8);
            int z = Mathf.FloorToInt((position.z + 4800) / 8);
            return x >= 0 && x < 1200 && z >= 0 && z < 1200 ?
                (ItemClass.Zone)zoneTargets[z * 1200 + x] : ItemClass.Zone.Unzoned;
        }

        private sealed class Lot
        {
            public Vector3 Position;
            public float Angle;
            public int Width;
            public int Depth;
            public ItemClass.Zone Zone;
        }

        private static float Number(XmlNode node, string name)
        {
            return float.Parse(node.Attributes[name].Value, Culture);
        }

        private static int Integer(XmlNode node, string name)
        {
            return int.Parse(node.Attributes[name].Value, Culture);
        }

        private static Vector3 Position(float x, float z)
        {
            return new Vector3(x, Singleton<TerrainManager>.instance.SampleRawHeightSmooth(new Vector3(x, 0, z)), z);
        }

        private static NetInfo Net(string name)
        {
            NetInfo result;
            if (!networks.TryGetValue(name, out result))
            {
                result = PrefabCollection<NetInfo>.FindLoaded(name);
                if (result == null) throw new InvalidOperationException("Required native network is missing: " + name);
                networks.Add(name, result);
            }
            return result;
        }

        private static string NetworkName(string kind, bool elevated)
        {
            string name;
            switch (kind)
            {
                case "highway": name = "Highway"; break;
                case "ramp": return elevated ? "HighwayRampElevated" : "HighwayRamp";
                case "avenue": name = "Large Road"; break;
                case "collector": name = "Small 4 Lane Road"; break;
                case "service": name = "Gravel Road"; break;
                case "oneway": name = "Oneway Road"; break;
                case "rail": name = "Train Track"; break;
                case "airpath": return "Airplane Path";
                default: name = "Basic Road"; break;
            }
            return name + (elevated ? " Elevated" : "");
        }

        // Only a Train Connection Track node creates the native Train Connection building that
        // intercity trains need; plain Train Track nodes at the map edge create nothing.
        // The Airplane Connection Path does the same for the native Airplane Connection building.
        private static string RoadNetworkName(XmlNode road, bool elevated)
        {
            string kind = road.Attributes["kind"].Value;
            XmlAttribute origin = road.Attributes["osm"];
            if (kind == "rail" && origin != null && origin.Value == "synthetic-outside-connection")
                return elevated ? "Train Connection Track Elevated" : "Train Connection Track";
            if (kind == "airpath" && origin != null && origin.Value == "synthetic-airport-connection")
                return "Airplane Connection Path";
            return NetworkName(kind, elevated);
        }

        private static ushort Node(NetInfo info, Vector3 position, bool outside, float elevation)
        {
            ushort id;
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            NetManager manager = Singleton<NetManager>.instance;
            if (!manager.CreateNode(out id, ref random, info, position, simulation.m_currentBuildIndex++))
                throw new InvalidOperationException("The native network node limit was reached");
            if (outside) manager.m_nodes.m_buffer[id].m_flags |= NetNode.Flags.Outside;
            manager.m_nodes.m_buffer[id].m_elevation = (byte)Mathf.Clamp(Mathf.Abs(elevation), 0, 255);
            if (elevation != 0) manager.m_nodes.m_buffer[id].m_flags &= ~NetNode.Flags.OnGround;
            if (elevation < 0) manager.m_nodes.m_buffer[id].m_flags |= NetNode.Flags.Underground;
            return id;
        }

        private static ushort Segment(NetInfo info, ushort a, ushort b, string name)
        {
            NetManager manager = Singleton<NetManager>.instance;
            Vector3 direction = manager.m_nodes.m_buffer[b].m_position - manager.m_nodes.m_buffer[a].m_position;
            direction.y = 0;
            direction.Normalize();
            return Segment(info, a, b, name, direction, -direction);
        }

        private static ushort Segment(NetInfo info, ushort a, ushort b, string name,
            Vector3 startDirection, Vector3 endDirection)
        {
            NetManager manager = Singleton<NetManager>.instance;
            ushort id;
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (!manager.CreateSegment(out id, ref random, info, a, b, startDirection, endDirection,
                simulation.m_currentBuildIndex++, simulation.m_currentBuildIndex++, false))
                throw new InvalidOperationException("Failed to create a native network segment");
            if (!string.IsNullOrEmpty(name)) manager.SetSegmentNameImpl(id, name);
            return id;
        }

        public static IEnumerable<Action> BuildSteps()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (simulation.m_metaData.m_gameInstanceIdentifier != Bootstrap.RunIdentifier ||
                Singleton<CitizenManager>.instance.m_citizenCount != 0 ||
                Singleton<BuildingManager>.instance.m_buildingCount != 0)
                throw new InvalidOperationException("The generator requires its own newly initialized, empty city");
            XmlDocument document = Plan();
            Bootstrap.Log("Applying real terrain");
            yield return delegate
            {
                simulation.m_timeOffsetTicks = simulation.m_metaData.m_currentDateTime.Ticks -
                    simulation.m_currentFrameIndex * simulation.m_timePerFrame.Ticks;
                simulation.m_dayTimeOffsetFrames = ((SimulationManager.DAYTIME_FRAMES >> 1) -
                    simulation.m_currentFrameIndex) & (SimulationManager.DAYTIME_FRAMES - 1);
                SetTerrain(document);
                UnlockLand();
                CacheBuildings();
            };
            Bootstrap.Log("Creating real street and railway network");
            // Track inside an inline station lot is the native platform itself, so the planned edges are not built.
            List<XmlNode> roads = document.SelectNodes("/city/roads/r[not(@station)]").Cast<XmlNode>().ToList();
            Dictionary<int, XmlNode> sourceNodes = new Dictionary<int, XmlNode>();
            foreach (XmlNode node in document.SelectNodes("/city/nodes/n"))
                sourceNodes.Add(Integer(node, "id"), node);
            // Keep each native terrain-update batch local rather than repainting the entire map.
            roads.Sort(delegate(XmlNode a, XmlNode b)
            {
                return SpatialOrder(sourceNodes[Integer(a, "a")]).CompareTo(SpatialOrder(sourceNodes[Integer(b, "a")]));
            });
            for (int offset = 0; offset < roads.Count; offset += 500)
            {
                int start = offset;
                yield return delegate { CreateRoads(roads, sourceNodes, start, 500); };
            }
            if (CorrectedPlan) yield return NormalizeRoadOverlaps;
            Bootstrap.Log("Placing neighborhoods and landmark approximations");
            List<XmlNode> buildings = document.SelectNodes("/city/buildings/b").Cast<XmlNode>().ToList();
            buildings.Sort(delegate(XmlNode a, XmlNode b) { return SpatialOrder(a).CompareTo(SpatialOrder(b)); });
            for (int offset = 0; offset < buildings.Count; offset += 100)
            {
                int start = offset;
                yield return delegate { CreateBuildings(buildings, start, 100); };
            }
            Bootstrap.Log("Building functional water, electricity, and service infrastructure");
            yield return Utilities;
            if (!CorrectedPlan) yield return ExpandUtilityCapacity;
            yield return ConnectWaterFacilities;
            yield return ZoneLots;
            yield return delegate { CreateDistricts(document); };
            yield return delegate { CreateTrees(document); };
            yield return delegate
            {
                FinalizeImportedConstruction();
                Populate();
                Singleton<EconomyManager>.instance.AddResource(EconomyManager.Resource.RewardAmount,
                    1000000000, ItemClass.Service.None, ItemClass.SubService.None, ItemClass.Level.None);
            };
            yield return RepairLots;
            yield return delegate { ConnectPowerSupply(false); };
            if (CorrectedPlan)
            {
                yield return ConnectTrainStations;
                yield return RefreshStationConnections;
                yield return CreateMetro;
                yield return delegate { CreateTransit(document); };
                yield return FinalizeImportedConstruction;
                yield return RepairLots;
            }
            Bootstrap.Log("BUILD COMPLETE: buildings=" + buildingsCreated + ", residents=" + residentsCreated +
                ", roads=" + roads.Count);
        }

        private static void SetTerrain(XmlDocument document)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(Bootstrap.Root, "terrain.raw"));
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            if (bytes.Length != terrain.RawHeights.Length * 2)
                throw new InvalidDataException("Heightmap dimensions do not match the native terrain");
            Buffer.BlockCopy(bytes, 0, terrain.RawHeights, 0, bytes.Length);
            Buffer.BlockCopy(bytes, 0, terrain.RawHeights2, 0, bytes.Length);
            Buffer.BlockCopy(bytes, 0, terrain.FinalHeights, 0, bytes.Length);
            for (int z = 0; z < 1080; z += 120)
                for (int x = 0; x < 1080; x += 120)
                    TerrainModify.UpdateArea(x, z, x + 120, z + 120, true, true, false);
            // A bulk import is instantaneous: do not displace sea water while
            // the ordinary terraforming simulation gradually raises its floor.
            Array.Copy(terrain.BlockHeightTargets, terrain.BlockHeights, terrain.BlockHeights.Length);
            WaterSimulation water = terrain.WaterSimulation;
            water.m_currentSeaLevel = 40;
            water.m_nextSeaLevel = 40;
            water.m_resetWater = true;
            EnsureWaterSources(document);
        }

        private static void EnsureWaterSources(XmlDocument document)
        {
            WaterSimulation water = Singleton<TerrainManager>.instance.WaterSimulation;
            List<Vector3> planned = document.SelectNodes("/city/water/w").Cast<XmlNode>()
                .Select(point => new Vector3(Number(point, "x"), 40, Number(point, "z"))).ToList();
            planned.AddRange(document.SelectNodes("/city/buildings/b[@kind='sewage' and @receivingWaterX]")
                .Cast<XmlNode>().Select(site =>
                    new Vector3(Number(site, "receivingWaterX"), 40, Number(site, "receivingWaterZ"))));
            List<Vector3> existing = new List<Vector3>();
            lock (water.m_waterSources)
            {
                for (int i = 0; i < water.m_waterSources.m_size; i++)
                    if (water.m_waterSources.m_buffer[i].m_type == WaterSource.TYPE_NATURAL)
                    {
                        existing.Add(water.m_waterSources.m_buffer[i].m_outputPosition);
                        WaterSource source = water.m_waterSources.m_buffer[i];
                        if (planned.Any(position => (source.m_outputPosition - position).sqrMagnitude < 1))
                        {
                            source.m_inputRate = 10000;
                            water.m_waterSources.m_buffer[i] = source;
                        }
                    }
            }
            foreach (Vector3 position in planned)
            {
                if (existing.Any(value => (value - position).sqrMagnitude < 1)) continue;
                WaterSource source = new WaterSource();
                source.m_type = WaterSource.TYPE_NATURAL;
                source.m_inputPosition = position;
                source.m_outputPosition = source.m_inputPosition;
                source.m_target = 40 * 64;
                // Tidal receiving waters must discharge treated effluent without raising their target level.
                source.m_inputRate = 10000;
                source.m_outputRate = 100;
                source.m_water = 10000;
                ushort id;
                if (!water.CreateWaterSource(out id, source))
                    throw new InvalidOperationException("Water source capacity exhausted");
                existing.Add(position);
            }
        }

        public static void RepairTerrain()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to change terrain in an unrelated city");
            CheckCoastalTerrain("coastal-before.tsv");
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            byte[] bytes = File.ReadAllBytes(Path.Combine(Bootstrap.Root, "terrain.raw"));
            if (bytes.Length != terrain.RawHeights.Length * 2)
                throw new InvalidDataException("Heightmap dimensions do not match the native terrain");
            Buffer.BlockCopy(bytes, 0, terrain.RawHeights, 0, bytes.Length);
            Buffer.BlockCopy(bytes, 0, terrain.RawHeights2, 0, bytes.Length);
            for (int z = 0; z < 1080; z += 120)
                for (int x = 0; x < 1080; x += 120)
                    TerrainModify.UpdateArea(x, z, x + 120, z + 120, true, true, false);
            NormalizeUtilityElevation();
            Array.Copy(terrain.BlockHeightTargets, terrain.BlockHeights, terrain.BlockHeights.Length);
            TreeManager trees = Singleton<TreeManager>.instance;
            int removedTrees = 0;
            for (uint i = 1; i < trees.m_trees.m_buffer.Length; i++)
            {
                TreeInstance tree = trees.m_trees.m_buffer[i];
                if ((tree.m_flags & (ushort)TreeInstance.Flags.Created) == 0) continue;
                if (terrain.SampleRawHeightSmooth(tree.Position) >= 40) continue;
                trees.ReleaseTree(i);
                removedTrees++;
            }
            Bootstrap.Log("Removed " + removedTrees + " trees from restored water bodies");
            XmlDocument document = new XmlDocument();
            document.XmlResolver = null;
            document.Load(Path.Combine(Bootstrap.Root, "city.xml"));
            EnsureWaterSources(document);
            terrain.WaterSimulation.m_currentSeaLevel = 40;
            terrain.WaterSimulation.m_nextSeaLevel = 40;
            terrain.WaterSimulation.m_resetWater = true;
            Bootstrap.Log("Restored mapped coastal land and lakes; reset surface water to sea level");
        }

        private static int CheckCoastalTerrain(string filename)
        {
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            Vector2[] points = {
                new Vector2(-640, 2500), new Vector2(-300, 2500),
                new Vector2(-1000, 2200), new Vector2(-1000, 2800),
                new Vector2(-1216, 3120), new Vector2(1248, 2608),
                new Vector2(1600, 2800), new Vector2(-1104, 3728)
            };
            List<string> report = new List<string> { "x\tz\trawHeight\tsurfaceHeight\twaterFloor\twaterLevel\texpected" };
            int failures = 0;
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 point = points[i];
                Vector3 position = new Vector3(point.x, 0, point.y);
                float floor, level;
                Vector3 velocity, normal;
                bool wet = terrain.SampleWaterData(point, out floor, out level, out velocity, out normal);
                float surface = terrain.SampleDetailHeight(position);
                bool lake = i == points.Length - 1;
                if (lake ? (!wet || level <= surface + 0.1f) : (surface < 43 || (wet && level > surface + 0.1f)))
                    failures++;
                report.Add(point.x.ToString(Culture) + "\t" + point.y.ToString(Culture) + "\t" +
                    terrain.SampleRawHeightSmooth(position).ToString(Culture) + "\t" +
                    surface.ToString(Culture) + "\t" + floor.ToString(Culture) + "\t" +
                    level.ToString(Culture) + "\t" + (lake ? "lake" : "dry land"));
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), report.ToArray());
            return failures;
        }

        private static void UnlockLand()
        {
            Singleton<UnlockManager>.instance.UnlockAllProgressionMilestones();
            GameAreaManager area = Singleton<GameAreaManager>.instance;
            area.m_maxAreaCount = 25;
            area.m_areaCount = 25;
            for (int z = 0; z < 5; z++)
                for (int x = 0; x < 5; x++)
                {
                    area.m_areaGrid[z * 5 + x] = z * 5 + x + 1;
                    Singleton<TerrainManager>.instance.SetDetailedPatch(x + 2, z + 2);
                }
        }

        private static int SpatialOrder(XmlNode node)
        {
            return Mathf.FloorToInt((Number(node, "z") + 8640) / 1024) * 32 +
                Mathf.FloorToInt((Number(node, "x") + 8640) / 1024);
        }

        private static void CreateRoads(List<XmlNode> roads, Dictionary<int, XmlNode> sourceNodes, int start, int count)
        {
            int end = Math.Min(start + count, roads.Count);
            for (int index = start; index < end; index++)
            {
                XmlNode road = roads[index];
                int a = Integer(road, "a"), b = Integer(road, "b");
                float elevationA = Number(sourceNodes[a], "elevation");
                float elevationB = Number(sourceNodes[b], "elevation");
                NetInfo info = Net(RoadNetworkName(road, elevationA > 0 || elevationB > 0));
                foreach (int nodeIndex in new int[] { a, b })
                {
                    if (nodes.ContainsKey(nodeIndex)) continue;
                    XmlNode source = sourceNodes[nodeIndex];
                    Vector3 position = Position(Number(source, "x"), Number(source, "z"));
                    float elevation = Number(source, "elevation");
                    position.y += elevation;
                    nodes.Add(nodeIndex, Node(info, position, source.Attributes["outside"].Value == "1", elevation));
                }
                Segment(info, nodes[a], nodes[b], road.Attributes["name"].Value);
            }
            Bootstrap.Log("Road segments: " + end);
        }

        private static void CacheBuildings()
        {
            models.Clear();
            for (uint i = 0; i < PrefabCollection<BuildingInfo>.LoadedCount(); i++)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.GetLoaded(i);
                if (info == null || info.m_buildingAI == null ||
                    info.m_zoningMode != BuildingInfo.ZoningMode.Straight) continue;
                string kind = null;
                if (info.m_buildingAI is ResidentialBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.ResidentialLow) kind = "residential";
                else if (info.m_buildingAI is ResidentialBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.ResidentialHigh) kind = "residential_high";
                else if (info.m_buildingAI is CommercialBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.CommercialLow) kind = "commercial";
                else if (info.m_buildingAI is CommercialBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.CommercialHigh) kind = "commercial_high";
                else if (info.m_buildingAI is IndustrialBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.IndustrialGeneric) kind = "industry";
                else if (info.m_buildingAI is OfficeBuildingAI &&
                    info.m_class.m_subService == ItemClass.SubService.OfficeGeneric) kind = "office";
                if (kind == null) continue;
                if (!models.ContainsKey(kind)) models.Add(kind, new List<BuildingInfo>());
                models[kind].Add(info);
            }
        }

        private static BuildingInfo Exact(params string[] names)
        {
            foreach (string name in names)
            {
                BuildingInfo info = PrefabCollection<BuildingInfo>.FindLoaded(name);
                if (info != null) return info;
            }
            throw new InvalidOperationException("Required native building is unavailable: " + string.Join(" / ", names));
        }

        private static BuildingInfo Service(string kind, string label)
        {
            switch (kind)
            {
                case "monument":
                    if (label.IndexOf("City Hall") >= 0) return Exact("City Hall");
                    if (label.IndexOf("Computer") >= 0) return Exact("ScienceCenter");
                    return Exact("Theater of Wonders");
                case "library": return Exact("Library 01");
                case "park": return Exact("Regular Park");
                case "elementary": return Exact("Elementary School", "Elementary_School_EU");
                case "highschool": return Exact("High School", "highschool_EU");
                case "hospital": return Exact("Hospital", "hospital_EU");
                case "clinic": return Exact("Medical Clinic", "medicalclinicEU");
                case "fire": return Exact("Fire Station");
                case "police": return Exact("Police Headquarters");
                default: throw new InvalidDataException("Unknown building category " + kind);
            }
        }

        private static BuildingInfo SelectModel(string kind, int width, int depth)
        {
            List<BuildingInfo> available;
            if (!models.TryGetValue(kind, out available) || available.Count == 0)
                throw new InvalidOperationException("No loaded buildings for category " + kind);
            List<BuildingInfo> matches = new List<BuildingInfo>();
            int score = int.MaxValue;
            foreach (BuildingInfo model in available)
            {
                if (model.m_cellWidth > width || model.m_cellLength > depth) continue;
                int value = Math.Abs((int)model.m_class.m_level - (int)ItemClass.Level.Level1) * 256 +
                    (width - model.m_cellWidth) * 20 + (depth - model.m_cellLength) * 20;
                if (value < score) { matches.Clear(); score = value; }
                if (value == score) matches.Add(model);
            }
            if (matches.Count == 0) throw new InvalidOperationException("No fitting model: " + kind + " " + width + "x" + depth);
            return matches[(int)random.Int32((uint)matches.Count)];
        }

        private static ItemClass.Zone Zone(string kind)
        {
            switch (kind)
            {
                case "residential": return ItemClass.Zone.ResidentialLow;
                case "residential_high": return ItemClass.Zone.ResidentialHigh;
                case "commercial": return ItemClass.Zone.CommercialLow;
                case "commercial_high": return ItemClass.Zone.CommercialHigh;
                case "office": return ItemClass.Zone.Office;
                case "industry": return ItemClass.Zone.Industrial;
                default: return ItemClass.Zone.Unzoned;
            }
        }

        private static ushort Building(BuildingInfo info, Vector3 position, float angle, string name)
        {
            ushort id;
            BuildingManager manager = Singleton<BuildingManager>.instance;
            if (!manager.CreateBuilding(out id, ref random, info, position, angle, info.m_cellLength,
                Singleton<SimulationManager>.instance.m_currentBuildIndex++))
                throw new InvalidOperationException("Native building capacity exhausted");
            manager.m_buildings.m_buffer[id].m_flags |= global::Building.Flags.Active;
            // CreateBuilding disables the network nodes of a building that is not yet active, and only UpdateFlags
            // enables them again. The game calls it when it sees a flag change during the simulation, never for a
            // building that is active from the start, so the nodes stayed disabled: a pedestrian cannot reach a
            // platform stop on a segment with disabled ends, and nobody boarded at a station.
            manager.UpdateFlags(id, global::Building.Flags.Active);
            manager.m_buildings.m_buffer[id].m_frame0.m_constructState = 255;
            manager.m_buildings.m_buffer[id].m_frame1.m_constructState = 255;
            manager.m_buildings.m_buffer[id].m_frame2.m_constructState = 255;
            manager.m_buildings.m_buffer[id].m_frame3.m_constructState = 255;
            manager.m_buildings.m_buffer[id].m_productionRate = 100;
            if (!string.IsNullOrEmpty(name))
            {
                IEnumerator<bool> naming = manager.SetBuildingName(id, name);
                while (naming.MoveNext()) { }
                namedBuildings[name] = id;
            }
            if (info.m_buildingAI is ResidentialBuildingAI) homes.Add(id);
            uint unit = manager.m_buildings.m_buffer[id].m_citizenUnits;
            CitizenManager citizens = Singleton<CitizenManager>.instance;
            while (unit != 0)
            {
                if ((citizens.m_units.m_buffer[unit].m_flags & CitizenUnit.Flags.Work) != 0) jobs.Add(unit);
                unit = citizens.m_units.m_buffer[unit].m_nextUnit;
            }
            manager.UpdateBuilding(id);
            buildingsCreated++;
            return id;
        }

        // The placement tool, not BuildingManager, creates a building's native sub-buildings and chains them
        // to it. The Airport's apron is the parking area its stops and taxiway lead to.
        private static void SubBuildings(ushort parent, BuildingInfo info, Vector3 position, float angle)
        {
            if (info.m_subBuildings == null) return;
            BuildingManager manager = Singleton<BuildingManager>.instance;
            Matrix4x4 matrix = default(Matrix4x4);
            matrix.SetTRS(position, Quaternion.AngleAxis(angle * 57.29578f, Vector3.down), Vector3.one);
            foreach (BuildingInfo.SubInfo sub in info.m_subBuildings)
            {
                if (sub == null || sub.m_buildingInfo == null) continue;
                ushort child = Building(sub.m_buildingInfo, matrix.MultiplyPoint(sub.m_position),
                    sub.m_angle * ((float)Math.PI / 180f) + angle, "");
                if (sub.m_fixedHeight)
                    manager.m_buildings.m_buffer[child].m_flags |= global::Building.Flags.FixedHeight;
                manager.m_buildings.m_buffer[parent].m_subBuilding = child;
                manager.m_buildings.m_buffer[child].m_parentBuilding = parent;
                manager.m_buildings.m_buffer[child].m_flags |= global::Building.Flags.Untouchable;
                parent = child;
            }
        }

        private static void CreateBuildings(List<XmlNode> buildings, int start, int count)
        {
            Bootstrap.Log("Placing building batch: " + start + " -> " + Math.Min(start + count, buildings.Count));
            for (int index = start; index < Math.Min(start + count, buildings.Count); index++)
            {
                XmlNode source = buildings[index];
                string kind = source.Attributes["kind"].Value;
                string name = source.Attributes["name"].Value;
                int width = Integer(source, "width"), depth = Integer(source, "depth");
                bool growable = models.ContainsKey(kind);
                BuildingInfo info = growable ? SelectModel(kind, width, depth) :
                    source.Attributes["prefab"] != null ? Exact(source.Attributes["prefab"].Value) : Service(kind, name);
                if (CorrectedPlan && growable && info.m_class.m_level != ItemClass.Level.Level1)
                    throw new InvalidOperationException("No level-1 model fits the imported lot: " + kind + " " + width + "x" + depth);
                if (!growable && source.Attributes["ai"] != null &&
                    (info.m_buildingAI.GetType().Name != source.Attributes["ai"].Value ||
                     info.m_cellWidth != width || info.m_cellLength != depth))
                    throw new InvalidDataException("The functional asset differs from its catalog footprint: " + name);
                float angle = Number(source, "angle");
                Vector3 position = Position(Number(source, "x"), Number(source, "z"));
                position += new Vector3(Mathf.Sin(angle), 0, -Mathf.Cos(angle)) * ((info.m_cellLength - depth) * 4);
                position.y = Position(position.x, position.z).y;
                if (position.y < 42) throw new InvalidDataException("A building lot lies below dry land: " + name);
                ushort created = Building(info, position, angle, name);
                if (kind == "airport") SubBuildings(created, info, position, angle);
                if (growable)
                {
                    Lot lot = new Lot { Position = position, Angle = angle,
                        Width = info.m_cellWidth, Depth = info.m_cellLength, Zone = Zone(kind) };
                    lots.Add(lot);
                    for (int z = -1; z <= 1; z++)
                        for (int x = -1; x <= 1; x++)
                        {
                            int key = Grid(position.x + x * 64, position.z + z * 64);
                            if (!lotGrid.ContainsKey(key)) lotGrid.Add(key, new List<Lot>());
                            lotGrid[key].Add(lot);
                        }
                }
            }
            Bootstrap.Log("Placed buildings: " + Math.Min(start + count, buildings.Count));
        }

        private static int Grid(float x, float z)
        {
            return (Mathf.FloorToInt(x / 64) + 256) + (Mathf.FloorToInt(z / 64) + 256) * 512;
        }

        private static void ZoneLots()
        {
            ZoneManager manager = Singleton<ZoneManager>.instance;
            int zoned = 0;
            for (int i = 1; i < manager.m_blocks.m_buffer.Length; i++)
            {
                if ((manager.m_blocks.m_buffer[i].m_flags & ZoneBlock.FLAG_CREATED) == 0) continue;
                ZoneBlock block = manager.m_blocks.m_buffer[i];
                Vector3 side = new Vector3(Mathf.Cos(block.m_angle), 0, Mathf.Sin(block.m_angle)) * 8;
                Vector3 forward = new Vector3(side.z, 0, -side.x);
                for (int row = 0; row < block.RowCount; row++)
                    for (int column = 0; column < 4; column++)
                    {
                        Vector3 position = block.m_position + (column - 3.5f) * side + (row - 3.5f) * forward;
                        List<Lot> near;
                        if (!lotGrid.TryGetValue(Grid(position.x, position.z), out near)) continue;
                        foreach (Lot lot in near)
                        {
                            Vector3 delta = position - lot.Position;
                            float across = delta.x * Mathf.Cos(lot.Angle) + delta.z * Mathf.Sin(lot.Angle);
                            float along = delta.x * Mathf.Sin(lot.Angle) - delta.z * Mathf.Cos(lot.Angle);
                            if (Mathf.Abs(across) <= lot.Width * 4 + 8 && Mathf.Abs(along) <= lot.Depth * 4 + 8)
                            {
                                if (!ZonePermitted(lot.Zone, position)) continue;
                                manager.m_blocks.m_buffer[i].SetZone(column, row, lot.Zone);
                                zoned++;
                                break;
                            }
                        }
                    }
            }
            Bootstrap.Log("Zoned cells: " + zoned);
            ZoneOpenCells(true, null);
        }

        // Zones every buildable cell no building covers with the use the official map gives it, and clears zones the
        // map does not allow there. Cells next to an imported lot keep the lot's zone when that use is permitted.
        // Returns the cells that were wrong; with repair false nothing changes and up to 200 are listed in the
        // report file.
        private static int ZoneOpenCells(bool repair, string report)
        {
            if (!CorrectedPlan) return 0;
            ZoneManager manager = Singleton<ZoneManager>.instance;
            int open = 0, missing = 0;
            List<string> gaps = new List<string> { "block\trow\tcolumn\tx\tz\tcurrent\ttarget" };
            for (int i = 1; i < manager.m_blocks.m_buffer.Length; i++)
            {
                if ((manager.m_blocks.m_buffer[i].m_flags & ZoneBlock.FLAG_CREATED) == 0) continue;
                ZoneBlock block = manager.m_blocks.m_buffer[i];
                ulong free = block.m_valid & ~block.m_shared & ~(block.m_occupied1 | block.m_occupied2);
                if (free == 0) continue;
                Vector3 side = new Vector3(Mathf.Cos(block.m_angle), 0, Mathf.Sin(block.m_angle)) * 8;
                Vector3 forward = new Vector3(side.z, 0, -side.x);
                bool changed = false;
                for (int row = 0; row < block.RowCount; row++)
                    for (int column = 0; column < 4; column++)
                    {
                        if ((free & (1UL << ((row << 3) | column))) == 0) continue;
                        Vector3 position = block.m_position + (column - 3.5f) * side + (row - 3.5f) * forward;
                        ItemClass.Zone target = ZoneTarget(position);
                        ItemClass.Zone current = block.GetZone(column, row);
                        bool permitted = current != ItemClass.Zone.Unzoned && ZonePermitted(current, position);
                        if (target == ItemClass.Zone.Unzoned)
                        {
                            if (current == ItemClass.Zone.Unzoned || permitted) continue;
                        }
                        else
                        {
                            open++;
                            if (permitted) continue;
                        }
                        missing++;
                        if (repair)
                        {
                            if (manager.m_blocks.m_buffer[i].SetZone(column, row, target)) changed = true;
                        }
                        else if (gaps.Count <= 200)
                            gaps.Add(i + "\t" + row + "\t" + column + "\t" + position.x.ToString(Culture) +
                                "\t" + position.z.ToString(Culture) + "\t" + current + "\t" + target);
                    }
                if (changed) manager.UpdateBlock((ushort)i);
            }
            if (report != null) File.WriteAllLines(Path.Combine(Bootstrap.Root, report), gaps.ToArray());
            openCellsAssigned = open;
            Bootstrap.Log((repair ? "Corrected open cells: " : "Open cells with the wrong official zone: ") + missing +
                " (" + open + " open cells are assigned a use by the official map)");
            return missing;
        }

        private static void Utilities()
        {
            if (CorrectedPlan)
            {
                UtilityGrid(Net("Water Pipe"), 160, -12);
                UtilityGrid(Net("Power Line"), 320, 0);
                EconomyManager economy = Singleton<EconomyManager>.instance;
                economy.SetBudget(ItemClass.Service.Water, ItemClass.SubService.None, 125, false);
                economy.SetBudget(ItemClass.Service.Water, ItemClass.SubService.None, 125, true);
                Bootstrap.Log("Regional power, water, waste and deathcare use the mapped roadside sites; no synthetic service roads");
                Bootstrap.Log("Water and wastewater day/night budgets: 125 percent");
                return;
            }
            NetInfo road = Net("Basic Road");
            Vector3 hub = Position(4050, -2300);
            ushort nearest = 0;
            float distance = float.MaxValue;
            NetManager net = Singleton<NetManager>.instance;
            foreach (ushort id in nodes.Values)
            {
                NetInfo info = net.m_nodes.m_buffer[id].Info;
                if (info == null || !(info.m_netAI is RoadAI) || info.name.IndexOf("Highway") >= 0) continue;
                float candidate = (net.m_nodes.m_buffer[id].m_position - hub).sqrMagnitude;
                if (candidate < distance) { distance = candidate; nearest = id; }
            }
            if (nearest == 0) throw new InvalidOperationException("No road access for service infrastructure");
            ushort center = Node(road, hub, false, 0);
            Connect(road, nearest, center, "Municipal Services Access");
            ushort previous = center;
            for (int i = 1; i <= 7; i++)
            {
                ushort next = Node(road, Position(hub.x, hub.z + i * 96), false, 0);
                Segment(road, previous, next, "Municipal Services");
                previous = next;
            }
            RoadsideBuilding(Exact("Nuclear Power Plant"), hub.x, -2240, true, "Regional Electricity Supply");
            for (int i = 0; i < 8; i++)
                Building(Exact("Water Tower"), Position(4005, -3200 + i * 55), -Mathf.PI / 2, "Mountain View Water " + (i + 1));
            for (int i = 0; i < 3; i++)
            {
                RoadsideBuilding(Exact("Combustion Plant"), hub.x, -2090 + i * 90, true, "Municipal Waste Recovery " + (i + 1));
                RoadsideBuilding(Exact("Crematory"), hub.x, -1790 + i * 36, false, "Memorial Services " + (i + 1));
            }
            RoadsideBuilding(Service("police", ""), hub.x, -1720, true, "Mountain View Police Services");
            RoadsideBuilding(Service("fire", ""), hub.x, -1680, false, "Mountain View Fire Services");
            UtilityGrid(Net("Water Pipe"), 160, -12);
            UtilityGrid(Net("Power Line"), 320, 0);
            // Shoreline outfalls use the native treatment plant and real water simulation.
            for (int i = 0; i < 4; i++)
            {
                float x = 2200 + i * 160, z = 3800;
                while (z < 4650 && Position(x, z).y > 42) z += 16;
                z -= 80;
                Vector3 p = Position(x, z);
                if (p.y < 42) p.y = 44;
                Building(Exact("Water Treatment Plant"), p, 0, "Shoreline Wastewater Treatment " + (i + 1));
            }
        }

        private static void RoadsideBuilding(BuildingInfo info, float roadX, float z, bool east, string name)
        {
            float direction = east ? 1 : -1;
            float x = roadX + direction * (Net("Basic Road").m_halfWidth + info.m_cellLength * 4);
            Building(info, Position(x, z), direction * Mathf.PI / 2, name);
        }

        public static void AlignMunicipalServices()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to align services in an unrelated city");
            if (CorrectedPlan)
            {
                VerifyMappedServices();
                Bootstrap.Log("Confirmed the corrected plan's real-road municipal service placements");
                return;
            }
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            NetInfo road = Net("Basic Road");
            ushort last = 0;
            float lastZ = -2301;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) != 0 && node.Info == road &&
                    Mathf.Abs(node.m_position.x - 4050) < 0.1f && node.m_position.z > lastZ && node.m_position.z < -1500)
                {
                    last = (ushort)i;
                    lastZ = node.m_position.z;
                }
            }
            if (last == 0) throw new InvalidOperationException("Municipal services road is missing");
            if (lastZ < -1628)
                Segment(road, last, Node(road, Position(4050, -1628), false, 0), "Municipal Services");
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null) continue;
                string name = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i });
                if (name == null || !(name == "Regional Electricity Supply" ||
                    name.StartsWith("Municipal Waste Recovery ") || name.StartsWith("Memorial Services ") ||
                    name == "Mountain View Police Services" || name == "Mountain View Fire Services")) continue;
                float direction = Mathf.Sin(building.m_angle) > 0 ? 1 : -1;
                Vector3 position = Position(4050 + direction * (road.m_halfWidth + building.Info.m_cellLength * 4),
                    building.m_position.z);
                if ((position - building.m_position).sqrMagnitude > 1)
                    buildings.RelocateBuilding((ushort)i, position, building.m_angle);
            }
        }

        private static void Connect(NetInfo info, ushort start, ushort end, string name)
        {
            NetManager manager = Singleton<NetManager>.instance;
            Vector3 a = manager.m_nodes.m_buffer[start].m_position;
            Vector3 b = manager.m_nodes.m_buffer[end].m_position;
            int count = Mathf.CeilToInt(Vector3.Distance(a, b) / 96);
            List<ushort> created = new List<ushort>();
            ushort previous = start;
            try
            {
                for (int i = 1; i <= count; i++)
                {
                    Vector3 p = Vector3.Lerp(a, b, (float)i / count);
                    ushort next = end;
                    if (i != count)
                    {
                        next = Node(info, info.m_netAI is PowerLineAI ? ClearPowerPosition(p) : Position(p.x, p.z), false, 0);
                        created.Add(next);
                    }
                    Segment(info, previous, next, name);
                    previous = next;
                }
            }
            catch (InvalidOperationException)
            {
                // A caller that handles the failure must not be left with a half-built chain whose last pole
                // ends a single wire.
                foreach (ushort node in created) manager.ReleaseNode(node);
                throw;
            }
        }

        private static Vector3 ClearPowerPosition(Vector3 desired)
        {
            BuildingManager manager = Singleton<BuildingManager>.instance;
            for (int radius = 0; radius <= 96; radius += 12)
                for (int direction = 0; direction < (radius == 0 ? 1 : 12); direction++)
                {
                    float angle = direction * Mathf.PI / 6;
                    Vector3 position = Position(desired.x + Mathf.Cos(angle) * radius,
                        desired.z + Mathf.Sin(angle) * radius);
                    Quad2 quad = new Quad2(new Vector2(position.x - 6.3f, position.z - 6.3f),
                        new Vector2(position.x + 6.3f, position.z - 6.3f),
                        new Vector2(position.x + 6.3f, position.z + 6.3f),
                        new Vector2(position.x - 6.3f, position.z + 6.3f));
                    if (!manager.OverlapQuad(quad, position.y - 1, position.y + 40,
                        ItemClass.CollisionType.Undefined, ItemClass.Layer.None, 0, 0, 0))
                        return position;
                }
            throw new InvalidOperationException("No clear electricity-pole site near " + desired);
        }

        private static int[] PowerLineComponents(NetManager net, NetInfo power, List<ushort> poles,
            out List<int> componentSizes)
        {
            int[] components = new int[net.m_nodes.m_buffer.Length];
            componentSizes = new List<int> { 0 };
            Queue<ushort> pending = new Queue<ushort>();
            foreach (ushort pole in poles)
            {
                if (components[pole] != 0) continue;
                int component = componentSizes.Count;
                int size = 0;
                components[pole] = component;
                pending.Enqueue(pole);
                while (pending.Count != 0)
                {
                    ushort current = pending.Dequeue();
                    size++;
                    NetNode node = net.m_nodes.m_buffer[current];
                    for (int slot = 0; slot < 8; slot++)
                    {
                        ushort segmentID = node.GetSegment(slot);
                        if (segmentID == 0 || net.m_segments.m_buffer[segmentID].Info != power) continue;
                        NetSegment segment = net.m_segments.m_buffer[segmentID];
                        ushort next = segment.m_startNode == current ? segment.m_endNode : segment.m_startNode;
                        if (next != 0 && components[next] == 0)
                        {
                            components[next] = component;
                            pending.Enqueue(next);
                        }
                    }
                }
                componentSizes.Add(size);
            }
            return components;
        }

        private static HashSet<int> PowerSourceComponents(BuildingManager buildings, NetManager net,
            List<ushort> poles, int[] components, float maxDistance)
        {
            HashSet<int> sources = new HashSet<int>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PowerPlantAI)) continue;
                ushort nearest = 0;
                float distance = float.MaxValue;
                foreach (ushort pole in poles)
                {
                    float candidate = (net.m_nodes.m_buffer[pole].m_position - building.m_position).sqrMagnitude;
                    if (candidate < distance) { nearest = pole; distance = candidate; }
                }
                if (nearest != 0 && Mathf.Sqrt(distance) <= maxDistance) sources.Add(components[nearest]);
            }
            return sources;
        }

        public static void ConnectPowerSupply(bool allBuildings = false)
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to connect utilities in an unrelated city");
            NetManager net = Singleton<NetManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetInfo power = Net("Power Line");
            List<ushort> poles = new List<ushort>();
            for (int j = 1; j < net.m_nodes.m_buffer.Length; j++)
                if ((net.m_nodes.m_buffer[j].m_flags & NetNode.Flags.Created) != 0 &&
                    net.m_nodes.m_buffer[j].Info == power) poles.Add((ushort)j);
            List<ushort> poweredPoles = poles;
            if (allBuildings)
            {
                List<int> componentSizes;
                int[] components = PowerLineComponents(net, power, poles, out componentSizes);
                HashSet<int> sourceComponents = PowerSourceComponents(buildings, net, poles, components, 128);
                poweredPoles = poles.Where(pole => sourceComponents.Contains(components[pole])).ToList();
                if (poweredPoles.Count == 0)
                    throw new InvalidOperationException("No connected electricity network reaches a power plant");
                Bootstrap.Log("Electricity source network: " + sourceComponents.Count + " components, " +
                    poweredPoles.Count + " connected poles");
            }
            int connected = 0, uncovered = 0, backups = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 ||
                    building.Info == null) continue;
                PlayerBuildingAI player = building.Info.m_buildingAI as PlayerBuildingAI;
                PrivateBuildingAI privateBuilding = building.Info.m_buildingAI as PrivateBuildingAI;
                if (player == null && (!allBuildings || privateBuilding == null)) continue;
                if (player != null && player.m_electricityConsumption == 0 &&
                    !(player is PowerPlantAI)) continue;
                if (allBuildings)
                {
                    bool supplied;
                    Singleton<ElectricityManager>.instance.CheckElectricity(building.m_position, out supplied);
                    if (supplied) continue;
                    uncovered++;
                }
                ushort nearest = 0;
                float distance = float.MaxValue;
                foreach (ushort j in poweredPoles)
                {
                    NetNode node = net.m_nodes.m_buffer[j];
                    if ((node.m_flags & NetNode.Flags.Created) == 0 || node.Info != power) continue;
                    float dx = node.m_position.x - building.m_position.x;
                    float dz = node.m_position.z - building.m_position.z;
                    float candidate = dx * dx + dz * dz;
                    if (!HasConnectionSlot(node)) continue;
                    if (candidate < distance) { nearest = (ushort)j; distance = candidate; }
                }
                if (nearest == 0) throw new InvalidOperationException("Electricity distribution network is missing");
                Vector3 edge = building.CalculatePosition(new Vector3(building.Width * 4 + 8, 0, 0));
                Vector3 position = ClearPowerPosition(edge);
                ushort supply = Node(power, position, false, 0);
                Connect(power, supply, nearest, "");
                if (privateBuilding != null && AddBackupWire(power, supply, nearest, poweredPoles)) backups++;
                poles.Add(supply);
                if (allBuildings) poweredPoles.Add(supply);
                connected++;
            }
            Bootstrap.Log("Electricity coverage: uncovered=" + uncovered + ", real grid connections added=" + connected +
                ", backup wires=" + backups);
            FinalizeImportedConstruction();
        }

        // The game flags a pole that ends a single wire in a grid cell nothing conducts to, and a private building
        // does not last: it is demolished when its zone cells drift, even after the city is saved, which leaves its
        // pole as exactly that dead end. A second wire to the nearest other pole keeps a building's pole from
        // ever being one, so the pole stays quiet however the building's lot ends.
        private static bool AddBackupWire(NetInfo power, ushort pole, ushort linked, List<ushort> candidates)
        {
            NetManager net = Singleton<NetManager>.instance;
            Vector3 origin = net.m_nodes.m_buffer[pole].m_position;
            List<ushort> near = new List<ushort>();
            List<float> distances = new List<float>();
            foreach (ushort candidate in candidates)
            {
                NetNode other = net.m_nodes.m_buffer[candidate];
                if (candidate == pole || candidate == linked || (other.m_flags & NetNode.Flags.Created) == 0 ||
                    other.Info != power || !HasConnectionSlot(other)) continue;
                float dx = other.m_position.x - origin.x;
                float dz = other.m_position.z - origin.z;
                float squared = dx * dx + dz * dz;
                if (squared > 400f * 400f) continue;
                int at = 0;
                while (at < distances.Count && distances[at] <= squared) at++;
                near.Insert(at, candidate);
                distances.Insert(at, squared);
                if (near.Count > 3) { near.RemoveAt(3); distances.RemoveAt(3); }
            }
            foreach (ushort candidate in near)
            {
                try
                {
                    Connect(power, pole, candidate, "");
                    return true;
                }
                catch (InvalidOperationException error)
                {
                    Bootstrap.Log("Could not add a backup wire from power pole " + pole + " to " + candidate + ": " + error.Message);
                }
            }
            Bootstrap.Log("Power pole " + pole + " has no second wire: no pole with a free slot within 400 m");
            return false;
        }

        // Runs after the long settle: homes and jobs that grew on newly zoned land get their official zone and a
        // real grid connection before the final verification, and workplaces that upgraded while the city was
        // still maturing are returned to level 1 if the services around them cannot support the upgrade.
        public static void FinalizeGrowth()
        {
            DemoteStarvedUpgrades();
            ZoneOpenCells(true, null);
            ConnectPowerSupply(true);
            CloseDeadEndPoles(400);
        }

        // The last repair before a settled city is verified and saved. Whenever a building changes, the game
        // recalculates the zone blocks beside it and copies cells between blocks that overlap, so cells can
        // drift from the official map while the city runs.
        public static void FinalizeZoning()
        {
            ZoneOpenCells(true, null);
        }

        private static bool ConsumesElectricity(BuildingInfo info)
        {
            if (info == null) return false;
            if (info.m_buildingAI is PrivateBuildingAI) return true;
            PlayerBuildingAI player = info.m_buildingAI as PlayerBuildingAI;
            return player != null && (player.m_electricityConsumption != 0 || player is PowerPlantAI);
        }

        // The grid marks a cell supplied only after a full 256-frame cycle has carried power to it, and a building
        // that grew moments ago has not had that long, so the final power check polls this until it reaches zero.
        public static int CountUnsuppliedBuildings()
        {
            BuildingManager manager = Singleton<BuildingManager>.instance;
            int unsupplied = 0;
            for (int i = 1; i < manager.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = manager.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || !ConsumesElectricity(building.Info))
                    continue;
                bool supplied;
                Singleton<ElectricityManager>.instance.CheckElectricity(building.m_position, out supplied);
                if (!supplied) unsupplied++;
            }
            return unsupplied;
        }

        // The game raises its "not connected" icon on a pole that ends a single wire in a grid cell no building
        // conducts to, even though the pole is energized. A second wire to the nearest pole with a free slot clears it.
        private static void CloseDeadEndPoles(float maxDistance)
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to connect utilities in an unrelated city");
            NetManager net = Singleton<NetManager>.instance;
            ElectricityManager electricity = Singleton<ElectricityManager>.instance;
            NetInfo power = Net("Power Line");
            List<ushort> poles = new List<ushort>();
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) != 0 &&
                    net.m_nodes.m_buffer[i].Info == power) poles.Add((ushort)i);
            int closed = 0, failed = 0;
            foreach (ushort pole in poles)
            {
                NetNode node = net.m_nodes.m_buffer[pole];
                if (node.CountSegments() > 1 || electricity.CheckConductivity(node.m_position)) continue;
                HashSet<ushort> linked = new HashSet<ushort> { pole };
                for (int slot = 0; slot < 8; slot++)
                {
                    ushort segmentID = node.GetSegment(slot);
                    if (segmentID == 0) continue;
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    linked.Add(segment.m_startNode);
                    linked.Add(segment.m_endNode);
                }
                ushort nearest = 0;
                float distance = maxDistance * maxDistance;
                foreach (ushort candidate in poles)
                {
                    NetNode other = net.m_nodes.m_buffer[candidate];
                    if (linked.Contains(candidate) || !HasConnectionSlot(other)) continue;
                    float dx = other.m_position.x - node.m_position.x;
                    float dz = other.m_position.z - node.m_position.z;
                    float squared = dx * dx + dz * dz;
                    if (squared < distance) { nearest = candidate; distance = squared; }
                }
                try
                {
                    if (nearest == 0)
                        throw new InvalidOperationException("No pole with a free slot within " + maxDistance + " m");
                    Connect(power, pole, nearest, "");
                    closed++;
                }
                catch (InvalidOperationException error)
                {
                    failed++;
                    Bootstrap.Log("Could not close dead-end power pole " + pole + ": " + error.Message);
                }
            }
            Bootstrap.Log("Closed " + closed + " dead-end power poles outside building coverage, failed=" + failed);
            if (closed != 0) FinalizeImportedConstruction();
        }

        // Counts power poles the game marks "not connected to the electricity grid" and lists the first 200.
        private static int AuditPowerPoles(string filename)
        {
            NetManager net = Singleton<NetManager>.instance;
            NetInfo power = Net("Power Line");
            List<string> rows = new List<string> { "node\tx\tz\tsegments\tflags" };
            int count = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0 || node.Info != power ||
                    (node.m_problems.m_Problems1 & Notification.Problem1.ElectricityNotConnected) == 0) continue;
                count++;
                if (rows.Count <= 200)
                    rows.Add(i + "\t" + node.m_position.x.ToString(Culture) + "\t" +
                        node.m_position.z.ToString(Culture) + "\t" + node.CountSegments() + "\t" + node.m_flags);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            return count;
        }

        // The nodes a building owns (platforms, connections, pedestrian links) are disabled while the building is
        // inactive, and the game enables them when it becomes active. A node still disabled on an active building
        // cannot be reached on foot, so a passenger never gets to the platform stop beside it, though trains still
        // run. Counts those nodes, lists the first 200, and logs how they spread over the building models.
        public static int AuditBuildingNodes(string filename)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            List<string> rows = new List<string> { "building\tmodel\tnodeInfo\tnode\tx\tz\tflags" };
            Dictionary<string, int> byModel = new Dictionary<string, int>();
            int count = 0, owners = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                global::Building.Flags live = global::Building.Flags.Created | global::Building.Flags.Active;
                if ((building.m_flags & live) != live || building.Info == null) continue;
                bool listed = false;
                ushort node = building.m_netNode;
                for (int guard = 0; node != 0 && guard < 32768; guard++)
                {
                    NetNode data = net.m_nodes.m_buffer[node];
                    if ((data.m_flags & NetNode.Flags.Disabled) != 0 && data.Info != null && data.Info.m_canDisable)
                    {
                        count++;
                        if (!listed) { owners++; listed = true; }
                        int perModel;
                        byModel.TryGetValue(building.Info.name, out perModel);
                        byModel[building.Info.name] = perModel + 1;
                        if (rows.Count <= 200)
                            rows.Add(i + "\t" + building.Info.name + "\t" + data.Info.name + "\t" + node + "\t" +
                                data.m_position.x.ToString(Culture) + "\t" + data.m_position.z.ToString(Culture) +
                                "\t" + data.m_flags);
                    }
                    node = data.m_nextBuildingNode;
                }
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            List<string> models = new List<string>();
            foreach (KeyValuePair<string, int> pair in byModel) models.Add(pair.Key + "=" + pair.Value);
            Bootstrap.Log("Building node audit: disabled nodes on active buildings=" + count + ", buildings=" + owners +
                (models.Count == 0 ? "" : ", models: " + string.Join("; ", models.ToArray())));
            return count;
        }

        public static void NormalizeUtilityElevation()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to move utilities in an unrelated city");
            NetManager net = Singleton<NetManager>.instance;
            NetInfo power = Net("Power Line"), pipe = Net("Water Pipe");
            int adjusted = 0;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
            {
                NetNode node = net.m_nodes.m_buffer[i];
                if ((node.m_flags & NetNode.Flags.Created) == 0) continue;
                bool isPower = node.Info == power;
                if (!isPower && (node.Info != pipe || (node.m_flags & NetNode.Flags.Untouchable) != 0)) continue;
                NetNode.Flags flags = node.m_flags & ~(NetNode.Flags.OnGround | NetNode.Flags.Underground);
                flags |= isPower ? NetNode.Flags.OnGround : NetNode.Flags.Underground;
                byte elevation = (byte)(isPower ? 0 : 12);
                Vector3 position = Position(node.m_position.x, node.m_position.z);
                if (!isPower) position.y -= elevation;
                if (node.m_flags == flags && node.m_elevation == elevation &&
                    (position - node.m_position).sqrMagnitude < 0.01f) continue;
                net.m_nodes.m_buffer[i].m_flags = flags;
                net.m_nodes.m_buffer[i].m_elevation = elevation;
                net.MoveNode((ushort)i, position);
                adjusted++;
            }
            Bootstrap.Log("Corrected native utility elevation for " + adjusted + " nodes");
        }

        public static void ExpandUtilityCapacity()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to expand utilities in an unrelated city");
            if (CorrectedPlan)
            {
                VerifyMappedServices();
                Bootstrap.Log("Regional capacity is supplied by the corrected plan's catalogued facilities");
                return;
            }
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            Dictionary<string, ushort> named = new Dictionary<string, ushort>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                if ((buildings.m_buildings.m_buffer[i].m_flags & global::Building.Flags.Created) == 0) continue;
                string name = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i });
                if (!string.IsNullOrEmpty(name)) named[name] = (ushort)i;
            }
            if (!named.ContainsKey("Regional Electricity Supply 2"))
            {
                NetManager net = Singleton<NetManager>.instance;
                NetInfo road = Net("Basic Road");
                ushort start = 0;
                for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
                {
                    NetNode node = net.m_nodes.m_buffer[i];
                    if ((node.m_flags & NetNode.Flags.Created) != 0 && node.Info == road &&
                        Mathf.Abs(node.m_position.x - 4050) < 0.1f &&
                        Mathf.Abs(node.m_position.z + 2300) < 0.1f)
                    { start = (ushort)i; break; }
                }
                if (start == 0) throw new InvalidOperationException("Municipal services access road is missing");
                Connect(road, start, Node(road, Position(4050, -2588), false, 0), "Municipal Services");
                RoadsideBuilding(Exact("Nuclear Power Plant"), 4050, -2460, true, "Regional Electricity Supply 2");
            }
            for (int i = 0; i < 24; i++)
            {
                string name = "Mountain View Water " + (i + 1);
                Vector3 position = Position(3960 + (i / 8) * 80, -3900 + (i % 8) * 64);
                ushort id;
                if (named.TryGetValue(name, out id))
                {
                    if ((position - buildings.m_buildings.m_buffer[id].m_position).sqrMagnitude > 1)
                        buildings.RelocateBuilding(id, position, -Mathf.PI / 2);
                }
                else Building(Exact("Water Tower"), position, -Mathf.PI / 2, name);
            }
            for (int i = 4; i < 8; i++)
            {
                string name = "Shoreline Wastewater Treatment " + (i + 1);
                if (named.ContainsKey(name)) continue;
                float x = 800 + (i - 4) * 160, z = 3800;
                while (z < 4650 && Position(x, z).y > 42) z += 16;
                Vector3 position = Position(x, z - 80);
                if (position.y < 42) position.y = 44;
                Building(Exact("Water Treatment Plant"), position, 0, name);
            }
            Bootstrap.Log("Provisioned two power plants, 24 water towers, and eight treatment plants");
        }

        public static void FinalizeImportedConstruction()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (simulation.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to finalize construction in an unrelated city");
            uint newest = simulation.m_currentBuildIndex;
            NetManager net = Singleton<NetManager>.instance;
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) != 0)
                    newest = Math.Max(newest, net.m_nodes.m_buffer[i].m_buildIndex);
            if (newest < (simulation.m_currentFrameIndex & 0xffffff80u)) return;
            // Native utility propagation rejects nodes newer than the current frame.
            // Bulk import outpaces that clock; establish its baseline before real settling.
            uint previous = simulation.m_currentFrameIndex;
            uint next = checked(newest + 512) & 0xffffff00u;
            simulation.m_currentFrameIndex = next;
            simulation.m_referenceFrameIndex = next;
            simulation.m_referenceTimer = 0;
            simulation.m_timeOffsetTicks = simulation.m_metaData.m_currentDateTime.Ticks -
                next * simulation.m_timePerFrame.Ticks;
            simulation.m_dayTimeOffsetFrames = (previous + simulation.m_dayTimeOffsetFrames - next) &
                (SimulationManager.DAYTIME_FRAMES - 1);
            Bootstrap.Log("Finalized bulk construction clock: " + previous + " -> " + next +
                "; city date preserved at " + simulation.m_metaData.m_currentDateTime.ToString("o"));
        }

        public static void ConnectWaterFacilities()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to connect utilities in an unrelated city");
            NetManager net = Singleton<NetManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            NetInfo pipe = Net("Water Pipe");
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is WaterFacilityAI)) continue;
                ushort source = building.m_netNode;
                if (source == 0) throw new InvalidOperationException("Water facility has no native pipe connection: " + i);
                if (HasExternalPipeConnection(source)) continue;
                ushort nearest = 0;
                float distance = float.MaxValue;
                for (int j = 1; j < net.m_nodes.m_buffer.Length; j++)
                {
                    NetNode node = net.m_nodes.m_buffer[j];
                    if (j == source || (node.m_flags & NetNode.Flags.Created) == 0 ||
                        node.Info != pipe || (node.m_flags & NetNode.Flags.Untouchable) != 0 ||
                        !HasConnectionSlot(node)) continue;
                    float candidate = (node.m_position - net.m_nodes.m_buffer[source].m_position).sqrMagnitude;
                    if (candidate < distance) { nearest = (ushort)j; distance = candidate; }
                }
                if (nearest == 0) throw new InvalidOperationException("Water distribution network is missing");
                Segment(pipe, source, nearest, "");
                Bootstrap.Log("Connected water facility " + i + " to the pipe network");
            }
        }

        private static bool HasConnectionSlot(NetNode node)
        {
            for (int i = 0; i < 8; i++)
                if (node.GetSegment(i) == 0) return true;
            return false;
        }

        private static bool HasExternalPipeConnection(ushort source)
        {
            NetManager net = Singleton<NetManager>.instance;
            HashSet<ushort> visited = new HashSet<ushort>();
            Queue<ushort> pending = new Queue<ushort>();
            visited.Add(source);
            pending.Enqueue(source);
            while (pending.Count != 0)
            {
                ushort current = pending.Dequeue();
                NetNode node = net.m_nodes.m_buffer[current];
                // Ordinary pipe junctions own WaterJunctionAI buildings too.
                // Untouchable, not m_building, distinguishes facility-owned nodes.
                if (current != source && (node.m_flags & NetNode.Flags.Untouchable) == 0) return true;
                for (int i = 0; i < 8; i++)
                {
                    ushort segmentID = node.GetSegment(i);
                    if (segmentID == 0) continue;
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    if (segment.Info == null || !(segment.Info.m_netAI is WaterPipeAI)) continue;
                    ushort next = segment.m_startNode == current ? segment.m_endNode : segment.m_startNode;
                    if (visited.Add(next)) pending.Enqueue(next);
                }
            }
            return false;
        }

        private static void UtilityGrid(NetInfo info, int step, float depth)
        {
            int count = 9280 / step + 1;
            ushort[,] grid = new ushort[count, count];
            for (int z = 0; z < count; z++)
                for (int x = 0; x < count; x++)
                {
                    Vector3 position = Position(-4640 + x * step, -4640 + z * step);
                    if (info.m_netAI is PowerLineAI) position = ClearPowerPosition(position);
                    position.y += depth;
                    grid[x, z] = Node(info, position, false, depth);
                    if (x > 0) Segment(info, grid[x - 1, z], grid[x, z], "");
                    if (z > 0) Segment(info, grid[x, z - 1], grid[x, z], "");
                }
        }

        private static bool Carries(NetInfo info, VehicleInfo.VehicleType type)
        {
            return info != null && info.m_lanes != null &&
                info.m_lanes.Any(lane => (lane.m_vehicleType & type) != 0);
        }

        private static bool CarriesTrains(NetInfo info)
        {
            return Carries(info, VehicleInfo.VehicleType.Train);
        }

        // A level crossing joins road and rail in one node whose network type is the track, so it must never be
        // chosen as the place where a station approach forks off the line.
        private static bool MeetsRoad(ushort node)
        {
            NetManager net = Singleton<NetManager>.instance;
            return NodeSegments(node).Any(segment => !CarriesTrains(net.m_segments.m_buffer[segment].Info));
        }

        private static List<ushort> StationTrackNodes(ushort building,
            VehicleInfo.VehicleType type = VehicleInfo.VehicleType.Train)
        {
            NetManager net = Singleton<NetManager>.instance;
            List<ushort> result = new List<ushort>();
            ushort current = Singleton<BuildingManager>.instance.m_buildings.m_buffer[building].m_netNode;
            int traversed = 0;
            while (current != 0)
            {
                if (++traversed > 256) throw new InvalidDataException("Invalid station-owned network chain");
                NetNode node = net.m_nodes.m_buffer[current];
                if (Carries(node.Info, type)) result.Add(current);
                current = node.m_nextBuildingNode;
            }
            return result;
        }

        private static void ConnectTrainStations()
        {
            NetManager net = Singleton<NetManager>.instance;
            List<ushort> corridor = nodes.Values.Where(id => CarriesTrains(net.m_nodes.m_buffer[id].Info) &&
                !MeetsRoad(id)).ToList();
            if (corridor.Count < 2) throw new InvalidOperationException("The surveyed Caltrain corridor is missing");
            foreach (XmlNode source in Plan().SelectNodes("/city/buildings/b[@kind='train_station']"))
            {
                ushort building = namedBuildings[source.Attributes["name"].Value];
                List<ushort> owned = StationTrackNodes(building);
                List<ushort> ends = owned.Where(id =>
                {
                    int count = 0;
                    for (int slot = 0; slot < 8; slot++)
                    {
                        ushort segment = net.m_nodes.m_buffer[id].GetSegment(slot);
                        if (segment != 0 && CarriesTrains(net.m_segments.m_buffer[segment].Info) &&
                            (net.m_segments.m_buffer[segment].m_flags & NetSegment.Flags.Untouchable) != 0) count++;
                    }
                    return count == 1;
                }).ToList();
                if (ends.Count != 2)
                    throw new InvalidOperationException("Expected two native platform-track ends at " + source.Attributes["name"].Value);
                foreach (ushort end in ends)
                {
                    if (corridor.Contains(end)) continue;
                    Vector3 position = net.m_nodes.m_buffer[end].m_position;
                    ushort platform = 0;
                    for (int slot = 0; slot < 8; slot++)
                    {
                        ushort segment = net.m_nodes.m_buffer[end].GetSegment(slot);
                        if (segment != 0 && CarriesTrains(net.m_segments.m_buffer[segment].Info) &&
                            (net.m_segments.m_buffer[segment].m_flags & NetSegment.Flags.Untouchable) != 0)
                        { platform = segment; break; }
                    }
                    NetSegment track = net.m_segments.m_buffer[platform];
                    Vector3 outward = -(track.m_startNode == end ? track.m_startDirection : track.m_endDirection);
                    outward.y = 0;
                    outward.Normalize();
                    ushort target = 0;
                    Vector3 targetDirection = Vector3.zero;
                    float best = 900 * 900;
                    foreach (ushort candidate in corridor)
                    {
                        NetNode node = net.m_nodes.m_buffer[candidate];
                        Vector3 delta = node.m_position - position;
                        delta.y = 0;
                        if (!HasConnectionSlot(node) || Vector3.Dot(delta, outward) < 48 ||
                            Vector3.Dot(delta.normalized, outward) < 0.6f || delta.sqrMagnitude >= best) continue;
                        Vector3 heading = Vector3.zero;
                        float alignment = 0.5f;
                        for (int slot = 0; slot < 8; slot++)
                        {
                            ushort segment = node.GetSegment(slot);
                            if (segment == 0 || !CarriesTrains(net.m_segments.m_buffer[segment].Info)) continue;
                            NetSegment line = net.m_segments.m_buffer[segment];
                            Vector3 direction = line.m_startNode == candidate ? line.m_startDirection : line.m_endDirection;
                            if (Vector3.Dot(direction, outward) > alignment)
                            { alignment = Vector3.Dot(direction, outward); heading = direction; }
                        }
                        if (heading == Vector3.zero) continue;
                        target = candidate;
                        targetDirection = heading;
                        best = delta.sqrMagnitude;
                    }
                    if (target == 0) throw new InvalidOperationException("No aligned Caltrain connection at " + source.Attributes["name"].Value);
                    Vector3 destination = net.m_nodes.m_buffer[target].m_position;
                    targetDirection = -SwitchTangent(-targetDirection, position - destination);
                    float handle = Mathf.Max(48, Mathf.Sqrt(best) / 3);
                    Bezier3 curve = new Bezier3(position, position + outward * handle,
                        destination - targetDirection * handle, destination);
                    int count = Mathf.CeilToInt((Mathf.Sqrt(best) + 2 * handle) / 64);
                    ushort previous = end;
                    for (int i = 1; i <= count; i++)
                    {
                        Vector3 point = curve.Position((float)i / count);
                        ushort next = i == count ? target : Node(Net("Train Track"), Position(point.x, point.z), false, 0);
                        Vector3 from = curve.Tangent((float)(i - 1) / count);
                        Vector3 to = -curve.Tangent((float)i / count);
                        from.y = to.y = 0;
                        Segment(Net("Train Track"), previous, next, "Caltrain station approach", from.normalized, to.normalized);
                        previous = next;
                    }
                }
                Bootstrap.Log("Connected native passenger platform to Caltrain: " + source.Attributes["name"].Value);
            }
        }

        private static Vector3 StationStop(ushort building, bool reverse)
        {
            NetManager net = Singleton<NetManager>.instance;
            Vector3 center = Singleton<BuildingManager>.instance.m_buildings.m_buffer[building].m_position;
            uint bestLane = 0;
            float best = float.MaxValue;
            foreach (ushort node in StationTrackNodes(building))
                for (int slot = 0; slot < 8; slot++)
                {
                    ushort segmentID = net.m_nodes.m_buffer[node].GetSegment(slot);
                    if (segmentID == 0) continue;
                    NetSegment segment = net.m_segments.m_buffer[segmentID];
                    NetInfo info = segment.Info;
                    if (!CarriesTrains(info) || (segment.m_flags & NetSegment.Flags.Untouchable) == 0) continue;
                    uint laneID = segment.m_lanes;
                    for (int index = 0; index < info.m_lanes.Length && laneID != 0; index++)
                    {
                        NetInfo.Lane lane = info.m_lanes[index];
                        if ((lane.m_laneType & NetInfo.LaneType.Pedestrian) != 0 &&
                            (lane.m_stopType & VehicleInfo.VehicleType.Train) != 0 &&
                            (lane.m_position > 0) == reverse)
                        {
                            Vector3 position = net.m_lanes.m_buffer[laneID].CalculatePosition(0.5f);
                            float score = (position - center).sqrMagnitude;
                            if (score < best) { best = score; bestLane = laneID; }
                        }
                        laneID = net.m_lanes.m_buffer[laneID].m_nextLane;
                    }
                }
            if (bestLane == 0) throw new InvalidOperationException("The train station has no usable native passenger platform");
            return net.m_lanes.m_buffer[bestLane].CalculatePosition(0.5f);
        }

        private static void CreateTransit(XmlDocument document, bool replace = false, string onlyType = null)
        {
            TransportManager transport = Singleton<TransportManager>.instance;
            string lines = onlyType == null ? "/city/transit/line" : "/city/transit/line[@type='" + onlyType + "']";
            if (replace)
            {
                HashSet<string> names = new HashSet<string>(document.SelectNodes(lines)
                    .Cast<XmlNode>().Select(line => line.Attributes["name"].Value));
                for (int i = 1; i < transport.m_lines.m_buffer.Length; i++)
                    if ((transport.m_lines.m_buffer[i].m_flags & TransportLine.Flags.Created) != 0 &&
                        names.Contains(Singleton<InstanceManager>.instance.GetName(new InstanceID { TransportLine = (ushort)i })))
                        transport.ReleaseLine((ushort)i);
            }
            foreach (XmlNode source in document.SelectNodes(lines))
            {
                TransportInfo.TransportType type = (TransportInfo.TransportType)Enum.Parse(
                    typeof(TransportInfo.TransportType), source.Attributes["type"].Value);
                TransportInfo info = null;
                for (uint i = 0; i < PrefabCollection<TransportInfo>.LoadedCount(); i++)
                {
                    TransportInfo candidate = PrefabCollection<TransportInfo>.GetLoaded(i);
                    if (candidate != null && candidate.m_transportType == type)
                    { info = candidate; break; }
                }
                if (info == null) throw new InvalidOperationException("Required native transport type is missing: " + type);
                ushort lineID;
                if (!transport.CreateLine(out lineID, ref random, info, true))
                    throw new InvalidOperationException("Native public transport line capacity exhausted");
                List<Vector3> stops = new List<Vector3>();
                bool onRails = type == TransportInfo.TransportType.Train || type == TransportInfo.TransportType.Metro;
                if (onRails)
                {
                    bool metro = type == TransportInfo.TransportType.Metro;
                    List<ushort> stations = source.SelectNodes("station").Cast<XmlNode>()
                        .Select(station => namedBuildings[station.Attributes["name"].Value]).ToList();
                    foreach (ushort station in stations)
                        stops.Add(metro ? MetroStop(station, false) : StationStop(station, false));
                    for (int i = stations.Count - 2; i > 0; i--)
                        stops.Add(metro ? MetroStop(stations[i], true) : StationStop(stations[i], true));
                }
                else
                    foreach (XmlNode stop in source.SelectNodes("stop"))
                        stops.Add(Position(Number(stop, "x"), Number(stop, "z")));
                if (stops.Count < 2) throw new InvalidDataException("A public transport route needs at least two stops");
                foreach (Vector3 stop in stops.Concat(new Vector3[] { stops[0] }))
                    if (!transport.m_lines.m_buffer[lineID].AddStop(lineID, -1, stop, onRails))
                        throw new InvalidOperationException("Native transport stop creation failed");
                IEnumerator<bool> naming = transport.SetLineName(lineID, source.Attributes["name"].Value);
                while (naming.MoveNext()) { }
                transport.UpdateLine(lineID);
                Bootstrap.Log("Created native " + type + " route: " + source.Attributes["name"].Value);
            }
        }

        public static void SettleTransitPaths(bool retryFailed = false)
        {
            if (!CorrectedPlan) return;
            PathManager paths = Singleton<PathManager>.instance;
            TransportManager transport = Singleton<TransportManager>.instance;
            NetManager net = Singleton<NetManager>.instance;
            HashSet<string> names = new HashSet<string>(Plan().SelectNodes("/city/transit/line")
                .Cast<XmlNode>().Select(line => line.Attributes["name"].Value));
            Bootstrap.Log("Waiting for native pathfinding: queued=" +
                paths.GetComponents<PathFind>().Sum(worker => worker.m_queuedPathFindCount) +
                ", pathUnits=" + paths.m_pathUnitCount);
            for (int pass = 0; pass < 3; pass++)
            {
                paths.WaitForAllPaths();
                for (int i = 1; i < transport.m_lines.m_buffer.Length; i++)
                {
                    TransportLine line = transport.m_lines.m_buffer[i];
                    if ((line.m_flags & TransportLine.Flags.Created) == 0 ||
                        !names.Contains(Singleton<InstanceManager>.instance.GetName(new InstanceID { TransportLine = (ushort)i })))
                        continue;
                    TransportInfo info = line.Info;
                    ushort stop = line.m_stops;
                    int count = 0;
                    do
                    {
                        if (stop == 0 || ++count > 256) throw new InvalidDataException("Invalid transport stop chain");
                        ushort segment = TransportLine.GetNextSegment(stop);
                        if (segment == 0) throw new InvalidDataException("A transport stop is disconnected");
                        NetSegment data = net.m_segments.m_buffer[segment];
                        if (retryFailed && pass == 0 && (data.m_flags & NetSegment.Flags.PathFailed) != 0 &&
                            (data.m_flags & NetSegment.Flags.WaitingPath) == 0)
                            TransportLineAI.StartPathFind(segment, ref net.m_segments.m_buffer[segment],
                                info.m_netService, info.m_secondaryNetService, info.m_vehicleType, info.vehicleCategory, true);
                        else if ((data.m_flags & NetSegment.Flags.WaitingPath) != 0 ||
                                 (data.m_flags & NetSegment.Flags.PathLength) == 0)
                            TransportLineAI.UpdatePath(segment, ref net.m_segments.m_buffer[segment],
                                info.m_netService, info.m_secondaryNetService, info.m_vehicleType, info.vehicleCategory, true);
                        stop = TransportLine.GetNextStop(stop);
                    } while (stop != line.m_stops);
                }
            }
            paths.WaitForAllPaths();
            Bootstrap.Log("Native pathfinding queue drained");
        }

        public static void DiagnoseIntegration()
        {
            AuditOutsideConnections("diagnostic-outside.tsv");
            VerifyMappedServices();
            SettleTransitPaths();
            SettleConnectionPaths();
            AuditOutsideConnections("diagnostic-outside-settled.tsv");
            AuditConnections();
            AuditDeathcare("diagnostic");
            AuditElectricityNetwork("diagnostic-power-coverage.tsv");
            NetManager net = Singleton<NetManager>.instance;
            PathManager paths = Singleton<PathManager>.instance;
            TransportInfo train = null;
            for (uint i = 0; i < PrefabCollection<TransportInfo>.LoadedCount(); i++)
            {
                TransportInfo candidate = PrefabCollection<TransportInfo>.GetLoaded(i);
                if (candidate != null && candidate.m_transportType == TransportInfo.TransportType.Train)
                { train = candidate; break; }
            }
            if (train == null) throw new InvalidOperationException("No native passenger-train transport type");
            List<PathUnit.Position> destinations = new List<PathUnit.Position>();
            List<string> lanes = new List<string> {
                "segment\tlane\tlaneID\tdirection\tspeed\tfirstTarget\tlastTarget\tlaneFlags\tstartFlags\tendFlags"
            };
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || !CarriesTrains(segment.Info)) continue;
                uint laneID = segment.m_lanes;
                for (int lane = 0; lane < segment.Info.m_lanes.Length && laneID != 0; lane++)
                {
                    NetInfo.Lane info = segment.Info.m_lanes[lane];
                    if ((info.m_vehicleType & VehicleInfo.VehicleType.Train) != 0)
                    {
                        destinations.Add(new PathUnit.Position { m_segment = (ushort)i, m_lane = (byte)lane, m_offset = 128 });
                        NetLane data = net.m_lanes.m_buffer[laneID];
                        lanes.Add(i + "\t" + lane + "\t" + laneID + "\t" + info.m_finalDirection +
                            "\t" + info.m_speedLimit.ToString(Culture) + "\t" + data.m_firstTarget + "\t" +
                            data.m_lastTarget + "\t" + data.m_flags + "\t" +
                            net.m_nodes.m_buffer[segment.m_startNode].m_flags + "\t" +
                            net.m_nodes.m_buffer[segment.m_endNode].m_flags);
                    }
                    laneID = net.m_lanes.m_buffer[laneID].m_nextLane;
                }
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "diagnostic-rail-lanes.tsv"), lanes.ToArray());
            List<string> results = new List<string> {
                "source\treverse\tstartSegment\tstartLane\tendSegment\tendLane\tpathFlags\tlength"
            };
            foreach (XmlNode station in Plan().SelectNodes("/city/buildings/b[@kind='train_station']"))
                foreach (bool reverse in new bool[] { false, true })
                {
                    string name = station.Attributes["name"].Value;
                    Vector3 point = StationStop(namedBuildings[name], reverse);
                    PathUnit.Position start, alternate;
                    float firstDistance, secondDistance;
                    if (!PathManager.FindPathPosition(point, train.m_netService, train.m_secondaryNetService,
                        NetInfo.LaneType.Pedestrian, VehicleInfo.VehicleType.None, VehicleInfo.VehicleCategory.None,
                        train.m_vehicleType, true, false, 32f, false, true,
                        out start, out alternate, out firstDistance, out secondDistance))
                        throw new InvalidOperationException("Native platform lookup failed: " + name);
                    int startLane;
                    uint startLaneID;
                    if (!net.m_segments.m_buffer[start.m_segment].GetClosestLane(start.m_lane,
                        NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle, train.m_vehicleType,
                        train.vehicleCategory, out startLane, out startLaneID))
                        throw new InvalidOperationException("Native platform vehicle lane is missing: " + name);
                    start.m_lane = (byte)startLane;
                    start.m_offset = 128;
                    Dictionary<uint, PathUnit.Position> pending = new Dictionary<uint, PathUnit.Position>();
                    try
                    {
                        foreach (PathUnit.Position destination in destinations)
                        {
                            uint path;
                            if (!paths.CreatePath(out path, ref random,
                                Singleton<SimulationManager>.instance.m_currentBuildIndex, start,
                                default(PathUnit.Position), destination, default(PathUnit.Position),
                                NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle,
                                train.m_vehicleType, train.vehicleCategory, 20000f, false, true, true, true))
                                throw new InvalidOperationException("Native diagnostic path allocation failed");
                            pending.Add(path, destination);
                        }
                        paths.WaitForAllPaths();
                        foreach (KeyValuePair<uint, PathUnit.Position> entry in pending)
                        {
                            PathUnit path = paths.m_pathUnits.m_buffer[entry.Key];
                            results.Add(name + "\t" + reverse + "\t" + start.m_segment + "\t" + start.m_lane +
                                "\t" + entry.Value.m_segment + "\t" + entry.Value.m_lane +
                                "\t" + path.m_pathFindFlags + "\t" + path.m_length.ToString(Culture));
                        }
                    }
                    finally
                    {
                        foreach (uint path in pending.Keys) paths.ReleasePath(path);
                    }
                    Bootstrap.Log("Probed native rail reachability: " + name + ", reverse=" + reverse);
                }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "diagnostic-rail-paths.tsv"), results.ToArray());
            TerrainManager terrain = Singleton<TerrainManager>.instance;
            WaterSimulation water = terrain.WaterSimulation;
            List<string> sources = new List<string> {
                "id\ttype\tposition\ttarget\tinputRate\toutputRate\tground\tsurface"
            };
            lock (water.m_waterSources)
                for (int i = 0; i < water.m_waterSources.m_size; i++)
                {
                    WaterSource source = water.m_waterSources.m_buffer[i];
                    sources.Add(i + "\t" + source.m_type + "\t" + source.m_outputPosition + "\t" +
                        source.m_target + "\t" + source.m_inputRate + "\t" + source.m_outputRate +
                        "\t" + terrain.SampleRawHeightSmooth(source.m_outputPosition).ToString(Culture) +
                        "\t" + terrain.SampleRawHeightSmoothWithWater(source.m_outputPosition, false, 0).ToString(Culture));
                }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "diagnostic-water-sources.tsv"), sources.ToArray());
            Bootstrap.Log("DIAGNOSTICS COMPLETE: no city save was changed");
        }

        private static void AuditElectricityNetwork(string filename)
        {
            NetManager net = Singleton<NetManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            ElectricityManager electricity = Singleton<ElectricityManager>.instance;
            NetInfo power = Net("Power Line");
            List<ushort> poles = new List<ushort>();
            for (int i = 1; i < net.m_nodes.m_buffer.Length; i++)
                if ((net.m_nodes.m_buffer[i].m_flags & NetNode.Flags.Created) != 0 &&
                    net.m_nodes.m_buffer[i].Info == power) poles.Add((ushort)i);
            List<int> componentSizes;
            int[] components = PowerLineComponents(net, power, poles, out componentSizes);
            HashSet<int> sourceComponents = PowerSourceComponents(buildings, net, poles, components, 128);
            List<string> plants = new List<string> { "building\tmodel\tx\tz\tnearestPole\tdistance\tcomponent" };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PowerPlantAI)) continue;
                ushort nearest = 0;
                float distance = float.MaxValue;
                foreach (ushort pole in poles)
                {
                    float candidate = (net.m_nodes.m_buffer[pole].m_position - building.m_position).sqrMagnitude;
                    if (candidate < distance) { nearest = pole; distance = candidate; }
                }
                if (nearest == 0) throw new InvalidOperationException("Electricity distribution network is missing");
                int component = components[nearest];
                plants.Add(i + "\t" + building.Info.name + "\t" +
                    building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture) +
                    "\t" + nearest + "\t" + Mathf.Sqrt(distance).ToString(Culture) + "\t" + component);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "diagnostic-power-plants.tsv"), plants.ToArray());
            List<string> rows = new List<string> {
                "building\tmodel\tx\tz\tbuildingSupplied\tnearestPole\tdistance\tpoleSupplied\tcomponent\tcomponentSize\tsourceComponent\tpoleFlags"
            };
            int uncoveredCount = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null) continue;
                PlayerBuildingAI player = building.Info.m_buildingAI as PlayerBuildingAI;
                PrivateBuildingAI privateBuilding = building.Info.m_buildingAI as PrivateBuildingAI;
                if (privateBuilding == null && (player == null ||
                    (player.m_electricityConsumption == 0 && !(player is PowerPlantAI)))) continue;
                bool supplied;
                electricity.CheckElectricity(building.m_position, out supplied);
                if (!supplied) uncoveredCount++;
                if (supplied && i % 1024 != 0) continue;
                ushort nearest = 0;
                float distance = float.MaxValue;
                foreach (ushort pole in poles)
                {
                    float candidate = (net.m_nodes.m_buffer[pole].m_position - building.m_position).sqrMagnitude;
                    if (candidate < distance) { nearest = pole; distance = candidate; }
                }
                if (nearest == 0) throw new InvalidOperationException("Electricity distribution network is missing");
                NetNode node = net.m_nodes.m_buffer[nearest];
                bool poleSupplied;
                electricity.CheckElectricity(node.m_position, out poleSupplied);
                int segments = 0;
                for (int slot = 0; slot < 8; slot++)
                    if (node.GetSegment(slot) != 0) segments++;
                int component = components[nearest];
                rows.Add(i + "\t" + building.Info.name + "\t" +
                    building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture) +
                    "\t" + supplied + "\t" + nearest + "\t" + Mathf.Sqrt(distance).ToString(Culture) + "\t" +
                    poleSupplied + "\t" + component + "\t" + componentSizes[component] + "\t" +
                    sourceComponents.Contains(component) + "\t" + node.m_flags);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, filename), rows.ToArray());
            Bootstrap.Log("Electricity network audit: " + uncoveredCount + " uncovered buildings, " +
                poles.Count + " poles, " + (componentSizes.Count - 1) + " line components, " +
                sourceComponents.Count + " source-connected components");
        }

        private static void VerifyMappedServices()
        {
            if (!CorrectedPlan) return;
            BuildingManager manager = Singleton<BuildingManager>.instance;
            Dictionary<string, List<ushort>> named = new Dictionary<string, List<ushort>>();
            for (int i = 1; i < manager.m_buildings.m_buffer.Length; i++)
            {
                if ((manager.m_buildings.m_buffer[i].m_flags & global::Building.Flags.Created) == 0) continue;
                string actualName = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i });
                if (string.IsNullOrEmpty(actualName)) continue;
                List<ushort> ids;
                if (!named.TryGetValue(actualName, out ids))
                {
                    ids = new List<ushort>();
                    named.Add(actualName, ids);
                }
                ids.Add((ushort)i);
            }
            List<string> report = new List<string> { "source\tname\tid\tprefab\tai\troad\tflags\tproblems" };
            foreach (XmlNode source in Plan().SelectNodes("/city/buildings/b[@prefab]"))
            {
                string name = source.Attributes["name"].Value;
                Vector3 position = new Vector3(Number(source, "x"), 0, Number(source, "z"));
                ushort found = 0;
                List<ushort> candidates;
                if (named.TryGetValue(name, out candidates))
                {
                    foreach (ushort id in candidates)
                    {
                        global::Building building = manager.m_buildings.m_buffer[id];
                        Vector3 offset = building.m_position - position;
                        offset.y = 0;
                        if (building.Info != null && offset.sqrMagnitude <= 4 &&
                            building.Info.name == source.Attributes["prefab"].Value)
                        { found = id; break; }
                    }
                }
                if (found == 0) throw new InvalidOperationException("Mapped native service is missing or uses the wrong model: " + name);
                BuildingInfo info = manager.m_buildings.m_buffer[found].Info;
                if (info.m_buildingAI.GetType().Name != source.Attributes["ai"].Value)
                    throw new InvalidOperationException("Mapped service has the wrong native function: " + name);
                namedBuildings[name] = found;
                report.Add(source.Attributes["osm"].Value + "\t" + name + "\t" + found + "\t" +
                    info.name + "\t" + info.m_buildingAI.GetType().Name + "\t" +
                    source.Attributes["road"].Value + "\t" + manager.m_buildings.m_buffer[found].m_flags +
                    "\t" + manager.m_buildings.m_buffer[found].m_problems);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verified-asset-mapping.tsv"), report.ToArray());
        }

        private static HashSet<ushort> Reachable(Dictionary<ushort, List<ushort>> graph, ushort seed)
        {
            HashSet<ushort> seen = new HashSet<ushort> { seed };
            Queue<ushort> pending = new Queue<ushort>();
            pending.Enqueue(seed);
            while (pending.Count != 0)
            {
                List<ushort> adjacent;
                if (!graph.TryGetValue(pending.Dequeue(), out adjacent)) continue;
                foreach (ushort next in adjacent)
                    if (seen.Add(next)) pending.Enqueue(next);
            }
            return seen;
        }

        private static int AuditConnections()
        {
            NetManager net = Singleton<NetManager>.instance;
            List<string> rail = new List<string> {
                "id\tmodel\tstart\tend\tstartX\tstartZ\tendX\tendZ\tstartDirection\tendDirection\tmaxTurnAngleCos\tflags"
            };
            Dictionary<ushort, List<ushort>> forward = new Dictionary<ushort, List<ushort>>();
            Dictionary<ushort, List<ushort>> backward = new Dictionary<ushort, List<ushort>>();
            Dictionary<ushort, List<ushort>> undirected = new Dictionary<ushort, List<ushort>>();
            Action<ushort, ushort> edge = delegate(ushort a, ushort b)
            {
                if (!forward.ContainsKey(a)) forward[a] = new List<ushort>();
                if (!backward.ContainsKey(b)) backward[b] = new List<ushort>();
                forward[a].Add(b);
                backward[b].Add(a);
            };
            ushort seed = 0;
            float distance = float.MaxValue;
            int roadSegments = 0;
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || segment.Info == null) continue;
                if (CarriesTrains(segment.Info))
                {
                    Vector3 railStart = net.m_nodes.m_buffer[segment.m_startNode].m_position;
                    Vector3 railEnd = net.m_nodes.m_buffer[segment.m_endNode].m_position;
                    rail.Add(i + "\t" + segment.Info.name + "\t" + segment.m_startNode + "\t" + segment.m_endNode +
                        "\t" + railStart.x.ToString(Culture) + "\t" + railStart.z.ToString(Culture) +
                        "\t" + railEnd.x.ToString(Culture) + "\t" + railEnd.z.ToString(Culture) +
                        "\t" + segment.m_startDirection + "\t" + segment.m_endDirection +
                        "\t" + segment.Info.m_maxTurnAngleCos.ToString(Culture) + "\t" + segment.m_flags);
                }
                if (segment.Info.m_class.m_service != ItemClass.Service.Road || segment.Info.m_lanes == null) continue;
                bool goesForward = false, goesBackward = false;
                foreach (NetInfo.Lane lane in segment.Info.m_lanes)
                {
                    if ((lane.m_vehicleType & VehicleInfo.VehicleType.Car) == 0 ||
                        (lane.m_laneType & (NetInfo.LaneType.Vehicle | NetInfo.LaneType.TransportVehicle)) == 0) continue;
                    goesForward |= (lane.m_finalDirection & NetInfo.Direction.Forward) != 0;
                    goesBackward |= (lane.m_finalDirection & NetInfo.Direction.Backward) != 0;
                }
                if (!goesForward && !goesBackward) continue;
                ushort a = segment.m_startNode, b = segment.m_endNode;
                if ((segment.m_flags & NetSegment.Flags.Invert) != 0) { ushort swap = a; a = b; b = swap; }
                if (goesForward) edge(a, b);
                if (goesBackward) edge(b, a);
                if (!undirected.ContainsKey(a)) undirected[a] = new List<ushort>();
                if (!undirected.ContainsKey(b)) undirected[b] = new List<ushort>();
                undirected[a].Add(b);
                undirected[b].Add(a);
                roadSegments++;
                foreach (ushort node in new ushort[] { a, b })
                {
                    float score = (net.m_nodes.m_buffer[node].m_position - new Vector3(0, 50, -600)).sqrMagnitude;
                    if (score < distance) { seed = node; distance = score; }
                }
            }
            HashSet<ushort> connected = Reachable(undirected, seed);
            HashSet<ushort> returning = Reachable(backward, seed);
            returning.IntersectWith(Reachable(forward, seed));
            int isolated = undirected.Count - connected.Count, unreachableBuildings = 0;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-rail.tsv"), rail.ToArray());
            List<string> access = new List<string> {
                "id\tname\tmodel\taccessSegment\tproblems\troadModel\tstartReturn\tendReturn"
            };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    (!(building.Info.m_buildingAI is PrivateBuildingAI) &&
                     !(building.Info.m_buildingAI is PlayerBuildingAI))) continue;
                ushort segmentID = building.m_accessSegment;
                if (segmentID == 0) continue;
                NetSegment segment = net.m_segments.m_buffer[segmentID];
                if (returning.Contains(segment.m_startNode) && returning.Contains(segment.m_endNode)) continue;
                unreachableBuildings++;
                access.Add(i + "\t" + Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i }) +
                    "\t" + building.Info.name + "\t" + segmentID + "\t" + building.m_problems +
                    "\t" + (segment.Info == null ? "(missing)" : segment.Info.name) +
                    "\t" + returning.Contains(segment.m_startNode) + "\t" + returning.Contains(segment.m_endNode));
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-road-access.tsv"), access.ToArray());
            TransportManager transport = Singleton<TransportManager>.instance;
            List<string> routes = new List<string> { "name\ttype\tstops\tvehicles\tfailedPaths\tpendingPaths\tflags" };
            List<string> paths = new List<string> {
                "line\tsegment\tstart\tend\tstartPosition\tendPosition\tflags\tpath\tpathFlags"
            };
            int routeFailures = 0;
            foreach (XmlNode source in Plan().SelectNodes("/city/transit/line"))
            {
                string name = source.Attributes["name"].Value;
                ushort found = 0;
                for (int i = 1; i < transport.m_lines.m_buffer.Length; i++)
                    if ((transport.m_lines.m_buffer[i].m_flags & TransportLine.Flags.Created) != 0 &&
                        Singleton<InstanceManager>.instance.GetName(new InstanceID { TransportLine = (ushort)i }) == name)
                    { found = (ushort)i; break; }
                if (found == 0) { routeFailures++; routes.Add(name + "\tMISSING"); continue; }
                TransportLine line = transport.m_lines.m_buffer[found];
                int stops = 0, failed = 0, pending = 0;
                ushort stop = line.m_stops;
                do
                {
                    if (stop == 0 || ++stops > 256) { failed++; break; }
                    ushort segment = TransportLine.GetNextSegment(stop);
                    if (segment == 0) { failed++; break; }
                    NetSegment data = net.m_segments.m_buffer[segment];
                    if ((data.m_flags & NetSegment.Flags.PathFailed) != 0) failed++;
                    if ((data.m_flags & NetSegment.Flags.PathLength) == 0 ||
                        (data.m_flags & NetSegment.Flags.WaitingPath) != 0)
                        pending++;
                    paths.Add(name + "\t" + segment + "\t" + data.m_startNode + "\t" + data.m_endNode +
                        "\t" + net.m_nodes.m_buffer[data.m_startNode].m_position +
                        "\t" + net.m_nodes.m_buffer[data.m_endNode].m_position +
                        "\t" + data.m_flags + "\t" + data.m_path + "\t" +
                        (data.m_path == 0 ? 0 : Singleton<PathManager>.instance.m_pathUnits.m_buffer[data.m_path].m_pathFindFlags));
                    stop = TransportLine.GetNextStop(stop);
                } while (stop != line.m_stops);
                int vehicles = line.CountVehicles(found);
                routes.Add(name + "\t" + line.Info.m_transportType + "\t" + stops + "\t" + vehicles +
                    "\t" + failed + "\t" + pending + "\t" + line.m_flags);
                if ((line.m_flags & TransportLine.Flags.Complete) == 0 || failed != 0 || pending != 0 ||
                    vehicles == 0 || stops < 2) routeFailures++;
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-transit.tsv"), routes.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-transit-paths.tsv"), paths.ToArray());
            string report = "Native drivable road segments: " + roadSegments +
                "\nIsolated road nodes: " + isolated + "\nBuildings without return road routes: " + unreachableBuildings +
                "\nPublic transport route failures: " + routeFailures + "\n";
            int junctionFailures = AuditJunctionOrder();
            report += "Invalid native junction routing: " + junctionFailures + "\n";
            int crossingsNative, crossingsPlanned;
            int crossingFailures = AuditLevelCrossings(out crossingsNative, out crossingsPlanned);
            report += "Native level crossings: " + crossingsNative + " of " + crossingsPlanned + " planned" +
                "\nInvalid level crossings or Shoreline/Central joins: " + crossingFailures + "\n";
            File.WriteAllText(Path.Combine(Bootstrap.Root, "verification-connections.txt"), report);
            Bootstrap.Log(report);
            return isolated + unreachableBuildings + routeFailures + junctionFailures + crossingFailures;
        }

        private static void CreateDistricts(XmlDocument document)
        {
            DistrictManager manager = Singleton<DistrictManager>.instance;
            foreach (XmlNode source in document.SelectNodes("/city/districts/d"))
            {
                byte id;
                if (!manager.CreateDistrict(out id)) throw new InvalidOperationException("District capacity exhausted");
                float cx = Number(source, "x"), cz = Number(source, "z"), radius = Number(source, "radius");
                for (int z = 0; z < 512; z++)
                    for (int x = 0; x < 512; x++)
                    {
                        float dx = (x - 256) * 19.2f - cx, dz = (z - 256) * 19.2f - cz;
                        if (dx * dx + dz * dz > radius * radius) continue;
                        DistrictManager.Cell cell = new DistrictManager.Cell();
                        cell.m_district1 = id;
                        cell.m_alpha1 = 255;
                        manager.ModifyCell(x, z, cell);
                    }
                IEnumerator<bool> naming = manager.SetDistrictName(id, source.Attributes["name"].Value);
                while (naming.MoveNext()) { }
            }
            manager.AreaModified(0, 0, 511, 511, true);
        }

        private static void CreateTrees(XmlDocument document)
        {
            TreeInfo info = null;
            for (uint i = 0; i < PrefabCollection<TreeInfo>.LoadedCount(); i++)
            {
                TreeInfo candidate = PrefabCollection<TreeInfo>.GetLoaded(i);
                if (candidate != null && candidate.name.IndexOf("Oak", StringComparison.OrdinalIgnoreCase) >= 0)
                { info = candidate; break; }
            }
            if (info == null) info = PrefabCollection<TreeInfo>.GetLoaded(0);
            if (info == null) throw new InvalidOperationException("No native trees are loaded");
            foreach (XmlNode source in document.SelectNodes("/city/trees/t"))
            {
                Vector3 position = Position(Number(source, "x"), Number(source, "z"));
                if (position.y < 42) continue;
                uint id;
                if (!Singleton<TreeManager>.instance.CreateTree(out id, ref random, info, position, true))
                    throw new InvalidOperationException("Native tree capacity exhausted");
            }
        }

        private static void Populate()
        {
            CitizenManager citizens = Singleton<CitizenManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            int jobIndex = 0;
            foreach (ushort home in homes)
            {
                uint unit = buildings.m_buildings.m_buffer[home].m_citizenUnits;
                int maximum = buildings.m_buildings.m_buffer[home].Info.m_class.m_subService ==
                    ItemClass.SubService.ResidentialHigh ? 4 : 1;
                int households = 0;
                while (unit != 0 && households < maximum)
                {
                    if ((citizens.m_units.m_buffer[unit].m_flags & CitizenUnit.Flags.Home) != 0)
                    {
                        int family = (int)random.Int32(256);
                        for (int member = 0; member < 3; member++)
                        {
                            uint citizen;
                            int age = member == 2 ? (int)random.Int32(38) : 50 + (int)random.Int32(110);
                            if (!citizens.CreateCitizen(out citizen, age, family, ref random))
                                throw new InvalidOperationException("Native resident capacity exhausted");
                            citizens.m_citizens.m_buffer[citizen].SetHome(citizen, home, unit);
                            if (citizens.m_citizens.m_buffer[citizen].m_homeBuilding != home)
                            {
                                citizens.ReleaseCitizen(citizen);
                                throw new InvalidOperationException("Could not assign a resident to the generated household");
                            }
                            citizens.m_citizens.m_buffer[citizen].CurrentLocation = Citizen.Location.Home;
                            citizens.m_citizens.m_buffer[citizen].m_health = 85;
                            citizens.m_citizens.m_buffer[citizen].m_wellbeing = 80;
                            if (member < 2)
                            {
                                citizens.m_citizens.m_buffer[citizen].m_flags |= Citizen.Flags.Education1;
                                if (random.Int32(4) != 0) citizens.m_citizens.m_buffer[citizen].m_flags |= Citizen.Flags.Education2;
                                if (random.Int32(2) == 0) citizens.m_citizens.m_buffer[citizen].m_flags |= Citizen.Flags.Education3;
                                while (jobIndex < jobs.Count && citizens.m_units.m_buffer[jobs[jobIndex]].m_citizen4 != 0) jobIndex++;
                                if (jobIndex < jobs.Count)
                                    citizens.m_citizens.m_buffer[citizen].SetWorkplace(citizen, 0, jobs[jobIndex]);
                            }
                            residentsCreated++;
                        }
                        citizens.m_units.m_buffer[unit].m_goods = 1000;
                        households++;
                    }
                    unit = citizens.m_units.m_buffer[unit].m_nextUnit;
                }
            }
        }

        private sealed class LotPlacement
        {
            public BuildingInfo Info;
            public Vector3 Position;
            public float Angle;
            public ushort Block;
            public int Row;
        }

        private static LotPlacement FindNativeLot(ushort id, global::Building building)
        {
            ItemClass.Zone zone = building.Info.m_class.GetZone();
            string kind;
            switch (zone)
            {
                case ItemClass.Zone.ResidentialLow: kind = "residential"; break;
                case ItemClass.Zone.ResidentialHigh: kind = "residential_high"; break;
                case ItemClass.Zone.CommercialLow: kind = "commercial"; break;
                case ItemClass.Zone.CommercialHigh: kind = "commercial_high"; break;
                case ItemClass.Zone.Industrial: kind = "industry"; break;
                case ItemClass.Zone.Office: kind = "office"; break;
                default: throw new InvalidOperationException("Unsupported private building zone: " + zone);
            }
            List<BuildingInfo> variants = models[kind]
                .Where(info => info.m_cellWidth <= building.Width && info.m_cellLength <= building.Length)
                .GroupBy(info => info.m_cellWidth * 8 + info.m_cellLength)
                .Select(group => group.OrderBy(info => Math.Abs((int)info.m_class.m_level - building.m_level)).First())
                .OrderByDescending(info => info.m_cellWidth * info.m_cellLength).ToList();
            ZoneManager zones = Singleton<ZoneManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            int minX = Mathf.Clamp((int)((building.m_position.x - 112) / 64 + 75), 0, 149);
            int maxX = Mathf.Clamp((int)((building.m_position.x + 112) / 64 + 75), 0, 149);
            int minZ = Mathf.Clamp((int)((building.m_position.z - 112) / 64 + 75), 0, 149);
            int maxZ = Mathf.Clamp((int)((building.m_position.z + 112) / 64 + 75), 0, 149);
            LotPlacement best = null;
            float bestScore = float.MaxValue;
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                {
                    ushort blockID = zones.m_zoneGrid[z * 150 + x];
                    int traversed = 0;
                    while (blockID != 0)
                    {
                        if (++traversed > zones.m_blocks.m_buffer.Length)
                            throw new InvalidDataException("Invalid native zoning grid chain");
                        ZoneBlock block = zones.m_blocks.m_buffer[blockID];
                        ulong valid = block.m_valid & ~block.m_shared;
                        Vector3 depthAxis = new Vector3(Mathf.Cos(block.m_angle), 0, Mathf.Sin(block.m_angle));
                        Vector3 rowAxis = new Vector3(depthAxis.z, 0, -depthAxis.x);
                        foreach (BuildingInfo info in variants)
                        {
                            int width = info.m_cellWidth, length = info.m_cellLength;
                            for (int row = 0; row + width <= block.RowCount; row++)
                            {
                                bool fits = true;
                                for (int r = row; r < row + width && fits; r++)
                                    for (int column = 0; column < length; column++)
                                    {
                                        Vector3 cell = block.m_position + depthAxis * ((column - 3.5f) * 8) +
                                            rowAxis * ((r - 3.5f) * 8);
                                        if ((valid & (1UL << (r * 8 + column))) == 0 || !ZonePermitted(zone, cell))
                                        { fits = false; break; }
                                    }
                                if (!fits) continue;
                                Vector3 position = block.m_position + depthAxis * (-28 + (length - 1) * 4) +
                                    rowAxis * ((row - 3.5f) * 8 + (width - 1) * 4);
                                float dx = position.x - building.m_position.x, dz = position.z - building.m_position.z;
                                float distance = dx * dx + dz * dz;
                                float score = distance + (building.Width * building.Length - width * length) * 256;
                                if (distance > 64 * 64 || score >= bestScore) continue;
                                position.y = Position(position.x, position.z).y;
                                if (position.y < 43) continue;
                                Vector3 across = -rowAxis * (width * 4 - 0.1f);
                                Vector3 depth = depthAxis * (length * 4 - 0.1f);
                                Vector3 a = position - across - depth, b = position + across - depth;
                                Vector3 c = position + across + depth, d = position - across + depth;
                                Quad2 quad = new Quad2(new Vector2(a.x, a.z), new Vector2(b.x, b.z),
                                    new Vector2(c.x, c.z), new Vector2(d.x, d.z));
                                if (buildings.OverlapQuad(quad, position.y - 1, position.y + Mathf.Max(8, info.m_size.y),
                                    ItemClass.CollisionType.Undefined, ItemClass.Layer.None, id, 0, 0)) continue;
                                best = new LotPlacement { Info = info, Position = position,
                                    Angle = block.m_angle + Mathf.PI / 2, Block = blockID, Row = row };
                                bestScore = score;
                            }
                        }
                        blockID = block.m_nextGridBlock;
                    }
                }
            return best;
        }

        public static void RepairLots()
        {
            if (Singleton<SimulationManager>.instance.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Refusing to change lots in an unrelated city");
            CacheBuildings();
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            ZoneManager zones = Singleton<ZoneManager>.instance;
            int moved = 0;
            List<ushort> unfit = new List<ushort>();
            for (int pass = 0; pass < 2; pass++)
            {
                unfit.Clear();
                for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
                {
                    global::Building building = buildings.m_buildings.m_buffer[i];
                    BuildingInfo info = building.Info;
                    if ((building.m_flags & global::Building.Flags.Created) == 0 || info == null ||
                        !(info.m_buildingAI is PrivateBuildingAI)) continue;
                    if (building.CheckZoning(info.m_class.GetZone(), info.m_class.GetSecondaryZone(), true) &&
                        ZonePermitted(info.m_class.GetZone(), building.m_position))
                    {
                        buildings.m_buildings.m_buffer[i].m_flags &= ~global::Building.Flags.Demolishing;
                        continue;
                    }
                    LotPlacement lot = FindNativeLot((ushort)i, building);
                    if (lot == null) { unfit.Add((ushort)i); continue; }
                    for (int row = lot.Row; row < lot.Row + lot.Info.m_cellWidth; row++)
                        for (int column = 0; column < lot.Info.m_cellLength; column++)
                            zones.m_blocks.m_buffer[lot.Block].SetZone(column, row, lot.Info.m_class.GetZone());
                    buildings.UpdateBuildingInfo((ushort)i, lot.Info);
                    buildings.m_buildings.m_buffer[i].Width = lot.Info.m_cellWidth;
                    buildings.m_buildings.m_buffer[i].Length = lot.Info.m_cellLength;
                    buildings.RelocateBuilding((ushort)i, lot.Position, lot.Angle);
                    lot.Info.m_buildingAI.BuildingUpgraded((ushort)i, ref buildings.m_buildings.m_buffer[i]);
                    buildings.m_buildings.m_buffer[i].m_flags &= ~global::Building.Flags.Demolishing;
                    zones.UpdateBlock(lot.Block);
                    moved++;
                }
                Bootstrap.Log("Native lot repair pass " + (pass + 1) + ": fitted=" + moved + ", unfit=" + unfit.Count);
            }
            foreach (ushort id in unfit) buildings.ReleaseBuilding(id);
            Bootstrap.Log("Omitted " + unfit.Count + " lots with no collision-free native zoning within 64 metres");
            ZoneOpenCells(true, null);
            AuditLots();
        }

        public static void AuditLots()
        {
            BuildingManager manager = Singleton<BuildingManager>.instance;
            List<string> rows = new List<string> { "id\tmodel\tsubService\tlevel\tzoningMode\twidth\tlength\tzoningValid\tflags\tx\tz" };
            for (int i = 1; i < manager.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = manager.m_buildings.m_buffer[i];
                BuildingInfo info = building.Info;
                if ((building.m_flags & global::Building.Flags.Created) == 0 || info == null ||
                    !(info.m_buildingAI is PrivateBuildingAI)) continue;
                rows.Add(i + "\t" + info.name + "\t" + info.m_class.m_subService + "\t" +
                    info.m_class.m_level + "\t" + info.m_zoningMode + "\t" + building.Width + "\t" +
                    building.Length + "\t" + building.CheckZoning(info.m_class.GetZone(),
                        info.m_class.GetSecondaryZone(), true) + "\t" + building.m_flags +
                    "\t" + building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture));
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "lot-audit.tsv"), rows.ToArray());
            Bootstrap.Log("Audited " + (rows.Count - 1) + " private building lots");
        }

        public static int ResidentialCount()
        {
            return Singleton<BuildingManager>.instance.m_buildings.m_buffer.Count(building =>
                (building.m_flags & global::Building.Flags.Created) != 0 &&
                building.Info != null && building.Info.m_buildingAI is ResidentialBuildingAI);
        }

        private static int AuditDeathcare(string prefix)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            CitizenManager citizens = Singleton<CitizenManager>.instance;
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            Dictionary<ushort, int> dead = new Dictionary<ushort, int>();
            Dictionary<ushort, int> incoming = new Dictionary<ushort, int>();
            Dictionary<ushort, int> responding = new Dictionary<ushort, int>();
            for (int i = 1; i < citizens.m_citizens.m_buffer.Length; i++)
            {
                Citizen citizen = citizens.m_citizens.m_buffer[i];
                if ((citizen.m_flags & Citizen.Flags.Dead) == 0) continue;
                ushort building = citizen.GetBuildingByLocation();
                if (building == 0) continue;
                int count;
                dead.TryGetValue(building, out count);
                dead[building] = count + 1;
            }
            List<string> fleet = new List<string> { "id\tsource\ttarget\tcargo\tposition\tflags\tpath\tpathFlags" };
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.Info == null ||
                    !(vehicle.Info.m_vehicleAI is HearseAI)) continue;
                if (vehicle.m_targetBuilding != 0)
                {
                    int count;
                    incoming.TryGetValue(vehicle.m_targetBuilding, out count);
                    incoming[vehicle.m_targetBuilding] = count + 1;
                    PathUnit path = vehicle.m_path == 0 ? default(PathUnit) :
                        Singleton<PathManager>.instance.m_pathUnits.m_buffer[vehicle.m_path];
                    if ((path.m_pathFindFlags & PathUnit.FLAG_READY) != 0 ||
                        (vehicle.m_flags & Vehicle.Flags.Arriving) != 0)
                    {
                        responding.TryGetValue(vehicle.m_targetBuilding, out count);
                        responding[vehicle.m_targetBuilding] = count + 1;
                    }
                }
                fleet.Add(i + "\t" + vehicle.m_sourceBuilding + "\t" + vehicle.m_targetBuilding +
                    "\t" + vehicle.m_transferSize + "\t" + vehicle.GetLastFramePosition() + "\t" + vehicle.m_flags +
                    "\t" + vehicle.m_path + "\t" + (vehicle.m_path == 0 ? 0 :
                        Singleton<PathManager>.instance.m_pathUnits.m_buffer[vehicle.m_path].m_pathFindFlags));
            }
            int unserved = 0;
            List<string> pending = new List<string> {
                "id\tmodel\tposition\tdeathTimer\tdead\tincoming\tresponding\taccessSegment\tproblems"
            };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    building.m_deathProblemTimer == 0) continue;
                int count, assigned, active;
                dead.TryGetValue((ushort)i, out count);
                incoming.TryGetValue((ushort)i, out assigned);
                responding.TryGetValue((ushort)i, out active);
                if ((building.m_problems.m_Problems1 & Notification.Problem1.Death) != 0 &&
                    count > 0 && active == 0) unserved++;
                pending.Add(i + "\t" + building.Info.name + "\t" + building.m_position +
                    "\t" + building.m_deathProblemTimer + "\t" + count + "\t" + assigned + "\t" + active +
                    "\t" + building.m_accessSegment + "\t" + building.m_problems);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-deathcare.tsv"), pending.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-hearses.tsv"), fleet.ToArray());
            AuditServiceCoverage(prefix);
            return unserved;
        }

        private static int AuditGarbageWarnings()
        {
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            PathUnit[] paths = Singleton<PathManager>.instance.m_pathUnits.m_buffer;
            Dictionary<ushort, int> responding = new Dictionary<ushort, int>();
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.m_targetBuilding == 0 ||
                    vehicle.Info == null || !(vehicle.Info.m_vehicleAI is GarbageTruckAI)) continue;
                bool ready = vehicle.m_path != 0 &&
                    (paths[vehicle.m_path].m_pathFindFlags & PathUnit.FLAG_READY) != 0;
                if (!ready && (vehicle.m_flags & Vehicle.Flags.Arriving) == 0) continue;
                int count;
                responding.TryGetValue(vehicle.m_targetBuilding, out count);
                responding[vehicle.m_targetBuilding] = count + 1;
            }
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            int unserved = 0;
            List<string> pending = new List<string> { "id\tmodel\tx\tz\tproblems" };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 ||
                    (building.m_problems.m_Problems1 & Notification.Problem1.Garbage) == 0) continue;
                int count;
                responding.TryGetValue((ushort)i, out count);
                if (count == 0)
                {
                    unserved++;
                    pending.Add(i + "\t" + (building.Info == null ? "(missing)" : building.Info.name) + "\t" +
                        building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture) +
                        "\t" + building.m_problems);
                }
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-unserved-garbage.tsv"), pending.ToArray());
            return unserved;
        }

        public static void RepairIntegration()
        {
            if (!CorrectedPlan) throw new InvalidOperationException("Integration checkpoints require a corrected city plan");
            Bootstrap.Log("Integration repair: auditing deathcare and service coverage");
            AuditDeathcare("integration-before");
            Bootstrap.Log("Integration repair: placing planned in-city police headquarters");
            EnsureSupplementalPoliceStations();
            Bootstrap.Log("Integration repair: adding regional waste recovery capacity");
            EnsureSupplementalWasteRecoveryFacilities();
            Bootstrap.Log("Integration repair: verifying mapped native services");
            VerifyMappedServices();
            EnsureWaterSources(Plan());
            NormalizeRoadOverlaps();
            RepairRailJunctions();
            RefreshStationConnections();
            ConnectPowerSupply(true);
            CreateTransit(Plan(), true);
            FinalizeImportedConstruction();
            Bootstrap.Log("Integration repair complete");
        }

        private static void EnsureSupplementalPoliceStations()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            HashSet<string> existing = new HashSet<string>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                if ((buildings.m_buildings.m_buffer[i].m_flags & global::Building.Flags.Created) == 0) continue;
                string name = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i });
                if (!string.IsNullOrEmpty(name)) existing.Add(name);
            }
            int added = 0;
            foreach (XmlNode source in Plan().SelectNodes("/city/buildings/b[@kind='police' and @supplemental='1']"))
            {
                string name = source.Attributes["name"].Value;
                if (!name.StartsWith("Mountain View ", StringComparison.Ordinal) || !existing.Add(name)) continue;
                Building(Exact("Police Headquarters"),
                    Position(Number(source, "x"), Number(source, "z")),
                    Number(source, "angle"), name);
                added++;
            }
            Bootstrap.Log("Added " + added + " planned in-city police headquarters");
        }

        private static void EnsureSupplementalWasteRecoveryFacilities()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            HashSet<string> existing = new HashSet<string>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                if ((buildings.m_buildings.m_buffer[i].m_flags & global::Building.Flags.Created) == 0) continue;
                string name = Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i });
                if (!string.IsNullOrEmpty(name)) existing.Add(name);
            }
            int added = 0;
            foreach (XmlNode source in Plan().SelectNodes("/city/buildings/b[@kind='garbage' and @supplemental='1']"))
            {
                string name = source.Attributes["name"].Value;
                if (!existing.Add(name)) continue;
                Building(Exact("Combustion Plant"), Position(Number(source, "x"), Number(source, "z")),
                    Number(source, "angle"), name);
                added++;
            }
            Bootstrap.Log("Added " + added + " supplemental regional waste recovery facilities");
        }

        public static void Verify()
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            if (simulation.m_metaData.m_CityName != "Mountain View, California")
                throw new InvalidOperationException("Verification loaded the wrong city");
            SettleTransitPaths();
            SettleConnectionPaths();
            int unservedDeathProblems = AuditDeathcare("verification");
            int residential = 0, abandoned = 0, powerProblems = 0, waterProblems = 0, roadProblems = 0, completed = 0;
            int outsideConnections = 0, flooded = 0, invalidLots = 0, zoningConflicts = 0;
            int garbageProblems = 0, deathProblems = 0, garbageTrucks = 0, hearses = 0, dryOutfalls = 0;
            int serviceProblems = 0, crimeProblems = 0, unservedPowerProblems = 0, powerNotices = 0;
            int garbageVehicles = 0, hearseVehicles = 0;
            List<string> problems = new List<string>();
            problems.Add("id\tmodel\tx\tz\tpower\twater\tflags\tproblems");
            List<string> facilities = new List<string>();
            facilities.Add("id\tmodel\tnode\tmainConnected\tnodeFlags\twaterSource\twaterBuffer\tsewageBuffer\toutfallWater\toutfallX\toutfallZ\tproblems");
            BuildingManager manager = Singleton<BuildingManager>.instance;
            List<string> allBuildings = new List<string> { "id\tname\tmodel\tai\tx\tz\tzone\tproblems\ty\tangle\tflags" };
            for (int i = 1; i < manager.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = manager.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0) continue;
                if (building.Info != null && (building.Info.m_buildingAI is PrivateBuildingAI ||
                    building.Info.m_buildingAI is PlayerBuildingAI))
                    allBuildings.Add(i + "\t" + Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i }) +
                        "\t" + building.Info.name + "\t" + building.Info.m_buildingAI.GetType().Name +
                        "\t" + building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture) +
                        "\t" + building.Info.m_class.GetZone() + "\t" + building.m_problems +
                        "\t" + building.m_position.y.ToString(Culture) + "\t" + building.m_angle.ToString(Culture) +
                        "\t" + building.m_flags);
                if (building.Info != null && building.Info.m_buildingAI is PrivateBuildingAI &&
                    !ZonePermitted(building.Info.m_class.GetZone(), building.m_position)) zoningConflicts++;
                LandfillSiteAI waste = building.Info == null ? null : building.Info.m_buildingAI as LandfillSiteAI;
                CemeteryAI deathcare = building.Info == null ? null : building.Info.m_buildingAI as CemeteryAI;
                if (waste != null) garbageTrucks += waste.m_garbageTruckCount;
                if (deathcare != null) hearses += deathcare.m_hearseCount;
                if (building.Info != null && building.Info.m_buildingAI is PrivateBuildingAI &&
                    !building.CheckZoning(building.Info.m_class.GetZone(), building.Info.m_class.GetSecondaryZone(), true))
                    invalidLots++;
                if (building.Info != null && building.Info.m_buildingAI is WaterFacilityAI)
                {
                    ushort node = building.m_netNode;
                    WaterFacilityAI facility = (WaterFacilityAI)building.Info.m_buildingAI;
                    Vector3 outlet = building.CalculatePosition(facility.m_waterLocationOffset);
                    Vector3 receiving = outlet;
                    receiving.y = 0;
                    bool outfallWater = facility.m_sewageOutlet == 0 || facility.m_useGroundWater ||
                        Singleton<TerrainManager>.instance.GetClosestWaterPos(ref receiving, facility.m_maxWaterDistance);
                    if (!outfallWater) dryOutfalls++;
                    facilities.Add(i + "\t" + building.Info.name + "\t" + node + "\t" +
                        (node != 0 && HasExternalPipeConnection(node)) + "\t" +
                        Singleton<NetManager>.instance.m_nodes.m_buffer[node].m_flags + "\t" +
                        building.m_waterSource + "\t" + building.m_waterBuffer + "\t" +
                        building.m_sewageBuffer + "\t" + outfallWater + "\t" +
                        outlet.x.ToString(Culture) + "\t" + outlet.z.ToString(Culture) + "\t" + building.m_problems);
                }
                if (building.Info != null && building.Info.m_buildingAI is ResidentialBuildingAI) residential++;
                if (building.Info != null && building.Info.m_buildingAI is OutsideConnectionAI) outsideConnections++;
                if ((building.m_flags & global::Building.Flags.Abandoned) != 0) abandoned++;
                if ((building.m_flags & global::Building.Flags.Flooded) != 0) flooded++;
                if ((building.m_flags & global::Building.Flags.Completed) != 0) completed++;
                if ((building.m_flags & global::Building.Flags.RoadAccessFailed) != 0) roadProblems++;
                if (building.m_electricityProblemTimer > 0) powerProblems++;
                if (building.m_waterProblemTimer > 0) waterProblems++;
                if (ConsumesElectricity(building.Info))
                {
                    bool supplied;
                    Singleton<ElectricityManager>.instance.CheckElectricity(building.m_position, out supplied);
                    if (!supplied) unservedPowerProblems++;
                    if ((building.m_problems.m_Problems1 & Notification.Problem1.Electricity) != 0) powerNotices++;
                }
                if ((building.m_problems.m_Problems1 & Notification.Problem1.Garbage) != 0) garbageProblems++;
                if ((building.m_problems.m_Problems1 & Notification.Problem1.Death) != 0) deathProblems++;
                if ((building.m_problems.m_Problems1 & Notification.Problem1.TooFewServices) != 0) serviceProblems++;
                if ((building.m_problems.m_Problems1 & Notification.Problem1.Crime) != 0) crimeProblems++;
                if (building.m_electricityProblemTimer > 0 || building.m_waterProblemTimer > 0 ||
                    (building.m_problems.m_Problems1 & (Notification.Problem1.Garbage | Notification.Problem1.Death)) != 0 ||
                    (building.m_flags & (global::Building.Flags.Abandoned | global::Building.Flags.RoadAccessFailed |
                        global::Building.Flags.Flooded)) != 0)
                    problems.Add(i + "\t" + (building.Info == null ? "(missing)" : building.Info.name) +
                        "\t" + building.m_position.x.ToString(Culture) + "\t" + building.m_position.z.ToString(Culture) +
                        "\t" + building.m_electricityProblemTimer + "\t" + building.m_waterProblemTimer +
                        "\t" + building.m_flags + "\t" + building.m_problems);
            }
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.Info == null) continue;
                if (vehicle.Info.m_vehicleAI is GarbageTruckAI) garbageVehicles++;
                if (vehicle.Info.m_vehicleAI is HearseAI) hearseVehicles++;
            }
            int citizens = Singleton<CitizenManager>.instance.m_citizenCount;
            District city = Singleton<DistrictManager>.instance.m_districts.m_buffer[0];
            WaterSimulation water = Singleton<TerrainManager>.instance.WaterSimulation;
            int wetCells = 0;
            WaterSimulation.Cell[] waterCells = water.BeginRead();
            try
            {
                for (int i = 0; i < waterCells.Length; i++)
                    if (waterCells[i].m_height > 0) wetCells++;
            }
            finally { water.EndRead(); }
            int coastalFailures = CheckCoastalTerrain("verification-coast.tsv");
            int unservedGarbageProblems = AuditGarbageWarnings();
            int openZoneGaps = ZoneOpenCells(false, "verification-zoning.tsv");
            // A reloaded city keeps simulating before it is checked, and the drift described at FinalizeZoning
            // moves a handful of cells; a thousandth of the open cells is allowed, and every one is listed.
            int zoneGapTolerance = openCellsAssigned / 1000;
            int disconnectedPoles = AuditPowerPoles("verification-power.tsv");
            int disabledNodes = AuditBuildingNodes("verification-nodes.tsv");
            int starvedUpgrades = CorrectedPlan ? CountStarvedUpgrades() : 0;
            int policeStations, policePopulated, policeNear, policeFar, policeBusiest, policeCitizens;
            AuditPoliceCoverage("verification-police.tsv", out policeStations, out policePopulated, out policeNear,
                out policeFar, out policeBusiest, out policeCitizens);
            string report = "City: " + simulation.m_metaData.m_CityName +
                "\nSimulation frame: " + simulation.m_currentFrameIndex +
                "\nBuildings: " + manager.m_buildingCount + "\nResidential buildings: " + residential +
                "\nCitizens: " + citizens + "\nNetwork segments: " + Singleton<NetManager>.instance.m_segmentCount +
                "\nCity population: " + city.m_populationData.m_finalCount +
                "\nNative simulation errors: " + Bootstrap.SimulationErrors +
                "\nVehicles: " + Singleton<VehicleManager>.instance.m_vehicleCount +
                "\nActive citizen instances: " + Singleton<CitizenManager>.instance.m_instanceCount +
                "\nOutside connections: " + outsideConnections +
                "\nUnlocked tiles: " + Singleton<GameAreaManager>.instance.m_areaCount +
                "\nCompleted buildings: " + completed + "\nRoad access warnings: " + roadProblems +
                "\nAbandoned buildings: " + abandoned + "\nElectricity warnings: " + powerProblems +
                "\nBuildings without electricity coverage: " + unservedPowerProblems +
                "\nBuildings with the no-electricity notification: " + powerNotices +
                "\nPower poles not connected to the grid: " + disconnectedPoles +
                "\nDisabled network nodes on active buildings: " + disabledNodes +
                "\nWater warnings: " + waterProblems +
                "\nGarbage warnings: " + garbageProblems + "\nDeathcare warnings: " + deathProblems +
                "\nUnserved garbage warnings: " + unservedGarbageProblems +
                "\nUnserved deathcare warnings: " + unservedDeathProblems +
                "\nInsufficient-service warnings: " + serviceProblems +
                "\nLevel 2-3 workplaces below their service floor: " + starvedUpgrades +
                "\nCrime warnings: " + crimeProblems +
                "\nPolice headquarters: " + policeStations +
                "\nPopulated buildings more than " + PoliceNearLimit + " m from a police headquarters: " + policeNear +
                " of " + policePopulated +
                "\nPopulated buildings more than " + PoliceFarLimit + " m from a police headquarters: " + policeFar +
                "\nCitizens nearest to the busiest police headquarters: " + policeBusiest + " of " + policeCitizens +
                "\nGarbage truck capacity/active: " + garbageTrucks + "/" + garbageVehicles +
                "\nHearse capacity/active: " + hearses + "/" + hearseVehicles +
                "\nElectricity capacity/demand: " + city.GetElectricityCapacity() + "/" + city.GetElectricityConsumption() +
                "\nWater capacity/demand: " + city.GetWaterCapacity() + "/" + city.GetWaterConsumption() +
                "\nSewage capacity/demand: " + city.GetSewageCapacity() + "/" + city.GetSewageAccumulation() +
                "\nWater pollution: " + city.GetWaterPollution() +
                "\nFlooded buildings: " + flooded +
                "\nInvalid native lots: " + invalidLots +
                "\nOfficial zoning conflicts: " + zoningConflicts +
                "\nOpen cells with the wrong official zone: " + openZoneGaps + " (allowed " + zoneGapTolerance + ")" +
                "\nWastewater outlets without nearby water: " + dryOutfalls +
                "\nCoastal terrain failures: " + coastalFailures +
                "\nSurface water cells: " + wetCells + "\n";
            File.WriteAllText(Path.Combine(Bootstrap.Root, "verification.txt"), report);
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-problems.tsv"), problems.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-facilities.tsv"), facilities.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, "verification-buildings.tsv"), allBuildings.ToArray());
            Bootstrap.Log(report);
            int connectionFailures = CorrectedPlan ? AuditConnections() + VerifyOutsideConnections() : 0;
            if (CorrectedPlan) VerifyMappedServices();
            if (CorrectedPlan && Plan().SelectSingleNode("/city/metro") != null &&
                AuditMetro("verification-metro.tsv", true) != 0)
                throw new InvalidOperationException("The metro audit failed; see verification-metro.tsv");
            int expectedHomes = Plan().SelectNodes("/city/buildings/b[@kind='residential' or @kind='residential_high']").Count;
            int expectedBuildings = Plan().SelectNodes("/city/buildings/b").Count;
            if (residential < expectedHomes * 9 / 10 || citizens < residential * 2 ||
                Singleton<NetManager>.instance.m_segmentCount < Plan().SelectNodes("/city/roads/r[not(@station)]").Count ||
                Singleton<GameAreaManager>.instance.m_areaCount != 25 || city.m_populationData.m_finalCount < 25000 ||
                Bootstrap.SimulationErrors != 0 || flooded != 0 || coastalFailures != 0 ||
                invalidLots > residential / 1000)
                throw new InvalidOperationException("The saved city is missing expected content");
            int warningLimit = completed / 100;
            if (completed < expectedBuildings * 9 / 10 || outsideConnections == 0 || city.GetElectricityConsumption() <= 0 ||
                city.GetWaterConsumption() <= 0 || city.GetSewageAccumulation() <= 0 ||
                city.GetElectricityCapacity() < city.GetElectricityConsumption() ||
                city.GetWaterCapacity() < city.GetWaterConsumption() ||
                city.GetSewageCapacity() < city.GetSewageAccumulation() ||
                city.GetWaterPollution() != 0 || abandoned > warningLimit ||
                powerProblems > warningLimit || waterProblems > warningLimit || roadProblems > warningLimit ||
                unservedPowerProblems != 0)
                throw new InvalidOperationException("City service health has not passed verification; see verification.txt");
            if (CorrectedPlan)
            {
                if (waterProblems != 0 || roadProblems != 0 || unservedGarbageProblems != 0 ||
                    unservedDeathProblems != 0 || serviceProblems != 0 || starvedUpgrades != 0 ||
                    zoningConflicts != 0 || dryOutfalls != 0 ||
                    openZoneGaps > zoneGapTolerance || powerNotices != 0 || disconnectedPoles != 0 ||
                    disabledNodes != 0 ||
                    garbageTrucks < 200 || hearses < 80 ||
                    garbageVehicles == 0 || connectionFailures != 0)
                    throw new InvalidOperationException("Corrected-city service, zoning or transit checks failed; see verification reports");
                // Crime is cleared only by patrol cars, so the stations must exist, reach every home and share the
                // citizens; a few warnings are normal in a living city, a tenth of a percent of buildings is not.
                if (policeStations < Plan().SelectNodes("/city/buildings/b[@kind='police']").Count ||
                    policeFar != 0 || policeNear > policePopulated / 100 ||
                    (policeCitizens >= PoliceLoadMinimumCitizens &&
                        policeBusiest * 100L > policeCitizens * (long)PoliceLoadPercent) ||
                    crimeProblems > completed / 500)
                    throw new InvalidOperationException("Police coverage or crime checks failed; see verification.txt");
            }
        }
    }
}
