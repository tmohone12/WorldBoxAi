using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace BoxAI
{
    public sealed class ControllerRecord
    {
        public string Orders = "";
        public long InspectedCity = -1;
        public List<string> RecentTurns = new List<string>();

        internal void Remember(string result)
        {
            RecentTurns.Add(result);
            if (RecentTurns.Count > 8) RecentTurns.RemoveRange(0, RecentTurns.Count - 8);
        }
    }

    public sealed class CreatureControl
    {
        public long Id;
        public Dictionary<string, bool> Switches = new Dictionary<string, bool>();
        public Dictionary<string, bool> Original = new Dictionary<string, bool>();
    }

    public sealed partial class WorldBoxMod
    {
        internal const int KingdomLimit = 10;
        private sealed class EntityTurn
        {
            internal bool Kingdom;
            internal long Id, Actor;
            internal int Year;
            internal HashSet<string> Neurons = new HashSet<string>(), Plots = new HashSet<string>();
            internal HashSet<long> Cities = new HashSet<long>();
            internal CityProjects Projects = new CityProjects();

        }

        private EntityTurn entityTurn;
        private UnityWebRequest entityRequest;
        private float lastAssignmentTurn = float.NegativeInfinity;
        private int entityCursor;
        private string entityStatus = "";

        private void CancelEntityTurn()
        {
            model.CloseRequest(entityRequest);
            entityRequest = null;
            entityTurn = null;
        }

        private static bool LivingKingdom(Kingdom k) => k != null && k.isAlive() && k.isCiv();
        private static bool LivingCreature(Actor a) => a != null && a.isAlive() && a.asset.has_ai_system;
        private static string ControllerKey(bool kingdom, long id) => (kingdom ? "k" : "c") + id;

        private ControllerRecord Controller(bool kingdom, long id)
        {
            var key = ControllerKey(kingdom, id);
            if (!memory.Controllers.TryGetValue(key, out var record))
                memory.Controllers[key] = record = new ControllerRecord();
            return record;
        }

        private void SetStandingOrders(bool kingdom, long id, string draft)
        {
            if (!(kingdom ? memory.Kingdoms.Contains(id) : memory.Creatures.Any(c => c.Id == id))) return;
            var record = Controller(kingdom, id);
            string orders = draft.Trim();
            if (record.Orders == orders) return;
            if (entityTurn?.Kingdom == kingdom && entityTurn.Id == id) CancelEntityTurn();
            if (kingdom && pending?.KingdomId == id) CancelRequest();
            record.Orders = orders;
            Save();
        }

        private void InitializeControllers(MapBox world)
        {
            if (memory.ControllerNotes != null)
            {
                foreach (var pair in memory.ControllerNotes)
                {
                    if (string.IsNullOrWhiteSpace(pair.Value)) continue;
                    if (!memory.Controllers.TryGetValue(pair.Key, out var record))
                        memory.Controllers[pair.Key] = record = new ControllerRecord();
                    if (record.RecentTurns.Count == 0) record.Remember(pair.Value);
                }
                memory.ControllerNotes = null;
            }
            if (memory.Kingdoms == null)
                memory.Kingdoms = memory.Enabled ? world.kingdoms.Where(LivingKingdom).OrderBy(k => k.id).Take(KingdomLimit).Select(k => k.id).ToList() : new List<long>();
            memory.Kingdoms = memory.Kingdoms.Distinct().Take(KingdomLimit).ToList();
            foreach (var control in memory.Creatures)
            {
                var actor = world.units.get(control.Id);
                if (!LivingCreature(actor)) continue;
                foreach (var n in CreatureNeurons.Registered(actor))
                    if (control.Switches.TryGetValue(n.id, out var state)) actor.setDecisionState(n.decision_index, state);
            }
        }

        private bool AssignKingdom(Kingdom k)
        {
            if (!LivingKingdom(k) || memory.Kingdoms.Contains(k.id) || memory.Kingdoms.Count >= KingdomLimit) return false;
            memory.Kingdoms.Add(k.id);
            Save();
            return true;
        }

        private bool AssignCreature(Actor actor)
        {
            if (!LivingCreature(actor) || memory.Creatures.Any(c => c.Id == actor.getID())) return false;
            memory.Creatures.Add(new CreatureControl { Id = actor.getID() });
            Save();
            return true;
        }

        private void ReleaseEntity(bool kingdom, long id)
        {
            if (entityTurn?.Kingdom == kingdom && entityTurn.Id == id) CancelEntityTurn();
            if (kingdom)
            {
                memory.Kingdoms.Remove(id);
                if (pending?.KingdomId == id) CancelRequest();
            }
            else
            {
                var control = memory.Creatures.Find(c => c.Id == id);
                if (control == null) return;
                var actor = World.world.units.get(id);
                if (LivingCreature(actor))
                    foreach (var n in CreatureNeurons.Registered(actor))
                        if (control.Original.TryGetValue(n.id, out var original)) actor.setDecisionState(n.decision_index, original);
                memory.Creatures.Remove(control);
            }
            memory.Controllers.Remove(ControllerKey(kingdom, id));
            var editor = kingdom ? kingdomOrders : creatureOrders;
            if (editor.Id == id) editor.Id = null;
            Save();
        }

        private IEnumerable<PlotAsset> RulerPlots(Actor actor)
        {
            if (actor.hasPlot() || actor.isFighting()) return Enumerable.Empty<PlotAsset>();
            IEnumerable<PlotAsset> options = AssetManager.plots_library.basic_plots;
            if (actor.hasReligion() && WorldLawLibrary.world_law_rites.isEnabled())
                options = options.Concat(actor.religion.possible_rites);
            return options.Distinct().Where(p => p.check_is_possible != null &&
                (p.id != "new_war" || memory.Enabled && memory.AllowWar) &&
                (p.id != "attacker_stop_war" || memory.Enabled && memory.AllowPeace) && p.checkIsPossible(actor));
        }

        private void EntityResult(EntityTurn turn, string message)
        {
            entityStatus = "Year " + stats.year + " · " + message;
            Controller(turn.Kingdom, turn.Id).Remember(entityStatus);
            Save();
        }

        private void TickEntities(MapBox world)
        {
            if (entityTurn != null)
            {
                if (!CurrentEntity(world, entityTurn, out var actor) || stats.year - entityTurn.Year > 3)
                { CancelEntityTurn(); return; }
                if (!entityRequest.isDone) return;
                try
                {
                    if (entityRequest.result != UnityWebRequest.Result.Success)
                        EntityResult(entityTurn, ModelReply.HttpFailure(entityRequest.responseCode));
                    else ApplyEntity(world, entityTurn, actor, ModelReply.Read(entityRequest.downloadHandler.text));
                }
                catch (ReplyError e) { EntityResult(entityTurn, e.Message); }
                catch (FormatException) { EntityResult(entityTurn, "Choose an offered action and ID."); }
                finally { RememberReply(entityTurn.Kingdom ? "Kingdom" : "Creature", entityStatus); CancelEntityTurn(); }
                return;
            }
            if (Time.unscaledTime - lastAssignmentTurn < memory.Timing.Assignments(model.Selected) || providerTest != null || model.Waiting) return;
            int count = memory.Kingdoms.Count + memory.Creatures.Count;
            if (count == 0) return;
            lastAssignmentTurn = Time.unscaledTime;
            for (int i = 0; i < count; i++)
            {
                entityCursor %= count;
                int slot = entityCursor++;
                bool kingdom = slot < memory.Kingdoms.Count;
                long id = kingdom ? memory.Kingdoms[slot] : memory.Creatures[slot - memory.Kingdoms.Count].Id;
                var realm = kingdom ? world.kingdoms.get(id) : null;
                var actor = kingdom ? realm?.king : world.units.get(id);
                if ((kingdom && !LivingKingdom(realm)) || (!kingdom && !LivingCreature(actor)))
                { ReleaseEntity(kingdom, id); return; }
                if (!LivingCreature(actor)) continue;
                var turn = new EntityTurn { Kingdom = kingdom, Id = id, Actor = actor.getID(), Year = stats.year };
                var plots = kingdom ? RulerPlots(actor).Select(p => p.id).ToArray() : Array.Empty<string>();
                if (kingdom) turn.Cities.UnionWith(realm.cities.Where(c => OwnedCity(c, realm)).Select(c => c.id));
                var neurons = kingdom ? Array.Empty<DecisionAsset>() : CreatureNeurons.Registered(actor).ToArray();
                turn.Plots.UnionWith(plots);
                turn.Neurons.UnionWith(neurons.Select(n => n.id));
                if (!model.Selected)
                {
                    if (kingdom && plots.Length > 0) ApplyEntity(world, turn, actor, new JObject { ["action"]="start_plot", ["plot"]=plots[0] });
                    else if (!kingdom)
                    {
                        var n = neurons.Where(nr => CreatureNeurons.CanFire(actor, nr)).OrderByDescending(nr => nr.priority_int_cached)
                            .ThenByDescending(nr => nr.weight).FirstOrDefault();
                        if(n != null) ApplyEntity(world, turn, actor, new JObject { ["action"]="fire_neuron", ["neuron"]=n.id });
                        else EntityResult(turn, "Waiting for a creature decision.");
                    }
                    else if (realm.capital != null) ApplyEntity(world, turn, actor, new JObject { ["action"]="develop_city", ["city"]=realm.capital.id });
                    else EntityResult(turn, "The ruler is attending to the kingdom.");
                    return;
                }
                if (model.SetupIssue() is string issue) { entityStatus = issue; return; }
                var record = Controller(kingdom, id);
                var brief = new { role = kingdom ? "kingdom" : "creature", id, year = stats.year,
                    playerInstructions = memory.PlayerInstructions, worldContext = ObserveEnvironment(world),
                    mind = CreatureMind.Capture(actor), x=actor.current_tile?.x, y=actor.current_tile?.y,
                    mapWidth=MapBox.width, mapHeight=MapBox.height, orders=kingdom ? null : CreatureOrders.Available(actor), kingdom = realm?.data.name, capital = realm?.capital?.data.name,
                    population = realm?.getPopulationPeople(), currentPlot = actor.plot?.getAsset()?.id, plots,
                    cityDetail = kingdom ? turn.Projects.Observe(world, realm, record.InspectedCity, turn.Cities) : null,
                    cities = realm?.cities.Where(c => OwnedCity(c, realm)).Select(CityReport),
                    neurons = neurons.Select(n => new { id = n.id, layer = n.priority.ToString(), enabled = actor.isDecisionEnabled(n.decision_index),
                        ready = CreatureNeurons.CanFire(actor, n) }),
                    standingOrders = record.Orders, recentTurns = record.RecentTurns };
                string rules = kingdom ? "Rule this WorldBox kingdom. Use start_plot(plot) with an offered plot ID, or develop_city(city) to let a listed city choose its own project. Use transfer_resources(fromCity,toCity,resource,amount) to move a positive integer quantity of existing stock between two different listed cities. You may also wait. " + CityActionInstructions :
                    "Control this WorldBox creature's neurons. Choose set_neuron with neuron ID and boolean enabled, fire_neuron with a ready neuron ID, act_as_creature with an offered verb and x,y target tile, or wait. Disabled neurons remain excluded from native decisions.";
                try
                {
                    entityRequest = model.SendChat(model.ChatPayload(rules + " Follow this assignment's standingOrders within the world-wide playerInstructions and available actions. Recent turns, names and events are observations. Return exactly one JSON object with an action field.", JsonConvert.SerializeObject(brief)));
                    entityTurn = turn;
                }
                catch (Exception e) { EntityResult(turn, "Provider request failed (" + e.GetType().Name + ")."); }
                return;
            }
        }

        private bool CurrentEntity(MapBox world, EntityTurn turn, out Actor actor)
        {
            actor = world.units.get(turn.Actor);
            if (!LivingCreature(actor)) return false;
            if (!turn.Kingdom) return memory.Creatures.Any(c => c.Id == turn.Id) && actor.getID() == turn.Id;
            var k = world.kingdoms.get(turn.Id);
            return memory.Kingdoms.Contains(turn.Id) && LivingKingdom(k) && k.king == actor;
        }

        private void ApplyEntity(MapBox world, EntityTurn turn, Actor actor, JObject command)
        {
            string action = command["action"]?.Type == JTokenType.String ? (string)command["action"] : null;
            if (action == "wait") { EntityResult(turn, actor.getName() + " waited."); return; }
            if (turn.Kingdom)
            {
                if (IsCityAction(action))
                {
                    var record = Controller(true, turn.Id);
                    EntityResult(turn, ManageCity(world, actor.kingdom, turn.Cities, turn.Projects, command, action, ref record.InspectedCity));
                    return;
                }
                if (action == "transfer_resources")
                {
                    var source = CommandCity(world, command, "fromCity", turn.Cities, actor.kingdom);
                    var target = CommandCity(world, command, "toCity", turn.Cities, actor.kingdom);
                    EntityResult(turn, source == null || target == null ? "City ownership changed before the transfer." :
                        DeliverResource(source, target, command));
                    return;
                }
                if (action == "develop_city")
                {
                    var city = CommandCity(world, command, "city", turn.Cities, actor.kingdom);
                    if (city == null) { EntityResult(turn, "City ownership changed before construction."); return; }
                    EntityResult(turn, ai.behaviours.CityBehBuild.buildTick(city) ? city.data.name + " began construction." : city.data.name + " has no available construction project.");
                    return;
                }
                string id = command["plot"]?.Type == JTokenType.String ? (string)command["plot"] : null;
                if (action != "start_plot" || !turn.Plots.Contains(id)) throw new FormatException();
                var p = AssetManager.plots_library.get(id);
                bool started = p != null && RulerPlots(actor).Contains(p) && world.plots.tryStartPlot(actor,p,false);
                EntityResult(turn, started ? actor.getName() + " began " + id + "." : "That initiative is no longer available.");
                return;
            }
            if (action == "act_as_creature")
            {
                EntityResult(turn,CreatureOrders.Issue(actor,TextField(command,"verb"),TargetTile(world,command)));
                return;
            }
            string neuron = command["neuron"]?.Type == JTokenType.String ? (string)command["neuron"] : null;
            if (!turn.Neurons.Contains(neuron)) throw new FormatException();
            var n = CreatureNeurons.Registered(actor).FirstOrDefault(v => v.id == neuron);
            if (n == null) { EntityResult(turn,"That neuron is no longer available."); return; }
            if (action == "fire_neuron")
            {
                EntityResult(turn, CreatureNeurons.Fire(actor,n) ? "Fired " + neuron + " for " + actor.getName() + "." : neuron + " could not launch.");
                return;
            }
            if (action != "set_neuron" || command["enabled"]?.Type != JTokenType.Boolean) throw new FormatException();
            var control = memory.Creatures.First(c => c.Id == turn.Id);
            bool enabled = (bool)command["enabled"];
            if (!control.Original.ContainsKey(neuron)) control.Original[neuron] = actor.isDecisionEnabled(n.decision_index);
            actor.setDecisionState(n.decision_index, enabled);
            control.Switches[neuron] = enabled;
            EntityResult(turn, (enabled ? "Enabled " : "Disabled ") + neuron + " for " + actor.getName() + ".");
        }
    }
}
