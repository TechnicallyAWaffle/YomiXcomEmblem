using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Commune: splits itself (schism) whenever it can, and otherwise closes in on the nearest enemy until it has a shot at someone, then
    /// keeps shooting. It never backs off to keep its distance.
    /// </summary>
    public class CommuneAI : KitAI
    {
        public const string Style = "commune";
        /// <summary>It closes in to this share of its attack's range, so a step back by its target doesn't cost it the shot.</summary>
        public float CloseTo = 0.7f;

        public override UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (Basic(sim, unit)) return base.Decide(sim, unit);
            var split = ByBehavior(unit, "schism");
            if (Ready(sim, unit, split))
            {
                string why;
                var cmd = UnitCommand.UseAction(unit.Id, split, unit.Id);
                if (ActionBehaviors.Get(split.BehaviorId).CanStart(sim, unit, cmd, out why)) return cmd;
            }
            var r = React(sim, unit) ?? Rest(sim, unit);
            if (r != null) return r;

            ActionDefinition shot; Unit target;
            BestShot(sim, unit, unit.Position, out shot, out target);
            if (shot != null) return UnitCommand.UseAction(unit.Id, shot, target.Id);
            if (unit.IsRooted || AnyTargetInSight(sim, unit, unit.Position)) return UnitCommand.Idle(unit.Id, 0.2f);
            return ApproachStep(sim, unit, sim.NearestEnemy(unit), MaxRange(unit) * CloseTo);
        }
    }

    /// <summary>
    /// Sapentia: hunts shooters and units near their strain limit, staying over them to channel whatever is ready: strain (a channel of
    /// statuses) on its prey first, then its seeking explosion.
    /// </summary>
    public class SapentiaAI : KitAI
    {
        public const string Style = "sapentia";
        /// <summary>Metres of extra distance a ranged enemy, and one at its strain limit, are worth going for.</summary>
        public float RangedBonus = 10f, StrainBonus = 12f;
        /// <summary>How near its prey it stays.</summary>
        public float StayWithin = 9f;

        public override UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (Basic(sim, unit)) return base.Decide(sim, unit);
            var r = React(sim, unit) ?? Rest(sim, unit);
            if (r != null) return r;

            var hunted = new List<Unit>(sim.EnemiesOf(unit));
            hunted.Sort((a, b) => Worth(sim, unit, b).CompareTo(Worth(sim, unit, a)));
            foreach (var def in new[] { ByBehavior(unit, "channeled_status"), ByBehavior(unit, "seek") })
            {
                if (!Ready(sim, unit, def)) continue;
                foreach (var e in hunted) if (Reach(sim, unit, def, e)) return UnitCommand.UseAction(unit.Id, def, e.Id);
            }
            var prey = hunted[0];
            if (!unit.IsRooted && (Flat(unit.Position, prey.Position) > StayWithin || !sim.Visibility.HasLineOfSight(unit, prey))) return ApproachStep(sim, unit, prey, StayWithin * 0.7f);
            return UnitCommand.Idle(unit.Id, 0.2f);
        }

        private float Worth(BattleSimulation sim, Unit unit, Unit e)
        {
            return -Flat(unit.Position, e.Position) * sim.TargetWeight(unit, e) + (IsRangedUnit(e) ? RangedBonus : 0f) + StrainBonus * StrainFraction(e);
        }
    }

    /// <summary>
    /// Abalith: prowls around the objective it guards (TerritoryRules) until an enemy comes onto its ground, and fights whoever is on it
    /// without ever leaving it. Guarding nothing, it hunts the nearest enemy. Its void (stratum) gets it out of the way of an attack, or to
    /// an enemy far off. It opens with its cone, then impales, dashes through them (again if someone is left in the way and nothing is
    /// coming at it), and claws in between.
    /// </summary>
    public class GuardianAI : KitAI, IBattleWatcher
    {
        public const string Style = "guardian";
        /// <summary>How far round its objective it prowls, as a share of its ground as the battle starts, and how far each hop goes.</summary>
        public float ProwlShare = 0.45f, ProwlHop = 5f;
        /// <summary>An enemy further than this is worth going into the void to reach.</summary>
        public float FarAway = 10f;
        /// <summary>How far inside the edge of its ground it stops.</summary>
        public float EdgeMargin = 0.5f;

        public override UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            var home = TerritoryRules.Guarded(sim, unit);
            if (home == null && Basic(sim, unit)) return base.Decide(sim, unit);
            if (unit.Phase == UnitPhase.Charging || unit.Grapple != null || unit.IsHeldAloft) return base.Decide(sim, unit);

            var hide = ByBehavior(unit, "stratum");
            bool gone = sim.IsVoided(unit);
            var coming = IncomingAttack(sim, unit);
            if (!gone && coming != null && Ready(sim, unit, hide) && sim.WindupOf(unit, hide) < coming.ResolveAt - sim.Now) return UnitCommand.UseAction(unit.Id, hide, unit.Id);
            if (!gone)
            {
                var react = React(sim, unit);
                if (react != null && Stays(sim, unit, home, react)) return react;
            }

            var prey = Intruder(sim, unit, home);
            if (prey == null) return Prowl(sim, unit, home);
            if (coming == null || !gone)   // in the void with an attack still on its way: stay there until it has passed
            {
                var attack = Attack(sim, unit, home, prey, coming != null);
                if (attack != null) return attack;
            }
            if (unit.IsRooted) return UnitCommand.Idle(unit.Id, 0.2f);
            if (!gone && Flat(unit.Position, prey.Position) > FarAway && Ready(sim, unit, hide)) return UnitCommand.UseAction(unit.Id, hide, unit.Id);
            Vector3 to = Inside(sim, home, sim.StepToward(unit, Beside(unit, prey), W(unit).ApproachStepLength));
            return Flat(to, unit.Position) > 0.4f ? UnitCommand.MoveTo(unit.Id, sim.WalkablePointNear(to, unit.Position)) : UnitCommand.Idle(unit.Id, 0.2f);
        }

        /// <summary>Prowling, it sets on an intruder at once; after one that has left its ground, it stops at once.</summary>
        public void Watch(BattleSimulation sim, Unit unit)
        {
            var home = TerritoryRules.Guarded(sim, unit);
            if (home == null || unit.IsHeldAloft) return;
            var hunting = sim.Memory<GuardianNotes>().Hunting;
            bool intruded = Intruder(sim, unit, home) != null;
            if (intruded == hunting.Contains(unit.Id)) return;
            if (intruded) hunting.Add(unit.Id); else hunting.Remove(unit.Id);
            sim.Wake(unit);
        }

        private class GuardianNotes { public readonly HashSet<string> Hunting = new HashSet<string>(); }

        private static Unit Intruder(BattleSimulation sim, Unit unit, Unit home)
        {
            if (home == null) return sim.NearestEnemy(unit);
            Unit best = null;
            float near = float.MaxValue, radius = TerritoryRules.Radius(sim);
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (Flat(e.Position, home.Position) > radius) continue;
                float d = Flat(e.Position, unit.Position) * sim.TargetWeight(unit, e);
                if (d < near) { near = d; best = e; }
            }
            return best;
        }

        private UnitCommand Attack(BattleSimulation sim, Unit unit, Unit home, Unit prey, bool threatened)
        {
            var dash = ByBehavior(unit, "line_dash");
            bool again = dash != null && unit.HasStatus(ActionBehaviors.Get(dash.BehaviorId).FollowupStatusOf(dash));
            if (again && !threatened && Dashes(sim, unit, home, dash, prey)) return UnitCommand.UseActionAt(unit.Id, dash, prey.Position);

            var cone = unit.Actions.Find(a => a != null && a.Shape == AreaShape.Cone && !a.InnatePassive);
            if (Ready(sim, unit, cone) && sim.AreaCatches(unit, cone, prey.Position, prey.Position, 0f, prey.BodyHeight)) return UnitCommand.UseActionAt(unit.Id, cone, prey.Position);

            var impale = ByBehavior(unit, "subduction");
            if (Ready(sim, unit, impale) && Reach(sim, unit, impale, prey)) return UnitCommand.UseAction(unit.Id, impale, prey.Id);
            if (!again && Dashes(sim, unit, home, dash, prey)) return UnitCommand.UseActionAt(unit.Id, dash, prey.Position);

            var claw = unit.Actions.Find(a => a != null && a.Id == unit.BasicAttackId);
            return Ready(sim, unit, claw) && Reach(sim, unit, claw, prey) ? UnitCommand.UseAction(unit.Id, claw, prey.Id) : null;
        }

        /// <summary>Is the dash ready, would it catch 'prey', and would it keep the unit on its ground?</summary>
        private bool Dashes(BattleSimulation sim, Unit unit, Unit home, ActionDefinition dash, Unit prey)
        {
            if (!Ready(sim, unit, dash) || unit.IsRooted || unit.HasFlag(StatusFlags.NoDash)) return false;
            float range = unit.RangeOf(dash);
            Vector3 d = prey.Position - unit.Position; d.y = 0f;
            if (d.magnitude > range || d.sqrMagnitude < 1e-4f) return false;
            return home == null || Flat(unit.Position + d.normalized * range, home.Position) <= TerritoryRules.Radius(sim);
        }

        /// <summary>Would 'cmd' (a dodge, say) leave the unit on its ground?</summary>
        private static bool Stays(BattleSimulation sim, Unit unit, Unit home, UnitCommand cmd)
        {
            bool moves = cmd.Type == CommandType.Move || (cmd.Action != null && cmd.Action.Targeting == TargetType.Position && ActionBehaviors.Get(cmd.Action.BehaviorId).MovesUser);
            return home == null || !moves || Flat(cmd.TargetPos, home.Position) <= TerritoryRules.Radius(sim);
        }

        /// <summary>'p', or the nearest point to it on the ground around 'home' it guards.</summary>
        private Vector3 Inside(BattleSimulation sim, Unit home, Vector3 p)
        {
            if (home == null) return p;
            Vector3 d = p - home.Position; d.y = 0f;
            float edge = TerritoryRules.Radius(sim) - EdgeMargin;
            return d.magnitude <= edge ? p : home.Position + d.normalized * edge;
        }

        private UnitCommand Prowl(BattleSimulation sim, Unit unit, Unit home)
        {
            if (home == null || unit.IsRooted) return UnitCommand.Idle(unit.Id, 0.4f);
            if (StrainFraction(unit) >= W(unit).HighStrain || (unit.FocusSince >= 0f && StrainFraction(unit) > W(unit).RestedStrain)) return UnitCommand.Wait(unit.Id, 0.5f);
            float radius = sim.Rules.Passives.TerritoryRadius * ProwlShare;
            Vector3 out_ = unit.Position - home.Position; out_.y = 0f;
            if (out_.sqrMagnitude < 1e-4f) out_ = Vector3.forward;
            float way = Roll01(unit.Id, 0) < 0.5f ? -1f : 1f;
            float angle = Mathf.Atan2(out_.z, out_.x) + way * ProwlHop / Mathf.Max(1f, radius);
            Vector3 to = sim.WalkablePointNear(home.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * radius, unit.Position);
            return Flat(to, unit.Position) > 0.75f ? UnitCommand.MoveTo(unit.Id, to) : UnitCommand.Idle(unit.Id, 0.5f);
        }
    }
}
