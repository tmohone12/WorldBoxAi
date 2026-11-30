using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private const int CityPageSize = 12;
        // Kingdom.cities is rebuilt on a later native tick after a conquest.
        private static readonly System.Reflection.FieldInfo CityOwner = typeof(City).GetField("kingdom", Instance);
        private static bool OwnedCity(City city, Kingdom owner) => owner != null && city != null && city.isAlive() &&
            ReferenceEquals(CityOwner?.GetValue(city), owner);
        private static readonly ResType[] ResourceTypes = (ResType[])Enum.GetValues(typeof(ResType));
        private readonly HashSet<long> offeredSupplyCities = new HashSet<long>();
        private int offeredCityPages;

        private static object CityReport(City city)
        {
            var stock = new Dictionary<string, int>();
            using (var slots = city.getTotalResourceSlots(ResourceTypes))
                foreach (var slot in slots)
                    if (slot.amount > 0) stock[slot.id] = slot.amount;
            var tile = city.getTile();
            return new { id = city.id, name = city.data.name, x = tile?.x, y = tile?.y,
                capital = city.isCapitalCity(), population = city.getPopulationPeople(),
                housing = city.getPopulationMaximum(), warriors = city.countWarriors(),
                zones = city.countZones(), underAttack = city.isInDanger(), beingCaptured = city.isGettingCaptured(),
                buildings = city.buildings.Count, storedFood = city.countFood(), hasStockpile = city.hasStockpiles(), stock };
        }

        private City[] OfferCities(Kingdom inspected, FoundingRun run)
        {
            offeredSupplyCities.Clear();
            var all = inspected == null ? Array.Empty<City>() :
                inspected.cities.Where(c => OwnedCity(c, inspected)).OrderBy(c => c.id).ToArray();
            offeredCityPages = (all.Length + CityPageSize - 1) / CityPageSize;
            run.CityPage = Math.Max(0, Math.Min(run.CityPage, offeredCityPages - 1));
            var page = all.Skip(run.CityPage * CityPageSize).Take(CityPageSize).ToArray();
            offeredSupplyCities.UnionWith(page.Select(c => c.id));
            return page;
        }

        private static City CommandCity(MapBox world, JObject command, string field, HashSet<long> offered, Kingdom owner)
        {
            var token = command[field];
            if (token?.Type != JTokenType.Integer || !long.TryParse(token.ToString(), out long id) || !offered.Contains(id))
                throw new FormatException();
            var city = world.cities.get(id);
            return LivingKingdom(owner) && OwnedCity(city, owner) ? city : null;
        }

        private static bool SupplyAsset(ResourceAsset res) => res != null && !res.id.StartsWith("$", StringComparison.Ordinal) && res.maximum > 0;

        private static string DeliverResource(City source, City target, JObject command)
        {
            string id = TextField(command, "resource");
            var res = AssetManager.resources.get(id);
            int requested = Integer(command, "amount");
            if (!SupplyAsset(res) || requested <= 0 || source == target) throw new FormatException();
            if (DebugConfig.isOn(DebugOption.CityInfiniteResources)) return "City stockpiles are under the infinite-resources rule.";
            if (!target.hasSpaceForResourceInStockpile(res)) return target.data.name + " has no available stockpile space for " + id + ".";
            int quantity = Math.Min(requested, Math.Min(res.maximum, res.storage_max));
            if (source != null) quantity = Math.Min(quantity, source.getResourcesAmount(id));
            if (quantity <= 0) return "No " + id + " available for delivery.";
            int before = target.getResourcesAmount(id);
            target.addResourcesToRandomStockpile(id, quantity);
            // The native return value is the resulting stack size. Charge only its actual increase.
            int received = target.getResourcesAmount(id) - before;
            if (received <= 0) return target.data.name + " received no " + id + ".";
            if (source != null) source.takeResource(id, received);
            return target.data.name + " received " + received + " " + id + (source == null ? "." : " from " + source.data.name + ".");
        }
    }
}
