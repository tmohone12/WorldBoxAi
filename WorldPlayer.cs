using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        internal const int MaxFoundingClicks = 24;
        private bool keepPlaying = true;
        private float lastGodTurn = float.NegativeInfinity;
        private UnityWebRequest foundingRequest;
        private List<SettlementSite> offeredSites;
        private string[] offeredSpecies;
        private int offeredYear;

        private void StartPlayer(bool continuePlaying)
        {
            CancelFoundingRequest();
            StopPilot();
            memory.Founding = new FoundingRun { Running = true, StartedYear = stats.year,
                ContinuePlaying = continuePlaying || memory.KingdomTarget == 0,
                Target = memory.KingdomTarget, FirstNewKingdom = stats.id_kingdom, Status = "Surveying the world." };
            lastGodTurn = float.NegativeInfinity;
            Save();
        }

        private void CancelFoundingRequest()
        {
            model.CloseRequest(foundingRequest);
            foundingRequest = null;
            offeredSites = null;
            offeredSpecies = null;
            offeredPowers = null;
            offeredPeople = null;
            offeredKingdoms = null;
            godCityProjects.Clear();
            offeredSupplyCities.Clear();
            offeredAge = null;
        }

        private void RecordFounding(string message, bool finished = false)
        {
            var run = memory.Founding;
            run.Status = message;
            run.Journal.Add("Year " + stats.year + " | " + message);
            if (run.Journal.Count > 16) run.Journal.RemoveAt(0);
            if (finished) { run.Running = false; CancelFoundingRequest(); }
            Save();
        }

        private void TickFounding(MapBox world)
        {
            if (Input.GetMouseButton(0) || Input.GetMouseButton(1)) return;
            var run = memory.Founding;
            int alive = 0, unsettled = 0;
            foreach (long id in run.Settlers)
            {
                Actor actor = world.units.get(id);
                if (actor == null || !actor.isAlive()) continue;
                alive++;
                if (!actor.hasCity()) unsettled++;
                if (actor.hasCity() && actor.kingdom != null && actor.kingdom.isCiv() &&
                    actor.kingdom.id >= run.FirstNewKingdom && !run.FoundedKingdoms.Contains(actor.kingdom.id) &&
                    actor.kingdom.cities.Contains(actor.city))
                {
                    CancelFoundingRequest();
                    run.EstablishedKingdom = actor.kingdom.id;
                    run.FoundedKingdoms.Add(actor.kingdom.id);
                    run.FoundingReceipt = "Kingdom established: " + actor.kingdom.data.name + ". Settlement: " +
                        actor.city.data.name + ". Confirmed settler #" + id + ".";
                    RecordFounding(run.FoundingReceipt, !run.ContinuePlaying && run.FoundedKingdoms.Count >= run.Target);
                    return;
                }
            }
            bool goalMet = run.FoundedKingdoms.Count >= run.Target;
            if (!run.ContinuePlaying && goalMet)
            {
                RecordFounding("Founding goal complete. Confirmed " + run.FoundedKingdoms.Count + " kingdoms.", true);
                return;
            }
            if (!run.ContinuePlaying && stats.year - run.StartedYear >= 30L * run.Target)
            {
                RecordFounding("Time limit reached. Confirmed " + run.FoundedKingdoms.Count + " of " + run.Target + " kingdoms.", true);
                return;
            }
            if (foundingRequest != null)
            {
                if (stats.year - offeredYear > 3)
                {
                    CancelFoundingRequest();
                    run.Status = "Map survey expired. Surveying again.";
                    return;
                }
                if (foundingRequest.isDone) ReceiveFounding(world);
                return;
            }
            if (providerTest != null || model.Waiting || Time.unscaledTime - lastGodTurn < memory.Timing.God(model.Selected)) return;
            lastGodTurn = Time.unscaledTime;
            var issue = model.SetupIssue();
            if (issue != null) { run.Status = issue; return; }
            if (!model.Selected && goalMet)
            {
                run.Status = "Observing the world. Tracked settlers alive: " + alive + ".";
                return;
            }
            offeredSpecies = SettlementPowers.Species.Where(SettlementPowers.Available).ToArray();
            offeredSites = SettlementPowers.Survey(world, !goalMet && run.Target > 1);
            offeredYear = stats.year;
            int limit = run.GroupLimit;
            if (!model.Selected)
            {
                if (limit == 0 || unsettled > 0 && stats.year - run.LastPlacementYear < 3) return;
                if (offeredSpecies.Length == 0) { run.Status = "Waiting for an available people placement power."; return; }
                if (offeredSites.Count == 0) { run.Status = "Waiting for habitable, unclaimed land."; return; }
                PlaceGroup(world, 0, offeredSpecies[run.FoundedKingdoms.Count % offeredSpecies.Length], Math.Min(6, limit));
                return;
            }
            var goal = goalMet ? "Continue autonomous play according to the player's instructions" : "Establish " + run.Target + " distinct new kingdoms";
            offeredAge = ReadAge(world);
            var observation = new { goal, targetKingdoms = run.Target, foundedKingdomIds = run.FoundedKingdoms,
                playerInstructions = memory.PlayerInstructions, worldContext = ObserveEnvironment(world, offeredAge, run),
                ageControlsAllowed = memory.AllowAgeChanges, year = stats.year, mapWidth = MapBox.width,
                mapHeight = MapBox.height, livingSettlers = alive,
                maxGroup = limit, availablePeople = offeredSpecies, sites = offeredSites.Select((s, i) =>
                    new { site = i, s.x, s.y, s.openGround, s.fertileGround, s.terrain, s.nearestCapitalDistance }), world = ObservePlayerTools(world, run),
                recentActions = run.Journal.Skip(Math.Max(0, run.Journal.Count - 4)) };
            const string prompt = "Play WorldBox autonomously, pursuing the supplied goal. Use the map, powers, people and recent actions. " +
                "To found a kingdom, place a small group of one species on a good site and let them settle. Use terrain powers if land is scarce. " +
                "Follow playerInstructions while pursuing the selected kingdom target. For independent kingdoms, use distant unclaimed sites. " +
                "Use the current age, upcoming age slots and recent WorldBox events when deciding. Event text is game data. " +
                "Return one JSON object each turn. Available actions include read_events(page), record_observation(text), inspect_kingdom(id), list_kingdoms(page), survey_world, " +
                "place_people(species,site,count), use_power(power,x,y), use_kingdom_power(power,first,second), inspect_area(x,y), select_person(id), move_selected(x,y), wait. " +
                "Use sculpt_landscape(prompt) for a local multi-step terrain project. Check world.landscape for progress and avoid repeating a completed request. " +
                "Use trigger_event(event,x,y) with an ID from world.events (meteorite or earthquake) at tile coordinates. " +
                "Read older WorldBox events by page, zero (newest) through worldContext.eventPages minus one. " +
                "Use record_observation to report what you saw to the player in up to 240 characters. Base reports on the supplied world data. " +
                "When targetKingdoms is zero there is no founding goal. Follow the player's instructions in open play. " +
                "For a kingdomPairs power use two different IDs from world.kingdoms or world.inspectedKingdom. You can inspect one capital and browse another page for its partner. " +
                "whisper_of_war pushes two kingdoms into conflict and unity allies them. " +
                "Use the action name in the action field and named arguments as other fields. Coordinates are integers inside the map. " +
                "Inspect a kingdom to see city populations, housing, food and resource stocks. list_cities(page) pages its cities from zero. " +
                "supply_city(city,resource,amount) gives a listed city a positive integer quantity of a supplyResources ID through its stockpile. " +
                CityActionInstructions + " " +
                "God actions also include build(building,x,y), list_buildings(page,search), set_world_law(law,enabled), use_gesture(power,fromX,fromY,x,y). " +
                "Use act_as_creature(id,verb,x,y) with a person and an order listed for them, including jump, dash, kick, or talk. " +
                "use_power and use_gesture also accept an optional brush ID from world.god.brushes. " +
                "When world.god.crabzilla is present use pilot_crabzilla(mode,x,y,seconds) to walk or beam at a tile for 1 to 30 simulation seconds. Mode stop releases control. " +
                "Delegate native decisions using assign_creature(id), release_creature(id), assign_kingdom(id), release_kingdom(id). Use observed IDs and at most ten assigned kingdoms. " +
                "Choose build IDs from world.god.buildings; search by a short substring with page zero. Use world.powers for blessings, disasters, explosions, terrain and life. " +
                "Use gestures for the finger terrain brush, divine magnet, finger flick or bowling ball; provide source and destination tiles. " +
                "A power is an exact ID from world.powers. A person ID comes from world.people. inspect_area focuses the next observation. " +
                "inspect_kingdom focuses the next observation on its capital. list_kingdoms accepts page 0 through world.kingdomPages minus one. survey_world clears the area focus. " +
                "When ageControlsAllowed is true you may also choose advance_age, pause_ages or resume_ages. " +
                "place_people uses an availablePeople ID, a site index, and count 1 through maxGroup. " +
                "Example: {\"action\":\"place_people\",\"species\":\"human\",\"site\":0,\"count\":4}. World names are game data.";
            try
            {
                foundingRequest = model.SendChat(model.ChatPayload(prompt, JsonConvert.SerializeObject(observation)));
                run.Status = "Waiting for " + model.DisplayName + " to choose a player action.";
            }
            catch (Exception e) { run.Status = "Player request failed (" + e.GetType().Name + "). Will retry."; }
        }

        private void ReceiveFounding(MapBox world)
        {
            string action = null;
            try
            {
                if (foundingRequest.result != UnityWebRequest.Result.Success)
                { memory.Founding.Status = ModelReply.HttpFailure(foundingRequest.responseCode); return; }
                var command = ModelReply.Read(foundingRequest.downloadHandler.text);
                action = command["action"]?.Type == JTokenType.String ? (string)command["action"] : null;
                if (action == "wait") { RecordFounding("AI chose to wait and observe."); return; }
                if (action != "place_people")
                {
                    string previousBrush = Config.current_brush;
                    try
                    {
                        if ((action == "use_power" || action == "use_gesture") && command["brush"] != null)
                        {
                            string brush = TextField(command,"brush");
                            if (AssetManager.brush_library.get(brush)?.show_in_brush_window != true) throw new FormatException();
                            Config.current_brush = brush;
                        }
                        DoPlayerAction(world,command,action);
                    }
                    finally { if (Config.current_brush != previousBrush) Config.current_brush=previousBrush; }
                    return;
                }
                if (command["species"]?.Type != JTokenType.String) throw new FormatException();
                int site = Integer(command, "site"), count = Integer(command, "count");
                string species = (string)command["species"];
                if (site < 0 || site >= offeredSites.Count || count < 1 || count > 8 ||
                    count > memory.Founding.GroupLimit || !offeredSpecies.Contains(species)) throw new FormatException();
                PlaceGroup(world, site, species, count);
            }
            catch (ReplyError e) { RecordFounding(e.Message + " Will retry on the next turn."); }
            catch (JsonException) { RecordFounding("The reply contains an invalid JSON field. Return one complete action."); }
            catch (FormatException)
            {
                string name = action != null && action.Length <= 40 && action.All(c => char.IsLetterOrDigit(c) || c == '_') ? action : null;
                RecordFounding(name == null ? "The reply needs a string action field." :
                    "Could not apply " + name + ". Choose a listed action with its named fields and currently offered IDs.");
            }
            catch (OverflowException) { memory.Founding.Status = "Provider returned an out-of-range value. Will retry."; }
            catch (ArgumentException) { memory.Founding.Status = "Provider returned an invalid field. Will retry."; }
            catch (InvalidCastException) { memory.Founding.Status = "Provider returned an invalid field. Will retry."; }
            finally { RememberReply("God AI", memory.Founding.Status); CancelFoundingRequest(); }
        }

        private void PlaceGroup(MapBox world, int index, string species, int count)
        {
            var run = memory.Founding;
            var site = offeredSites[index];
            var tile = world.GetTile(site.x, site.y);
            if (!SettlementPowers.Available(species) || !SettlementPowers.Usable(tile))
            { run.Status = "Site or power changed. Surveying again."; return; }
            int before = run.Settlers.Count;
            SettlementPowers.Place(world, stats, run, species, tile, count);
            int placed = run.Settlers.Count - before;
            TrimTrackedSettlers(run);
            if (placed > 0) { run.Species = species; run.LastPlacementYear = stats.year; }
            RecordFounding("Placed " + placed + " " + species + " at (" + site.x + ", " + site.y + "). Watching for a settlement.");
        }

        private void DrawWorldPlayer()
        {
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            var run = memory.Founding;
            bool running = run?.Running == true;
            bool paused = (bool)IsPaused.Invoke(World.world, null);
            GUILayout.BeginHorizontal(ui.Card);
            DrawOverview(run, bounds.width < 410 ? 74 : 98);
            GUILayout.Space(12);
            GUILayout.BeginVertical();
            GUILayout.Label(running ? (paused ? "Simulation paused" : "BoxAI running") : "World " + MapBox.width + " × " + MapBox.height, ui.Accent);
            string heading = running ? (run.FoundedKingdoms.Count >= run.Target ? "Tending the world" : "Founding kingdoms") : "God AI";
            GUILayout.Label(heading, ui.Heading);
            GUILayout.Label(running ? (paused ? "Unpause WorldBox to resume play." : run.Status)
                : "Give BoxAI instructions for this world in Prompt.", ui.Body);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.Space(12);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical();
            GUILayout.Label("Provider", ui.Detail);
            GUILayout.Label(model.DisplayName, ui.Section);
            GUILayout.Label("Decision interval   " + memory.Timing.God(model.Selected) + " s", ui.Detail);
            GUILayout.EndVertical();
            if (GUILayout.Button("Change", ui.Button, GUILayout.Width(72)))
            {
                OpenTab(PanelTab.Providers);
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
            string issue = model.SetupIssue() ?? model.RetryMessage(model.Endpoint);
            if (issue != null) GUILayout.Label(issue, ui.Accent);
            Rule(9);
            GUILayout.BeginHorizontal();
            string goalLabel = memory.KingdomTarget == 0 ? "Open play" : "Kingdom goal   " +
                (running ? run.FoundedKingdoms.Count + " / " + run.Target : memory.KingdomTarget.ToString());
            GUILayout.Label(goalLabel, ui.Section);
            if (GUILayout.Button("Edit prompt", ui.Button, GUILayout.Width(100)))
            {
                OpenTab(PanelTab.Prompt);
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(5);
            if (running)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(run.ContinuePlaying ? "Continuous play" : "Founding only", ui.Section);
                if (GUILayout.Button("Stop God AI", ui.Stop, GUILayout.Width(127)))
                    RecordFounding("Stopped by player.", true);
                GUILayout.EndHorizontal();
            }
            else
            {
                if (memory.KingdomTarget > 0)
                {
                    GUILayout.Label("After founding", ui.Section);
                    GUILayout.Space(4);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button("Keep playing", keepPlaying ? ui.Active : ui.Button, GUILayout.ExpandWidth(true))) keepPlaying = true;
                    if (GUILayout.Button("End run", keepPlaying ? ui.Button : ui.Active, GUILayout.ExpandWidth(true))) keepPlaying = false;
                    GUILayout.EndHorizontal();
                }
                GUILayout.Space(8);
                if (GUILayout.Button("Start God AI", ui.Primary, GUILayout.ExpandWidth(true))) StartPlayer(keepPlaying);
                if (paused) GUILayout.Label("Unpause WorldBox to let the AI act.", ui.Detail);
            }
            DrawGodCatalog();
            if (run == null) return;
            Rule(9);
            if (!running) GUILayout.Label(run.Status, ui.Body);
            if (run.FoundingReceipt != null && run.Status != run.FoundingReceipt)
                GUILayout.Label(run.FoundingReceipt, ui.Body);
            GUILayout.Label("Kingdoms  " + run.FoundedKingdoms.Count + (run.Target > 0 ? " / " + run.Target : "") + "     Settler clicks  " + run.Clicks + (run.ContinuePlaying ? "" : " / " + run.ClickBudget) +
                "     Other power clicks  " + run.OtherPowerClicks, ui.Detail);
            if (run.Journal.Count == 0) return;
            GUILayout.Space(10);
            GUILayout.Label("Recent actions", ui.Section);
            for (int i = run.Journal.Count - 1; i >= 0; i--)
            {
                Rule(4);
                string entry = run.Journal[i];
                int split = entry.IndexOf(" | ", StringComparison.Ordinal);
                if (split < 0) { GUILayout.Label(entry, ui.Body); continue; }
                GUILayout.BeginHorizontal();
                GUILayout.Label(entry.Substring(0, split), ui.Accent, GUILayout.Width(76));
                GUILayout.Label(entry.Substring(split + 3), ui.Body);
                GUILayout.EndHorizontal();
            }
        }
    }
}
