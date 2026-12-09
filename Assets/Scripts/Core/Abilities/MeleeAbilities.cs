using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // Melee Fighter abilities that need rules beyond data. The rest are plain data:
    //   Evasive Strike - basic_attack with an "evasive" dodge status applied on windup.
    //   Battle Trance  - self_buff: relieves strain (negative StrainOnSelf) and grants the "trance" status Final Cut requires.
    //   Wrath          - self_buff: the "wrath" status (StrainCostMult 0, DamageDealtMult, ForbidsActions block + battle_trance);
    //                    the trance forbids wrath in turn.
    //   Strain relief on dodge - passive, see Passives.

    /// <summary>
    /// Chain attack (chain_attack): a plain attack that can be used ChainFollowups more times in a row on the same target.
    /// Each use opens (or extends) a window, the "<id>_chain" status aimed at that target, through the recovery and
    /// ChainWindow seconds after. Inside it, using it on that target again ignores its cooldown and costs ChainCostMultiplier
    /// of its strain, until the follow-ups run out. Using it on someone else starts a fresh chain at full price (off
    /// cooldown only). Flickershots; Rapid Slices is one with fixed numbers.
    /// </summary>
    public class ChainAttackBehavior : BasicAttackBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Chain; }

        protected virtual int Followups(ActionDefinition def) { return def.ChainFollowups; }
        protected virtual float CostMultiplier(ActionDefinition def) { return def.ChainCostMultiplier; }
        protected virtual float Window(ActionDefinition def) { return def.ChainWindow; }
        public virtual string ChainStatus(ActionDefinition def) { return def.Id + "_chain"; }

        /// <summary>Would the next use on 'targetId' (on anyone, if null) be a follow-up?</summary>
        public bool InChain(Unit actor, ActionDefinition def, string targetId)
        {
            var chain = actor.GetStatus(ChainStatus(def));
            return chain != null && chain.Stacks < Followups(def) && (targetId == null || chain.TargetId == targetId);
        }

        public override float StrainCost(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            return targetId != null && InChain(actor, def, targetId) ? actor.ActionStat(def, ActionStat.StrainOnSelf) * CostMultiplier(def) : actor.ActionStat(def, ActionStat.StrainOnSelf);
        }

        public override bool IgnoresCooldown(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return InChain(actor, def, targetId); }

        public override string FollowupStatusOf(ActionDefinition def) { return ChainStatus(def); }
        public override bool FollowupStillOpen(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return targetId != null && InChain(actor, def, targetId); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            base.OnResolve(sim, a, effects);
            if (a.IsFree) return;
            var actor = a.Actor;
            var def = a.Definition;
            string id = ChainStatus(def);
            float windowEnds = sim.Now + actor.ActionStat(def, ActionStat.Recovery) / actor.EffectiveActionSpeed() + Window(def);
            var chain = actor.GetStatus(id);
            if (chain == null || chain.TargetId != a.TargetUnitId)
            {
                if (Followups(def) > 0) sim.ApplyStatus(actor, new StatusEffect { Id = id, SourceId = actor.Id, TargetId = a.TargetUnitId, ExpiresAt = windowEnds, Flags = StatusFlags.FollowupWindow }, actor);
                return;
            }
            chain.Stacks++;
            if (chain.Stacks >= Followups(def)) sim.RemoveStatus(actor, id);
            else chain.ExpiresAt = windowEnds;
        }
    }

    /// <summary>
    /// Rapid Slices: a quick melee hit and a follow-up ability (Space re-casts it): a chain attack of MaxFollowups more
    /// slices at followup_cost of the strain ("rapid_chain"), its own Params rather than its asset's chain fields.
    /// </summary>
    public class RapidSlicesBehavior : ChainAttackBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("follow_ups", Param(tip.Def, "followups"));
            tip.Stat("follow_up_cost", Param(tip.Def, "followup_cost"));
            tip.Stat("follow_up_window", Param(tip.Def, "followup_window"));
        }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("followups", 4f);
                yield return new BehaviorParam("followup_cost", 0.5f);
                yield return new BehaviorParam("followup_window", 1.5f);   // seconds after recovery ends
            }
        }

        protected override int Followups(ActionDefinition def) { return Mathf.RoundToInt(Param(def, "followups")); }
        protected override float CostMultiplier(ActionDefinition def) { return Param(def, "followup_cost"); }
        protected override float Window(ActionDefinition def) { return Param(def, "followup_window"); }
        public override string ChainStatus(ActionDefinition def) { return StatusIds.RapidChain; }
        // Rapid Slices has no cooldown to skip.
        public override bool IgnoresCooldown(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return false; }
    }

    /// <summary>
    /// Steady Strikes: a deliberate melee strike. Transcended (hold its button; ActionDefinition.TranscendStrain extra
    /// strain) it is the empowered blow: transcend_accuracy more hit chance (80% -> 100%) and it pierces transcend_pierce
    /// of block (its Params).
    /// </summary>
    public class SteadyStrikesBehavior : BasicAttackBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (!tip.Def.CanTranscend) return;
            tip.Stat("transcend_accuracy", Param(tip.Def, "transcend_accuracy"));
            tip.Stat("transcend_pierce", Param(tip.Def, "transcend_pierce"));
        }

        public override float PreviewAccuracyBonus(ActionDefinition def, bool transcended) { return transcended ? Param(def, "transcend_accuracy") : 0f; }

        public const string EmpoweredTag = "steady_empowered";

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("transcend_accuracy", 0.2f);
                yield return new BehaviorParam("transcend_pierce", 0.25f);
            }
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            if (a.Transcended) a.Tag = EmpoweredTag;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            bool empowered = a.Tag == EmpoweredTag;
            effects.Add(new AttackEffect
            {
                Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                AccuracyBonus = empowered ? Param(a.Definition, "transcend_accuracy") : 0f,
                BlockPierceBonus = empowered ? Param(a.Definition, "transcend_pierce") : 0f,
            });
        }
    }

    /// <summary>
    /// Final Cut (shown as Certainty): usable any time, and keeps Battle Trance or Wrath if they are up. Execute: damage grows
    /// with the target's missing health, up to double. A kill extends the trance or Wrath, if one is up, by kill_extends seconds.
    /// </summary>
    public class FinalCutBehavior : ActionBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("kill_extends", Param(tip.Def, "kill_extends"));
        }

        public const string PrimaryTag = "final_cut";

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("kill_extends", 3f); } }
        private static readonly string[] Extends = { StatusIds.Trance, StatusIds.Wrath };

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Killed, ctx =>
            {
                var attacker = ctx.Other;
                if (ctx.Tag != PrimaryTag || attacker == null || !attacker.IsAlive) return;
                foreach (var id in Extends)
                {
                    var status = attacker.GetStatus(id);
                    if (status == null) continue;
                    var extended = status.Copy();
                    extended.ExpiresAt += Param(ctx.Action, "kill_extends");
                    sim.ApplyStatus(attacker, extended, attacker);   // refresh: same status, later end
                }
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            float missing = 1f - Mathf.Clamp01(target.Health / Mathf.Max(1f, target.MaxHealth));
            effects.Add(new AttackEffect
            {
                Source = a.Actor, TargetId = target.Id, Definition = a.Definition,
                DamageMultiplier = a.DamageMultiplier * (1f + missing),
                Tag = a.Tag ?? PrimaryTag,
            });
        }
    }

    /// <summary>
    /// Phantom Strike: dash to the target (Range is the reach of the dash) and slash it, marking it (TargetStatusesOnHit).
    /// The dash phases through walls and cover: it lands beside the target on the target's side of anything in between
    /// (clamped outward from the target, so it never ends up inside a wall).
    /// </summary>
    public class PhantomStrikeBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Opener; }

        public override bool MovesUser { get { return true; } }   // not while airborne
        public override bool Dashes { get { return true; } }      // a CRIPPLED unit can't

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("strike_reach", 2f);   // the slash lands if the dash ends this close
                yield return new BehaviorParam("grounds_user", 0f);   // 1: a user that flies comes down with it, and no longer flies (Intrepid Advance)
            }
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor;
            Vector3 from = target.Position - actor.Position; from.y = 0f;
            from = from.sqrMagnitude > 1e-6f ? from.normalized : Vector3.forward;
            Vector3 beside = target.Position - from * (actor.BodyRadius + target.BodyRadius + 0.3f);
            Vector3 landed = sim.Paths.ClampDash(target.Position, beside);   // from the target out: walls between don't matter
            if (Param(a.Definition, "grounds_user") > 0f) sim.Flights.Land(actor);
            sim.SlideUnitTo(actor, landed, BattleSimulation.DashDuration, target.Position);
            sim.FollowDuringGlide(actor, target);   // a target on the move is still caught
            if (Vector3.Distance(landed, target.Position) > Param(a.Definition, "strike_reach")) return;
            effects.Add(new AttackEffect { Source = actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true });
        }
    }

    /// <summary>
    /// Fatebreak: usable any time; used in Trance or Wrath, it ends that state as it lands. While it winds up the target is
    /// heavily slowed (TargetStatusesDuringWindup, "fated"); then a massive blow that knocks the target DisplaceDistance
    /// straight back (off ledges too, like Bash, but no wall bonus). Wrath's extra damage counts: it is taken as the blow lands.
    /// </summary>
    public class FatebreakBehavior : ActionBehavior
    {
        private static readonly string[] Ends = { StatusIds.Trance, StatusIds.Wrath };

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target != null && target.IsAlive)
            {
                Vector3 dir = target.Position - a.Actor.Position; dir.y = 0f;
                dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
                Vector3 landed = sim.ClampShove(target.Position, target.Position + dir * a.Stat(ActionStat.DisplaceDistance));
                effects.Add(new AttackEffect
                {
                    Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                    HasPush = a.Stat(ActionStat.DisplaceDistance) > 0f, PushTo = landed,
                });
            }
        }

        // The state it was used in is spent as it lands, after the blow has taken Wrath's bonus.
        public override IEnumerable<string> StatusesSpentOnResolve(ActionDefinition def) { return Ends; }
    }

    /// <summary>
    /// Mesmerize: the "mesmerized" status (a big dodge bonus, SelfStatuses). The first attack dodged while it lasts ends it
    /// and blinks the Fighter to the attacker for CounterStrikes rapid strikes (the LinkedAction), see
    /// BattleSimulation.StartMesmerCounter. That replaces the usual dodge dash.
    /// </summary>
    public class MesmerizeBehavior : SelfBuffBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("counter_strikes", CounterStrikes);
        }

        public const int CounterStrikes = 4;

        public override void Attach(BattleSimulation sim)
        {
            // Its stance counters (StatusFlags.Counters): the first attack on it is met by the counter, never left to a dodge.
            sim.Triggers.Subscribe(TriggerType.Countered, ctx =>
            {
                var stance = ctx.Subject.GetStatus(StatusIds.Mesmerized);
                if (stance == null || stance.LinkedAction == null || ctx.Other == null || !ctx.Other.IsAlive) return;
                sim.RemoveStatus(ctx.Subject, StatusIds.Mesmerized);
                sim.StartMesmerCounter(ctx.Subject, ctx.Other, stance.LinkedAction, CounterStrikes);
            });
        }
    }

    /// <summary>
    /// A Million Cuts (flurry): dash to the target like Phantom Strike (Range is the dash's reach), then channel
    /// (ChannelSeconds): 'strikes' (15) hits spread over it, each its own hit for the ability's Damage and stun. A channel
    /// can't be cancelled by orders; damage on the user still breaks it. Ends with its recovery once the strikes are in,
    /// at once if the dash didn't reach (strike_reach) or the target falls. Before every cut after the first the user
    /// blinks to a random spot around the target, at striking distance.
    /// </summary>
    public partial class FlurryBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Opener; }

        public override bool Dashes { get { return true; } }      // a CRIPPLED unit can't
        public override bool MovesUser { get { return true; } }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("strikes", 15f); yield return new BehaviorParam("strike_reach", 2f); }
        }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip, "damage_per_hit", "stun_per_hit");
            tip.Stat("strikes", Param(tip.Def, "strikes"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.Steps = -1;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor;
            Vector3 from = target.Position - actor.Position; from.y = 0f;
            from = from.sqrMagnitude > 1e-6f ? from.normalized : Vector3.forward;
            Vector3 beside = target.Position - from * (actor.BodyRadius + target.BodyRadius + 0.3f);
            Vector3 landed = sim.Paths.ClampDash(target.Position, beside);
            sim.SlideUnitTo(actor, landed, BattleSimulation.DashDuration, target.Position);
            sim.FollowDuringGlide(actor, target);   // a target on the move is still caught
            if (Vector3.Distance(landed, target.Position) > Param(a.Definition, "strike_reach")) return;
            a.Steps = 0;
            a.NextStepAt = sim.Now + BattleSimulation.DashDuration;   // the first cut as it arrives
        }

        public override bool ChannelLinks { get { return false; } }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            int strikes = Mathf.Max(1, Mathf.RoundToInt(Param(a.Definition, "strikes")));
            if (a.Steps < 0 || target == null || !target.IsAlive) { sim.CutChannel(a.Actor, sim.Now); return true; }
            float interval = Mathf.Max(BattleSimulation.TickLength, (a.Definition.ChannelSeconds - BattleSimulation.DashDuration) / strikes);
            while (a.Steps < strikes && sim.Now + 1e-4f >= a.NextStepAt && target.IsAlive)
            {
                if (a.Steps > 0) BlinkAround(sim, a.Actor, target);
                sim.StrikeNow(new AttackEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true });
                a.Steps++;
                a.NextStepAt += interval;
            }
            if (a.Steps >= strikes) sim.CutChannel(a.Actor, sim.Now);
            return true;
        }
    }

    public partial class FlurryBehavior
    {
        /// <summary>Blink 'actor' to a random point around 'target', just outside both bodies (the battle's seeded random).</summary>
        private static void BlinkAround(BattleSimulation sim, Unit actor, Unit target)
        {
            float angle = sim.RandomValue() * Mathf.PI * 2f;
            Vector3 dir = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            Vector3 spot = target.Position + dir * (actor.BodyRadius + target.BodyRadius + 0.3f);
            sim.TeleportUnit(actor, sim.WalkablePointNear(spot, target.Position), actor);
        }
    }

    /// <summary>
    /// The Endless Hunt (hunt): a long windup on any enemy in Range, seen or not (PiercesTerrain), that slows the target
    /// while it lasts (TargetStatusesDuringWindup: Fated), then a blink to its side.
    /// </summary>
    public class HuntBehavior : ActionBehavior
    {
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }

        public override bool MovesUser { get { return true; } }

        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || actor.IsRooted) return;
            Vector3 from = target.Position - actor.Position; from.y = 0f;
            from = from.sqrMagnitude > 1e-6f ? from.normalized : Vector3.forward;
            Vector3 beside = target.Position - from * (actor.BodyRadius + target.BodyRadius + 0.3f);
            sim.TeleportUnit(actor, sim.WalkablePointNear(beside, target.Position), actor);
        }
    }

    // ------------------------------------------------------------------ Fighter: Unleashed Impact, Axe, Ruin, Mindscorching Kinesion, Measured Extension

    /// <summary>
    /// Unleashed Impact (unleashed_impact): a charge (IsCharge) released toward a point. Every enemy in the line in front of
    /// the user (Range long, LineWidth wide) is hit, its damage growing from x1 to ChargeDamageMultiplier with the charge (the
    /// stun stays as it is), and knocked DisplaceDistance straight away from the user (off ledges too, like Fatebreak).
    /// </summary>
    public class UnleashedImpactBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool MovesTargets(ActionDefinition def) { return true; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            Vector3 ahead = a.TargetPos - actor.Position; ahead.y = 0f;
            ahead = ahead.sqrMagnitude > 1e-6f ? ahead.normalized : Vector3.forward;
            float push = a.Stat(ActionStat.DisplaceDistance);
            float mult = a.DamageMultiplier * Mathf.Lerp(1f, def.ChargeDamageMultiplier, a.Charge);
            foreach (var u in sim.UnitsInArea(actor, def, a.TargetPos))
            {
                Vector3 away = u.Position - actor.Position; away.y = 0f;
                away = away.sqrMagnitude > 1e-6f ? away.normalized : ahead;
                effects.Add(new AttackEffect
                {
                    Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = mult, Tag = a.Tag, IgnoreRange = true, IgnoreCover = true,
                    HasPush = push > 0f, PushTo = sim.ClampShove(u.Position, u.Position + away * push),
                });
            }
        }
    }

    /// <summary>
    /// Axe (axe): once the windup is over the user blinks straight above the target enemy ('height' up, 5m) and hangs there
    /// for the channel (ChannelSeconds with LandsAfterChannel: the slam's delay), then crashes down onto the spot below
    /// (Crash Down's landing, in 'fall_seconds'), hitting every enemy within AreaRadius of it. Damage while it hangs knocks it
    /// out of the air (a hover's rule), and the slam with it.
    /// </summary>
    public class AxeBehavior : CrashDownBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("blink", ActionStat.Range);
            tip.Stat("blink_height", Param(tip.Def, "height"));
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a) { }   // no leap: it blinks once the windup is over

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            if (a.Steps > 0) return true;
            a.Steps = 1;
            var actor = a.Actor;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return false;
            Vector3 below = sim.Terrain.OnGround(target.Position);
            a.TargetPos = below;   // where it comes down
            sim.TeleportUnit(actor, below, actor);   // beside the target, as near the spot as there is room
            float hang = Mathf.Max(BattleSimulation.TickLength, a.Definition.ChannelSeconds);
            a.OwnsHover = sim.HoverUnit(actor, actor.Position + Vector3.up * Param(a.Definition, "height"), float.MaxValue, null, BattleSimulation.TickLength, hang);
            return a.OwnsHover;
        }
    }

    /// <summary>
    /// A melee strike that follows itself up (auto_strikes): after its first hit the user channels (ChannelSeconds is only a
    /// cap) and strikes the same target again, each follow-up taking the ability's own recovery and windup: 'followups' more
    /// times (Measured Extension: 2), or, with 'while_stunned' 1, for as long as the target is stunned as each follow-up
    /// starts to wind up, with no limit (Ruin). It ends when they run out or the target falls or gets out of reach. A stun
    /// on the user ends it; damage doesn't (ChannelIgnoresDamage).
    /// </summary>
    public class AutoStrikeBehavior : BasicAttackBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Channel; } }
        public override bool ChannelLinks { get { return false; } }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("followups", 2f);
                yield return new BehaviorParam("while_stunned", 0f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (Param(tip.Def, "while_stunned") > 0f) tip.Text("follow_ups", GameText.Get("tip.while_stunned", "while the target is stunned"));
            else tip.Stat("follow_ups", Param(tip.Def, "followups"));
        }

        /// <summary>Runs on each of its hits that lands (the first one too): Ruin's FRACTURE.</summary>
        protected virtual void OnStrikeLanded(BattleSimulation sim, Unit actor, Unit target, ActionDefinition def) { }

        private AttackEffect Strike(ActionInstance a, Unit target)
        {
            var actor = a.Actor; var def = a.Definition;
            return new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                OnLanded = (s, t) => OnStrikeLanded(s, actor, t, def),
            };
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.Steps = 0;   // even: waiting for a follow-up's windup to start; odd: for that follow-up's strike
            a.NextStepAt = sim.Now + a.Stat(ActionStat.Recovery) / a.Actor.EffectiveActionSpeed();
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) { a.Steps = -1; return; }
            effects.Add(Strike(a, target));
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (a.Steps < 0 || target == null || !target.IsAlive) { sim.CutChannel(actor, sim.Now); return true; }
            float speed = actor.EffectiveActionSpeed();
            bool whileStunned = Param(def, "while_stunned") > 0f;
            int limit = Mathf.RoundToInt(Param(def, "followups"));
            while (sim.Now + 1e-4f >= a.NextStepAt)
            {
                if (a.Steps % 2 == 0)
                {
                    // A follow-up would start winding up now: does it?
                    bool more = whileStunned ? target.Phase == UnitPhase.Stunned : a.Steps / 2 < limit;
                    if (!more || !sim.InReach(actor, def, target)) { a.Steps = -1; sim.CutChannel(actor, sim.Now); return true; }
                    a.Steps++;
                    a.NextStepAt += a.Stat(ActionStat.Windup) / speed;
                    continue;
                }
                sim.StrikeNow(Strike(a, target));
                a.Steps++;
                a.NextStepAt += a.Stat(ActionStat.Recovery) / speed;
                if (!target.IsAlive) { a.Steps = -1; sim.CutChannel(actor, sim.Now); return true; }
            }
            return true;
        }
    }

    /// <summary>
    /// Ruin (ruin): an auto_strikes melee hit (while_stunned) that lodges a stack of FRACTURE in what it lands on. The next
    /// Heavy hit on a FRACTURED unit, from anyone, deals 'fracture_bonus' (10%) more damage per stack and spends them all.
    /// </summary>
    public class RuinBehavior : AutoStrikeBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                foreach (var p in base.Parameters) yield return p;
                yield return new BehaviorParam("fracture_bonus", 0.1f);
            }
        }

        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Fracture; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("fracture_bonus", Param(tip.Def, "fracture_bonus"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.AddHitRule(HitStage.Damage, (s, hit) =>
            {
                if (hit.Impact != ImpactType.Heavy) return;
                var st = hit.Target.GetStatus(StatusIds.Fracture);
                if (st == null) return;
                if (st.Stacks > 0) hit.DamageMultiplier *= 1f + st.Stacks * (st.LinkedAction != null ? Param(st.LinkedAction, "fracture_bonus") : 0.1f);
                s.RemoveStatus(hit.Target, st);
            });
        }

        protected override void OnStrikeLanded(BattleSimulation sim, Unit actor, Unit target, ActionDefinition def)
        {
            var st = target.GetStatus(StatusIds.Fracture);
            if (st == null)
            {
                st = new StatusEffect { Id = StatusIds.Fracture, SourceId = actor.Id, ExpiresAt = BattleSimulation.UntimedStatus, LinkedAction = def };
                sim.ApplyStatus(target, st, actor);
            }
            else st.LinkedAction = def;   // the latest Ruin's numbers count
            sim.SetStacks(target, st, st.Stacks + 1);
        }
    }

    /// <summary>
    /// Mindscorching Kinesion (mindscorch): an extremely powerful melee strike. As its windup starts the user pays for it:
    /// one of its abilities, picked at random, is burned out for the rest of the battle (MINDSCORCHED forbids it), and so is
    /// one of its Etchings (EtchingSuppression). Never this ability, nor the basic attack, Block (or a guard in its place),
    /// Dash or Vault, nor what is already gone. With nothing left to take, that part is skipped.
    /// </summary>
    public class MindscorchBehavior : BasicAttackBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Mindscorched; }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            if (a.IsFree) return;
            var u = a.Actor;
            var burned = BurnAbility(sim, u, a.Definition);
            var slots = EtchingSuppression.Slots(u);
            string etching = slots.Count > 0 ? EtchingSuppression.Suppress(sim, u, slots[Pick(sim, slots.Count)]) : null;
            if (burned != null || etching != null) sim.EmitFx(u, null, "mindscorch", a.Definition, u.Position);
        }

        private static int Pick(BattleSimulation sim, int count) { return Mathf.Min(count - 1, (int)(sim.RandomValue() * count)); }

        /// <summary>Has 'u' had 'actionId' burned out (its MINDSCORCHED status forbids it)? The orders panel shows it red.</summary>
        public static bool Burned(Unit u, string actionId)
        {
            var s = u != null ? u.GetStatus(StatusIds.Mindscorched) : null;
            return s != null && s.ForbidsActions != null && s.ForbidsActions.Contains(actionId);
        }

        /// <summary>Burn out one of 'u's abilities at random: the one taken, or null if none is left to take.</summary>
        private static ActionDefinition BurnAbility(BattleSimulation sim, Unit u, ActionDefinition self)
        {
            var scorched = u.GetStatus(StatusIds.Mindscorched);
            var pool = new List<ActionDefinition>();
            foreach (var x in u.Actions)
            {
                if (x == null || x == self || x.Id == u.BasicAttackId || x.RequiresLink || u.TemporaryActions.Contains(x.Id)) continue;
                var b = ActionBehaviors.Get(x.BehaviorId);
                if (b.TakesBlockSlot || x.BehaviorId == "dash" || x.BehaviorId == "vault") continue;
                if (scorched != null && scorched.ForbidsActions != null && scorched.ForbidsActions.Contains(x.Id)) continue;
                if (pool.Exists(p => p.Id == x.Id)) continue;
                pool.Add(x);
            }
            if (pool.Count == 0) return null;
            var burned = pool[Pick(sim, pool.Count)];
            var next = scorched != null ? scorched.Copy() : new StatusEffect { Id = StatusIds.Mindscorched, SourceId = u.Id, ExpiresAt = BattleSimulation.UntimedStatus };
            next.ForbidsActions = scorched != null && scorched.ForbidsActions != null ? new List<string>(scorched.ForbidsActions) : new List<string>();
            next.ForbidsActions.Add(burned.Id);
            sim.ApplyStatus(u, next, u);   // replaces the last one: the same status, one more ability burned out
            return burned;
        }
    }
}
