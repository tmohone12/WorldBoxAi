using System;
using System.Linq;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private bool showChronicle, showNeurons, showGodCatalog;
        private int kingdomListPage;

        private sealed class OrderEditor
        {
            internal long? Id;
            internal string Draft;
        }
        private readonly OrderEditor kingdomOrders = new OrderEditor(), creatureOrders = new OrderEditor();

        private void OpenOrders(bool kingdom, long id)
        {
            var editor = kingdom ? kingdomOrders : creatureOrders;
            editor.Id = id;
            editor.Draft = Controller(kingdom, id).Orders;
            tabScroll[(int)tab] = Vector2.zero;
        }

        private void OrdersButton(bool kingdom, long id)
        {
            if (!GUILayout.Button("Orders", ui.Button, GUILayout.Width(72))) return;
            OpenOrders(kingdom, id);
            GUI.FocusControl(null);
            GUIUtility.ExitGUI();
        }

        private bool DrawOrders(bool kingdom)
        {
            var editor = kingdom ? kingdomOrders : creatureOrders;
            if (!editor.Id.HasValue) return false;
            long id = editor.Id.Value;
            string name = kingdom ? World.world.kingdoms.get(id)?.data.name : World.world.units.get(id)?.getName();
            if (name == null) { editor.Id = null; return false; }
            var record = Controller(kingdom, id);
            GUILayout.Label(name, ui.Heading);
            GUILayout.Label("Standing orders", ui.Section);
            GUILayout.Label(kingdom ? "Give this ruler a goal for its cities, capital, trade, or diplomacy." :
                "Tell this creature how to behave and use its neurons.", ui.Detail);
            editor.Draft = GUILayout.TextArea(editor.Draft, 2000, ui.PromptField, GUILayout.MinHeight(72));
            bool changed = editor.Draft.Trim() != record.Orders;
            GUILayout.BeginHorizontal();
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && changed;
            if (GUILayout.Button("Apply orders", ui.Primary))
            {
                SetStandingOrders(kingdom, id, editor.Draft);
                editor.Draft = record.Orders;
                changed = false;
            }
            GUI.enabled = wasEnabled;
            if (GUILayout.Button(changed ? "Discard and return" : (kingdom ? "Back to kingdoms" : "Back to creatures"), ui.Button))
            {
                editor.Id = null;
                tabScroll[(int)tab] = Vector2.zero;
                GUI.FocusControl(null);
                GUIUtility.ExitGUI();
            }
            GUILayout.EndHorizontal();
            if (!model.Selected) GUILayout.Label("Choose a model in Providers to follow standing orders.", ui.Detail);
            Rule(8);
            if (kingdom && record.InspectedCity >= 0)
            {
                var city = World.world.cities.get(record.InspectedCity);
                if (OwnedCity(city, World.world.kingdoms.get(id)))
                {
                    GUILayout.Label("Inspected city", ui.Section);
                    DetailRow(city.isCapitalCity() ? "Capital" : "City", city.data.name);
                    var active = CityProjects.ActiveBuilding(city);
                    var asset = active == null ? null : AssetManager.buildings.get(BuildingId(active));
                    DetailRow("Project", asset == null ? "None" : BuildingLabel(asset));
                    Rule(8);
                }
            }
            GUILayout.Label("Recent turns", ui.Section);
            if (record.RecentTurns.Count == 0) GUILayout.Label("Waiting for the first decision.", ui.Detail);
            for (int i = record.RecentTurns.Count - 1; i >= 0; --i)
                GUILayout.Label(record.RecentTurns[i], ui.Body);
            return true;
        }

        private void DrawLatestTurn(bool kingdom, long id)
        {
            if (memory.Controllers.TryGetValue(ControllerKey(kingdom, id), out var record) && record.RecentTurns.Count > 0)
                GUILayout.Label(record.RecentTurns[record.RecentTurns.Count - 1], ui.Detail);
        }

        private void DrawKingdoms()
        {
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            if (DrawOrders(true)) return;
            GUILayout.Label("AI kingdoms", ui.Heading);
            GUILayout.Label(memory.Kingdoms.Count + " / " + KingdomLimit + " assigned  ·  " + model.DisplayName, ui.Accent);
            GUILayout.Label("Kingdoms and creatures share one turn every " + memory.Timing.Assignments(model.Selected) + " s.", ui.Body);
            var all = World.world.kingdoms.Where(LivingKingdom).OrderByDescending(k => memory.Kingdoms.Contains(k.id))
                .ThenBy(k => k.id).ToArray();
            if (all.Length == 0) GUILayout.Label("Found a kingdom to assign its ruler.", ui.Detail);
            kingdomListPage = Mathf.Clamp(kingdomListPage, 0, Math.Max(0,(all.Length-1)/10));
            foreach (var k in all.Skip(kingdomListPage*10).Take(10))
            {
                bool assigned = memory.Kingdoms.Contains(k.id);
                Rule(4);
                GUILayout.BeginHorizontal();
                GUILayout.BeginVertical();
                GUILayout.Label(k.data.name,ui.Section);
                GUILayout.Label((k.king?.getName() ?? "Awaiting ruler") + "  ·  " + k.getPopulationPeople() + " inhabitants",ui.Detail);
                GUILayout.EndVertical();
                if (assigned) OrdersButton(true, k.id);
                bool enabled = GUI.enabled;
                GUI.enabled = enabled && (assigned || memory.Kingdoms.Count < KingdomLimit);
                bool clicked = GUILayout.Button(assigned ? "Release" : "Assign", assigned ? ui.Active : ui.Button, GUILayout.Width(76));
                GUI.enabled = enabled;
                GUILayout.EndHorizontal();
                if (clicked) { if (assigned) ReleaseEntity(true,k.id); else AssignKingdom(k); }
                DrawLatestTurn(true, k.id);
            }
            if (all.Length>10)
            {
                GUILayout.BeginHorizontal();
                if (kingdomListPage>0 && GUILayout.Button("Previous",ui.Button)) kingdomListPage--;
                if ((kingdomListPage+1)*10<all.Length && GUILayout.Button("Next",ui.Button)) kingdomListPage++;
                GUILayout.EndHorizontal();
            }
            if (entityStatus.Length>0) GUILayout.Label(entityStatus,ui.Detail);
            Rule();
            if (GUILayout.Button(showChronicle ? "Hide diplomacy and history" : "Diplomacy and war history",ui.Button)) showChronicle = !showChronicle;
            if (showChronicle) DrawDiplomacy();
        }

        private void DrawCreatureAssignments()
        {
            GUILayout.Label("AI creatures",ui.Heading);
            GUILayout.Label("Select a creature on the map to give BoxAI control of its neurons.",ui.Body);
            GUILayout.Label("Shared decision interval   " + memory.Timing.Assignments(model.Selected) + " s", ui.Detail);
            var actor = SelectedUnit.unit;
            if (LivingCreature(actor) && !memory.Creatures.Any(c => c.Id == actor.getID()))
                if (GUILayout.Button("Assign " + actor.getName(),ui.Primary)) AssignCreature(actor);
            if (memory.Creatures.Count==0) GUILayout.Label("No creatures assigned",ui.Detail);
            foreach(var c in memory.Creatures.ToArray())
            {
                var living = World.world.units.get(c.Id);
                GUILayout.BeginHorizontal();
                GUILayout.Label((living?.getName() ?? "Departed") + "  ·  #" + c.Id,ui.Section);
                if (LivingCreature(living)) OrdersButton(false, c.Id);
                if (GUILayout.Button("Release",ui.Button,GUILayout.Width(76))) ReleaseEntity(false,c.Id);
                GUILayout.EndHorizontal();
                DrawLatestTurn(false, c.Id);
            }
            if (LivingCreature(actor))
            {
                if (GUILayout.Button(showNeurons ? "Hide neurons" : "Show neurons",ui.Button)) showNeurons=!showNeurons;
                if (showNeurons)
                    foreach(var n in CreatureNeurons.Registered(actor))
                        DetailRow(actor.isDecisionEnabled(n.decision_index) ? "Enabled" : "Disabled",n.id);
            }
            Rule();
        }

        private void DrawGodCatalog()
        {
            if (GUILayout.Button(showGodCatalog ? "Hide god powers" : "View god powers",ui.Button)) showGodCatalog=!showGodCatalog;
            if (!showGodCatalog) return;
            foreach(var group in PowerButton.power_buttons.Select(b => new { button=b, group=SettlementPowers.Category(b) })
                .Where(x => x.group!=null).GroupBy(x=>x.group).OrderBy(g=>g.Key))
            {
                GUILayout.Label(group.Key,ui.Section);
                GUILayout.Label(string.Join(", ",group.Select(x=>x.button.gameObject.name).OrderBy(s=>s)),ui.Detail);
            }
            GUILayout.Label("Build structures · Set world laws · Direct creatures · Plan city construction · Supply cities · Move capitals · Read world history",ui.Body);
        }
    }
}
