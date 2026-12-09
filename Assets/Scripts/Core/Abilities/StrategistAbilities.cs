using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    // The Strategist: moves units about and folds them out of the world. Madness and Wrinkles Of Reality (status_spell,
    // teleport) are the Paradigm User's old ones. VOIDED, swaps and the way back across a threshold are BattleSimulation's (Void.cs).

    /// <summary>
    /// Scepter Of Tyranny (scepter): three linked abilities, one asset each, telling their stage by the 'stage' param (0, 1, 2).
    /// Each opens the next as it lands (ActionDefinition.LinkedAbilities; the later two RequiresLink), open until the user
    /// starts another ability (BattleSimulation.Recasts.cs). Scepter of Tyranny (0): blink the target to a picked point within
    /// DestinationRange of it (as Wrinkles Of Reality). Scepter of Neglect (1): 'haste' (x1.5) action speed for
    /// 'haste_seconds' (1.5s) and 'haste_weakpoints' (2) weakpoints. Scepter of Insanity (2): its TargetStatusesOnHit
    /// (MADNESS, with its LinkedAction to swing with), and the first stage goes on cooldown for 'final_cooldown'. On an ally or
    /// an enemy; each stage at any target.
    /// </summary>
    public class ScepterBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("stage", 0f);
                yield return new BehaviorParam("haste", 1.5f);
                yield return new BehaviorParam("haste_seconds", 1.5f);
                yield return new BehaviorParam("haste_weakpoints", 2f);
                yield return new BehaviorParam("final_cooldown", 2f);
            }
        }

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        /// <summary>0, 1 or 2: which stage 'def' is (its 'stage' param).</summary>
        public static int StageOf(ActionDefinition def) { return Mathf.Clamp(Mathf.RoundToInt(ActionBehaviors.Get("scepter").Param(def, "stage")), 0, 2); }

        /// <summary>A stage with a DestinationRange (the first) sends its target to a picked point.</summary>
        public override bool PicksDestination(BattleSimulation sim, Unit actor, ActionDefinition def) { return def.DestinationRange > 0f; }

        public override void Describe(AbilityTip tip)
        {
            var d = tip.Def;
            switch (StageOf(d))
            {
                case 0:
                    tip.Stat("blink", d.DestinationRange);
                    break;
                case 1:
                    tip.Stat("action_speed", Param(d, "haste"));
                    tip.Stat("duration", Param(d, "haste_seconds"));
                    tip.Stat("weakpoints", Param(d, "haste_weakpoints"));
                    break;
                default:
                {
                    float mad = 0f;
                    foreach (var s in d.TargetStatusesOnHit) if (s != null) mad = Mathf.Max(mad, s.Duration);
                    tip.Stat("status_duration", mad, "Madness");
                    tip.Stat("final_cooldown", Param(d, "final_cooldown"));
                    break;
                }
            }
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            int stage = StageOf(def);
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || !sim.InReach(actor, def, target)) return;
            switch (stage)
            {
                case 0:
                {
                    // To the picked point, no further than DestinationRange from where it stands. With no point picked (an AI's
                    // use), a random one.
                    float reach = def.DestinationRange;
                    Vector3 d = a.TargetPos - target.Position; d.y = 0f;
                    if (a.TargetPos == Vector3.zero)
                    {
                        float ang = sim.RandomValue() * Mathf.PI * 2f;
                        d = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * Mathf.Lerp(Mathf.Min(1.5f, reach), reach, sim.RandomValue());
                    }
                    if (d.magnitude > reach) d = d.normalized * reach;
                    if (reach > 0f) sim.TeleportUnit(target, sim.WalkablePointNear(target.Position + d, target.Position), actor);
                    break;
                }
                case 1:
                    sim.ApplyStatus(target, new StatusEffect
                    {
                        Id = StatusIds.Hastened, SourceId = actor.Id, ExpiresAt = sim.Now + Param(def, "haste_seconds") * actor.DurationScale(def),
                        Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, Param(def, "haste")) },
                    }, actor);
                    sim.Weakpoints.Add(target, Mathf.RoundToInt(Param(def, "haste_weakpoints")), target.Position - actor.Position, def.WeakpointSeconds, actor);
                    break;
                default:
                {
                    foreach (var spec in def.TargetStatusesOnHit)
                        if (spec != null && spec.AppliesToUnit(actor, target)) sim.ApplyStatus(target, spec.Create(sim.Now, actor.Id, def.LinkedAction, actor.DurationScale(def)), actor);
                    // The chain is done: its first stage (whatever links to this one, back to the start) waits out the cooldown.
                    float cooldown = Param(def, "final_cooldown");
                    var first = FirstStage(actor, def);
                    if (cooldown > 0f) actor.CooldownReadyAt[first.Id] = Mathf.Max(sim.Now + cooldown, actor.CooldownReadyAt.ContainsKey(first.Id) ? actor.CooldownReadyAt[first.Id] : 0f);
                    break;
                }
            }
            sim.EmitFx(actor, target, "scepter", def, target.Position, stage);
        }

        /// <summary>The ability 'def' is linked from, followed back to the start of the chain (one the unit has that links to it,
        /// and so on). 'def' itself if nothing links to it.</summary>
        public static ActionDefinition FirstStage(Unit actor, ActionDefinition def)
        {
            var at = def;
            for (int guard = 0; guard < 8; guard++)
            {
                var from = actor.Actions.Find(x => x != null && x != at && x.LinkedAbilities != null && x.LinkedAbilities.Contains(at));
                if (from == null) break;
                at = from;
            }
            return at;
        }
    }

    /// <summary>
    /// Spatial Chrysalis (chrysalis): VOIDs and stuns its target and channels (ChannelSeconds at most). When the channel ends, or is
    /// broken, the target comes back and is stunned for StunDuration.
    /// </summary>
    public class ChrysalisBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("status_duration", tip.Def.ChannelSeconds, "Voided");
            if (tip.V(ActionStat.StunDuration) > 0f) tip.StatOf("stun", ActionStat.StunDuration);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            a.Steps = target != null && sim.InReach(a.Actor, a.Definition, target) && sim.Voids.Banish(target, float.MaxValue, a.Actor, a.Definition.ChannelSeconds) ? 1 : 0;
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            return a.Steps > 0 && target != null && target.IsAlive && sim.IsVoided(target);   // nothing held: the channel is over
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (a.Steps > 0 && target != null && sim.IsVoided(target)) sim.Voids.End(target, a.Stat(ActionStat.StunDuration), a.Actor);
        }
    }

    /// <summary>
    /// Cross Beyond Thresholds (threshold): blink to a point and remember where you stood. While its SelfStatuses'
    /// BeyondThresholds lasts, taking damage or using a dash sends you back there and ends it.
    /// </summary>
    public class ThresholdBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser | AbilityRole.Escape; }
        public override bool MovesUser { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void Describe(AbilityTip tip) { }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                if (ctx.Subject != null && ctx.Amount > 0f && ctx.Other != ctx.Subject && ctx.Subject.GetState<ThresholdState>() != null) sim.Voids.ReturnAcrossThreshold(ctx.Subject);
            });
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                if (ctx.Subject == null || ctx.Action == null || ctx.Subject.GetState<ThresholdState>() == null) return;
                var b = ActionBehaviors.Get(ctx.Action.BehaviorId);
                if (b != null && b.Dashes) sim.Voids.ReturnAcrossThreshold(ctx.Subject);
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            if (u.IsRooted) return;
            Vector3 origin = u.Position;
            sim.TeleportUnit(u, a.TargetPos, u);
            var old = u.GetState<ThresholdState>();
            if (old != null) u.RemoveState(old);
            u.AddState(new ThresholdState { Origin = origin });
            sim.EmitFx(u, null, "threshold", a.Definition, origin);
        }
    }

    /// <summary>
    /// Stride In Unison (stride): blink to a point, taking every ally within AreaRadius along, each as far from you as it
    /// was. Transcended: enemies within it come too.
    /// </summary>
    public class StrideBehavior : ActionBehavior
    {
        public override bool MovesUser { get { return true; } }
        public override float GatherRadius(Unit actor, ActionDefinition def) { return actor.ActionStat(def, ActionStat.AreaRadius); }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }   // the allies it takes along
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void Describe(AbilityTip tip)
        {
            tip.StatOf("radius", ActionStat.AreaRadius);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            if (u.IsRooted) return;
            float radius = a.Stat(ActionStat.AreaRadius);
            Vector3 from = u.Position;
            Vector3 delta = a.TargetPos - from; delta.y = 0f;
            var along = sim.State.Units.Where(o => o != u && o.IsAlive && (o.Team == u.Team || a.Transcended) && sim.IsTargetableBy(o, u))
                                       .Where(o => { Vector3 d = o.Position - from; d.y = 0f; return d.magnitude <= radius + o.BodyRadius; }).ToList();
            sim.TeleportUnit(u, from + delta, u);
            Vector3 moved = u.Position - from; moved.y = 0f;   // where it really landed (the map's edge may have cut it short)
            foreach (var o in along) sim.TeleportUnit(o, o.Position + moved, u, true);
            sim.EmitFx(u, null, "stride", a.Definition, u.Position, radius, from);
        }
    }

    /// <summary>
    /// Supersede (supersede): swap where two units stand: its target and a second unit picked after it
    /// (UnitCommand.SecondTargetId), both within its range. Each swapped enemy gets WeakpointsOnTarget weakpoints; each
    /// ally its TargetStatusesOnHit (a burst of action speed).
    /// </summary>
    public class SupersedeBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override bool PicksSecondUnit(ActionDefinition def) { return true; }

        /// <summary>Can 'second' be the other unit of the swap? (Alive, not the first, one 'actor' can target, in range.)</summary>
        private static string SecondProblem(BattleSimulation sim, Unit actor, ActionDefinition def, Unit first, Unit second)
        {
            if (second == null || !second.IsAlive) return "pick a second unit to swap it with";
            if (second == first) return "pick two different units";
            if (second.Team != actor.Team && !sim.IsTargetableBy(second, actor)) return "can't target the second unit";
            if (!sim.InReach(actor, def, second)) return "the second unit is out of range";
            return null;
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            var first = sim.GetUnit(cmd.TargetUnitId);
            reason = first == null ? "needs a target" : SecondProblem(sim, actor, cmd.Action, first, sim.GetUnit(cmd.SecondTargetId));
            return reason == null;
        }

        public override void Describe(AbilityTip tip) { }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var first = sim.GetUnit(a.TargetUnitId);
            if (first == null || !first.IsAlive || !sim.InReach(actor, def, first)) return;
            var second = sim.GetUnit(a.SecondTargetId);
            if (SecondProblem(sim, actor, def, first, second) != null || !sim.SwapUnits(first, second, actor)) return;
            foreach (var u in new[] { first, second })
            {
                if (u.Team != actor.Team) { if (u != actor) sim.Weakpoints.AddOnTarget(actor, u, def); }
                foreach (var spec in def.TargetStatusesOnHit)
                    if (spec != null && spec.AppliesToUnit(actor, u)) sim.ApplyStatus(u, spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def)), actor);
            }
            sim.EmitFx(actor, first, "supersede", def, second.Position, 0f, first.Position);
        }
    }

    /// <summary>
    /// Mindmeld (mindmeld): every debuff on an ally (a status an enemy put on it: BattleSimulation.CleanseDebuffs) is gone,
    /// and if it is in its recovery, that is over at once. A stun is not a status: it stays.
    /// </summary>
    public class MindmeldBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip) { }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || target.Team != actor.Team || !sim.InReach(actor, def, target)) return;
            sim.CleanseDebuffs(target, actor);
            if (target.Phase == UnitPhase.Recovery) sim.EndRecoveryNow(target);
            sim.EmitFx(actor, target, "mindmeld", def, target.Position);
        }
    }

    /// <summary>
    /// Theory Of Displacement (displacement): two units, picked one after the other (UnitCommand.SecondTargetId), both
    /// within its range, are shoved toward each other, each up to DisplaceDistance (they stop when they meet). Transcended
    /// (TranscendStrain more strain): away from each other instead, each DisplaceDistance. Shoves, as a push is: off a
    /// ledge they fall, and Unstoppable or a Transcended Block holds them.
    /// </summary>
    public class DisplacementBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override bool PicksSecondUnit(ActionDefinition def) { return true; }
        public override bool MovesTargets(ActionDefinition def) { return true; }

        private static string SecondProblem(BattleSimulation sim, Unit actor, ActionDefinition def, Unit first, Unit second)
        {
            if (second == null || !second.IsAlive) return "pick a second unit";
            if (second == first) return "pick two different units";
            if (second.Team != actor.Team && !sim.IsTargetableBy(second, actor)) return "can't target the second unit";
            if (!sim.InReach(actor, def, second)) return "the second unit is out of range";
            return null;
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            var first = sim.GetUnit(cmd.TargetUnitId);
            reason = first == null ? "needs a target" : SecondProblem(sim, actor, cmd.Action, first, sim.GetUnit(cmd.SecondTargetId));
            return reason == null;
        }

        /// <summary>How high 'u' ends up if it flies, moved 'each' metres along the ground: on along the line between the two, or (toward
        /// each other) to the other's level, meeting halfway if both fly. No more than 'reach' up or down.</summary>
        private static float FlyerEnd(Unit u, Unit other, bool away, float each, float apart, float reach)
        {
            float y = u.Position.y, up = y - other.Position.y;
            if (!u.IsFlyer) return y;
            if (away) return y + each * up / Mathf.Max(0.01f, Vector3.Distance(u.Position, other.Position));
            float gap = (apart - u.BodyRadius - other.BodyRadius - BattleSimulation.StandingGap - 0.1f) / 2f;
            float closed = gap > 0.01f ? Mathf.Clamp01(each / gap) : 1f;
            return Mathf.MoveTowards(y, y - up * closed * (other.IsFlyer ? 0.5f : 1f), reach);
        }

        protected override void DescribeMovement(AbilityTip tip) { }

        public override void Describe(AbilityTip tip)
        {
            tip.StatOf("shove", ActionStat.DisplaceDistance);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var first = sim.GetUnit(a.TargetUnitId);
            if (first == null || !first.IsAlive || !sim.InReach(actor, def, first)) return;
            var second = sim.GetUnit(a.SecondTargetId);
            if (SecondProblem(sim, actor, def, first, second) != null) return;
            float reach = a.Stat(ActionStat.DisplaceDistance);
            Vector3 line = second.Position - first.Position; line.y = 0f;
            float apart = line.magnitude;
            Vector3 dir = apart > 1e-4f ? line / apart : Vector3.forward;
            // Toward: each closes up to its reach, meeting in the middle at the latest. Away: each goes its full reach.
            float each = a.Transcended ? reach : Mathf.Min(reach, Mathf.Max(0f, apart - first.BodyRadius - second.BodyRadius - BattleSimulation.StandingGap - 0.1f) / 2f);
            float high1 = FlyerEnd(first, second, a.Transcended, each, apart, reach), high2 = FlyerEnd(second, first, a.Transcended, each, apart, reach);
            if (each <= 0.01f && high1 == first.Position.y && high2 == second.Position.y) return;
            Vector3 a1 = first.Position, a2 = second.Position;
            Vector3 to1 = a1 + (a.Transcended ? -dir : dir) * each, to2 = a2 + (a.Transcended ? dir : -dir) * each;
            sim.PushUnit(first, sim.ClampShove(a1, to1), BattleSimulation.DisplaceDuration, actor, high1);
            sim.PushUnit(second, sim.ClampShove(a2, to2), BattleSimulation.DisplaceDuration, actor, high2);
            foreach (var u in new[] { first, second })
                if (u.Team != actor.Team) sim.Weakpoints.AddOnTarget(actor, u, def);
            sim.EmitFx(actor, first, "displacement", def, second.Position, a.Transcended ? 1f : 0f, a1);
        }
    }


    // ------------------------------------------------------------------ the directives
    // The Strategist's directives: abilities that set its allies (and foes) up rather than strike. Locus of Attention and
    // Unstable Axis lend their LinkedAction (a dash, a blink) to nearby squad allies through GrantSystem. Two-Fitted Warp is
    // warp; Fleuroe's Dynamis is summon_makina (The Fractal: MakinaAbilities.cs).

    /// <summary>
    /// Actualize (actualize): used on any unit, ally or enemy, within Range. It Unravels (BattleSimulation.UnravelUnit: its strain
    /// is reset and it is stunned for long), then gets the ability's TargetStatusesOnHit (a shield). No roll.
    /// </summary>
    public class ActualizeBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Support; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(actor, def, target)) return;
            sim.UnravelUnit(target, actor);
            foreach (var spec in def.TargetStatusesOnHit)
                if (spec != null && spec.AppliesToUnit(actor, target)) effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def)) });
            sim.EmitFx(actor, target, "actualize", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>
    /// Locus of Attention (locus): marks an enemy within Range with the ability's TargetStatusesOnHit (LOCUS). While the mark
    /// lasts, every squad ally within 'ally_radius' (10m) of the Strategist is lent its LinkedAction (a dash to the marked
    /// enemy: grant_dash), once each.
    /// </summary>
    public class LocusBehavior : StatusSpellBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("ally_radius", 10f); } }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Mark; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("ally_radius", Param(tip.Def, "ally_radius"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || target.Team == actor.Team || !sim.InReach(actor, def, target)) return;
            float seconds = 0f;
            foreach (var spec in def.TargetStatusesOnHit)
            {
                if (spec == null || !spec.AppliesToUnit(actor, target)) continue;
                var s = spec.Create(sim.Now, actor.Id, def.LinkedAction, actor.DurationScale(def));
                sim.ApplyStatus(target, s, actor);   // now, so the dash it lends has its mark to go to
                seconds = Mathf.Max(seconds, s.ExpiresAt - sim.Now);
            }
            if (def.LinkedAction != null && seconds > 0f)
                sim.Grants.Lend(actor, def, def.LinkedAction, actor, actor.Position, Param(def, "ally_radius"), seconds, target.Id,
                                () => target.IsAlive && MarkedBy(target, actor), true);
            sim.EmitFx(actor, target, "locus", def, target.Position, 0f, actor.Position);
        }

        /// <summary>Does 'u' carry 'strategist''s LOCUS?</summary>
        public static bool MarkedBy(Unit u, Unit strategist)
        {
            var s = u.GetStatus(StatusIds.Locus);
            return s != null && s.SourceId == strategist.Id;
        }
    }

    /// <summary>
    /// A lent dash to one enemy (grant_dash: Locus of Attention's): usable only on the enemy the grant names (GrantSystem.Grant.TargetId),
    /// at any distance within Range, it dashes its user up beside it through walls and cover (A Duet's dash). No hit.
    /// </summary>
    public class GrantDashBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        protected override void DescribeMovement(AbilityTip tip) { tip.StatOf("dash", ActionStat.Range); }

        public override string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            if (actor.IsRooted) return "immobilized";
            return sim.Grants.OnlyAt(actor, def, targetId) ? null : "only the marked enemy";
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || !sim.InReach(a.Actor, a.Definition, target)) return;
            DuetBehavior.DashBeside(sim, a.Actor, target);
        }
    }

    /// <summary>
    /// Unstable Axis (unstable_axis): a zone at the target point (an aura dome: AreaRadius, AuraSeconds, AuraAtTarget) in which
    /// every squad ally of the Strategist is lent its LinkedAction (an instant blink: blink), once each, while the zone lasts.
    /// </summary>
    public class UnstableAxisBehavior : AuraBehavior
    {
        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            base.OnResolve(sim, a, effects);
            var actor = a.Actor; var def = a.Definition;
            if (def.LinkedAction == null) return;
            Vector3 at = def.AuraAtTarget ? sim.Terrain.OnGround(a.TargetPos) : actor.Position;
            sim.Grants.Lend(actor, def, def.LinkedAction, def.AuraAtTarget ? null : actor, at, a.Stat(ActionStat.AreaRadius), def.AuraSeconds * actor.DurationScale(def), null, null, true);
        }
    }

    /// <summary>
    /// Dictation (dictation): a channel held on one of the squad's own Makina (not a map objective's): its TargetStatusesOnHit
    /// (HASTE) for as long as the Strategist channels (ChanneledStatusBehavior).
    /// </summary>
    public class DictationBehavior : ChanneledStatusBehavior
    {
        public override string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            var target = sim.GetUnit(targetId);
            return target != null && (!target.IsMakina || target.IsMapObjective || target.Team != actor.Team || target.SwayedFrom.HasValue) ? "only your own Makina" : null;
        }
    }

    /// <summary>
    /// Suppress Reality (suppress_reality): every unit within AreaRadius of the target point, on any side (its user too), is
    /// VOIDED and stunned for 'void_seconds' (2s: VoidSystem.Banish). No roll.
    /// </summary>
    public class SuppressRealityBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("void_seconds", 2f); } }
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("status_duration", Param(tip.Def, "void_seconds"), "VOID");
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            Vector3 at = sim.Terrain.OnGround(a.TargetPos);
            float radius = a.Stat(ActionStat.AreaRadius), seconds = Param(def, "void_seconds") * actor.DurationScale(def);
            foreach (var u in sim.State.Units.ToArray())
                if (u.IsAlive && BattleSimulation.FlatDistance(u.Position, at) <= radius + u.BodyRadius) sim.Voids.Banish(u, seconds, actor);
            sim.EmitFx(actor, null, "suppress_reality", def, at, radius);
        }
    }

    /// <summary>
    /// Compression (compression): puts the ability's TargetStatusesOnHit (DENSITY: StatusFlags.HeavyAbilities) on any unit. Its
    /// holder's next ability that deals damage (a Dash aside) spends it: it winds up 'windup_increase' (+50%) longer, and each
    /// of its hits lands as a Heavy impact dealing 'damage_bonus' (+50%) more (DensityState, until the holder's next ability).
    /// </summary>
    public class CompressionBehavior : StatusSpellBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("damage_bonus", 0.5f); yield return new BehaviorParam("windup_increase", 0.5f); }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("damage_amp", Param(tip.Def, "damage_bonus"));
            tip.Stat("windup_increase", Param(tip.Def, "windup_increase"));
        }

        /// <summary>The ability whose hits DENSITY made Heavy, on its user until its next ability starts.</summary>
        private class DensityState : ControlState { public ActionDefinition Action; public ActionDefinition From; }

        /// <summary>Does 'def' spend DENSITY: an ability that deals damage, not a move.</summary>
        private static bool Spends(Unit u, ActionDefinition def)
        {
            return def != null && u.ActionStat(def, ActionStat.Damage) > 0f && !ActionBehaviors.Get(def.BehaviorId).CountsAsMove;
        }

        private static StatusEffect DensityOf(Unit u) { return u != null ? u.GetStatus(StatusIds.Density) : null; }

        public override void Attach(BattleSimulation sim)
        {
            var h = sim.Hooks;
            h.WindupScale.Add((s, c) =>
            {
                var d = DensityOf(c.Actor);
                if (d != null && d.FromAction != null && Spends(c.Actor, c.Def)) c.Scale *= 1f + Param(d.FromAction, "windup_increase");
            });
            h.AbilityStarted.Add((s, c) =>
            {
                var u = c.Unit;
                if (ActionBehaviors.Get(c.Def.BehaviorId).CountsAsMove) return;   // a Dash keeps both the status and the last ability's hits
                u.RemoveState<DensityState>();
                var d = DensityOf(u);
                if (d == null || !Spends(u, c.Def)) return;
                s.RemoveStatus(u, d);
                if (d.FromAction != null) u.AddState(new DensityState { Action = c.Def, From = d.FromAction });
            });
            sim.AddHitRule(HitStage.Aiming, (s, hit) =>
            {
                var st = hit.Source != null ? hit.Source.GetState<DensityState>() : null;
                if (st != null && st.Action == hit.Definition && hit.Effect != null) hit.Effect.Heavy = true;
            });
            sim.AddHitRule(HitStage.Damage, (s, hit) =>
            {
                var st = hit.Source != null ? hit.Source.GetState<DensityState>() : null;
                if (st != null && st.Action == hit.Definition) hit.DamageMultiplier *= 1f + Param(st.From, "damage_bonus");
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(actor, def, target)) return;
            foreach (var spec in def.TargetStatusesOnHit)
            {
                if (spec == null || !spec.AppliesToUnit(actor, target)) continue;
                var s = spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def));
                if (s.Id == StatusIds.Density) s.FromAction = def;   // its numbers are this ability's
                effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = s });
            }
            sim.EmitFx(actor, target, "compression", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>
    /// Two-Fitted Warp (warp): Wrinkles of Reality's teleport (TeleportBehavior: the target to the picked point, within
    /// DestinationRange of it), and the target takes the ability's StrainOnTarget.
    /// </summary>
    public class WarpBehavior : TeleportBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (tip.Def.DestinationRange > 0f) tip.Stat("teleport", tip.Def.DestinationRange);
            DescribeStrainOnTarget(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(a.Actor, a.Definition, target)) return;
            base.OnResolve(sim, a, effects);
            StrainTarget(sim, a, target);
        }
    }

    // ------------------------------------------------------------------ the works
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
