using System;
using System.Linq;
using System.Reflection;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

namespace BoxAI
{
    public sealed partial class WorldBoxMod : MonoBehaviour
    {
        // Keep the original serialized key so existing worlds resume in place.
        private const string Key = "KingdomCouncil.v1";
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly FieldInfo StatsField = typeof(MapBox).GetField("map_stats", Instance);
        private static readonly MethodInfo IsPaused = typeof(MapBox).GetMethod("isPaused", Instance, null, Type.EmptyTypes, null);
        private static readonly MethodInfo StartWar = typeof(DiplomacyManager).GetMethod("startWar", Instance, null,
            new[] { typeof(Kingdom), typeof(Kingdom), typeof(WarTypeAsset), typeof(bool) }, null);
        private readonly ModelClient model = new ModelClient();
        private MapStats stats;
        private RealmMemory memory;
        private readonly List<Campaign> openWars = new List<Campaign>();
        private UnityWebRequest request;
        private Brief pending;
        private float nextPoll, lastDiplomaticTurn = float.NegativeInfinity;
        private bool visible, faulted;
        private int page;
        private string status = "Waiting for a world.";
        private Rect bounds = new Rect(32, 70, 470, 400);

        private void Awake()
        {
            model.ConfigureInstallation(System.IO.Path.Combine(Application.streamingAssetsPath, "mods"),
                Application.persistentDataPath);
            if (StatsField == null || IsPaused == null || StartWar == null)
            {
                Debug.LogError("[BoxAI] Incompatible WorldBox simulation API.");
                enabled = false;
                return;
            }
            Debug.Log("[BoxAI] Loaded. Press F8 for world control.");
        }

        private void OnDisable()
        {
            StopPilot();
            CloseLandscapeRequest();
            footprint = null;
            CancelRequest();
            CancelFoundingRequest();
            CancelEntityTurn();
            StopProviderTest();
            CloseCatalog();
            if (inputSurface != null) inputSurface.gameObject.SetActive(false);
        }

