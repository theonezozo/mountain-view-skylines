using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ColossalFramework;

namespace MountainView
{
    internal static partial class CityBuilder
    {
        private static void AuditServiceCoverage(string prefix)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            ImmaterialResourceManager resources = Singleton<ImmaterialResourceManager>.instance;
            ImmaterialResourceManager.Resource[] kinds = {
                ImmaterialResourceManager.Resource.HealthCare,
                ImmaterialResourceManager.Resource.FireDepartment,
                ImmaterialResourceManager.Resource.PoliceDepartment,
                ImmaterialResourceManager.Resource.DeathCare,
                ImmaterialResourceManager.Resource.PublicTransport,
                ImmaterialResourceManager.Resource.Entertainment,
                ImmaterialResourceManager.Resource.EducationElementary,
                ImmaterialResourceManager.Resource.EducationHighSchool,
                ImmaterialResourceManager.Resource.EducationUniversity,
                ImmaterialResourceManager.Resource.NoisePollution,
                ImmaterialResourceManager.Resource.Abandonment
            };
            List<string> coverage = new List<string> {
                "id\tmodel\tx\tz\tlevel\tcrime\tgarbage\tserviceTimer\tserviceValue\tproblems\t" +
                string.Join("\t", kinds.Select(kind => kind.ToString()).ToArray())
            };
            List<string> facilities = new List<string> {
                "id\tname\tmodel\tposition\tproductionRate\tflags\tproblems\tstatistics"
            };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                BuildingInfo info = building.Info;
                if ((building.m_flags & global::Building.Flags.Created) == 0 || info == null) continue;
                if (info.m_buildingAI is PrivateBuildingAI)
                {
                    ushort[] local;
                    int offset;
                    resources.CheckLocalResources(building.m_position, out local, out offset);
                    MethodInfo serviceValue = info.m_buildingAI.GetType().GetMethod("CalculateServiceValue",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    string value = serviceValue == null ? "" :
                        serviceValue.Invoke(info.m_buildingAI, new object[] { (ushort)i, building }).ToString();
                    coverage.Add(i + "\t" + info.name + "\t" + building.m_position.x.ToString(Culture) +
                        "\t" + building.m_position.z.ToString(Culture) + "\t" + building.m_level +
                        "\t" + building.m_crimeBuffer + "\t" + building.m_garbageBuffer +
                        "\t" + building.m_serviceProblemTimer + "\t" + value + "\t" + building.m_problems +
                        "\t" + string.Join("\t", kinds.Select(kind => local[offset + (int)kind].ToString()).ToArray()));
                }
                if (info.m_buildingAI is PoliceStationAI || info.m_buildingAI is FireStationAI ||
                    info.m_buildingAI is CemeteryAI || info.m_buildingAI is LandfillSiteAI)
                    facilities.Add(i + "\t" + Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i }) +
                        "\t" + info.name + "\t" + building.m_position + "\t" + building.m_productionRate +
                        "\t" + building.m_flags + "\t" + building.m_problems + "\t" +
                        info.m_buildingAI.GetLocalizedStats((ushort)i, ref buildings.m_buildings.m_buffer[i])
                            .Replace("\r", "").Replace("\n", "\\n").Replace("\t", " "));
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-service-coverage.tsv"), coverage.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-service-facilities.tsv"), facilities.ToArray());

            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            PathManager paths = Singleton<PathManager>.instance;
            List<string> fleet = new List<string> {
                "id\tai\tsource\ttarget\tcargo\tposition\tspeed\tblocked\tflags\tpathFlags\tremainingLength\tsegment\tlane"
            };
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.Info == null) continue;
                VehicleAI ai = vehicle.Info.m_vehicleAI;
                if (!(ai is HearseAI) && !(ai is GarbageTruckAI) && !(ai is PoliceCarAI) && !(ai is FireTruckAI)) continue;
                PathUnit path = paths.m_pathUnits.m_buffer[vehicle.m_path];
                PathUnit.Position position = default(PathUnit.Position);
                if (vehicle.m_path != 0 && vehicle.m_pathPositionIndex != 255)
                    path.GetPosition(vehicle.m_pathPositionIndex >> 1, out position);
                fleet.Add(i + "\t" + ai.GetType().Name + "\t" + vehicle.m_sourceBuilding + "\t" +
                    vehicle.m_targetBuilding + "\t" + vehicle.m_transferSize + "\t" +
                    vehicle.GetLastFramePosition() + "\t" + vehicle.GetLastFrameVelocity().magnitude.ToString(Culture) +
                    "\t" + vehicle.m_blockCounter + "\t" + vehicle.m_flags + "\t" + path.m_pathFindFlags +
                    "\t" + path.m_length.ToString(Culture) + "\t" + position.m_segment + "\t" + position.m_lane);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-service-vehicles.tsv"), fleet.ToArray());

            NetManager net = Singleton<NetManager>.instance;
            List<string> roads = new List<string> {
                "id\tname\tmodel\tstart\tend\tlength\ttraffic\tstartFlags\tendFlags"
            };
            for (int i = 1; i < net.m_segments.m_buffer.Length; i++)
            {
                NetSegment segment = net.m_segments.m_buffer[i];
                if ((segment.m_flags & NetSegment.Flags.Created) == 0 || segment.Info == null ||
                    segment.Info.m_class.m_service != ItemClass.Service.Road) continue;
                roads.Add(i + "\t" + RoadName((ushort)i) + "\t" + segment.Info.name + "\t" +
                    net.m_nodes.m_buffer[segment.m_startNode].m_position + "\t" +
                    net.m_nodes.m_buffer[segment.m_endNode].m_position + "\t" + segment.m_averageLength.ToString(Culture) +
                    "\t" + segment.m_trafficDensity + "\t" + net.m_nodes.m_buffer[segment.m_startNode].m_flags +
                    "\t" + net.m_nodes.m_buffer[segment.m_endNode].m_flags);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-road-traffic.tsv"), roads.ToArray());
        }
    }
}
