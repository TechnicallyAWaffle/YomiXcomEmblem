using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // The Duelist: opens weakpoints with its blade and darts in and out. Finite Blade and Incoherency are plain
    // basic_attacks with WeakpointsOnTarget.

    /// <summary>
    /// Gouge (gouge): dash Range along the aimed line, hitting every enemy on it (the ability's line: LineWidth). Each hit
    /// breaks BreaksWeakpoints of its weakpoints, from any side.
    /// </summary>
    public class GougeBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            if (actor.IsRooted) return;
            Vector3 dir = a.TargetPos - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            Vector3 end = sim.PhaseLanding(actor.Position, actor.Position + dir * a.Stat(ActionStat.Range));   // through walls and cover
            foreach (var u in sim.UnitsInArea(actor, def, actor.Position + dir * a.Stat(ActionStat.Range)))
                effects.Add(new AttackEffect { Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true, IgnoreCover = true });
            sim.SlideUnitTo(actor, end, BattleSimulation.DashDuration, end);
        }
    }

    /// <summary>
    /// Sever (recursive_severance): a slash that links to itself (ActionDefinition.LinkedAbilities). Each use in an unbroken
    /// linked run (any target; walking and dashing don't break it, any other ability does) deals 'amp' (0.25: +25%) more
    /// damage and costs that much more strain than the first, added up per use (Unit.LinkDepth).
    /// </summary>
    public class RecursiveSeveranceBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("amp", 0.25f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike | AbilityRole.Chain; }

        /// <summary>How deep in a linked run the next use would be: 0 for a fresh one.</summary>
        public static int Depth(BattleSimulation sim, Unit actor, ActionDefinition def)
        {
            return sim != null && sim.LinkedOpenFor(actor, def) ? actor.LinkDepth + 1 : 0;
        }

        public override float StrainCost(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            return actor.ActionStat(def, ActionStat.StrainOnSelf) * (1f + Param(def, "amp") * Depth(sim, actor, def));
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("amp", Param(tip.Def, "amp"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            float more = 1f + Param(a.Definition, "amp") * (a.IsFree ? 0 : a.LinkDepth);
            for (int i = first; i < effects.Count; i++)
            {
                var atk = effects[i] as AttackEffect;
                if (atk != null) atk.DamageMultiplier *= more;
            }
        }
    }

    /// <summary>
    /// Monostep (quick_dash): dash up to Range toward a point, at dodge speed. Its SelfStatuses (a burst of move speed) come
    /// with it. Abilities that dash and do more derive from it (Graze The Precipice).
    /// </summary>
    public class QuickDashBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Escape; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            if (u.IsRooted) return;
            Vector3 d = a.TargetPos - u.Position; d.y = 0f;
            float reach = a.Stat(ActionStat.Range);
            if (d.magnitude > reach) d = d.normalized * reach;
            sim.PhaseDashTo(u, u.Position + d, BattleSimulation.DashDuration);   // through walls and cover
        }
    }

    /// <summary>
    /// Graze The Precipice (graze): a quick dash; every other ability's cooldown is over. Its WeakpointsOnSelf are the price.
    /// </summary>
    public class GrazeBehavior : QuickDashBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            if (u.IsRooted) return;
            base.OnResolve(sim, a, effects);
            foreach (var id in new List<string>(u.CooldownReadyAt.Keys))
                if (id != a.Definition.Id && u.CooldownReadyAt[id] > sim.Now) u.CooldownReadyAt[id] = sim.Now;
        }
    }

    /// <summary>
    /// A Duet (duet): dash to an enemy within Range and strike it. If the strike breaks a weakpoint, the ability's cooldown
    /// is over at once.
    /// </summary>
    public class DuetBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser | AbilityRole.Strike; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (!sim.DashStillGoes(actor, def, target)) return;
            if (!DashBeside(sim, actor, target)) return;
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true,
                AfterHit = (s, hit) => { if (hit.WeakpointsBroken > 0) actor.CooldownReadyAt.Remove(def.Id); },
            });
        }

        /// <summary>Dash 'actor' up to 'target', stopping at arm's length on the side it comes from, straight through walls and
        /// cover (BattleSimulation.PhaseDashBeside). False: it can't dash (IMMOBILIZED since it set out) and isn't beside it already.</summary>
        public static bool DashBeside(BattleSimulation sim, Unit actor, Unit target)
        {
            if (actor.IsRooted) return IsBeside(actor, target);
            sim.PhaseDashBeside(actor, target, BattleSimulation.DashDuration);
            return true;
        }

        private const float ArmsLength = 1f;   // between their bodies: close enough to strike without the dash

        /// <summary>Is 'actor' at arm's length from 'target' where it stands?</summary>
        public static bool IsBeside(Unit actor, Unit target)
        {
            return Vector3.Distance(actor.Position, target.Position) <= actor.BodyRadius + target.BodyRadius + ArmsLength;
        }
    }

    /// <summary>
    /// Unsigned Rebuttal (parry): as it lands, PARRYING for 'window' (0.25s): no damage, no stun. A hit taken in that time
    /// sheds 'strain_relief' (15) strain, ends the recovery at once, and opens a follow-up for 'followup_seconds' (1.5s):
    /// the next Unsigned Rebuttal in that time has no windup and ignores its cooldown. It is the Duelist's Block (in the
    /// unit's Block slot, UnitDefinition.Universal): no cooldown; Transcended, no windup but TranscendCooldown (4s).
    /// </summary>
    public class ParryBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("window", 0.25f);
                yield return new BehaviorParam("strain_relief", 15f);
                yield return new BehaviorParam("followup_seconds", 1.5f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Guard; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool TakesBlockSlot { get { return true; } }   // the Duelist's Block

        // A Transcended parry's cooldown holds even when it parries: its Rebuttal (Stacks 1) doesn't lift it.
        public override bool IgnoresCooldown(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            var r = actor.GetStatus(StatusIds.Rebuttal);
            return r != null && r.Stacks == 0;
        }
        public override float WindupSeconds(BattleSimulation sim, Unit actor, ActionDefinition def) { return actor.HasStatus(StatusIds.Rebuttal) ? 0f : base.WindupSeconds(sim, actor, def); }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("window", Param(tip.Def, "window"));
            tip.Stat("strain_relief", Param(tip.Def, "strain_relief"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var u = ctx.Subject;
                if (u == null || !u.IsAlive || ctx.Other == null || ctx.Other == u || !u.HasStatus(StatusIds.Parrying) || u.HasStatus(StatusIds.Rebuttal)) return;   // once per parry
                var def = u.Actions.Find(x => x != null && x.BehaviorId == "parry");
                if (def == null) return;
                sim.AddStrain(u, -Param(def, "strain_relief"));
                var parrying = u.GetStatus(StatusIds.Parrying);
                sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Rebuttal, SourceId = u.Id, ExpiresAt = sim.Now + Param(def, "followup_seconds"), Flags = StatusFlags.FollowupWindow,
                                                      Stacks = parrying != null ? parrying.Stacks : 0 }, u);   // 1: from a Transcended parry (its cooldown stands)
                if (u.Phase == UnitPhase.Recovery) sim.EndRecoveryNow(u);
                sim.EmitFx(u, ctx.Other, "parry", def, u.Position);
            });
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            if (a.Actor.HasStatus(StatusIds.Rebuttal)) sim.RemoveStatus(a.Actor, StatusIds.Rebuttal);   // spent by this one
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Parrying, SourceId = u.Id, ExpiresAt = sim.Now + Param(a.Definition, "window") + BattleSimulation.TickLength,
                Flags = StatusFlags.NegatesDamage | StatusFlags.StunImmune | StatusFlags.Counters,   // meets attacks before any dodge
                Stacks = a.Transcended ? 1 : 0,   // a Transcended parry: what it earns doesn't lift its cooldown
            }, u);
        }
    }

    /// <summary>
    /// Vindication (vindication): its SelfStatuses (HASTE, a moment of doubled action speed) as it lands, and, if the
    /// Duelist has a NEMESIS (Karranos Sigil) within Range, an instant blink to its far side: 'beyond' (0.4m) past its body,
    /// on the line from the Duelist through it, through walls and cover.
    /// </summary>
    public class VindicationBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("beyond", 0.4f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }
        public override bool MovesUser { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        /// <summary>The Duelist's NEMESIS within its blink range, or null.</summary>
        public static Unit NemesisInReach(BattleSimulation sim, Unit duelist, ActionDefinition def)
        {
            float reach = duelist.ActionStat(def, ActionStat.Range);
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive || Passives.NemesisOf(u, duelist) == null) continue;
                Vector3 d = u.Position - duelist.Position; d.y = 0f;
                if (d.magnitude <= reach + u.BodyRadius) return u;
            }
            return null;
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            var nemesis = NemesisInReach(sim, u, a.Definition);
            if (nemesis == null || u.IsRooted) return;
            Vector3 through = nemesis.Position - u.Position; through.y = 0f;
            through = through.sqrMagnitude > 1e-6f ? through.normalized : Vector3.forward;
            Vector3 from = u.Position;
            sim.TeleportUnit(u, nemesis.Position + through * (nemesis.BodyRadius + u.BodyRadius + Param(a.Definition, "beyond")), u);
            sim.EmitFx(u, nemesis, "vindication", a.Definition, u.Position, 0f, from);
        }
    }

    /// <summary>
    /// Quell The Uproar (quell): every enemy within AreaRadius around the Duelist gets the ability's TargetStatusesOnHit
    /// (QUELLED, a heavy slow) and is pushed DisplaceDistance straight away from it, except its NEMESIS (Karranos Sigil),
    /// which stays where it is. No roll: nothing dodges it.
    /// </summary>
    public class QuellBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Peel; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool MovesTargets(ActionDefinition def) { return true; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            foreach (var u in sim.UnitsInArea(actor, def, actor.Position))
            {
                foreach (var spec in def.TargetStatusesOnHit)
                    if (spec != null && spec.AppliesToUnit(actor, u)) effects.Add(new ApplyStatusEffect { Source = actor, TargetId = u.Id, Status = spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def)) });
                if (Passives.NemesisOf(u, actor) == null) effects.Add(new DisplaceEffect { Source = actor, TargetId = u.Id, Definition = def });
            }
            sim.EmitFx(actor, null, "quell", def, actor.Position, a.Stat(ActionStat.AreaRadius));
        }
    }

    /// <summary>
    /// Summation (summation): dash to an enemy within Range, then put the ability's TargetStatusesOnHit (FATED) and
    /// WeakpointsOnTarget on it.
    /// </summary>
    public class SummationBehavior : ActionBehavior
    {
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (!sim.DashStillGoes(actor, def, target) || !DuetBehavior.DashBeside(sim, actor, target)) { a.TargetUnitId = null; return; }   // nothing there: no weakpoints either
            foreach (var spec in def.TargetStatusesOnHit)
                if (spec != null && spec.AppliesToUnit(actor, target)) effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = spec.Create(sim.Now, actor.Id, def.LinkedAction, actor.DurationScale(def)) });
        }
    }

    /// <summary>
    /// Opening Theorem (opening_theorem): dash to an enemy within Range (through walls and cover) and strike it, then bound
    /// into the air past it: 'bound_range' (3m) on along the way it came, peaking 'bound_height' (2m) up, over
    /// 'bound_seconds'. Its SelfStatuses open Conjecture (its FollowUps) for a moment.
    /// </summary>
    public class OpeningTheoremBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("bound_height", 2f);
                yield return new BehaviorParam("bound_range", 3f);
                yield return new BehaviorParam("bound_seconds", 0.35f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser | AbilityRole.Opener; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
            tip.Stat("bound", Param(tip.Def, "bound_range"));
            tip.Stat("bound_height", Param(tip.Def, "bound_height"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (!sim.DashStillGoes(actor, def, target) || (actor.IsRooted && !DuetBehavior.IsBeside(actor, target))) return;
            Vector3 dir = target.Position - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            Vector3 beside = actor.IsRooted ? actor.Position : sim.PhaseDashBeside(actor, target, BattleSimulation.DashDuration);
            effects.Add(new AttackEffect { Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true });
            float range = Param(def, "bound_range"), height = Param(def, "bound_height"), seconds = Mathf.Max(BattleSimulation.TickLength, Param(def, "bound_seconds"));
            if (range <= 0f) return;
            // Once the dash arrives: up and over, landing past the target.
            sim.After(actor, BattleSimulation.DashDuration, () =>
            {
                if (actor.IsRooted || actor.Phase == UnitPhase.Stunned) return;
                sim.PhaseDashTo(actor, beside + dir * range, seconds, height);
            });
        }
    }

    /// <summary>
    /// Conjecture (conjecture): dash Range along the aimed line, through enemies, walls and cover. Every enemy on the line
    /// gets the ability's TargetStatusesOnHit (FATED) and one slash for each weakpoint it has, 'slash_interval' (0.2s) apart,
    /// the first as the dash goes through. Each slash always connects and breaks a weakpoint (BreaksWeakpoints).
    /// </summary>
    public class ConjectureBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("slash_interval", 0.2f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool HitsOnArrival(ActionDefinition def) { return false; }   // it times its own slashes, as it passes each enemy

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip, "damage_per_hit", "stun_per_hit", accuracy: false);   // each slash's: they always connect
            base.Describe(tip);
            tip.Stat("interval", Param(tip.Def, "slash_interval"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            if (actor.IsRooted) return;
            Vector3 dir = a.TargetPos - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            float range = a.Stat(ActionStat.Range), interval = Mathf.Max(BattleSimulation.TickLength, Param(def, "slash_interval"));
            Vector3 start = actor.Position;
            float mult = a.DamageMultiplier * actor.DamageDealtMult();
            foreach (var u in sim.UnitsInArea(actor, def, start + dir * range))
            {
                // Each enemy is reached as the dash passes it: FATED then, its first slash then, the rest after.
                Vector3 to = u.Position - start; to.y = 0f;
                float reached = BattleSimulation.DashDuration * Mathf.Clamp01(Vector3.Dot(to, dir) / Mathf.Max(0.01f, range));
                var target = u;
                sim.After(actor, reached, () =>
                {
                    if (!target.IsAlive) return;
                    foreach (var spec in def.TargetStatusesOnHit)
                        if (spec != null && spec.AppliesToUnit(actor, target)) sim.ApplyStatus(target, spec.Create(sim.Now, actor.Id, def.LinkedAction, actor.DurationScale(def)), actor);
                });
                int slashes = u.Weakpoints.Count;
                for (int i = 0; i < slashes; i++)
                    sim.ScheduleStrike(new AttackEffect
                    {
                        Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = mult, Tag = a.Tag,
                        IgnoreRange = true, IgnoreCover = true, Unerring = true, NoStatuses = true, From = start,
                    }, reached + interval * i);
            }
            sim.PhaseDashTo(actor, start + dir * range, BattleSimulation.DashDuration);
        }
    }

    // ------------------------------------------------------------------ the fate kit
    // The Duelist's fate kit: abilities that pick out one foe (its NEMESIS, Karranos Sigil) or bind it to one (FATAL DUEL,
    // FATED). Closure (Predestination's counter) and Follow (Lead's lent strike) are their LinkedActions.

    /// <summary>
    /// Redirected Hostility (redirected_hostility): no roll. The target becomes the Duelist's NEMESIS (Passives.MarkNemesis:
    /// Karranos Sigil's mark, its parry and its bonus) and gets the ability's TargetStatusesOnHit (a heavy movement slow).
    /// Landing the killing blow on any enemy ends its cooldown.
    /// </summary>
    public class RedirectedHostilityBehavior : StatusSpellBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Mark; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Nemesis; }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Killed, ctx =>
            {
                var killer = ctx.Other; var victim = ctx.Subject;
                if (killer == null || victim == null || !killer.IsAlive || victim.Team == killer.Team) return;
                foreach (var def in killer.Actions)
                    if (def != null && def.BehaviorId == "redirected_hostility") killer.CooldownReadyAt.Remove(def.Id);
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || target.Team == a.Actor.Team || !sim.InReach(a.Actor, a.Definition, target)) return;
            base.OnResolve(sim, a, effects);
            Passives.MarkNemesis(sim, a.Actor, target);
            sim.EmitFx(a.Actor, target, "redirected_hostility", a.Definition, target.Position, 0f, a.Actor.Position);
        }
    }

    /// <summary>
    /// Absence of Blades (absence_of_blades): a melee strike that breaks every weakpoint its target has (AttackEffect.BreakWeakpoints)
    /// and knocks it DisplaceDistance away (Displace AwayFromSource), then stuns it 'stun_per_weakpoint' (0.6s) for each one broken.
    /// </summary>
    public class AbsenceOfBladesBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("stun_per_weakpoint", 0.6f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Peel; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("stun_per_weakpoint", Param(tip.Def, "stun_per_weakpoint"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor; var def = a.Definition;
            float per = Param(def, "stun_per_weakpoint") * actor.DurationScale(def);
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                BreakWeakpoints = WeakpointSystem.Max,   // all of them, from any side
                AfterHit = (s, hit) => { if (hit.WeakpointsBroken > 0 && hit.Target.IsAlive) s.StunUnit(hit.Target, per * hit.WeakpointsBroken, actor); },
            });
        }
    }

    /// <summary>
    /// Appel (appel): a stomp. Every enemy within AreaRadius of the Duelist gets WeakpointsOnTarget (the first on its side away
    /// from the Duelist) and the ability's TargetStatusesOnHit (TAUNTED: its AI goes after the Duelist, StatusFlags.Taunted).
    /// No roll: nothing dodges it.
    /// </summary>
    public class AppelBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Peel; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            int weakpoints = Mathf.RoundToInt(a.Stat(ActionStat.Weakpoints));
            foreach (var u in sim.UnitsInArea(actor, def, actor.Position))
            {
                foreach (var spec in def.TargetStatusesOnHit)
                    if (spec != null && spec.AppliesToUnit(actor, u)) effects.Add(new ApplyStatusEffect { Source = actor, TargetId = u.Id, Status = spec.Create(sim.Now, actor.Id, null, actor.DurationScale(def)) });
                sim.Weakpoints.AddOnTarget(actor, u, def, weakpoints);
            }
            sim.EmitFx(actor, null, "appel", def, actor.Position, a.Stat(ActionStat.AreaRadius));
        }
    }

    /// <summary>
    /// Delusion Of Victory (delusion_of_victory): no roll. The target is knocked DisplaceDistance away (Displace AwayFromSource)
    /// and gets the ability's TargetStatusesOnHit (HASTE); then the Duelist and it are both in a FATAL DUEL for 'duel_seconds'
    /// (2.5s): each deals the other 'damage_amp' (+100%) more damage, or 'nemesis_amp' (+150%) while it is the Duelist's
    /// NEMESIS (looked at as each hit lands: once Karranos Sigil's parry spends the NEMESIS, the duel goes on at the lower amp).
    /// </summary>
    public class DelusionOfVictoryBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("duel_seconds", 2.5f);
                yield return new BehaviorParam("damage_amp", 1f);
                yield return new BehaviorParam("nemesis_amp", 1.5f);
            }
        }

        public override ActionSection Sections { get { return base.Sections | ActionSection.Support; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool MovesTargets(ActionDefinition def) { return true; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.FatalDuel; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("status_duration", Param(tip.Def, "duel_seconds"), "Fatal Duel");
            tip.Stat("damage_amp", Param(tip.Def, "damage_amp"));
            tip.Stat("nemesis_amp", Param(tip.Def, "nemesis_amp"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.AddHitRule(HitStage.Damage, (s, hit) =>
            {
                var duel = DuelBetween(hit.Source, hit.Target);
                if (duel == null) return;
                var def = duel.FromAction;
                var duelist = s.GetUnit(duel.SourceId);
                var foe = duelist == hit.Source ? hit.Target : hit.Source;
                bool nemesis = duelist != null && Passives.NemesisOf(foe, duelist) != null;
                hit.DamageMultiplier *= 1f + Param(def, nemesis ? "nemesis_amp" : "damage_amp");
            });
        }

        /// <summary>The FATAL DUEL 'from' holds against 'to', or null.</summary>
        private static StatusEffect DuelBetween(Unit from, Unit to)
        {
            if (from == null || to == null || from == to) return null;
            foreach (var s in from.Statuses) if (s.Id == StatusIds.FatalDuel && s.TargetId == to.Id) return s;
            return null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || target.Team == actor.Team || !sim.InReach(actor, def, target)) return;
            effects.Add(new DisplaceEffect { Source = actor, TargetId = target.Id, Definition = def });
            float scale = actor.DurationScale(def);
            foreach (var spec in def.TargetStatusesOnHit)
                if (spec != null && spec.AppliesToUnit(actor, target)) effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = spec.Create(sim.Now, actor.Id, null, scale) });
            float until = sim.Now + Param(def, "duel_seconds") * scale;
            effects.Add(new ApplyStatusEffect { Source = actor, TargetId = actor.Id, Status = new StatusEffect { Id = StatusIds.FatalDuel, SourceId = actor.Id, TargetId = target.Id, FromAction = def, Origin = def, ExpiresAt = until } });
            effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = new StatusEffect { Id = StatusIds.FatalDuel, SourceId = actor.Id, TargetId = actor.Id, FromAction = def, Origin = def, ExpiresAt = until } });
            sim.EmitFx(actor, target, "fatal_duel", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>
    /// Carved Into Memory (carved_into_memory): used on the Duelist itself, it slashes its NEMESIS (Karranos Sigil) wherever it
    /// is: the NEMESIS it has as the windup starts, struck as it lands even if the mark was spent meanwhile. The slash always
    /// connects (no roll, no dodge) and ignores Block; then the NEMESIS is no longer one. With no NEMESIS it can't be used.
    /// </summary>
    public class CarvedIntoMemoryBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool AlwaysConnects(ActionDefinition def) { return true; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            return Passives.NemesisFor(sim, actor) == null ? "no NEMESIS" : null;
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var nemesis = Passives.NemesisFor(sim, a.Actor);
            a.SecondTargetId = nemesis != null ? nemesis.Id : null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.SecondTargetId);
            if (target == null || !target.IsAlive) return;
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                IgnoreRange = true, IgnoreCover = true, Unerring = true, BlockPierceBonus = 1f,
                AfterHit = (s, hit) => { if (Passives.NemesisOf(hit.Target, actor) != null) s.RemoveStatus(hit.Target, StatusIds.Nemesis); },
            });
            sim.EmitFx(actor, target, "carved_into_memory", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>
    /// Predestination (predestination): a counter stance, PREDESTINED for 'stance_seconds' (0.5s) as it lands. The next hit
    /// on the Duelist in that time meets it before any dodge and does nothing to it; its attacker is stunned 'stun' (1.2s) and
    /// the Duelist casts Closure (its LinkedAction) at once, paying nothing: at the attacker if it is in Closure's reach, else
    /// toward where it stands (free aim, UnitCommand.UseActionToward).
    /// </summary>
    public class PredestinationBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("stance_seconds", 0.5f); yield return new BehaviorParam("stun", 1.2f); }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Guard; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Predestined; }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("window", Param(tip.Def, "stance_seconds"));
            tip.Stat("stun", Param(tip.Def, "stun"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var u = ctx.Subject; var attacker = ctx.Other;
                if (u == null || !u.IsAlive || attacker == null || attacker == u || attacker.Team == u.Team) return;
                var stance = u.GetStatus(StatusIds.Predestined);
                if (stance == null || !stance.Has(StatusFlags.Counters)) return;   // once
                var def = stance.FromAction;
                // Spent: it no longer meets hits, but stays stun-immune until this one has finished landing (its stun too).
                stance.Flags = StatusFlags.StunImmune;
                sim.EmitFx(u, attacker, "predestined", def, u.Position);
                if (def != null) sim.StunUnit(attacker, Param(def, "stun") * u.DurationScale(def), u);
                var closure = def != null ? def.LinkedAction : null;
                // After this hit: the counter is a fresh start, not part of it.
                sim.After(u, 0f, () =>
                {
                    sim.RemoveStatus(u, stance);
                    if (closure == null || !u.IsAlive || u.Phase == UnitPhase.Stunned) return;
                    var cmd = attacker.IsAlive && sim.InReach(u, closure, attacker)
                        ? UnitCommand.UseAction(u.Id, closure, attacker.Id)
                        : UnitCommand.UseActionToward(u.Id, closure, attacker.Position);
                    sim.ForceAction(u, cmd);
                });
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Predestined, SourceId = u.Id, FromAction = a.Definition,
                ExpiresAt = sim.Now + Param(a.Definition, "stance_seconds") * u.DurationScale(a.Definition) + BattleSimulation.TickLength,
                Flags = StatusFlags.NegatesDamage | StatusFlags.StunImmune | StatusFlags.Counters,   // meets attacks before any dodge
            }, u);
        }
    }

    /// <summary>
    /// Lead (lead): dash to an enemy within Range and strike it (A Duet's dash). If it lands, the target gets the ability's
    /// TargetStatusesOnHit (FATED), and for as long as it is FATED by the Duelist, the Duelist's squad allies within
    /// 'ally_radius' (15m) of it, and in Follow's own range of it, are lent Follow (its LinkedAction: GrantSystem), usable on it alone.
    /// </summary>
    public class LeadBehavior : DuetBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("ally_radius", 15f); } }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("ally_radius", Param(tip.Def, "ally_radius"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (!sim.DashStillGoes(actor, def, target)) return;
            if (!DashBeside(sim, actor, target)) return;
            float radius = Param(def, "ally_radius");
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true,
                OnLanded = (s, t) =>
                {
                    if (def.LinkedAction == null || FatedBy(t, actor, def) == null) return;
                    s.Grants.Lend(actor, def, def.LinkedAction, t, t.Position, radius, BattleSimulation.UntimedStatus, t.Id, () => FatedBy(t, actor, def) != null, false, true);
                },
            });
        }

        /// <summary>The FATED 'lead' put on 'u' for 'duelist' (its TargetStatusesOnHit's), or null.</summary>
        public static StatusEffect FatedBy(Unit u, Unit duelist, ActionDefinition lead)
        {
            if (u == null || duelist == null || lead == null) return null;
            foreach (var s in u.Statuses)
                if (s.Id == StatusIds.Fated && s.SourceId == duelist.Id && s.Origin is StatusSpec && lead.TargetStatusesOnHit.Contains((StatusSpec)s.Origin)) return s;
            return null;
        }
    }

    /// <summary>
    /// Follow (follow): lent by Lead (GrantSystem) and usable only on the enemy Lead made FATED. As its windup starts that
    /// FATED comes off (so no one else can Follow it); then it dashes to the enemy and strikes it (A Duet's dash).
    /// </summary>
    public class FollowBehavior : DuetBehavior
    {
        public override string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            return sim.Grants.OnlyAt(actor, def, targetId) ? null : "only the FATED enemy";
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            if (!base.CanStart(sim, actor, cmd, out reason)) return false;
            reason = Unusable(sim, actor, cmd.Action, cmd.TargetUnitId);
            return reason == null;
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var g = sim.Grants.For(a.Actor, a.Definition);
            var target = sim.GetUnit(a.TargetUnitId);
            if (g == null || target == null) return;
            var fated = LeadBehavior.FatedBy(target, g.Source, g.From);
            if (fated != null) sim.RemoveStatus(target, fated);
            sim.Grants.End(g);
        }
    }

    // ------------------------------------------------------------------ the tempo kit
    // The Duelist's tempo kit: Feint, Contempt and Countersign. Clear and Steady and Third Intention are self_buffs whose
    // statuses are spent by the next abilities (StatusFlags.SpentOnAbility); Breakthrough is an area_attack line.

    /// <summary>
    /// Feint (feint): a feint at an enemy within Range. If it can act right now (standing, walking, or waiting out a
    /// recovery) and can use its Block (the shared Block or its class's own: Unsigned Rebuttal), it Blocks at once, dropping
    /// what it was about to do. Otherwise (stunned, winding up, channeling, no Block to use) it gains 'strain' (25) instead.
    /// No roll: a feint isn't dodged.
    /// </summary>
    public class FeintBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("strain", 25f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("strain_dealt", Param(tip.Def, "strain"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || target.Team == actor.Team || !sim.InReach(actor, def, target)) return;
            bool blocked = sim.ForceBlock(target, a.Actor);
            if (!blocked) sim.AddStrain(target, Param(def, "strain") * actor.StrainDealtMult());
            sim.EmitFx(actor, target, "feint", def, target.Position, blocked ? 1f : 0f, actor.Position);
        }
    }

    /// <summary>
    /// Contempt (contempt): dash to an enemy within Range, through walls and cover, and put the ability's
    /// TargetStatusesOnHit (IMMOBILIZED) on it. On the Duelist's NEMESIS (Karranos Sigil) they last 'nemesis_duration'
    /// (1.5) times as long. No roll.
    /// </summary>
    public class ContemptBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("nemesis_duration", 1.5f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("nemesis_duration", Param(tip.Def, "nemesis_duration"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (!sim.DashStillGoes(actor, def, target)) return;
            if (!DuetBehavior.DashBeside(sim, actor, target)) return;
            float scale = actor.DurationScale(def) * (Passives.NemesisOf(target, actor) != null ? Param(def, "nemesis_duration") : 1f);
            foreach (var spec in def.TargetStatusesOnHit)
                if (spec != null && spec.AppliesToUnit(actor, target))
                    effects.Add(new ApplyStatusEffect { Source = actor, TargetId = target.Id, Status = spec.Create(sim.Now, actor.Id, null, scale) });
            if (target.Team != actor.Team) sim.Weakpoints.AddOnTarget(actor, target, def);
            sim.EmitFx(actor, target, "contempt", def, target.Position);
        }
    }

    /// <summary>
    /// Countersign (countersign): COUNTERSIGN on an enemy within Range for 'seconds' (3). The next time it would damage one
    /// of the Duelist's allies, the Duelist blinks in front of that ally and the hit is the Duelist's instead
    /// (Countersign.Intercept). Against the Duelist's NEMESIS the redirected hit meets the parry Karranos
    /// Sigil gives (it is parried, and the NEMESIS mark is spent). No roll.
    /// </summary>
    public class CountersignBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("seconds", 3f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Mark; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Countersign; }

        public override void Describe(AbilityTip tip)
        {
            tip.Lasting("status_duration", Param(tip.Def, "seconds"), "Countersign");
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || target.Team == actor.Team || !sim.InReach(actor, def, target)) return;
            sim.ApplyStatus(target, new StatusEffect { Id = StatusIds.Countersign, SourceId = actor.Id, ExpiresAt = sim.Now + Param(def, "seconds") * actor.DurationScale(def), FromAction = def }, actor);
            sim.EmitFx(actor, target, "countersign", def, target.Position, 0f, actor.Position);
        }
    }

    /// <summary>COUNTERSIGN's rule (CountersignBehavior puts the mark on; DuelistModule runs this as hits are aimed).</summary>
    public static class Countersign
    {
        /// <summary>
        /// Countersign: 'src' is about to hit 'target' with damage. If 'src' carries a COUNTERSIGN from a Duelist on 'target's
        /// side (not 'target' itself), the Duelist blinks in front of 'target', between it and 'src', the mark is spent, and
        /// the Duelist is who the hit reaches. Null: nobody stepped in.
        /// </summary>
        internal static Unit Intercept(BattleSimulation sim, Unit src, Unit target, ActionDefinition def, AttackEffect atk)
        {
            if (src == null || target == null || src.Team == target.Team) return null;
            if (atk.Tag == BattleSimulation.ReflectedTag || (atk.FlatDamage < 0f && def.Damage <= 0f && def.MissingHealthDamage <= 0f)) return null;
            var mark = src.GetStatus(StatusIds.Countersign);
            if (mark == null) return null;
            var duelist = sim.GetUnit(mark.SourceId);
            if (duelist == null || !duelist.IsAlive || duelist == target || duelist.Team != target.Team || duelist.HasStatus(StatusIds.Voided)) return null;
            sim.RemoveStatus(src, StatusIds.Countersign);
            Vector3 toward = src.Position - target.Position; toward.y = 0f;
            toward = toward.sqrMagnitude > 1e-6f ? toward.normalized : Vector3.forward;
            Vector3 from = duelist.Position;
            sim.TeleportUnit(duelist, target.Position + toward * (target.BodyRadius + duelist.BodyRadius + BattleSimulation.StandingGap), duelist);
            sim.EmitFx(duelist, src, "countersign_blink", mark.FromAction ?? def, duelist.Position, 0f, from);
            return duelist;
        }
    }
}