        private void CancelRequest()
        {
            model.CloseRequest(request);
            request = null;
            pending = null;
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.F8)) visible = !visible;
            model.PollResponses();
            PollCatalog();
            PollProviderTest();
            try { Tick(); }
            catch (Exception e)
            {
                CancelRequest();
                CancelFoundingRequest();
                CancelEntityTurn();
                CloseLandscapeRequest();
                faulted = true;
                status = "AI control stopped for this world. See Player.log for the error.";
                Debug.LogException(e);
            }
            if (visible && tab == PanelTab.Creatures) RefreshSelectedMind();
        }

        private void Tick()
        {
            var world = World.world;
            if (!Config.game_loaded || world == null || SmoothLoader.isLoading())
            {
                if (stats != null) Bind(null);
                return;
            }
            var current = (MapStats)StatsField.GetValue(world);
            if (!ReferenceEquals(stats, current)) Bind(current);
            if (memory == null || faulted) return;
            if (memory.Landscape?.Running == true && Time.unscaledTime >= nextLandscapeBatch)
                TickLandscape(world, (bool)IsPaused.Invoke(world, null));
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + 0.35f;
            RefreshWars(world);
            for (int i = memory.Kingdoms.Count - 1; i >= 0; --i)
            {
                long id = memory.Kingdoms[i];
                if (!LivingKingdom(world.kingdoms.get(id))) ReleaseEntity(true, id);
            }
            if (!(bool)IsPaused.Invoke(world, null))
            {
                TickEntities(world);
                if (memory.Founding?.Running == true) TickFounding(world);
            }
            if (!memory.Enabled || !WorldLawLibrary.world_law_diplomacy.isEnabled())
            {
                CancelRequest();
                return;
            }
            if ((bool)IsPaused.Invoke(world, null)) return;
            if (request != null) { Receive(world); return; }
            if (providerTest != null || model.Waiting) return;
            var issue = model.SetupIssue();
            if (issue != null) { status = issue; return; }
            if (stats.year <= memory.LastCouncilYear || Time.unscaledTime - lastDiplomaticTurn < memory.Timing.Diplomacy(model.Selected)) return;
            Convene(world);
        }

        private void Bind(MapStats current)
        {
            StopPilot();
            CancelFoundingRequest();
            lastGodTurn = float.NegativeInfinity;
            lastDiplomaticTurn = float.NegativeInfinity;
            CancelRequest();
            CancelEntityTurn();
            entityCursor = 0;
            kingdomListPage = 0;
            kingdomOrders.Id = creatureOrders.Id = null;
            entityStatus = "";
            recentReplies.Clear();
            lastAssignmentTurn = float.NegativeInfinity;
            CloseLandscapeRequest();
            footprint = null;
            nextLandscapeBatch = 0;
            landscapeDraft = "";
            repaintDraft = false;
            stats = current;
            memory = null;
            faulted = false;
            openWars.Clear();
            latestMind = null;
            latestRivalMind = null;
            selectedMind = null;
            page = 0;
            refreshOverviewAt = 0;
            cachedEvents = null;
            showWorldEvents = false;
            Array.Clear(tabScroll, 0, (int)PanelTab.Providers);
            status = "Waiting for a world.";
            if (current == null) return;
            string json = null;
            current.custom_data?.get(Key, out json);
            memory = string.IsNullOrEmpty(json) ? new RealmMemory() : JsonConvert.DeserializeObject<RealmMemory>(json);
            if (memory == null || memory.Campaigns == null) throw new FormatException("Unreadable BoxAI world data.");
            if (memory.Timing == null) memory.Timing = new DecisionTiming();
            memory.KingdomTarget = Math.Max(0, memory.KingdomTarget);
            var run = memory.Founding;
            if (run != null)
            {
                run.Target = Math.Max(0, run.Target);
                if (run.Target == 0) run.ContinuePlaying = true;
                if (run.EstablishedKingdom >= 0 && !run.FoundedKingdoms.Contains(run.EstablishedKingdom))
                    run.FoundedKingdoms.Add(run.EstablishedKingdom);
            }
            RestoreLandscapeCursor();
            showLandscapeLayers = false;
            landscapeDraft = memory.Landscape?.Prompt ?? "";
            repaintDraft = memory.Landscape?.Repaint == true;
            InitializeControllers(World.world);
            ResetPromptDraft();
            openWars.AddRange(memory.Campaigns.Where(c => !c.EndYear.HasValue && c.Outcome == null));
            status = "Rulers make decisions while the simulation runs.";
        }

        private void Save()
        {
            if (stats.custom_data == null) stats.custom_data = new SaveCustomData();
            stats.custom_data.set(Key, JsonConvert.SerializeObject(memory));
        }

        private void RefreshWars(MapBox world)
        {
            bool changed = false;
            for (int i = openWars.Count - 1; i >= 0; --i)
            {
                Campaign c = openWars[i];
                War war = world.wars.get(c.WarId);
                if (war == null)
                    c.Outcome = "Final result unavailable";
                else if (war.hasEnded())
                {
                    c.EndYear = war.getYearEnded();
                    c.Outcome = war.data.winner.ToString();
                    c.Deaths = war.getDeadAttackers() + war.getDeadDefenders();
                }
                else continue;
                openWars.RemoveAt(i);
                changed = true;
            }
            if (changed) Save();
        }

        private static Kingdom Rival(Kingdom k)
        {
            if (k == null || !k.isAlive() || !k.isCiv() || !k.hasKing() || k.king.hasPlot() ||
                !AssetManager.plots_library.get("new_war").check_is_possible(k.king)) return null;
            var target = DiplomacyHelpers.getWarTarget(k);
            return target != null && target.isAlive() && target.isCiv() &&
                !(k.hasAlliance() && k.getAlliance() == target.getAlliance()) ? target : null;
        }

        private static int Strength(Kingdom k)
        {
            return k.hasAlliance() ? k.getAlliance().countWarriors() : k.countTotalWarriors();
        }

        private static bool CanSignPeace(Kingdom k, War war)
        {
            return k != null && k.isAlive() && k.hasKing() && !k.king.hasPlot() &&
                war != null && !war.hasEnded() && war.isMainAttacker(k) && !war.isTotalWar() &&
                war.getAsset().can_end_with_plot && war.getAge() > SimGlobals.m.minimum_age_before_war_stop &&
                war.main_defender != null && war.main_defender.isAlive();
        }

        private List<Campaign> RecentWars(MapBox world, Kingdom k, Kingdom target)
        {
            var known = memory.Campaigns.Where(c => c.Between(k.id, target.id))
                .ToDictionary(c => c.WarId);
            foreach (var war in world.wars)
            {
                var d = war.data;
                if (known.ContainsKey(war.id)) continue;
                bool attacking = d.main_attacker == k.id && d.main_defender == target.id;
                bool defending = d.main_attacker == target.id && d.main_defender == k.id;
                if (!attacking && !defending) continue;
                var c = new Campaign { WarId = war.id, WarName = d.name, StartYear = war.getYearStarted(),
                    AttackerId = d.main_attacker, DefenderId = d.main_defender,
                    Attacker = attacking ? k.data.name : target.data.name,
                    Defender = attacking ? target.data.name : k.data.name, Ruler = d.started_by_actor_name,
                    Reason = "Recorded in the world's war history." };
                if (war.hasEnded())
                {
                    c.EndYear = war.getYearEnded();
                    c.Outcome = d.winner.ToString();
                    c.Deaths = war.getDeadAttackers() + war.getDeadDefenders();
                }
                known.Add(c.WarId, c);
            }
            return known.Values.OrderByDescending(c => c.StartYear).ThenByDescending(c => c.WarId).Take(4).ToList();
        }

        private void Convene(MapBox world)
        {
            memory.LastCouncilYear = stats.year;
            var kingdoms = world.kingdoms.Where(k => memory.Kingdoms.Contains(k.id)).OrderBy(k => k.id <= memory.LastKingdom).ThenBy(k => k.id);
            foreach (var k in kingdoms)
            {
                War war = memory.AllowPeace && k.isCiv() && k.hasEnemies()
                    ? k.getWars().Where(w => CanSignPeace(k, w)).OrderBy(w => w.id).FirstOrDefault() : null;
                Kingdom target = war != null ? war.main_defender : (memory.AllowWar ? Rival(k) : null);
                if (target == null) continue;
                memory.LastKingdom = k.id;
                var b = new Brief { Year = stats.year, KingdomId = k.id, RulerId = k.king.getID(), RivalId = target.id,
                    Kingdom = k.data.name, Rival = target.data.name, Ruler = k.king.getName(),
                    Strength = Strength(k), RivalStrength = Strength(target), Opinion = world.diplomacy.getOpinion(k, target).total,
                    History = RecentWars(world, k, target), RulerMind = CreatureMind.Capture(k.king),
                    RivalRulerMind = target.hasKing() ? CreatureMind.Capture(target.king) : null };
                latestMind = b.RulerMind;
                latestRivalMind = b.RivalRulerMind;
                latestMindYear = b.Year;
                if (war != null)
                {
                    b.WarId = war.id;
                    b.WarName = war.data.name;
                    b.WarYears = war.getDuration();
                    b.Losses = war.getDeadAttackers();
                    b.RivalLosses = war.getDeadDefenders();
                    b.Strength = war.countAttackersWarriors();
                    b.RivalStrength = war.countDefendersWarriors();
                    b.History.RemoveAll(c => c.WarId == war.id);
                }
                Save();
                lastDiplomaticTurn = Time.unscaledTime;
                if (!model.Selected) { Apply(world, b, Vote.Local(b)); return; }
                b.WorldContext = ObserveEnvironment(world);
                b.PlayerInstructions = memory.PlayerInstructions;
                var record = Controller(true, k.id);
                b.StandingOrders = record.Orders;
                b.RecentTurns = record.RecentTurns.ToArray();
                try { request = model.Request(b); pending = b; status = b.Ruler + " is deliberating."; }
                catch (Exception e) { status = "Model request could not start (" + e.GetType().Name + "). Ruler holds."; }
                return;
            }
            status = "Year " + stats.year + " | No eligible diplomatic decision.";
            Save();
        }

        private void Receive(MapBox world)
        {
            if (stats.year - pending.Year > 3) { CancelRequest(); status = "The decision expired. The ruler holds."; return; }
            if (!request.isDone) return;
            var b = pending;
            try
            {
                if (request.result != UnityWebRequest.Result.Success)
                { status = ModelReply.HttpFailure(request.responseCode); return; }
                Vote vote;
                try { vote = model.Parse(request.downloadHandler.text, b); }
                catch (ReplyError e) { status = e.Message + " Ruler holds."; return; }
                catch (FormatException) { status = "The vote needs an offered choice and a short reason."; return; }
                Apply(world, b, vote);
            }
            finally { RememberReply("Diplomacy", status); CancelRequest(); }
        }

        private void Apply(MapBox world, Brief b, Vote vote)
        {
            if (!memory.Kingdoms.Contains(b.KingdomId)) return;
            ApplyDiplomaticChoice(world, b, vote);
            Controller(true, b.KingdomId).Remember("Year " + stats.year + " · " + status);
            Save();
        }

        private void ApplyDiplomaticChoice(MapBox world, Brief b, Vote vote)
        {
            Kingdom k = world.kingdoms.get(b.KingdomId);
            if (b.WarId >= 0)
            {
                SignPeace(world, k, b, vote);
                return;
            }
            Kingdom target = Rival(k);
            if (!memory.AllowWar || target == null || target.id != b.RivalId || k.king.getID() != b.RulerId)
            { status = "The diplomatic situation changed. Decision skipped."; return; }
            status = b.Ruler + " holds. " + vote.Reason;
            if (!vote.Declare) return;
            var war = (War)StartWar.Invoke(world.diplomacy, new object[] { k, target, WarTypeLibrary.normal, true });
            if (war == null) { status = "WorldBox declined the declaration."; return; }
            var c = new Campaign { WarId = war.id, WarName = war.data.name, StartYear = war.getYearStarted(),
                AttackerId = k.id, Attacker = k.data.name, DefenderId = target.id, Defender = target.data.name,
                Ruler = k.king.getName(), Reason = vote.Reason, DeclarationCouncil = model.DisplayName };
            memory.Campaigns.Add(c);
            openWars.Add(c);
            status = c.Ruler + " declared war on " + c.Defender + ". " + vote.Reason;
            Debug.Log("[BoxAI] Year " + c.StartYear + " | war " + c.WarId + " | " + status);
        }

        private void SignPeace(MapBox world, Kingdom k, Brief b, Vote vote)
        {
            var war = world.wars.get(b.WarId);
            if (!memory.AllowPeace || !CanSignPeace(k, war) || k.king.getID() != b.RulerId || war.main_defender.id != b.RivalId)
            { status = "The war or its leadership changed. Decision skipped."; return; }
            if (!vote.Peace) { status = b.Ruler + " continues " + b.WarName + ". " + vote.Reason; return; }
            var entry = memory.Campaigns.FirstOrDefault(c => c.WarId == war.id);
            var defender = war.main_defender;
            var original = entry ?? new Campaign { WarId = war.id, WarName = war.data.name, StartYear = war.getYearStarted(),
                AttackerId = k.id, DefenderId = defender.id, Attacker = k.data.name, Defender = defender.data.name,
                Ruler = war.data.started_by_actor_name, Reason = "Recorded in the world's war history." };
            world.wars.endWar(war, WarWinner.Peace);
            if (!war.hasEnded() || war.data.winner != WarWinner.Peace) { status = "WorldBox declined the peace decision."; return; }
            original.PeaceRuler = b.Ruler;
            original.PeaceReason = vote.Reason;
            original.PeaceCouncil = model.DisplayName;
            if (entry == null) { memory.Campaigns.Add(original); openWars.Add(original); }
            RefreshWars(world);
            status = b.Ruler + " ended " + b.WarName + " in peace. " + vote.Reason;
            Debug.Log("[BoxAI] Year " + stats.year + " | war " + war.id + " | " + status);
        }

    }
}
