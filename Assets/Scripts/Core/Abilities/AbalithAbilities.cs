using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Stratum (stratum): the user is VOIDED for 'seconds', free to move and act. The next ability it starts brings it back.</summary>
    public class StratumBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("seconds", 3f); } }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Voided; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("duration", Param(tip.Def, "seconds"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            sim.Voids.Begin(a.Actor, Param(a.Definition, "seconds") * a.Actor.DurationScale(a.Definition), a.Actor, true);
        }
    }

    /// <summary>
    /// Faultline (line_dash): a dash of Range toward the target point, hitting every enemy within LineWidth / 2 of its line as the user
    /// reaches them. ChainFollowups more can follow within ChainWindow of recovering, whatever its cooldown.
    /// </summary>
    public class LineDashBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("dash_speed", 25f); } }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override string FollowupStatusOf(ActionDefinition def) { return def.Id + "_chain"; }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Chain; }

        public override bool IgnoresCooldown(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return actor.HasStatus(FollowupStatusOf(def)); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            var def = a.Definition;
            Vector3 dir = a.TargetPos - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            Vector3 from = actor.Position;
            float range = actor.RangeOf(def);
            Vector3 end = sim.Paths.ClampDash(from, from + dir * range), gone = end - from; gone.y = 0f;
            float seconds = Mathf.Max(BattleSimulation.TickLength, gone.magnitude / Mathf.Max(1f, Param(def, "dash_speed")));
            sim.SlideUnitTo(actor, end, seconds);
            float multiplier = a.DamageMultiplier;
            string tag = a.Tag;
            sim.StartSweep(new Sweep
            {
                Source = actor, Definition = def, Origin = from, Dir = dir, Range = range, HalfWidth = def.LineWidth / 2f, Rider = actor,
                OnHit = (s, e) => s.StrikeNow(new AttackEffect { Source = actor, TargetId = e.Id, Definition = def, DamageMultiplier = multiplier, Tag = tag, IgnoreRange = true, IgnoreCover = true, From = from }),
            });

            string id = FollowupStatusOf(def);
            var chain = actor.GetStatus(id);
            float windowEnds = sim.Now + Mathf.Max(seconds, a.Stat(ActionStat.Recovery) / actor.EffectiveActionSpeed()) + def.ChainWindow;
            if (chain == null)
            {
                if (def.ChainFollowups > 0) sim.ApplyStatus(actor, new StatusEffect { Id = id, SourceId = actor.Id, ExpiresAt = windowEnds, Flags = StatusFlags.FollowupWindow }, actor);
                return;
            }
            chain.Stacks++;
            if (chain.Stacks >= def.ChainFollowups) sim.RemoveStatus(actor, id);
            else chain.ExpiresAt = windowEnds;
        }
    }

    /// <summary>
    /// Subduction (subduction): impales the target (a hit of this ability's impact, with no damage yet) and drags it into the void:
    /// both are VOIDED for the channel (ChannelSeconds) while the user carries it up to drag_distance toward what it guards
    /// (TerritoryRules) or, guarding nothing, away from the target's nearest friend. Then they come back, and the target takes the
    /// ability's damage and stun and is thrown DisplaceDistance up. A target that can't be VOIDED takes the hit where it stands.
    /// </summary>
    public class SubductionBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Channel; } }
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("drag_distance", 10f); } }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Voided; }
        public override bool ChannelLinks { get { return false; } }
        public override bool MovesTargets(ActionDefinition def) { return true; }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.Stat("drag_distance", Param(tip.Def, "drag_distance"));
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("knock_up", ActionStat.DisplaceDistance);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.Steps = 0;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            effects.Add(new AttackEffect
            {
                Source = a.Actor, TargetId = target.Id, Definition = a.Definition, FlatDamage = 0f, FlatStun = 0f, Tag = a.Tag,
                OnLanded = (s, t) => Drag(s, a, t),
            });
        }

        private void Drag(BattleSimulation sim, ActionInstance a, Unit target)
        {
            var actor = a.Actor;
            float seconds = a.Definition.ChannelSeconds;
            a.Steps = 1;
            // The channel's end brings them back; the void only outlasts it in case it never comes to that.
            if (!sim.Voids.Banish(target, seconds + 0.5f, actor)) { sim.CutChannel(actor, sim.Now); return; }
            sim.Voids.Begin(actor, seconds + 0.5f, actor);
            Vector3 way = Way(sim, actor, target);
            Vector3 gap = target.Position - actor.Position; gap.y = 0f;
            gap = (gap.sqrMagnitude > 1e-6f ? gap.normalized : Vector3.forward) * (actor.BodyRadius + target.BodyRadius + 0.3f);
            Vector3 to = sim.PhaseLanding(actor.Position, actor.Position + way.normalized * Mathf.Min(way.magnitude, Param(a.Definition, "drag_distance")));
            sim.SlideUnitTo(actor, to, seconds, to);
            sim.SlideUnitTo(target, to + gap, seconds, to);
        }

        /// <summary>Which way, and how far at most, it drags 'target'.</summary>
        private static Vector3 Way(BattleSimulation sim, Unit actor, Unit target)
        {
            var home = TerritoryRules.Guarded(sim, actor);
            Vector3 d;
            if (home != null)
            {
                d = home.Position - actor.Position; d.y = 0f;
                return d.normalized * Mathf.Max(0f, d.magnitude - home.BodyRadius - actor.BodyRadius - 1.5f);
            }
            Unit friend = null;
            float near = float.MaxValue;
            foreach (var u in sim.State.Units)
            {
                if (u == target || !u.IsAlive || u.Team != target.Team || u.IsMapObjective) continue;
                float away = (u.Position - target.Position).sqrMagnitude;
                if (away < near) { near = away; friend = u; }
            }
            d = friend != null ? target.Position - friend.Position : actor.Position - target.Position; d.y = 0f;
            return (d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward) * 1000f;
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            if (a.Steps == 0) sim.CutChannel(a.Actor, sim.Now);   // it missed
            return true;
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            if (a.Steps == 0) return;
            a.Steps = 0;
            var actor = a.Actor;
            var target = sim.GetUnit(a.TargetUnitId);
            sim.Voids.End(actor);
            if (target == null) return;
            sim.StopGlide(target);
            sim.Voids.End(target);
            if (broken || !actor.IsAlive || !target.IsAlive) return;
            float height = a.Stat(ActionStat.DisplaceDistance);
            sim.StrikeNow(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                Unerring = true, IgnoreRange = true, IgnoreCover = true,
                OnLanded = (s, t) => s.LiftUnit(t, height, actor),
            });
        }
    }
}
