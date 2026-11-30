using System;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private CreatureMind selectedMind, latestMind, latestRivalMind;
        private int latestMindYear;
        private float nextMindRefresh;

        private void RefreshSelectedMind()
        {
            var unit = SelectedUnit.unit;
            if (stats == null || unit == null || !unit.isAlive()) { selectedMind = null; return; }
            if (Time.unscaledTime < nextMindRefresh && selectedMind?.actorId == unit.getID()) return;
            nextMindRefresh = Time.unscaledTime + 0.5f;
            selectedMind = CreatureMind.Capture(unit);
        }

        private void DrawCreatures()
        {
            if (memory == null || faulted) { GUILayout.Label(status, ui.Body); return; }
            if (DrawOrders(false)) return;
            DrawCreatureAssignments();
            GUILayout.Label("Selected creature", ui.Section);
            GUILayout.Space(8);
            if (selectedMind == null)
            {
                GUILayout.BeginVertical(ui.Card);
                GUILayout.Label("Select a living creature on the map to see its health, job, and current action.", ui.Body);
                GUILayout.EndVertical();
            }
            else DrawMind(selectedMind);
            if (latestMind == null) return;
            Rule(10);
            GUILayout.Label("Ruler observations", ui.Section);
            GUILayout.Label("Year " + latestMindYear, ui.Accent);
            DrawMind(latestMind);
            if (latestRivalMind != null) { GUILayout.Space(8); DrawMind(latestRivalMind); }
        }

        private void DrawMind(CreatureMind m)
        {
            GUILayout.BeginVertical(ui.Card);
            GUILayout.Label(string.IsNullOrEmpty(m.name) ? m.actorType : m.name, ui.Section);
            GUILayout.Label(m.actorType + "  ·  " + m.profession + "  ·  #" + m.actorId, ui.Detail);
            Rule();
            DetailRow("Health", m.health + " / " + m.maxHealth + (m.hungry ? "   ·   Hungry" : "") +
                (m.fighting ? "   ·   Has combat target" : ""));
            DetailRow("Last decision", string.IsNullOrEmpty(m.lastDecision) ? "None recorded" : m.lastDecision);
            DetailRow("Job", m.job ?? "None");
            DetailRow("Task", m.task ?? "None");
            DetailRow("Action slot", m.actionType ?? "None");
            if (m.actorDecisionExamples.Count > 0)
            {
                Rule();
                GUILayout.Label("Actor-specific decisions  ·  " + m.actorDecisionExamples.Count + " of " +
                    m.actorDecisionCount, ui.Accent);
                GUILayout.Label(string.Join(", ", m.actorDecisionExamples), ui.Body);
            }
            GUILayout.EndVertical();
        }
    }
}
