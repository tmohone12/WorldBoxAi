using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BoxAI
{
    internal static class CreatureNeurons
    {
        private static readonly FieldInfo LastDecision = typeof(Actor).GetField("_last_decision_id", BindingFlags.Instance | BindingFlags.NonPublic);

        internal static IEnumerable<DecisionAsset> Registered(Actor actor)
        {
            if (actor?.asset == null || !actor.asset.has_ai_system || !actor.isAlive() || actor.getDecisionsDisabled() == null)
                return Enumerable.Empty<DecisionAsset>();
            var library = AssetManager.decisions_library;
            var groups = new List<IEnumerable<DecisionAsset>>();
            if (!actor.asset.is_boat)
            {
                if (actor.isAnimal()) groups.Add(library.list_only_animal);
                else if (actor.isKingdomCiv())
                {
                    groups.Add(library.list_only_civ);
                    if (actor.hasCity()) groups.Add(library.list_only_city);
                }
                if (actor.isBaby()) groups.Add(library.list_only_children);
                groups.Add(library.list_others);
            }
            if (actor.asset.hasDecisions()) groups.Add(actor.asset.getDecisions().Take(actor.asset.decisions_counter));
            groups.Add(actor.decisions.Take(actor.decisions_counter));
            return groups.SelectMany(g => g).Where(n => n != null && n.decision_index >= 0 &&
                n.decision_index < actor.getDecisionsDisabled().Length).Distinct();
        }

        internal static bool CanFire(Actor actor, DecisionAsset n)
        {
            return !actor.isStatsDirty() && actor.isDecisionEnabled(n.decision_index) &&
                !actor.isDecisionOnCooldown(n.decision_index, n.cooldown) && n.isPossible(actor);
        }

        internal static bool Fire(Actor actor, DecisionAsset n)
        {
            if (!CanFire(actor, n) || (n.action_check_launch != null && !n.action_check_launch(actor))) return false;
            string task = string.IsNullOrEmpty(n.task_id) ? n.id : n.task_id;
            if (AssetManager.tasks_actor.get(task) == null) return false;
            actor.setTask(task);
            actor.setDecisionCooldown(n);
            LastDecision?.SetValue(actor, n.id);
            return true;
        }
    }
}
