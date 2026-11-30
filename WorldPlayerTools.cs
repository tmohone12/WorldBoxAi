using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private static readonly MethodInfo MovePerson = typeof(PlayerControl).GetMethod("tryToMoveSelectedUnit",
            Instance, null, new[] { typeof(Actor), typeof(WorldTile), typeof(bool) }, null);
        private Dictionary<string, string> offeredPowers;
        private HashSet<long> offeredPeople;
        private HashSet<long> offeredKingdoms;
        private int offeredPages;

        private static bool OnMap(int x, int y) => x >= 0 && x < MapBox.width && y >= 0 && y < MapBox.height;

        private static void TrimTrackedSettlers(FoundingRun run)
        {
            if (run.Settlers.Count > 64) run.Settlers.RemoveRange(0, run.Settlers.Count - 64);
        }

        private static object DescribeTile(WorldTile t) => new { x = t.pos.x, y = t.pos.y, terrain = t.Type.id,
            water = t.Type.liquid, burning = t.isOnFire(), building = t.hasBuilding(), claimed = t.zone?.hasCity() };

        private static IEnumerable<object> SampleMap(MapBox world, FoundingRun run)
        {
            for (int row = 0; row < 5; row++)
            for (int col = 0; col < 5; col++)
            {
                int x = run.FocusX < 0 ? (col * 2 + 1) * MapBox.width / 10 : run.FocusX + 4 * (col - 2);
                int y = run.FocusY < 0 ? (row * 2 + 1) * MapBox.height / 10 : run.FocusY + 4 * (row - 2);
                if (OnMap(x, y)) yield return DescribeTile(world.GetTile(x, y));
            }
        }

        private object ObservePlayerTools(MapBox world, FoundingRun run)
        {
            offeredPowers = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var button in PowerButton.power_buttons)
            {
                string group = SettlementPowers.Category(button);
                if (group != null) offeredPowers[button.gameObject.name] = group;
            }
            offeredPeople = new HashSet<long>();
            var people = new List<object>();
            foreach (Actor actor in run.Settlers.Select(id => world.units.get(id)).Concat(world.units))
            {
                if (actor == null || !actor.isAlive() || !actor.asset.can_be_inspected || actor.current_tile == null) continue;
                var pos = actor.current_tile.pos;
                if (run.FocusX >= 0 && (Math.Abs(pos.x - run.FocusX) > 12 || Math.Abs(pos.y - run.FocusY) > 12)) continue;
                if (!offeredPeople.Add(actor.getID())) continue;
                people.Add(new { id = actor.getID(), species = actor.asset.id, x = pos.x, y = pos.y,
                    city = actor.city?.data.name, kingdom = actor.kingdom?.data.name, orders = CreatureOrders.Available(actor) });
                if (people.Count == 16) break;
            }
            var selected = run.SelectedPerson >= 0 ? world.units.get(run.SelectedPerson) : null;
            var tile = selected?.current_tile;
            var all = world.kingdoms.Where(k => k.isCiv() && k.isAlive() && k.capital != null).OrderBy(k => k.id).ToArray();
            offeredPages = (all.Length + 15) / 16;
            run.KingdomPage = Math.Max(0, Math.Min(run.KingdomPage, offeredPages - 1));
            var kingdoms = all.Skip(run.KingdomPage * 16).Take(16).ToArray();
            var inspected = run.InspectedKingdom < 0 ? null : world.kingdoms.get(run.InspectedKingdom);
            if (inspected != null && (!inspected.isAlive() || inspected.capital == null)) inspected = null;
            offeredKingdoms = new HashSet<long>(kingdoms.Select(k => k.id));
            if (inspected != null) offeredKingdoms.Add(inspected.id);
            var cityPage = OfferCities(inspected, run);
            return new {
                god = ObserveGodTools(run), assignedKingdoms = memory.Kingdoms, kingdomControlLimit = KingdomLimit,
                assignedCreatures = memory.Creatures.Select(c => c.Id),
                powers = offeredPowers.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.Select(p => p.Key).OrderBy(k => k).ToArray()),
                landscape = memory.Landscape == null ? null : new { prompt = memory.Landscape.Prompt, running = memory.Landscape.Running, status = memory.Landscape.Status },
                events = DisasterPowers.Where(id => offeredPowers.ContainsKey(id)),
                brush = Config.current_brush, tiles = SampleMap(world, run), focusX = run.FocusX, focusY = run.FocusY,
                people, selected = CreatureMind.Capture(selected), selectedX = tile?.pos.x, selectedY = tile?.pos.y,
                canOrderMove = MovePerson != null && selected != null && selected.isAlive() && SelectedUnit.unit == selected,
                kingdomPage = run.KingdomPage, kingdomPages = offeredPages, kingdomCount = all.Length,
                inspectedKingdom = inspected == null ? null : new { id = inspected.id, name = inspected.data.name,
                    capital = inspected.capital?.data.name, population = inspected.getPopulationPeople(), ruler = CreatureMind.Capture(inspected.king),
                    cityPage = run.CityPage, cityPages = offeredCityPages, cities = cityPage.Select(CityReport),
                    cityDetail = godCityProjects.Observe(world, inspected, run.InspectedCity, offeredSupplyCities),
                    supplyResources = AssetManager.resources.list.Where(SupplyAsset).Select(r => r.id) },
                cityCount = world.cities.Count, kingdoms = kingdoms.Select(k => new { id = k.id, name = k.data.name,
                    cities = k.cities.Count, enemies = all.Where(o => o != k && k.isEnemy(o)).Select(o => o.id),
                    alliance = k.hasAlliance() ? (long?)k.getAlliance().id : null }),
                recentWars = memory.Campaigns.Skip(Math.Max(0, memory.Campaigns.Count - 4)).Select(c => c.Summary())
            };
        }

        private Kingdom OfferedKingdom(MapBox world, JToken token)
        {
            if (token?.Type != JTokenType.Integer || !long.TryParse(token.ToString(), out var id) ||
                !offeredKingdoms.Contains(id)) throw new FormatException();
            var kingdom = world.kingdoms.get(id);
            if (kingdom == null || !kingdom.isAlive() || kingdom.capital == null) throw new FormatException();
            return kingdom;
        }

        private void UseKingdomPower(MapBox world, JObject command)
        {
            string id = command["power"]?.Type == JTokenType.String ? (string)command["power"] : null;
            if (id == null || !offeredPowers.TryGetValue(id, out var category) || category != "kingdomPairs" ||
                SettlementPowers.Category(PowerButton.get(id)) != category) throw new FormatException();
            var first = OfferedKingdom(world, command["first"]);
            var second = OfferedKingdom(world, command["second"]);
            if (first == second) throw new FormatException();
            var a = first.capital.getTile();
            var b = second.capital.getTile();
            if (a?.zone_city != first.capital || b?.zone_city != second.capital) throw new FormatException();
            bool war = id == "whisper_of_war";
            if ((Config.whisper_A ?? Config.whisper_B ?? Config.unity_A ?? Config.unity_B) != null)
            { RecordFounding("Kingdom power deferred while a player selection is in progress."); return; }
            var previous = new HashSet<long>(world.wars.Select(w => w.id));
            var power = AssetManager.powers.get(id);
            try
            {
                power.select_button_action?.Invoke(id);
                SettlementPowers.ClickPower(world, a, power);
                SettlementPowers.ClickPower(world, b, power);
            }
            finally
            {
                if (war) Config.whisper_A = Config.whisper_B = null;
                else Config.unity_A = Config.unity_B = null;
            }
            memory.Founding.OtherPowerClicks += 2;
            if (war)
            {
                foreach (var c in RecentWars(world, first, second).Where(c => !previous.Contains(c.WarId)))
                {
                    c.WorldPlayerDeclaration = true;
                    c.DeclarationCouncil = model.DisplayName;
                    memory.Campaigns.Add(c);
                    openWars.Add(c);
                }
            }
            RecordFounding("Used " + id + " between " + first.data.name + " and " + second.data.name +
                ". Now at war: " + first.isEnemy(second) + ". Allied: " +
                (first.hasAlliance() && first.getAlliance() == second.getAlliance()) + ".");
        }

        private static int Integer(JObject command, string key)
        {
            var token = command[key];
            if (token?.Type != JTokenType.Integer || !int.TryParse(token.ToString(), out var value)) throw new FormatException();
            return value;
        }

        private void DoPlayerAction(MapBox world, JObject command, string action)
        {
            var run = memory.Founding;
            if (action == "assign_kingdom" || action == "release_kingdom" || action == "assign_creature" || action == "release_creature")
            {
                if (command["id"]?.Type != JTokenType.Integer || !long.TryParse(command["id"].ToString(),out var targetId)) throw new FormatException();
                bool kingdom = action.EndsWith("_kingdom", StringComparison.Ordinal);
                if (action.StartsWith("release", StringComparison.Ordinal))
                {
                    if (kingdom ? !memory.Kingdoms.Contains(targetId) : !memory.Creatures.Any(c => c.Id == targetId)) throw new FormatException();
                    ReleaseEntity(kingdom,targetId);
                    RecordFounding("Released " + (kingdom ? "kingdom #" : "creature #") + targetId + ".");
                }
                else
                {
                    if (!(kingdom ? offeredKingdoms : offeredPeople).Contains(targetId)) throw new FormatException();
                    bool added = kingdom ? AssignKingdom(world.kingdoms.get(targetId)) : AssignCreature(world.units.get(targetId));
                    RecordFounding(added ? "Assigned " + (kingdom ? "kingdom #" : "creature #") + targetId + "." : "Assignment unavailable or already active.");
                }
                return;
            }
            if (action == "build" || action == "list_buildings" || action == "set_world_law" || action == "use_gesture")
            { DoGodAction(world,run,command,action); return; }
            if (action == "pilot_crabzilla") { OrderCrabzilla(world, command); return; }
            if (action == "act_as_creature")
            {
                if (command["id"]?.Type != JTokenType.Integer || !long.TryParse(command["id"].ToString(),out var unitId) ||
                    !offeredPeople.Contains(unitId)) throw new FormatException();
                RecordFounding(CreatureOrders.Issue(world.units.get(unitId),TextField(command,"verb"),TargetTile(world,command)));
                return;
            }
            if (action == "record_observation")
            {
                string note = command["text"]?.Type == JTokenType.String ? ((string)command["text"]).Trim() : null;
                if (string.IsNullOrEmpty(note) || note.Length > 240) throw new FormatException();
                RecordFounding("AI note: " + note);
                return;
            }
            if (action == "sculpt_landscape") { RequestGodLandscape(TextField(command, "prompt")); return; }
            if (action == "trigger_event")
            {
                string id = TextField(command, "event");
                if (offeredPowers == null || !offeredPowers.ContainsKey(id)) throw new FormatException();
                TriggerEvent(world, id, Integer(command, "x"), Integer(command, "y"), out string message);
                RecordFounding(message);
                return;
            }
            if (action == "read_events")
            {
                int page = Integer(command, "page");
                if (page < 0 || page >= offeredEventPages) throw new FormatException();
                run.EventPage = page;
                RecordFounding("Reading world event page " + (page + 1) + ".");
                return;
            }
            if (action == "list_kingdoms")
            {
                int page = Integer(command, "page");
                if (page < 0 || page >= offeredPages) throw new FormatException();
                run.KingdomPage = page;
                RecordFounding("Viewing kingdom list page " + (page + 1) + ".");
                return;
            }
            if (action == "list_cities")
            {
                int page = Integer(command, "page");
                if (page < 0 || page >= offeredCityPages) throw new FormatException();
                run.CityPage = page;
                run.InspectedCity = -1;
                RecordFounding("Viewing city page " + (page + 1) + ".");
                return;
            }
            if (IsCityAction(action))
            {
                string result = ManageCity(world, world.kingdoms.get(run.InspectedKingdom), offeredSupplyCities,
                    godCityProjects, command, action, ref run.InspectedCity);
                if (action == "inspect_city" && run.InspectedCity >= 0)
                {
                    var center = world.cities.get(run.InspectedCity)?.getTile();
                    if (center != null) { run.FocusX = center.x; run.FocusY = center.y; }
                }
                RecordFounding(result);
                return;
            }
            if (action == "supply_city")
            {
                var city = CommandCity(world, command, "city", offeredSupplyCities, world.kingdoms.get(run.InspectedKingdom));
                RecordFounding(city == null ? "City ownership changed before delivery." : DeliverResource(null, city, command));
                return;
            }
            if (action == "inspect_kingdom")
            {
                var kingdom = OfferedKingdom(world, command["id"]);
                var capital = kingdom.capital.getTile();
                if (capital == null) throw new FormatException();
                run.FocusX = capital.pos.x; run.FocusY = capital.pos.y;
                run.CityPage = 0;
                run.InspectedCity = -1;
                run.InspectedKingdom = kingdom.id;
                RecordFounding("Inspecting " + kingdom.data.name + " at its capital, " + kingdom.capital.data.name + ".");
                return;
            }
            if (action == "survey_world")
            {
                run.FocusX = run.FocusY = -1;
                run.InspectedKingdom = run.InspectedCity = -1;
                RecordFounding("Returned to the world map survey.");
                return;
            }
            if (action == "advance_age" || action == "pause_ages" || action == "resume_ages")
            { ApplyAgeAction(world, action); return; }
            if (action == "use_kingdom_power") { UseKingdomPower(world, command); return; }
            if (action == "select_person")
            {
                if (command["id"]?.Type != JTokenType.Integer || !long.TryParse(command["id"].ToString(), out var id) ||
                    !offeredPeople.Contains(id)) throw new FormatException();
                var actor = world.units.get(id);
                if (actor == null || !actor.isAlive() || !actor.asset.can_be_inspected)
                { RecordFounding("Person is no longer available."); return; }
                SelectedUnit.clear();
                if (SelectedUnit.select(actor))
                {
                    run.SelectedPerson = id;
                    RecordFounding("Selected " + actor.getName() + " (#" + id + ").");
                }
                return;
            }
            if (action != "inspect_area" && action != "move_selected" && action != "use_power") throw new FormatException();
            int x = Integer(command, "x"), y = Integer(command, "y");
            if (!OnMap(x, y)) throw new FormatException();
            var tile = world.GetTile(x, y);
            string at = " at (" + x + ", " + y + ").";
            if (action == "inspect_area")
            {
                run.InspectedKingdom = run.InspectedCity = -1;
                run.FocusX = x;
                run.FocusY = y;
                RecordFounding("Inspecting " + tile.Type.id + at);
                return;
            }
            if (action == "move_selected")
            {
                var actor = run.SelectedPerson < 0 ? null : world.units.get(run.SelectedPerson);
                if (actor == null || !actor.isAlive() || SelectedUnit.unit != actor || MovePerson == null)
                { RecordFounding("Move skipped because the active selection changed."); return; }
                bool accepted = (bool)MovePerson.Invoke(world.player_control, new object[] { actor, tile, true });
                RecordFounding((accepted ? "Issued move order for #" : "WorldBox declined move for #") + run.SelectedPerson + at);
                return;
            }
            var idToken = command["power"];
            if (idToken?.Type != JTokenType.String || !offeredPowers.TryGetValue((string)idToken, out var group) ||
                (group == "kingdomPairs" || group == "gestures")) throw new FormatException();
            string powerId = (string)idToken;
            var button = PowerButton.get(powerId);
            if (SettlementPowers.Category(button) == null) { RecordFounding("Power is no longer available."); return; }
            var power = AssetManager.powers.get(powerId);
            if (SettlementPowers.Species.Contains(powerId) && (run.ContinuePlaying || run.FoundedKingdoms.Count < run.Target))
            {
                if (run.GroupLimit <= 0) throw new FormatException();
                int before = run.Settlers.Count;
                SettlementPowers.Place(world, stats, run, powerId, tile, 1, requireSettlementSite: false);
                int placed = run.Settlers.Count - before;
                TrimTrackedSettlers(run);
                if (placed > 0) { run.Species = powerId; run.LastPlacementYear = stats.year; }
                RecordFounding("Placed " + placed + " " + powerId + at);
                return;
            }
            if (group == "inspectors")
            {
                run.InspectedCity = -1;
                run.FocusX = x; run.FocusY = y; run.InspectedKingdom = tile.zone_city == null ? -1 : world.kingdoms.FirstOrDefault(k => k.cities.Contains(tile.zone_city))?.id ?? -1;
                RecordFounding("Inspecting the world" + at);
                return;
            }
            string previous = tile.Type.id;
            SettlementPowers.ClickPower(world, tile, power);
            run.OtherPowerClicks++;
            RecordFounding("Clicked " + powerId + at + " Terrain " + previous + " → " + tile.Type.id + ".");
        }
    }
}
