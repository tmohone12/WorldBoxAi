using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private static readonly FieldInfo Laws = typeof(MapBox).GetField("world_laws", Instance);
        private static readonly FieldInfo InMagnet = typeof(Actor).GetField("is_in_magnet", Instance);
        private static readonly MethodInfo ApplyStatus = typeof(Actor).GetMethod("addStatusEffect",Instance,null,new[] {typeof(StatusAsset),typeof(float),typeof(bool)},null);
        private const int BuildingPageSize = 32;
        private HashSet<string> offeredBuildings, offeredLaws;
        private static readonly MethodInfo CanBuild = typeof(BuildingManager).GetMethod("canBuildFrom", Instance, null, new[] { typeof(WorldTile), typeof(BuildingAsset), typeof(City), typeof(BuildPlacingType), typeof(bool) }, null);
        private static readonly MethodInfo AddBuilding = typeof(BuildingManager).GetMethod("addBuilding", Instance, null, new[] { typeof(BuildingAsset), typeof(WorldTile), typeof(bool), typeof(bool), typeof(BuildPlacingType) }, null);
        private static readonly MethodInfo SpawnActorOn = typeof(Actor).GetMethod("spawnOn", Instance, null, new[] { typeof(WorldTile), typeof(float) }, null);
        private static readonly MethodInfo FlickActor = typeof(Actor).GetMethod("calculateForce", Instance, null, new[] { typeof(float), typeof(float), typeof(float), typeof(float), typeof(float), typeof(float), typeof(bool) }, null);
        private static readonly FieldInfo BoulderOrigin = typeof(Boulder).GetField("_initial_charge_position", BindingFlags.NonPublic | BindingFlags.Static);
        private static readonly FieldInfo BoulderCharging = typeof(Boulder).GetField("_charge_started", BindingFlags.NonPublic | BindingFlags.Static);

        private static BuildingAsset[] FindBuildings(string filter)
        {
            return AssetManager.buildings.list.Where(b => !b.id.StartsWith("$",StringComparison.Ordinal) && b.fundament != null &&
                b.fundament.width > 0 && b.fundament.height > 0 && b.id.IndexOf(filter ?? "", StringComparison.OrdinalIgnoreCase) >= 0)
                .OrderByDescending(b => b.city_building).ThenBy(b => b.id, StringComparer.Ordinal).ToArray();
        }

        private object ObserveGodTools(FoundingRun run)
        {
            var all = FindBuildings(run.BuildingFilter);
            int pages = (all.Length+BuildingPageSize-1)/BuildingPageSize;
            run.BuildingPage = Math.Max(0,Math.Min(run.BuildingPage,pages-1));
            var buildings = all.Skip(run.BuildingPage*BuildingPageSize).Take(BuildingPageSize).Select(b => b.id).ToArray();
            offeredBuildings = new HashSet<string>(buildings);
            var laws = AssetManager.world_laws_library.list.Where(l => !l.requires_premium || Config.hasPremium)
                .Select(l => new { id=l.id, enabled=l.isEnabled(), canDisable=l.can_turn_off }).ToArray();
            offeredLaws = new HashSet<string>(laws.Select(l => l.id));
            return new { crabzilla=ObserveCrabzilla(), buildings, brushes=AssetManager.brush_library.list.Where(b => b.show_in_brush_window).Select(b => b.id), buildingPages=pages, buildingPage=run.BuildingPage, search=run.BuildingFilter, laws };
        }

        private static string TextField(JObject command, string key)
        {
            if (command[key]?.Type != JTokenType.String) throw new FormatException();
            return (string)command[key];
        }

        private static WorldTile TargetTile(MapBox world, JObject command, string xKey="x", string yKey="y")
        {
            int x=Integer(command,xKey), y=Integer(command,yKey);
            if (!OnMap(x,y)) throw new FormatException();
            return world.GetTile(x,y);
        }

        private void DoGodAction(MapBox world, FoundingRun run, JObject command, string action)
        {
            if (action == "list_buildings")
            {
                string search = command["search"] == null ? run.BuildingFilter : TextField(command,"search").Trim();
                int page = Integer(command,"page");
                if (search.Length > 80 || page < 0 || page > Math.Max(0,(FindBuildings(search).Length-1)/BuildingPageSize))
                    throw new FormatException();
                run.BuildingFilter=search; run.BuildingPage=page;
                RecordFounding("Browsing structures · page " + (page+1) + ".");
                return;
            }
            if (action == "set_world_law")
            {
                string id = TextField(command,"law");
                if (!offeredLaws.Contains(id) || command["enabled"]?.Type != JTokenType.Boolean) throw new FormatException();
                var law = AssetManager.world_laws_library.get(id);
                bool state = (bool)command["enabled"];
                if (law == null || law.requires_premium && !Config.hasPremium || !state && !law.can_turn_off) throw new FormatException();
                var option = law.getOption();
                if (option.boolVal != state)
                {
                    option.boolVal = state;
                    if (state) law.on_state_enabled?.Invoke(option);
                    ((WorldLaws)Laws.GetValue(world)).updateCaches();
                    option.on_switch?.Invoke(option);
                }
                RecordFounding(law.getTranslatedName() + (law.isEnabled() ? " enabled." : " disabled."));
                return;
            }
            var tile = TargetTile(world, command);
            if (action == "build")
            {
                string id = TextField(command,"building");
                if (!offeredBuildings.Contains(id)) throw new FormatException();
                var asset = AssetManager.buildings.get(id);
                var city = tile.zone_city;
                if (asset == null || asset.city_building && (city == null || !tile.canBuildOn(asset)) ||
                    !(bool)CanBuild.Invoke(world.buildings,new object[]{tile,asset,asset.city_building ? city : null,BuildPlacingType.New,false}))
                { RecordFounding("WorldBox declined " + id + " at " + tile.pos + "."); return; }
                var b = (Building)AddBuilding.Invoke(world.buildings,new object[]{asset,tile,false,false,BuildPlacingType.New});
                if (b != null) run.OtherPowerClicks++;
                RecordFounding(b == null ? "The structure could not be placed." : "Built " + id + " #" + b.id + " at " + tile.pos + ".");
                return;
            }
            var source = TargetTile(world,command,"fromX","fromY");
            string power = TextField(command,"power");
            if (!offeredPowers.TryGetValue(power,out var group) || group!="gestures" ||
                SettlementPowers.Category(PowerButton.get(power))!=group) throw new FormatException();
            ApplyGesture(world,run,power,source,tile);
        }

        private void ApplyGesture(MapBox world, FoundingRun run, string power, WorldTile source, WorldTile target)
        {
            if (power=="finger")
            {
                SettlementPowers.ClickPower(world,target,AssetManager.powers.get(power),source);
            }
            else if (power=="bowling_ball")
            {
                if ((bool)BoulderCharging.GetValue(null)) { RecordFounding("Waiting for the current boulder gesture."); return; }
                var previous = BoulderOrigin.GetValue(null);
                try
                {
                    BoulderOrigin.SetValue(null,(Vector2)source.pos);
                    EffectsLibrary.spawnAt("fx_boulder",(Vector2)target.pos,1f);
                }
                finally { BoulderOrigin.SetValue(null,previous); }
            }
            else
            {
                var targets = new HashSet<Actor>();
                if (power=="finger_flick") source.doUnits(a => targets.Add(a));
                else foreach(var pixel in Config.current_brush_data.pos)
                    world.GetTile(source.x+pixel.x,source.y+pixel.y)?.doUnits(a => targets.Add(a));
                var movers = targets.Where(a => a.isAlive() && a.asset.can_be_moved_by_powers && !a.isInsideSomething() && !(bool)InMagnet.GetValue(a)).OrderBy(a=>a.getID());
                int count=0;
                foreach(var a in movers)
                {
                    if (power=="finger_flick")
                    {
                        FlickActor.Invoke(a,new object[]{a.current_position.x,a.current_position.y,(float)target.x,(float)target.y,3.5f,2.5f,true});
                        ApplyStatus.Invoke(a,new object[] { AssetManager.status.get("flicked"),0f,true }); a.makeStunned(); count++; break;
                    }
                    a.cancelAllBeh();
                    SpawnActorOn.Invoke(a,new object[]{target,a.asset.default_height});
                    a.makeStunned(1f); ApplyStatus.Invoke(a,new object[] { AssetManager.status.get("magnetized"),0f,true }); count++;
                }
                if (count==0) { RecordFounding("No movable creature at " + source.pos + "."); return; }
            }
            run.OtherPowerClicks++;
            RecordFounding("Used " + power + " from " + source.pos + " to " + target.pos + ".");
        }
    }
}
