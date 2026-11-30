using System;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace BoxAI
{
    public sealed partial class WorldBoxMod
    {
        private static readonly FieldInfo Beam = typeof(Crabzilla).GetField("_beam_enabled",Instance);
        private static readonly FieldInfo TileDirty = typeof(Actor).GetField("dirty_current_tile",Instance);
        private long offeredCrab = -1;
        private Actor pilot;
        private string pilotMode;
        private Vector2 pilotTarget;
        private float pilotRemaining;

        private object ObserveCrabzilla()
        {
            var actor = ControllableUnit.getControllableUnit();
            if (actor == null || !actor.isAlive() || actor.asset.id != "crabzilla") { offeredCrab = -1; return null; }
            offeredCrab = actor.getID();
            return new { id=offeredCrab, x=actor.current_tile?.x, y=actor.current_tile?.y, order=pilot==actor ? pilotMode : null };
        }

        private void OrderCrabzilla(MapBox world, JObject command)
        {
            var actor=ControllableUnit.getControllableUnit();
            if (actor==null || !actor.isAlive() || actor.asset.id!="crabzilla" || actor.getID()!=offeredCrab) throw new FormatException();
            string mode=TextField(command,"mode");
            if (mode=="stop") { StopPilot(); RecordFounding("Released Crabzilla's controls."); return; }
            if (mode!="walk" && mode!="beam") throw new FormatException();
            var tile=TargetTile(world,command);
            int duration=command["seconds"]==null ? 3 : Integer(command,"seconds");
            if (duration<1 || duration>30) throw new FormatException();
            StopPilot();
            pilot=actor; pilotMode=mode; pilotTarget=tile.pos; pilotRemaining=duration;
            RecordFounding("Crabzilla " + mode + " toward " + tile.pos + " for up to " + duration + " seconds.");
        }

        private void StopPilot()
        {
            if (pilot!=null && pilot.isAlive() && pilotMode=="beam")
            {
                var body=pilot.getActorComponent<Crabzilla>();
                if (body!=null) Beam.SetValue(body,false);
            }
            pilot=null;
        }

        private void LateUpdate()
        {
            if (pilot==null) return;
            var world=World.world;
            if (!enabled || faulted || world==null || SmoothLoader.isLoading() || memory?.Founding?.Running!=true ||
                !pilot.isAlive() || ControllableUnit.getControllableUnit()!=pilot || Input.GetMouseButton(0) ||
                Input.GetMouseButton(1) || ControllableUnit.isMovementActionActive())
            { StopPilot(); return; }
            if (Config.paused) return;
            var body=pilot.getActorComponent<Crabzilla>();
            if (body==null || pilotRemaining<=0) { StopPilot(); return; }
            float elapsed=Time.deltaTime * (world.calculateCurElapsed() / Time.fixedDeltaTime);
            pilotRemaining-=elapsed;
            if (pilotMode=="beam")
            {
                // The native arm update consumes last frame's aim and beam state, advances its animation and applies damage.
                body.armTarget.transform.position=pilotTarget;
                Beam.SetValue(body,true);
                return;
            }
            Vector2 next=Vector2.MoveTowards(body.transform.position,pilotTarget,12f*elapsed);
            body.transform.position=new Vector3(next.x,next.y,body.z_pos);
            pilot.current_position=next;
            TileDirty.SetValue(pilot,true);
            if (next==pilotTarget) StopPilot();
        }
    }
}
