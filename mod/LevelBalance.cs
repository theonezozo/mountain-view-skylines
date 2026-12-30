using System;
using System.Collections.Generic;
using System.Reflection;
using ColossalFramework;
using ColossalFramework.Math;

namespace MountainView
{
    // Industrial and office buildings upgrade only while the services around them score high enough, and the game
    // never downgrades them. A level-2 workplace that upgraded while the new city was still maturing can be left
    // below the score that raises the "not enough city services" warning once noise and abandonment settle, so the
    // importer returns those buildings to their level-1 model after the long settle, and verification checks the
    // score itself instead of waiting for the warning timer to expire.
    internal static partial class CityBuilder
    {
        // How far above the warning floor a level-2 or level-3 workplace must stay. A settled city's service scores
        // drifted by two or three points during a long reload, so eight leaves room beyond that drift.
        private const int ServiceMargin = 8;

        // The service score below which the game raises the warning for this building, or -1 when it raises none:
        // level-1 buildings, every other kind of building, and buildings the game is not evaluating.
        private static int ServiceFloor(BuildingInfo info, global::Building building)
        {
            global::Building.Flags state = building.m_flags;
            if ((state & global::Building.Flags.Completed) == 0 ||
                (state & (global::Building.Flags.Upgrading | global::Building.Flags.Collapsed |
                    global::Building.Flags.Abandoned | global::Building.Flags.Demolishing)) != 0) return -1;
            Type kind = info.m_buildingAI.GetType();
            if (kind == typeof(IndustrialBuildingAI)) return building.m_level == 1 ? 20 : building.m_level == 2 ? 40 : -1;
            if (kind == typeof(OfficeBuildingAI)) return building.m_level == 1 ? 30 : building.m_level == 2 ? 60 : -1;
            return -1;
        }

        // The game keeps its score for a workplace in a private method of each building AI.
        private static int ServiceScore(BuildingInfo info, ushort id, global::Building building)
        {
            MethodInfo score = info.m_buildingAI.GetType().GetMethod("CalculateServiceValue",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (score == null)
                throw new InvalidOperationException("The game does not expose its service score for " + info.name);
            return (int)score.Invoke(info.m_buildingAI, new object[] { id, building });
        }

        private static BuildingInfo BasicModel(BuildingInfo info, ushort id, global::Building building)
        {
            DistrictManager districts = Singleton<DistrictManager>.instance;
            Randomizer picker = new Randomizer(id);
            BuildingInfo basic = Singleton<BuildingManager>.instance.GetRandomBuildingInfo(ref picker,
                info.m_class.m_service, info.m_class.m_subService, ItemClass.Level.Level1, building.Width,
                building.Length, info.m_zoningMode,
                districts.m_districts.m_buffer[districts.GetDistrict(building.m_position)].m_Style);
            if (basic != null) return basic;
            foreach (List<BuildingInfo> candidates in models.Values)
                foreach (BuildingInfo candidate in candidates)
                    if (candidate.m_class.m_service == info.m_class.m_service &&
                        candidate.m_class.m_subService == info.m_class.m_subService &&
                        candidate.m_class.m_level == ItemClass.Level.Level1 &&
                        candidate.m_zoningMode == info.m_zoningMode &&
                        candidate.m_cellWidth == building.Width && candidate.m_cellLength == building.Length)
                        return candidate;
            return null;
        }

        // Returns a level-2 or level-3 workplace to a level-1 building of its footprint when its service score sits
        // within ServiceMargin of the warning floor. Level-1 workplaces never raise the warning, and a score this low
        // is below the band the game needs to upgrade one, so the building does not climb straight back.
        public static int DemoteStarvedUpgrades()
        {
            if (!CorrectedPlan) return 0;
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            if (models.Count == 0) CacheBuildings();
            int demoted = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                BuildingInfo info = building.Info;
                if ((building.m_flags & global::Building.Flags.Created) == 0 || info == null) continue;
                int floor = ServiceFloor(info, building);
                if (floor < 0) continue;
                int score = ServiceScore(info, (ushort)i, building);
                if (score >= floor + ServiceMargin) continue;
                BuildingInfo basic = BasicModel(info, (ushort)i, building);
                if (basic == null || basic == info)
                {
                    Bootstrap.Log("No level-1 model fits starved workplace " + i + " " + info.name);
                    continue;
                }
                buildings.UpdateBuildingInfo((ushort)i, basic);
                // BuildingUpgraded keeps the higher of the old level and the model's level.
                buildings.m_buildings.m_buffer[i].m_level = 0;
                basic.m_buildingAI.BuildingUpgraded((ushort)i, ref buildings.m_buildings.m_buffer[i]);
                buildings.m_buildings.m_buffer[i].m_serviceProblemTimer = 0;
                buildings.m_buildings.m_buffer[i].m_problems = Notification.RemoveProblems(
                    buildings.m_buildings.m_buffer[i].m_problems, Notification.Problem1.TooFewServices);
                Bootstrap.Log("Returned workplace " + i + " from " + info.name + " to " + basic.name +
                    " (service score " + score + ", floor " + floor + ")");
                demoted++;
            }
            Bootstrap.Log("Workplaces returned to level 1 for lack of services: " + demoted);
            return demoted;
        }

        // Counts level-2 and level-3 workplaces whose score is already below the warning floor. The game shows the
        // warning only after the score has stayed low for several checks, so a count here is a warning that is
        // about to appear.
        private static int CountStarvedUpgrades()
        {
            BuildingManager buildings = Singleton<BuildingManager>.instance;
            int starved = 0;
            for (int i = 1; i < buildings.m_buildings.m_buffer.Length; i++)
            {
                global::Building building = buildings.m_buildings.m_buffer[i];
                BuildingInfo info = building.Info;
                if ((building.m_flags & global::Building.Flags.Created) == 0 || info == null) continue;
                int floor = ServiceFloor(info, building);
                if (floor < 0) continue;
                int score = ServiceScore(info, (ushort)i, building);
                if (score >= floor) continue;
                starved++;
                Bootstrap.Log("Workplace " + i + " " + info.name + " (level " + (building.m_level + 1) +
                    ") scores " + score + ", below its service floor of " + floor);
            }
            return starved;
        }
    }
}
