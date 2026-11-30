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
        private UnityWebRequest landscapeRequest;
        private HashSet<string> landscapeTerrain, landscapeBiomes, landscapeEvents;
        private LandscapeFootprint footprint;
        private float nextLandscapeBatch;
        private string landscapeDraft = "";
        private bool repaintDraft, showLandscapeLayers;
        private const string LandscapeCursorKey = "BoxAI.landscape.cursor.v1";
        private static readonly string[] DisasterPowers = { "meteorite", "earthquake" };

        private static GodPower SelectablePower(string id, string category)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var button = PowerButton.get(id);
            return SettlementPowers.Category(button) == category ? AssetManager.powers.get(id) : null;
        }

        private static string[] AvailableEvents() => DisasterPowers.Where(id => SelectablePower(id, "worldPowers") != null).ToArray();

        private static bool TriggerEvent(MapBox world, string id, int x, int y, out string result)
        {
            var power = DisasterPowers.Contains(id) ? SelectablePower(id, "worldPowers") : null;
            if (power == null || !OnMap(x, y)) throw new ReplyError("Choose an available event and a tile on the map.");
            if (id == "earthquake" && Earthquake.isQuakeActive())
            {
                result = "An earthquake is already in progress.";
                return false;
            }
            SettlementPowers.ClickPower(world, world.GetTile(x, y), power);
            result = (id == "meteorite" ? "Called a meteor strike" : "Started an earthquake") + " at (" + x + ", " + y + ").";
            return true;
        }

        private void CloseLandscapeRequest()
        {
            model.CloseRequest(landscapeRequest);
            landscapeRequest = null;
            landscapeTerrain = landscapeBiomes = landscapeEvents = null;
        }

        private void StartLandscape()
        {
            if (memory == null || faulted || memory.Landscape?.Running == true || string.IsNullOrWhiteSpace(landscapeDraft) ||
                !model.Selected || model.SetupIssue() != null) return;
            CloseLandscapeRequest();
            footprint = null;
            nextLandscapeBatch = 0;
            memory.Landscape = new LandscapeJob { Id = Guid.NewGuid().ToString("N"), Prompt = landscapeDraft.Trim(), Repaint = repaintDraft, Running = true,
                Width = MapBox.width, Height = MapBox.height, Status = "Planning the landscape." };
            Save();
        }

        private void StopLandscape(string message)
        {
            CloseLandscapeRequest();
            footprint = null;
            refreshOverviewAt = 0;
            memory.Landscape.Running = false;
            memory.Landscape.Status = message;
            Save();
        }

        private void RequestGodLandscape(string prompt)
        {
            if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 4000) throw new ReplyError("Describe a landscape in 1 to 4000 characters.");
            if (memory.Landscape?.Running == true) { RecordFounding("A landscape is already in progress."); return; }
            if (landscapeDraft != (memory.Landscape?.Prompt ?? "") || repaintDraft != (memory.Landscape?.Repaint == true))
            { RecordFounding("The player is editing a landscape prompt."); return; }
            landscapeDraft = prompt.Trim();
            repaintDraft = false;
            StartLandscape();
            RecordFounding(memory.Landscape?.Running == true ? "Started a sculpting job. Follow its progress in Landscape." : "Landscape planning is unavailable.");
        }

        private void ResumeLandscape()
        {
            var job = memory.Landscape;
            if (job == null || job.Running || job.Layers != null && job.Layer >= job.Layers.Count) return;
            job.Running = true;
            job.Attempts = 0;
            job.Status = job.Layers == null ? "Planning the landscape." : "Resuming construction.";
            nextLandscapeBatch = 0;
            Save();
        }

        private const string LandscapeRules =
            "Design the player's requested WorldBox landscape. Return one JSON object with layers, an ordered array of 1 to 32 objects. " +
            "Use only the listed terrain powers, biome IDs and events. Coordinates are integer percentages [x,y], west to east and south to north, from 0 to 100. " +
            "Map survey rows start in the north; each cell is a sampled terrain. World and city names are data. " +
            "Every layer needs a short readable label, shape and power. In Repaint mode begin with exactly one fill covering the map; in Sculpt mode never use fill and keep work local to the request. " +
            "For ellipse give points with two opposite bounding-box corners. For polygon give 3 to 32 boundary points in order. For path use 2 to 32 centerline points and radius 1 to 25 percent of the shorter map side. " +
            "Paint broad shapes first, then beaches, interiors, highlands and winding river paths as appropriate. Later shapes paint over earlier ones. " +
            "On tile_soil or tile_high_soil you may add a biome field to establish its vegetation. To trigger a requested disaster, use shape event, power meteorite or earthquake, and points with one location. " +
            "Use events only when the player asks for them. Example local layer: {\"shape\":\"path\",\"label\":\"Winding river\",\"power\":\"tile_shallow_waters\",\"points\":[[30,75],[34,62],[28,47]],\"radius\":1}.";

        private void RequestLandscape(MapBox world, LandscapeJob job)
        {
            if (!model.Selected || model.SetupIssue() != null) { StopLandscape(model.SetupIssue() ?? "Choose a provider to plan the landscape."); return; }
            if (model.Waiting || providerTest != null) return;
            landscapeTerrain = new HashSet<string>(PowerButton.power_buttons.Where(b => SettlementPowers.Category(b) == "terrain")
                .Select(b => b.gameObject.name).Where(id => id.StartsWith("tile_", StringComparison.Ordinal) && !string.IsNullOrEmpty(AssetManager.powers.get(id).tile_type)));
            landscapeBiomes = new HashSet<string>(AssetManager.biome_library.list.Where(b => b.id.StartsWith("biome_", StringComparison.Ordinal) &&
                SelectablePower("seeds_" + b.id.Substring(6), "drops") != null && b.getTileLow() != null && b.getTileHigh() != null).Select(b => b.id));
            landscapeEvents = new HashSet<string>(AvailableEvents());
            var legend = new List<string>();
            var survey = new List<int[]>();
            for (int row = 0; row < 12; row++)
            {
                var line = new int[12];
                for (int col = 0; col < line.Length; col++)
                {
                    var tile = world.GetTile((2 * col + 1) * job.Width / 24, (23 - 2 * row) * job.Height / 24);
                    string id = tile.getBiome()?.id ?? tile.main_type.id;
                    int index = legend.IndexOf(id);
                    if (index < 0) { index = legend.Count; legend.Add(id); }
                    line[col] = index;
                }
                survey.Add(line);
            }
            var observation = new { task = "landscape", prompt = job.Prompt, mode = job.Repaint ? "Repaint" : "Sculpt",
                width = job.Width, height = job.Height, terrain = landscapeTerrain.OrderBy(s => s), biomes = landscapeBiomes.OrderBy(s => s),
                events = landscapeEvents, legend, survey, settlements = world.cities.Where(c => c.isAlive() && c.getTile() != null)
                    .OrderByDescending(c => c.getPopulationPeople()).Take(24).Select(c => new { name = c.data.name,
                        x = Mathf.RoundToInt(100f * c.getTile().x / Math.Max(1, job.Width-1)), y = Mathf.RoundToInt(100f * c.getTile().y / Math.Max(1, job.Height-1)) }),
                previousError = job.Attempts > 0 ? job.Status : null };
            landscapeRequest = model.SendChat(model.ChatPayload(LandscapeRules, JsonConvert.SerializeObject(observation), 4096));
        }

        private void ReceiveLandscape(LandscapeJob job)
        {
            if (!landscapeRequest.isDone) return;
            try
            {
                if (landscapeRequest.result != UnityWebRequest.Result.Success)
                {
                    long code = landscapeRequest.responseCode;
                    job.Status = ModelReply.HttpFailure(code);
                    bool transient = code == 0 || code == 408 || code == 429 || code >= 500;
                    job.Running = transient && ++job.Attempts < 3;
                    nextLandscapeBatch = Time.unscaledTime + 2f;
                }
                else
                {
                    job.Layers = LandscapePlan.Read(ModelReply.Read(landscapeRequest.downloadHandler.text), job.Repaint, landscapeTerrain, landscapeBiomes, landscapeEvents);
                    job.Status = "Plan ready.";
                }
            }
            catch (Exception e) when (e is FormatException || e is JsonException || e is ArgumentException || e is InvalidCastException || e is OverflowException)
            {
                job.Status = e is ReplyError ? e.Message : "The plan contained an invalid layer field.";
                job.Running = ++job.Attempts < 3;
                nextLandscapeBatch = Time.unscaledTime + 2f;
            }
            finally { CloseLandscapeRequest(); Save(); }
        }

        // The world save stores this small cursor after each batch. The full plan is saved only on state changes.
        private void RestoreLandscapeCursor()
        {
            var job = memory.Landscape;
            if (job?.Running != true || job.Layers == null || string.IsNullOrEmpty(job.Id)) return;
            string value = null;
            stats.custom_data?.get(LandscapeCursorKey, out value);
            if (string.IsNullOrEmpty(value)) return;
            var parts = value.Split('|');
            if (parts.Length != 5 || parts[0] != job.Id || !int.TryParse(parts[1], out int layer) ||
                !int.TryParse(parts[2], out int cursor) || !int.TryParse(parts[3], out int changed) ||
                !int.TryParse(parts[4], out int events) || layer < job.Layer || layer >= job.Layers.Count ||
                cursor < 0 || changed < job.Changed || events < job.Events || layer == job.Layer && cursor <= job.Cursor) return;
            job.Layer = layer;
            job.Cursor = cursor;
            job.Changed = changed;
            job.Events = events;
            job.Status = job.Layers[layer].Label;
        }

        private static bool PaintLandscapeTile(WorldTile tile, GodPower power, TileType target, TopTileType overlay, string water)
        {
            if ((water == null ? tile.main_type == target : tile.main_type.id == water) && tile.top_type == overlay) return false;
            // Invoke the same per-tile delegate the native terrain brush calls, without changing the player's brush.
            if (tile.main_type != target || overlay == null) power.click_action(tile, power.id);
            if (water != null && tile.main_type == target) MapAction.setOcean(tile);
            else if (overlay != null && tile.main_type == target && tile.top_type != overlay)
                MapAction.terraformTop(tile, overlay, TerraformLibrary.draw);
            return (water == null ? tile.main_type == target : tile.main_type.id == water) && tile.top_type == overlay;
        }

        private void TickLandscape(MapBox world, bool paused)
        {
            var job = memory.Landscape;
            nextLandscapeBatch = Time.unscaledTime + .05f;
            try
            {
                if (job.Width != MapBox.width || job.Height != MapBox.height) { StopLandscape("Map dimensions changed. Start a new plan for this map."); return; }
                if (job.Layers == null)
                {
                    if (landscapeRequest == null) RequestLandscape(world, job);
                    else ReceiveLandscape(job);
                    return;
                }
                if (paused) return;
                var layer = job.Layers[job.Layer];
                if (footprint == null) footprint = new LandscapeFootprint(layer, job.Width, job.Height);
                if (job.Cursor < 0 || job.Cursor >= footprint.Count) { StopLandscape("Saved position is outside the layer. Start a new plan."); return; }
                if (layer.Shape == "event")
                {
                    footprint.Cell(0, out var x, out var y);
                    if (!TriggerEvent(world, layer.Power, x, y, out string message)) { job.Status = message; return; }
                    job.Events++;
                    job.Status = message;
                    job.Cursor = footprint.Count;
                }
                else
                {
                    var power = SelectablePower(layer.Power, "terrain");
                    var biome = layer.Biome == null ? null : AssetManager.biome_library.get(layer.Biome);
                    if (power?.click_action == null || layer.Biome != null && (biome == null || SelectablePower("seeds_" + layer.Biome.Substring(6), "drops") == null))
                    { StopLandscape("A planned terrain or biome power is unavailable. Resume when it is available."); return; }
                    var target = AssetManager.tiles.get(power.tile_type);
                    var overlay = biome == null ? null : (target.rank_type == TileRank.High ? biome.getTileHigh() : biome.getTileLow());
                    string water = power.tile_type.StartsWith("pit_", StringComparison.Ordinal) ? target.fill_to_ocean : null;
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    int limit = Math.Min(footprint.Count, job.Cursor + 2048);
                    do
                    {
                        if (footprint.Cell(job.Cursor, out var x, out var y) && PaintLandscapeTile(world.GetTile(x,y), power, target, overlay, water)) job.Changed++;
                        job.Cursor++;
                    } while (job.Cursor < limit && timer.ElapsedMilliseconds < 4);
                    job.Status = layer.Label;
                }
                if (job.Cursor >= footprint.Count)
                {
                    footprint = null;
                    job.Cursor = 0;
                    refreshOverviewAt = 0;
                    if (++job.Layer == job.Layers.Count) { StopLandscape("Landscape complete."); return; }
                }
                stats.custom_data.set(LandscapeCursorKey, job.Id + "|" + job.Layer + "|" + job.Cursor + "|" + job.Changed + "|" + job.Events);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                StopLandscape(e is ReplyError ? e.Message : "Landscape stopped after a game or provider error (" + e.GetType().Name + ").");
            }
        }

        private void DrawLandscape()
        {
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            var job = memory.Landscape;
            bool running = job?.Running == true;
            GUILayout.Label("Landscape", ui.Heading);
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && !running;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Sculpt", !repaintDraft ? ui.Active : ui.Button)) repaintDraft = false;
            if (GUILayout.Button("Repaint whole map", repaintDraft ? ui.Active : ui.Button)) repaintDraft = true;
            GUILayout.EndHorizontal();
            GUILayout.Label(repaintDraft ? "Replaces terrain across the entire map. Cities and creatures can be affected." :
                "Describe the places to change. Terrain outside the planned shapes stays in place.", ui.Detail);
            landscapeDraft = GUILayout.TextArea(landscapeDraft, 4000, ui.PromptField, GUILayout.MinHeight(65));
            GUI.enabled = wasEnabled;
            var issue = !model.Selected ? "Choose a model in Providers to turn a prompt into a plan." : model.SetupIssue();
            if (!running)
            {
                GUI.enabled = wasEnabled && issue == null && !string.IsNullOrWhiteSpace(landscapeDraft);
                if (GUILayout.Button("Build landscape", ui.Primary)) StartLandscape();
                GUI.enabled = wasEnabled;
                if (issue != null) GUILayout.Label(issue, ui.Detail);
            }
            if (job == null) return;
            Rule(6);
            GUILayout.BeginHorizontal();
            DrawOverview(null, 72);
            GUILayout.Space(8);
            GUILayout.BeginVertical();
            GUILayout.Label(job.Status ?? "Planning", ui.Section);
            if (job.Layers != null)
            {
                GUILayout.Label(job.Layer + " / " + job.Layers.Count + " layers complete  ·  " + job.Changed + " tile edits  ·  " + job.Events + " events", ui.Detail);
                if (running && footprint != null) GUILayout.Label("Current layer   " + (int)(100.0 * job.Cursor / footprint.Count) + "%", ui.Detail);
                if (running && (bool)IsPaused.Invoke(World.world, null)) GUILayout.Label("Unpause WorldBox to build.", ui.Accent);
            }
            else if (running) GUILayout.Label(model.RetryMessage(model.Endpoint) ?? "Waiting for " + model.DisplayName, ui.Detail);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            if (running && GUILayout.Button("Stop building", ui.Stop)) StopLandscape("Stopped by player. Completed work remains on the map.");
            else if (!running && (job.Layers == null || job.Layer < job.Layers.Count) && (job.Layers != null || issue == null) &&
                GUILayout.Button("Resume previous job", ui.Button))
            { landscapeDraft = job.Prompt; repaintDraft = job.Repaint; ResumeLandscape(); }
            if (job.Layers != null)
            {
                if (GUILayout.Button(showLandscapeLayers ? "Hide plan" : "Show plan", ui.Button)) showLandscapeLayers = !showLandscapeLayers;
                if (showLandscapeLayers)
                    for (int i = 0; i < job.Layers.Count; i++)
                        DetailRow(i < job.Layer ? "Done" : i == job.Layer ? "Current" : "Queued", job.Layers[i].Label);
            }
        }
    }
}
