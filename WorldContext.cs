using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private sealed class AgeInfo
        {
            public string id, name, nextId, nextName;
            public int slot, remainingMoons;
            public bool paused;
            public float speed;
            public string[] cycle;
        }

        private sealed class WorldEvent
        {
            public string type, text;
            public int year, month;
            public int? x, y;
            public long? kingdomId, actorId;
        }

        private static readonly FieldInfo EraManager = typeof(MapBox).GetField("era_manager", Instance);
        private static readonly Regex ColorTags = new Regex("</?(?:color|size|b|i)(?:=[^>]{0,64})?>", RegexOptions.IgnoreCase);
        private List<WorldEvent> cachedEvents;
        private const int EventsPerPage = 20;
        private int availableEvents, offeredEventPages;
        private List<WorldEvent> olderEvents;
        private float nextEventRead;
        private string eventLogStatus;
        private AgeInfo offeredAge;

        private AgeInfo ReadAge(MapBox world)
        {
            var ages = EraManager?.GetValue(world) as WorldAgeManager;
            var current = ages?.getCurrentAge();
            if (current == null) return null;
            var next = stats.world_ages_slots?.Length > 0 ? ages.getNextAge() : null;
            return new AgeInfo { id = current.id, name = LocalizedTextManager.getText(current.getLocaleID()),
                nextId = next?.id, nextName = next == null ? null : LocalizedTextManager.getText(next.getLocaleID()),
                paused = ages.isPaused(), speed = stats.world_ages_speed_multiplier, slot = ages.getCurrentSlotIndex(),
                remainingMoons = ages.calculateMoonsLeft(), cycle = stats.world_ages_slots };
        }

        private static string EventText(WorldLogMessage message)
        {
            string text = null;
            var asset = message.getAsset();
            if (asset != null)
            {
                try
                {
                    var key = asset.random_ids > 0 ? asset.getLocaleID(message.timestamp % asset.random_ids + 1) : asset.getLocaleID();
                    text = LocalizedTextManager.getText(key);
                    asset.text_replacer?.Invoke(message, ref text);
                }
                catch (Exception) { text = null; }
            }
            if (string.IsNullOrEmpty(text))
                text = string.Join(" · ", new[] { message.asset_id, message.special1, message.special2, message.special3 }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
            text = ColorTags.Replace(text, "");
            return text.Length > 360 ? text.Substring(0, 359) + "…" : text;
        }

        private static WorldEvent DescribeEvent(WorldLogMessage m)
        {
            return new WorldEvent { type = m.asset_id, text = EventText(m),
                year = Date.getYear(m.timestamp), month = Date.getMonth(m.timestamp),
                kingdomId = m.kingdom_id >= 0 ? (long?)m.kingdom_id : null,
                actorId = m.unit_id >= 0 ? (long?)m.unit_id : null, x = m.x, y = m.y };
        }

        private List<WorldEvent> ReadEvents(bool fresh, int page = 0)
        {
            if (!fresh && cachedEvents != null && Time.unscaledTime < nextEventRead) return cachedEvents;
            var events = new List<WorldEvent>();
            availableEvents = 0;
            olderEvents = null;
            eventLogStatus = "available";
            try
            {
                if (Config.disable_db) eventLogStatus = "World history is disabled.";
                else
                {
                    // The native history window uses the same newest-first query (timestamp, then insertion order).
                    using (var messages = db.DBGetter.getWorldLogMessages())
                    {
                        availableEvents = messages.Count;
                        for (int i = 0; i < Math.Min(EventsPerPage, messages.Count); i++)
                            events.Add(DescribeEvent(messages[i]));
                        if (page > 0 && page <= (availableEvents - 1) / EventsPerPage)
                        {
                            olderEvents = new List<WorldEvent>();
                            for (int i = page * EventsPerPage; i < Math.Min((page + 1) * EventsPerPage, messages.Count); i++)
                                olderEvents.Add(DescribeEvent(messages[i]));
                        }
                    }
                }
            }
            catch (Exception e) { eventLogStatus = "World history is unavailable (" + e.GetType().Name + ")."; }
            nextEventRead = Time.unscaledTime + 10;
            return cachedEvents = events;
        }

        private object ObserveEnvironment(MapBox world, AgeInfo age = null, FoundingRun run = null)
        {
            var events = ReadEvents(true, run?.EventPage ?? 0);
            int pages = (availableEvents + EventsPerPage - 1) / EventsPerPage;
            if (run != null)
            {
                offeredEventPages = pages;
                if (run.EventPage >= pages) run.EventPage = 0;
            }
            return new { age = age ?? ReadAge(world), decisionTiming = ObserveTiming(), eventLogStatus, recentWorldEvents = events,
                eventCount = availableEvents, eventPages = pages, eventPage = run?.EventPage ?? 0, olderEvents };
        }

        private void ApplyAgeAction(MapBox world, string action)
        {
            var ages = EraManager?.GetValue(world) as WorldAgeManager;
            if (!memory.AllowAgeChanges || offeredAge == null || ages == null) throw new FormatException();
            if (ages.getCurrentAge()?.id != offeredAge.id || ages.getCurrentSlotIndex() != offeredAge.slot ||
                ages.isPaused() != offeredAge.paused || ages.getNextAge()?.id != offeredAge.nextId)
            { RecordFounding("Age cycle changed before the model replied. Surveying again."); return; }
            if (action == "advance_age") ages.startNextAge(0.5f);
            else ages.togglePlay(action == "resume_ages");
            var now = ReadAge(world);
            RecordFounding("Age cycle " + (action == "advance_age" ? "advanced" : now.paused ? "paused" : "resumed") +
                ". Current age: " + now.name + ".");
        }
    }
}
