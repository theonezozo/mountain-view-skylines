using System;
using System.Collections.Generic;
using System.IO;
using ColossalFramework;
using UnityEngine;

namespace MountainView
{
    // Read-only police coverage and crime measurements, used by Verify and by the "crime" soak, plus optional
    // what-if changes read from crime-experiment.tsv. The soak never saves, so an experiment cannot alter a
    // delivered city.
    internal static partial class CityBuilder
    {
        // Crime buffer per citizen at which the game posts a police call (25) and shows the notice (60, major 90).
        private static readonly int[] CrimeBands = { 5, 15, 25, 40, 60, 90 };

        // A populated building should have a police headquarters within PoliceNearLimit metres (a small share
        // may exceed it) and none may be beyond PoliceFarLimit; no headquarters should be the nearest one for more
        // than PoliceLoadPercent of the citizens, because its cars would then be too busy to answer every call.
        private const float PoliceNearLimit = 1000f;
        private const float PoliceFarLimit = 1500f;
        private const int PoliceLoadPercent = 12;
        private const int PoliceLoadMinimumCitizens = 10000;

        // Assigns every populated building to its nearest Police Headquarters. The game clears crime only when a
        // patrol car reaches a building, so homes far from every station, or stations that are nearest to too
        // many homes, are what keep crime notices showing.
        public static void AuditPoliceCoverage(string reportName, out int stations, out int populated,
            out int beyondNear, out int beyondFar, out int busiest, out int citizens)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            List<ushort> found = new List<ushort>();
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) != 0 && building.Info != null &&
                    building.Info.m_buildingAI is PoliceStationAI &&
                    building.Info.m_class.m_level < ItemClass.Level.Level4)
                    found.Add((ushort)i);
            }
            int[] load = new int[found.Count];
            stations = found.Count;
            populated = beyondNear = beyondFar = busiest = citizens = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PrivateBuildingAI) || building.m_citizenCount == 0) continue;
                int nearest = -1;
                float best = float.MaxValue;
                for (int s = 0; s < found.Count; s++)
                {
                    Vector3 offset = buildings.m_buildings.m_buffer[found[s]].m_position - building.m_position;
                    float distance = offset.x * offset.x + offset.z * offset.z;
                    if (distance < best) { best = distance; nearest = s; }
                }
                populated++;
                citizens += building.m_citizenCount;
                if (nearest < 0 || best > PoliceNearLimit * PoliceNearLimit) beyondNear++;
                if (nearest < 0 || best > PoliceFarLimit * PoliceFarLimit) beyondFar++;
                if (nearest >= 0) load[nearest] += building.m_citizenCount;
            }
            List<string> rows = new List<string> { "id\tname\tx\tz\tcitizensNearest" };
            for (int s = 0; s < found.Count; s++)
            {
                if (load[s] > busiest) busiest = load[s];
                global::Building station = buildings.m_buildings.m_buffer[found[s]];
                rows.Add(found[s] + "\t" + Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = found[s] }) +
                    "\t" + station.m_position.x.ToString(Culture) + "\t" + station.m_position.z.ToString(Culture) +
                    "\t" + load[s]);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, reportName), rows.ToArray());
        }

        public static string CrimeTimelineHeader()
        {
            return "frame\tsoak\thour\tbuildings\tcitizens\tbufferPerCitizen" +
                "\tr0to5\tr5to15\tr15to25\tr25to40\tr40to60\tr60to90\tr90plus\tcrimeNotices\tmajorNotices" +
                "\tdistrictCrime\tunemployment\tworkers\tworkplaces\thappiness" +
                "\tpoliceCars\tgoingBack\twaiting\tenRoute\tarresting\tidle\tcriminals\tjailCapacity\textraCriminals";
        }

        public static string SampleCrime(uint soakFrames)
        {
            SimulationManager simulation = Singleton<SimulationManager>.instance;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            int[] bands = new int[CrimeBands.Length + 1];
            int counted = 0, notices = 0, major = 0;
            long citizens = 0, buffer = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PrivateBuildingAI)) continue;
                Notification.Problem1 problems = building.m_problems.m_Problems1;
                if ((problems & Notification.Problem1.Crime) != 0)
                {
                    notices++;
                    if ((problems & Notification.Problem1.MajorProblem) != 0) major++;
                }
                int people = building.m_citizenCount;
                if (people == 0) continue;
                counted++;
                citizens += people;
                buffer += building.m_crimeBuffer;
                int band = 0;
                while (band < CrimeBands.Length && building.m_crimeBuffer >= people * CrimeBands[band]) band++;
                bands[band]++;
            }

            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            int cars = 0, goingBack = 0, waiting = 0, enRoute = 0, arresting = 0, idle = 0;
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.Info == null ||
                    !(vehicle.Info.m_vehicleAI is PoliceCarAI)) continue;
                cars++;
                if ((vehicle.m_flags & Vehicle.Flags.GoingBack) != 0) goingBack++;
                else if ((vehicle.m_flags & Vehicle.Flags.WaitingTarget) != 0) waiting++;
                else if (vehicle.m_targetBuilding != 0) enRoute++;
                else idle++;
                if ((vehicle.m_flags & Vehicle.Flags.Emergency2) != 0) arresting++;
            }

            District city = Singleton<DistrictManager>.instance.m_districts.m_buffer[0];
            List<string> row = new List<string> {
                simulation.m_currentFrameIndex.ToString(), soakFrames.ToString(),
                simulation.m_metaData.m_currentDayHour.ToString("0.0", Culture),
                counted.ToString(), citizens.ToString(),
                (citizens == 0 ? 0f : (float)buffer / citizens).ToString("0.00", Culture)
            };
            foreach (int count in bands) row.Add(count.ToString());
            row.Add(notices.ToString());
            row.Add(major.ToString());
            row.Add(city.m_finalCrimeRate.ToString());
            row.Add(city.GetUnemployment().ToString());
            row.Add(city.GetWorkerCount().ToString());
            row.Add(city.GetWorkplaceCount().ToString());
            row.Add(city.m_finalHappiness.ToString());
            row.Add(cars.ToString());
            row.Add(goingBack.ToString());
            row.Add(waiting.ToString());
            row.Add(enRoute.ToString());
            row.Add(arresting.ToString());
            row.Add(idle.ToString());
            row.Add(city.GetCriminalAmount().ToString());
            row.Add(city.GetCriminalCapacity().ToString());
            row.Add(city.GetExtraCriminals().ToString());
            return string.Join("\t", row.ToArray());
        }

        // Per-building and per-station detail: where the crime is, how far the nearest station is and whether
        // a police car is already on its way, so unserved areas can be told apart from overloaded ones.
        public static void WriteCrimeAudit(string prefix)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            VehicleManager vehicles = Singleton<VehicleManager>.instance;
            Dictionary<ushort, int[]> own = new Dictionary<ushort, int[]>();
            Dictionary<ushort, int> guests = new Dictionary<ushort, int>();
            for (int i = 1; i < vehicles.m_vehicles.m_buffer.Length; i++)
            {
                Vehicle vehicle = vehicles.m_vehicles.m_buffer[i];
                if ((vehicle.m_flags & Vehicle.Flags.Created) == 0 || vehicle.Info == null ||
                    !(vehicle.Info.m_vehicleAI is PoliceCarAI)) continue;
                int[] fleet;
                if (!own.TryGetValue(vehicle.m_sourceBuilding, out fleet)) own[vehicle.m_sourceBuilding] = fleet = new int[4];
                fleet[0]++;
                bool back = (vehicle.m_flags & Vehicle.Flags.GoingBack) != 0;
                if (back) fleet[1]++;
                else if ((vehicle.m_flags & Vehicle.Flags.WaitingTarget) != 0) fleet[2]++;
                else if (vehicle.m_targetBuilding != 0) fleet[3]++;
                if (!back && vehicle.m_targetBuilding != 0)
                {
                    int count;
                    guests.TryGetValue(vehicle.m_targetBuilding, out count);
                    guests[vehicle.m_targetBuilding] = count + 1;
                }
            }

            List<ushort> stations = new List<ushort>();
            List<string> stationRows = new List<string> {
                "id\tname\tmodel\tx\tz\tproductionRate\tflags\tproblems\tcars\tgoingBack\twaiting\tenRoute\tstatistics"
            };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PoliceStationAI) ||
                    building.Info.m_class.m_level >= ItemClass.Level.Level4) continue;
                stations.Add((ushort)i);
                int[] fleet;
                if (!own.TryGetValue((ushort)i, out fleet)) fleet = new int[4];
                stationRows.Add(i + "\t" + Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i }) +
                    "\t" + building.Info.name + "\t" + building.m_position.x.ToString(Culture) +
                    "\t" + building.m_position.z.ToString(Culture) + "\t" + building.m_productionRate +
                    "\t" + building.m_flags + "\t" + building.m_problems + "\t" + fleet[0] + "\t" + fleet[1] +
                    "\t" + fleet[2] + "\t" + fleet[3] + "\t" +
                    building.Info.m_buildingAI.GetLocalizedStats((ushort)i, ref buildings.m_buildings.m_buffer[i])
                        .Replace("\r", "").Replace("\n", "\\n").Replace("\t", " "));
            }

            List<string> rows = new List<string> {
                "id\tmodel\tx\tz\tlevel\tcitizens\tcrime\tperCitizen\tnotice\thappiness\tunemployed\tstation\tdistance\tpoliceGuests"
            };
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                if ((building.m_flags & global::Building.Flags.Created) == 0 || building.Info == null ||
                    !(building.Info.m_buildingAI is PrivateBuildingAI) || building.m_citizenCount == 0) continue;
                ushort nearest = 0;
                float best = float.MaxValue;
                foreach (ushort station in stations)
                {
                    Vector3 offset = buildings.m_buildings.m_buffer[station].m_position - building.m_position;
                    float distance = offset.x * offset.x + offset.z * offset.z;
                    if (distance < best) { best = distance; nearest = station; }
                }
                int visiting;
                guests.TryGetValue((ushort)i, out visiting);
                rows.Add(i + "\t" + building.Info.name + "\t" + building.m_position.x.ToString(Culture) +
                    "\t" + building.m_position.z.ToString(Culture) + "\t" + building.m_level +
                    "\t" + building.m_citizenCount + "\t" + building.m_crimeBuffer +
                    "\t" + ((float)building.m_crimeBuffer / building.m_citizenCount).ToString("0.0", Culture) +
                    "\t" + ((building.m_problems.m_Problems1 & Notification.Problem1.Crime) != 0 ? 1 : 0) +
                    "\t" + building.m_happiness + "\t" + building.m_allUnemployed + "\t" + nearest +
                    "\t" + (nearest == 0 ? "" : Math.Sqrt(best).ToString("0", Culture)) + "\t" + visiting);
            }
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-stations.tsv"), stationRows.ToArray());
            File.WriteAllLines(Path.Combine(Bootstrap.Root, prefix + "-buildings.tsv"), rows.ToArray());
        }

        // crime-experiment.tsv (optional, tab separated; '#' starts a comment):
        //   station <prefab> <x> <z> <angle> <name>   place a native building
        //   remove <name>                              release the named building
        //   budget <service> <percent>                 set the day and night budget of a service
        public static void ApplyCrimeExperiment()
        {
            string path = Path.Combine(Bootstrap.Root, "crime-experiment.tsv");
            if (!File.Exists(path))
            {
                Bootstrap.Log("Crime soak: no experiment file; measuring the saved city as delivered");
                return;
            }
            EconomyManager economy = Singleton<EconomyManager>.instance;
            int added = 0, removed = 0, budgets = 0;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                string[] field = line.Split('\t');
                if (field[0] == "station" && field.Length == 6)
                {
                    Building(Exact(field[1]), Position(float.Parse(field[2], Culture), float.Parse(field[3], Culture)),
                        float.Parse(field[4], Culture), field[5]);
                    added++;
                }
                else if (field[0] == "remove" && field.Length == 2)
                {
                    ushort id = FindBuildingByName(field[1]);
                    if (id == 0) throw new InvalidDataException("No building is named " + field[1]);
                    Singleton<BuildingManager>.instance.ReleaseBuilding(id);
                    removed++;
                }
                else if (field[0] == "budget" && field.Length == 3)
                {
                    ItemClass.Service service = (ItemClass.Service)Enum.Parse(typeof(ItemClass.Service), field[1]);
                    int percent = int.Parse(field[2], Culture);
                    economy.SetBudget(service, ItemClass.SubService.None, percent, false);
                    economy.SetBudget(service, ItemClass.SubService.None, percent, true);
                    budgets++;
                }
                else throw new InvalidDataException("Unrecognised experiment line: " + line);
            }
            Bootstrap.Log("Crime soak experiment: added " + added + ", removed " + removed + ", budgets " + budgets);
        }

        private static ushort FindBuildingByName(string name)
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                if ((buildings.m_buildings.m_buffer[i].m_flags & global::Building.Flags.Created) == 0) continue;
                if (Singleton<InstanceManager>.instance.GetName(new InstanceID { Building = (ushort)i }) == name)
                    return (ushort)i;
            }
            return 0;
        }
    }
}
