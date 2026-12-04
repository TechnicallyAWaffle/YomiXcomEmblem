using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // The Strategist's works: Wrathful Reflection and Obstruction. Strange Axis is an aura
    // left at the target point whose status turns damage into strain (StatusSpec.DamageAsStrain).

    /// <summary>
    /// Wrathful Reflection (reflect_shield): an ally within Range (or the user) gets the ability's TargetStatusesOnHit: a
    /// shield (StatusSpec.Shield) that reflects (ReflectShare of the damage and stun each attack on it deals, back at the
    /// attacker ReflectDelay later, with the attack's impact: BattleSimulation.Reflect). Used up, the shield and its
    /// reflection end. No roll.
    /// </summary>
    public class ReflectShieldBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            foreach (var s in tip.Def.TargetStatusesOnHit)
            {
                if (s == null) continue;
                if (s.Shield > 0f) { tip.Stat("shield", s.Shield); tip.Stat("duration", s.Duration * (tip.Who != null ? tip.Who.DurationScale(tip.Def) : 1f)); }
                if (s.ReflectShare > 0f) { tip.Stat("reflect", s.ReflectShare); tip.Stat("delay", s.ReflectDelay); }
            }
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || target.Team != actor.Team || (target != actor && !sim.InReach(actor, def, target))) return;
            foreach (var spec in def.TargetStatusesOnHit)
            {
                if (spec == null) continue;
                var s = spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def));
                s.FromAction = def;   // the reflected hits are this ability's (BattleSimulation.Reflect)
                sim.ApplyStatus(target, s, actor);
            }
            sim.EmitFx(actor, target, "wrathful_reflection", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>
    /// Obstruction (wall): a wall 'length' (10m) long and 'height' (5m) tall at the target point for 'seconds' (4s). It
    /// blocks line of sight (a row of occluders); units walk through it, and an enemy that does gets the ability's
    /// TargetStatusesOnHit (CRIPPLED) as it enters, kept up while it stays inside. The player turns it before placing it
    /// (hold R: UnitCommand.Facing); unturned (the AI), it stands across the line from the user to the point.
    /// </summary>
    public class WallBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("length", 10f);
                yield return new BehaviorParam("height", 5f);
                yield return new BehaviorParam("seconds", 4f);
                yield return new BehaviorParam("thickness", 0.6f);
            }
        }

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override bool Rotatable(ActionDefinition def) { return true; }

        public override void Describe(AbilityTip tip)
        {
            var d = tip.Def;
            tip.Stat("length", Param(d, "length"));
            tip.Stat("height", Param(d, "height"));
            tip.Stat("duration", Param(d, "seconds") * (tip.Who != null ? tip.Who.DurationScale(tip.Def) : 1f));
        }

        /// <summary>Which way the wall runs (flat, unit length): 'facing' in degrees if set, else across the line from 'from' to 'at'.</summary>
        public static Vector3 Direction(Vector3 from, Vector3 at, float facing)
        {
            if (!float.IsNaN(facing))
            {
                float r = facing * Mathf.Deg2Rad;
                return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r));
            }
            Vector3 d = at - from; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            return new Vector3(-d.z, 0f, d.x);
        }

        /// <summary>The default facing (degrees) for a wall placed at 'at' from 'from': across the line between them.</summary>
        public static float DefaultFacing(Vector3 from, Vector3 at)
        {
            var d = Direction(from, at, float.NaN);
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            Vector3 at = a.TargetPos;
            Vector3 flat = at - actor.Position; flat.y = 0f;
            float reach = a.Stat(ActionStat.Range);
            if (flat.magnitude > reach) at = actor.Position + flat.normalized * reach;
            sim.Walls.Raise(actor, def, at, Direction(actor.Position, at, a.Facing), Param(def, "length"), Param(def, "height"), Param(def, "thickness"),
                          Param(def, "seconds") * actor.DurationScale(def));
        }
    }
}
