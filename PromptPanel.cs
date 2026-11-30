using System;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private string draftInstructions = "", draftTarget = "1", promptStatus = "";
        private bool draftAgeChanges, showWorldEvents;

        private void ResetPromptDraft()
        {
            draftInstructions = memory.PlayerInstructions ?? "";
            draftTarget = memory.KingdomTarget.ToString();
            draftAgeChanges = memory.AllowAgeChanges;
            ResetTimingDraft();
            promptStatus = "";
        }

        private void ApplyPrompt()
        {
            if (!int.TryParse(draftTarget, out int target) || target < 0)
            { promptStatus = "Enter zero or a positive whole number."; return; }
            if (!ReadTiming(out var timing))
            { promptStatus = "Enter whole seconds of zero or more, or leave the interval blank."; return; }
            bool timingChanged = TimingDraftChanged();
            string instructions = draftInstructions.Trim();
            bool promptChanged = instructions != memory.PlayerInstructions || target != memory.KingdomTarget || draftAgeChanges != memory.AllowAgeChanges;
            if (promptChanged)
            {
                CancelFoundingRequest();
                CancelRequest();
                CancelEntityTurn();
                StopPilot();
                memory.PlayerInstructions = instructions;
                memory.KingdomTarget = target;
                memory.AllowAgeChanges = draftAgeChanges;
                if (memory.Founding?.Running == true)
                {
                    memory.Founding.Target = target;
                    if (target == 0) memory.Founding.ContinuePlaying = true;
                }
            }
            if (timingChanged) memory.Timing = timing;
            if (promptChanged || timingChanged) Save();
            ResetPromptDraft();
            promptStatus = "Applied to this world.";
        }

        private void DrawPrompt()
        {
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            GUILayout.Label("Player instructions", ui.Heading);
            GUILayout.Label("Tell the model how to play this world. You can update its instructions during a run.", ui.Detail);
            GUILayout.Space(5);
            draftInstructions = GUILayout.TextArea(draftInstructions, 4000, ui.PromptField, GUILayout.MinHeight(76));
            GUILayout.Space(8);
            GUILayout.BeginHorizontal();
            GUILayout.Label("New kingdoms (0 for open play)", ui.Section);
            draftTarget = GUILayout.TextField(draftTarget, 10, ui.Field, GUILayout.Width(76));
            GUILayout.EndHorizontal();
            draftAgeChanges = GUILayout.Toggle(draftAgeChanges, "  Allow AI to advance, pause, or resume ages");
            if (!model.Selected) GUILayout.Label("Offline follows the kingdom target. Choose a model for free-text instructions.", ui.Detail);
            DrawDecisionTiming();
            Rule(8);
            GUILayout.Label("What the AI sees", ui.Section);
            var age = ReadAge(World.world);
            if (age != null)
            {
                DetailRow("Current age", age.name + (age.paused ? "  ·  paused" : ""));
                DetailRow("Next age", (age.nextName ?? "Unknown") + "  ·  " + age.remainingMoons + " moons remaining");
            }
            if (GUILayout.Button(showWorldEvents ? "Hide recent world events" : "Show recent world events", ui.Button))
                showWorldEvents = !showWorldEvents;
            if (!showWorldEvents) return;
            var events = ReadEvents(false);
            if (eventLogStatus != "available") GUILayout.Label(eventLogStatus, ui.Detail);
            else if (events.Count == 0) GUILayout.Label("WorldBox has recorded no events in this world yet.", ui.Detail);
            foreach (var entry in events)
            {
                Rule(3);
                GUILayout.Label("Year " + entry.year + "  ·  Month " + entry.month, ui.Accent);
                GUILayout.Label(entry.text, ui.Body);
            }
        }

        private void DrawPromptActions()
        {
            if (memory == null || faulted) return;
            Rule(5);
            if (GUILayout.Button("Apply to this world", ui.Primary)) ApplyPrompt();
            bool changed = draftInstructions != (memory.PlayerInstructions ?? "") || draftTarget != memory.KingdomTarget.ToString() ||
                draftAgeChanges != memory.AllowAgeChanges || TimingDraftChanged();
            string feedback = changed && (promptStatus.Length == 0 || promptStatus == "Applied to this world.")
                ? "Unapplied changes" : promptStatus;
            if (feedback.Length != 0) GUILayout.Label(feedback, ui.Accent);
        }
    }
}
