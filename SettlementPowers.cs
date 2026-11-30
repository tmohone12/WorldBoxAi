using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BoxAI
{
    public sealed class FoundingRun
    {
        public bool Running;
        public bool ContinuePlaying;
        public long EstablishedKingdom = -1, SelectedPerson = -1;
        public List<long> FoundedKingdoms = new List<long>();
        public int Target = 1;
        public int KingdomPage, CityPage, EventPage, BuildingPage;
        public string BuildingFilter = "";
        public long InspectedKingdom = -1, InspectedCity = -1;
        public string FoundingReceipt;
        public int FocusX = -1, FocusY = -1, OtherPowerClicks;
        public long FirstNewKingdom;
        public int StartedYear, LastPlacementYear = -1, Clicks;
        public string Species, Status;
        public List<long> Settlers = new List<long>();
        public List<string> Journal = new List<string>();
        [Newtonsoft.Json.JsonIgnore]
        public long ClickBudget => (long)WorldBoxMod.MaxFoundingClicks * Target;
        [Newtonsoft.Json.JsonIgnore]
        public int GroupLimit => ContinuePlaying ? 8 : (int)Math.Max(0, Math.Min(8, ClickBudget - Clicks));
    }

    internal sealed class SettlementSite
    {
        public int x, y, openGround, fertileGround;
        public int? nearestCapitalDistance;
        public string terrain;
        public int Score => openGround + fertileGround;
    }

    internal static class SettlementPowers
    {
        internal static readonly string[] Species = { "human", "elf", "orc", "dwarf" };
        private static readonly HashSet<string> TileTools = new HashSet<string> { "shovel_plus", "shovel_minus",
            "life_eraser", "demolish", "scissors", "sponge", "sickle", "spade", "axe", "bucket", "pickaxe",
            "divine_light", "temperature_plus", "temperature_minus", "grey_goo", "conway", "conway_inverse" };
        private static readonly MethodInfo Click = typeof(PlayerControl).GetMethod("clickedFinal",
            BindingFlags.NonPublic | BindingFlags.Instance, null,
            new[] { typeof(UnityEngine.Vector2Int), typeof(GodPower), typeof(bool) }, null);

        private const BindingFlags ControlFields = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo PressTile = typeof(PlayerControl).GetField("first_pressed_tile",ControlFields);
        private static readonly FieldInfo PressType = typeof(PlayerControl).GetField("first_pressed_type",ControlFields);
        private static readonly FieldInfo PressTop = typeof(PlayerControl).GetField("first_pressed_top_type",ControlFields);
        private static readonly FieldInfo ClickTimer = typeof(PlayerControl).GetField("_click_timer",ControlFields);

        internal static void ClickPower(MapBox world, WorldTile tile, GodPower power, WorldTile source = null)
        {
            var control = world.player_control;
            var priorTile = PressTile.GetValue(control);
            var priorType = PressType.GetValue(control);
            var priorTop = PressTop.GetValue(control);
            var timer = ClickTimer.GetValue(control);
            source = source ?? tile;
            try
            {
                PressTile.SetValue(control,source);
                PressType.SetValue(control,source.main_type);
                PressTop.SetValue(control,source.top_type);
                ClickTimer.SetValue(control,-1f);
                Click.Invoke(control,new object[] { tile.pos, power, true });
            }
            finally
            {
                PressTile.SetValue(control,priorTile);
                PressType.SetValue(control,priorType);
                PressTop.SetValue(control,priorTop);
                ClickTimer.SetValue(control,timer);
            }
        }

        internal static string Category(PowerButton button)
        {
            if (Click == null || button == null || button.type != PowerButtonType.Active) return null;
            var power = AssetManager.powers.get(button.gameObject.name);
            if (power == null || power.requires_premium && !Config.hasPremium || !button.canSelect()) return null;
            if (power.id == "finger" || power.id == "magnet" || power.id == "bowling_ball" || power.id == "finger_flick") return "gestures";
            if (power.id == "inspect" || power.id == "city_select" || power.id == "relations") return "inspectors";
            if (power.click_special_action != null)
                return power.id == "whisper_of_war" || power.id == "unity" ? "kingdomPairs" : null;
            if (power.click_action == null && power.click_power_action == null &&
                power.click_brush_action == null && power.click_power_brush_action == null) return null;
            if (!string.IsNullOrEmpty(power.actor_asset_id) || power.actor_asset_ids?.Length > 0) return "creatures";
            if (!string.IsNullOrEmpty(power.tile_type) || !string.IsNullOrEmpty(power.top_tile_type)) return "terrain";
            if (!string.IsNullOrEmpty(power.drop_id)) return "drops";
            if (power.click_action?.Method.Name.StartsWith("spawnCloud", StringComparison.Ordinal) == true) return "clouds";
            if (TileTools.Contains(power.id)) return "tileTools";
            return "worldPowers";
        }

        internal static bool Available(string id)
        {
            if (Click == null || !Species.Contains(id)) return false;
            GodPower power = AssetManager.powers.get(id);
            PowerButton button = PowerButton.get(id);
            return power != null && power.actor_asset_id == id && power.click_action != null &&
                (!power.requires_premium || Config.hasPremium) && button != null && button.canSelect();
        }

        private static bool Open(WorldTile t)
        {
            if (t == null || t.zone == null || t.zone.hasCity() || t.hasBuilding() || t.isOnFire()) return false;
            var terrain = t.Type;
            return terrain.ground && terrain.can_build_on && !terrain.block && !terrain.liquid &&
                !terrain.lava && !terrain.mountains && !terrain.damage_units;
        }

        internal static bool Usable(WorldTile t) => Open(t) && t.zone.isGoodForNewCity();

        internal static List<SettlementSite> Survey(MapBox world, bool separateKingdoms)
        {
            // Inspect each 8x8 map zone and offer geographically distinct sites.
            var choices = new List<SettlementSite>();
            for (int y = 0; y < MapBox.height; y += 8)
            for (int x = 0; x < MapBox.width; x += 8)
            {
                var zone = world.GetTile(x, y)?.zone;
                if (zone == null || zone.tiles_with_ground < 12 || zone.hasCity() || !zone.isGoodForNewCity()) continue;
                WorldTile center = null;
                int open = 0, fertile = 0, closest = int.MaxValue;
                foreach (WorldTile tile in zone.tiles)
                {
                    if (!Open(tile)) continue;
                    open++;
                    if (tile.Type.soil || tile.Type.can_be_farm) fertile++;
                    int distance = Math.Abs(tile.pos.x - x - 4) + Math.Abs(tile.pos.y - y - 4);
                    if (distance < closest) { closest = distance; center = tile; }
                }
                if (open >= 12)
                    choices.Add(new SettlementSite { x = center.pos.x, y = center.pos.y, openGround = open,
                        fertileGround = fertile, terrain = center.Type.id });
            }
            var capitals = world.kingdoms.Where(k => k.isCiv() && k.isAlive() && k.capital != null)
                .Select(k => k.capital.getTile()).Where(t => t != null).Select(t => t.pos).ToArray();
            if (capitals.Length > 0)
                foreach (var site in choices)
                    site.nearestCapitalDistance = capitals.Min(p => Math.Abs(p.x - site.x) + Math.Abs(p.y - site.y));
            var result = new List<SettlementSite>();
            while (choices.Count > 0 && result.Count < 5)
            {
                var best = choices.OrderByDescending(s => separateKingdoms ? Math.Min(96, s.nearestCapitalDistance ?? 96) : 0)
                    .ThenByDescending(s => s.Score).ThenByDescending(s => result.Count == 0
                    ? -Math.Abs(s.x - MapBox.width / 2) - Math.Abs(s.y - MapBox.height / 2)
                    : result.Min(p => Math.Abs(s.x - p.x) + Math.Abs(s.y - p.y))).First();
                result.Add(best);
                choices.RemoveAll(s => Math.Abs(s.x - best.x) + Math.Abs(s.y - best.y) < 24);
            }
            return result;
        }

        internal static void Place(MapBox world, MapStats stats, FoundingRun run, string species, WorldTile tile, int count,
            bool requireSettlementSite = true)
        {
            // Use the game's mouse-click dispatcher. The simulation allocates the actor IDs.
            var power = AssetManager.powers.get(species);
            int allowed = Math.Min(count, run.GroupLimit);
            for (int i = 0; i < allowed; i++)
            {
                if (!Available(species) || requireSettlementSite && !Usable(tile)) break;
                long first = stats.id_unit;
                run.Clicks++;
                ClickPower(world, tile, power);
                for (long id = first; id < stats.id_unit; id++)
                {
                    Actor actor = world.units.get(id);
                    if (actor != null && actor.asset.id == species) run.Settlers.Add(id);
                }
            }
        }
    }
}
