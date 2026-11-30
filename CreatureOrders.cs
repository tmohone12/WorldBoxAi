using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BoxAI
{
    internal static class CreatureOrders
    {
        private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Static;
        private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Instance;
        private static readonly FieldInfo Aim = typeof(ControllableUnit).GetField("_click_vector",Static);
        private static readonly FieldInfo Move = typeof(ControllableUnit).GetField("_movement_vector",Static);
        private static readonly FieldInfo Attack = typeof(ControllableUnit).GetField("_attack_pressed_button_left",Static);
        private static readonly FieldInfo Kick = typeof(ControllableUnit).GetField("_attack_just_pressed_button_right",Static);
        private static readonly MethodInfo Ray = Handler("getActorTargetRaycast");
        private static MethodInfo Handler(string name) => typeof(StatusLibrary).GetMethod(name, Instance, null, new[] { typeof(Actor) }, null);
        private static readonly Dictionary<string, MethodInfo> Handlers = new Dictionary<string, MethodInfo>
        {
            {"jump",Handler("checkJump")}, {"dash",Handler("checkDash")}, {"backstep",Handler("checkBackstep")},
            {"talk",Handler("checkTalk")}, {"steal",Handler("checkSteal")}, {"swear",Handler("checkSwear")},
            {"attack",Handler("checkPossessedAttackLeft")}, {"kick",Handler("checkPossessedAttackRight")}
        };

        internal static IEnumerable<string> Available(Actor actor)
        {
            if (actor == null || !actor.isAlive() || !actor.canBePossessed() || actor.is_unconscious || actor.asset.id=="crabzilla") yield break;
            var a = actor.asset;
            if (!a.skip_fight_logic) yield return "attack";
            if (a.control_can_kick && !a.skip_fight_logic) yield return "kick";
            if (a.control_can_jump) yield return "jump";
            if (a.control_can_dash) yield return "dash";
            if (a.control_can_backstep) yield return "backstep";
            if (a.control_can_steal) yield return "steal";
            if (a.control_can_swear && !actor.hasTrait("mute")) yield return "swear";
            if (a.control_can_talk && !actor.hasTrait("mute")) yield return "talk";
        }

        internal static string Issue(Actor actor, string verb, WorldTile tile)
        {
            if (!Available(actor).Contains(verb)) throw new FormatException();
            if (ControllableUnit.isControllingUnit(actor)) return "The player has possession of this creature.";
            // The native possession handlers read shared aim and button state synchronously.
            // Restore the player's input before returning to the simulation.
            object priorAim=Aim.GetValue(null), priorMove=Move.GetValue(null), priorAttack=Attack.GetValue(null), priorKick=Kick.GetValue(null);
            try
            {
                Vector2 target=tile.pos;
                Aim.SetValue(null,target);
                Move.SetValue(null,(target-actor.current_position).normalized);
                Attack.SetValue(null,verb=="attack");
                Kick.SetValue(null,verb=="kick");
                if ((verb=="talk" || verb=="swear") && Ray.Invoke(AssetManager.status,new object[]{actor})==null)
                    return "No local creature in that direction.";
                Handlers[verb].Invoke(AssetManager.status,new object[]{actor});
            }
            finally
            {
                Aim.SetValue(null,priorAim); Move.SetValue(null,priorMove);
                Attack.SetValue(null,priorAttack); Kick.SetValue(null,priorKick);
            }
            return "Issued " + verb + " to " + actor.getName() + " toward " + tile.pos + ".";
        }
    }
}
