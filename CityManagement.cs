using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using ai.behaviours;
using Newtonsoft.Json.Linq;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private const string CityActionInstructions =
            "Use inspect_city(city) with a listed city ID to see cityDetail on the next turn. " +
            "start_city_project(city,project) requests one affordable project ID from that city's cityDetail.projects. " +
            "Use set_capital(city) to move the kingdom's capital to another listed city.";
        private readonly CityProjects godCityProjects = new CityProjects();

        private static bool IsCityAction(string action) => action == "inspect_city" || action == "set_capital" || action == "start_city_project";

        private static string ManageCity(MapBox world, Kingdom owner, HashSet<long> cities, CityProjects projects,
            JObject command, string action, ref long inspected)
        {
            var city = CommandCity(world, command, "city", cities, owner);
            if (city == null) return "City ownership changed before the order arrived.";
            if (action == "inspect_city")
            {
                inspected = city.id;
                return "Inspecting " + city.data.name + " (#" + city.id + ").";
            }
            if (action == "start_city_project") return projects.Start(city, TextField(command, "project"));
            if (owner.capital == city) return city.data.name + " is already the capital.";
            string previous = owner.capital?.data.name;
            owner.setCapital(city);
            return owner.data.name + " moved its capital " + (previous == null ? "" : "from " + previous + " ") + "to " + city.data.name + ".";
        }

        private static string BuildingId(Building b) => (b?.getData() as BuildingData)?.asset_id;

        private static string BuildingLabel(BuildingAsset asset)
        {
            if (LocalizedTextManager.stringExists(asset.id)) return LocalizedTextManager.getText(asset.id);
            string type = asset.type;
            string name = !string.IsNullOrEmpty(type) && type.StartsWith("type_", StringComparison.Ordinal)
                ? type.Substring(5) : asset.id;
            return name.Replace('_', ' ') + (asset.upgrade_level > 0 ? " (level " + asset.upgrade_level + ")" : "");
        }

        private sealed class CityProjects
        {
            // Newly placed foundations can precede the city's next building census.
            private static readonly FieldInfo Foundation = typeof(City).GetField("under_construction_building", Instance);
            private long cityId = -1;
            private readonly HashSet<string> offered = new HashSet<string>(StringComparer.Ordinal);

            internal void Clear() { cityId = -1; offered.Clear(); }

            internal static Building ActiveBuilding(City city)
            {
                var pending = Foundation?.GetValue(city) as Building;
                if (pending != null && pending.isAlive() && pending.isUnderConstruction()) return pending;
                return city.buildings.FirstOrDefault(b => b != null && b.isAlive() && b.isUnderConstruction() && b.current_tile?.zone_city == city);
            }

            private static string Delay(City city)
            {
                if (!DebugConfig.isOn(DebugOption.SystemBuildTick)) return "City construction is disabled.";
                if (city.isGettingCaptured() || city.isInDanger()) return "The city is under attack.";
                if (city.isCityUnderDangerFire() && city.hasLeader() && !city.leader.isImmuneToFire()) return "The city is fighting a fire.";
                return null;
            }

            private sealed class Project
            {
                internal string Id;
                internal BuildingAsset Result;
                internal BuildingAsset UpgradeFrom;
                internal bool Affordable;
            }

            private static IEnumerable<Building> UpgradeCandidates(City city, BuildingAsset asset) =>
                city.buildings.Where(b => b != null && b.isUsable() && !b.isUnderConstruction() &&
                    b.current_tile?.zone_city == city && (!asset.city_building || b.isCiv()) && BuildingId(b) == asset.id);

            private static IEnumerable<Project> Available(City city)
            {
                var species = city.getActorAsset();
                var template = species == null ? null : AssetManager.city_build_orders.get(species.build_order_template_id);
                if (template == null) yield break;
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var order in template.list)
                {
                    var asset = order.getBuildingAsset(city);
                    if (asset == null || !CityBehBuild.canUseBuildAsset(order, city)) continue;
                    var result = asset;
                    BuildingAsset upgradeFrom = null;
                    if (order.upgrade)
                    {
                        if (!asset.can_be_upgraded || string.IsNullOrEmpty(asset.upgrade_to)) continue;
                        result = AssetManager.buildings.get(asset.upgrade_to);
                        if (result == null) continue;
                        if (!UpgradeCandidates(city, asset).Any()) continue;
                        upgradeFrom = asset;
                    }
                    string id = order.upgrade ? "upgrade:" + asset.id + ":" + result.id : "build:" + asset.id;
                    if (!ids.Add(id) || result.cost == null) continue;
                    var cost = result.cost;
                    bool affordable = DebugConfig.isOn(DebugOption.CityInfiniteResources) ||
                        city.amount_wood >= cost.wood && city.amount_stone >= cost.stone &&
                        city.getResourcesAmount("common_metals") >= cost.common_metals && city.getResourcesAmount("gold") >= cost.gold;
                    yield return new Project { Id = id, Result = result, UpgradeFrom = upgradeFrom, Affordable = affordable };
                }
            }

            internal object Observe(MapBox world, Kingdom owner, long id, HashSet<long> cities)
            {
                Clear();
                if (!cities.Contains(id)) return null;
                var city = world.cities.get(id);
                if (!OwnedCity(city, owner)) return null;
                cityId = city.id;
                var active = ActiveBuilding(city);
                string delay = Delay(city);
                var options = active == null && delay == null ? Available(city).ToArray() : Array.Empty<Project>();
                offered.UnionWith(options.Where(p => p.Affordable).Select(p => p.Id));
                return new { id = city.id, name = city.data.name, leader = city.leader?.getName(),
                    lastKnownLoyalty = city.getCachedLoyalty(), activeConstruction = BuildingId(active), constructionDelay = delay,
                    buildingCounts = city.buildings.Where(b => b != null && b.isAlive() && b.current_tile?.zone_city == city)
                        .GroupBy(BuildingId).ToDictionary(g => g.Key, g => g.Count()),
                    projects = options.Select(p => new { id = p.Id, building = p.Result.id, name = BuildingLabel(p.Result), cost = p.Result.cost, affordable = p.Affordable }) };
            }

            internal string Start(City city, string id)
            {
                if (city.id != cityId || !offered.Contains(id)) throw new FormatException();
                string delay = Delay(city);
                if (delay != null) return city.data.name + ": " + delay;
                if (ActiveBuilding(city) != null) return city.data.name + " already has construction in progress.";
                var project = Available(city).FirstOrDefault(p => p.Id == id);
                if (project == null) return "That project is no longer available in " + city.data.name + ".";
                string name = BuildingLabel(project.Result);
                if (!project.Affordable) return city.data.name + " needs more materials for its " + name + " project.";
                if (project.UpgradeFrom != null)
                {
                    foreach (var building in UpgradeCandidates(city, project.UpgradeFrom))
                        if (CityBehBuild.upgradeBuilding(building, city)) return city.data.name + " completed its " + name + " upgrade.";
                    return "WorldBox declined the " + name + " upgrade in " + city.data.name + ".";
                }
                return CityBehBuild.tryToBuild(city, project.Result) != null ? city.data.name + " started building " + name + "." :
                    city.data.name + " could not find a suitable site for " + name + ".";
            }
        }
    }
}
