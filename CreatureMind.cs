using System;
using System.Collections.Generic;
using System.Reflection;
using ai.behaviours;

namespace BoxAI
{
    // Plain values can outlive the game tick that supplied them.
    public sealed class CreatureMind
    {
        public long actorId;
        public string name, actorType, profession, job, task, actionType, lastDecision;
        public int health, maxHealth, actorDecisionCount;
        public bool hungry, fighting, hasNativeAI;
        public List<string> actorDecisionExamples = new List<string>();

        internal static CreatureMind Capture(Actor actor)
        {
            var data = actor?.getData();
            if (data == null || !actor.isAlive() || actor.asset == null) return null;
            var ai = Brain?.GetValue(actor) as AiSystemActor;
            var taskAsset = ai == null ? null : Task?.GetValue(ai) as BehaviourTaskActor;
            var action = ai == null ? null : Action?.GetValue(ai);
            int count = Math.Min(actor.decisions_counter, actor.decisions?.Length ?? 0);
            var mind = new CreatureMind {
                actorId = actor.getID(), name = data.name, actorType = actor.asset.id,
                profession = actor.getProfession().ToString(), health = actor.getHealth(), maxHealth = actor.getMaxHealth(),
                hungry = actor.isHungry(), fighting = actor.isFighting(), hasNativeAI = actor.asset.has_ai_system,
                job = ai?.job?.id, task = taskAsset?.id, actionType = action?.GetType().Name,
                lastDecision = actor.getLastDecisionForMindOverview(), actorDecisionCount = count
            };
            for (int i = 0; i < count && mind.actorDecisionExamples.Count < 8; i++)
            {
                string id = actor.decisions[i]?.id;
                if (!string.IsNullOrEmpty(id) && !mind.actorDecisionExamples.Contains(id)) mind.actorDecisionExamples.Add(id);
            }
            return mind;
        }

        // These slots are also read by the built-in AI debugger. Never run a decision to inspect it.
        private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo Brain = typeof(Actor).GetField("ai", Fields);
        private static readonly FieldInfo Task = typeof(AiSystemActor).BaseType.GetField("task", Fields);
        private static readonly FieldInfo Action = typeof(AiSystemActor).BaseType.GetField("action", Fields);
    }
}
