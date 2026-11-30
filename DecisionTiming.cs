using System;
using UnityEngine;

namespace BoxAI
{
    public sealed class DecisionTiming
    {
        public int GodSeconds, AssignmentSeconds, DiplomacySeconds;

        internal int God(bool connected) => GodSeconds > 0 ? GodSeconds : (connected ? 30 : 5);
        internal int Assignments(bool connected) => AssignmentSeconds > 0 ? AssignmentSeconds : (connected ? 15 : 5);
        internal int Diplomacy(bool connected) => DiplomacySeconds > 0 ? DiplomacySeconds : (connected ? 30 : 0);
    }

    public sealed partial class WorldBoxMod
    {
        private string draftGodSeconds, draftAssignmentSeconds, draftDiplomacySeconds;

        private void ResetTimingDraft()
        {
            draftGodSeconds = SecondsText(memory.Timing.GodSeconds);
            draftAssignmentSeconds = SecondsText(memory.Timing.AssignmentSeconds);
            draftDiplomacySeconds = SecondsText(memory.Timing.DiplomacySeconds);
        }

        private static string SecondsText(int value) => value > 0 ? value.ToString() : "";
        private static bool ReadSeconds(string text, out int seconds)
        {
            seconds = 0;
            return string.IsNullOrWhiteSpace(text) || (int.TryParse(text, out seconds) && seconds >= 0);
        }

        private bool ReadTiming(out DecisionTiming timing)
        {
            timing = new DecisionTiming();
            return ReadSeconds(draftGodSeconds, out timing.GodSeconds) && ReadSeconds(draftAssignmentSeconds, out timing.AssignmentSeconds)
                && ReadSeconds(draftDiplomacySeconds, out timing.DiplomacySeconds);
        }

        private bool TimingDraftChanged() => !ReadTiming(out var t) || t.GodSeconds != memory.Timing.GodSeconds ||
            t.AssignmentSeconds != memory.Timing.AssignmentSeconds || t.DiplomacySeconds != memory.Timing.DiplomacySeconds;

        private string IntervalRow(string label, string draft, string defaultText)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, ui.Body);
            GUILayout.Label(defaultText, ui.Detail, GUILayout.Width(96));
            string value = GUILayout.TextField(draft, 10, ui.Field, GUILayout.Width(76));
            GUILayout.EndHorizontal();
            return value;
        }

        private void DrawDecisionTiming()
        {
            Rule(8);
            GUILayout.Label("Decision timing", ui.Section);
            GUILayout.Label("Minimum real seconds between turns. Leave a field blank for its default.", ui.Detail);
            bool online = model.Selected;
            draftGodSeconds = IntervalRow("God AI", draftGodSeconds, online ? "Default 30 s" : "Default 5 s");
            draftAssignmentSeconds = IntervalRow("Kingdom and creature queue", draftAssignmentSeconds, online ? "Default 15 s" : "Default 5 s");
            draftDiplomacySeconds = IntervalRow("Diplomacy", draftDiplomacySeconds, online ? "Default 30 s" : "Default yearly");
            if (ReadTiming(out var t))
            {
                int n = memory.Kingdoms.Count + memory.Creatures.Count;
                if (n > 1) GUILayout.Label(n + " assignments share the queue. One round at this pace takes about " +
                    ((long)n * t.Assignments(online)) + " s.", ui.Detail);
            }
            GUILayout.Label("Turns run while unpaused. Diplomacy also requires a new world year and an eligible rival.", ui.Detail);
        }

        private object ObserveTiming() => new {
            godIntervalSeconds = memory.Timing.God(model.Selected),
            assignmentQueueIntervalSeconds = memory.Timing.Assignments(model.Selected),
            assignmentsInRotation = memory.Kingdoms.Count + memory.Creatures.Count,
            diplomacyIntervalSeconds = memory.Timing.Diplomacy(model.Selected),
            diplomacyRequiresNewYear = true
        };
    }
}
