using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    // Sharpshooter abilities that need rules beyond data. The rest are plain data on basic_attack:
    //   Snapshot      - short windup, low BaseAccuracy.
    //   Marking Shot  - TargetStatusesOnHit "marked", SelfStatuses "hidden" (Untargetable, BreaksOnDamage).
    //   Tracking Shot - long windup, InterruptedByDamage + InterruptedByStun, PiercesTerrain, BlockPierce 0.5.

    /// <summary>Snipe: aim, then fire. Cancels if the target leaves line of sight (or goes hidden) during the windup.</summary>
    public class SnipeBehavior : BasicAttackBehavior
    {
        // A snipe is saved for marked targets; it marks nothing itself.
        public override AbilityRole DefaultRoles(ActionDefinition def) { return (base.DefaultRoles(def) & ~AbilityRole.Mark) | AbilityRole.Snipe; }

        public override bool OnWindupTick(BattleSimulation sim, ActionInstance a)
        {
            if (a.FreeAimed) return true;   // aimed freely: no target to keep in sight (it needs sight of the one it finds as it lands)
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || !sim.IsTargetableBy(target, a.Actor)) return false;
            return a.Definition.PiercesTerrain || sim.Visibility.HasLineOfSight(a.Actor, target);
        }
    }

    /// <summary>
    /// Take Aim: enter a stance (the "take_aim" status, whose LinkedAction is Snipe). The first enemy that starts
    /// an action within the snipe's range and sight gets sniped as a fast reaction, which ends the stance. Your own other
    /// actions don't cancel it; it simply runs out (the status lasts 3s in the squad data).
    /// </summary>
    public class TakeAimBehavior : SelfBuffBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.LinkedAction; } }
        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                var actor = ctx.Subject;
                foreach (var aimer in sim.State.Units)
                {
                    if (!aimer.IsAlive || aimer.Team == actor.Team || aimer.Phase == UnitPhase.Stunned) continue;
                    var stance = aimer.GetStatus(StatusIds.TakeAim);
                    if (stance == null || stance.LinkedAction == null) continue;
                    if (!sim.InReach(aimer, stance.LinkedAction, actor)) continue;
                    sim.RemoveStatus(aimer, StatusIds.TakeAim);
                    sim.QueueFreeAction(aimer, stance.LinkedAction, actor.Id, sim.Rules.ReactionWindup);
                }
            });
        }
    }

    /// <summary>Retaliate: the "retaliate" status adds dodge and dash distance; every dodge fires its LinkedAction back for free.</summary>
    public class RetaliateBehavior : SelfBuffBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.LinkedAction; } }
        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Dodged, ctx =>
            {
                var stance = ctx.Subject.GetStatus(StatusIds.Retaliate);
                if (stance == null || stance.LinkedAction == null || ctx.Other == null || !ctx.Other.IsAlive) return;
                if (!sim.InReach(ctx.Subject, stance.LinkedAction, ctx.Other)) return;
                sim.QueueFreeAction(ctx.Subject, stance.LinkedAction, ctx.Other.Id);
            });
        }
    }

    /// <summary>Trap: toss a trap at the target point. It arms after TrapArmDelay and applies TargetStatusesOnHit (rooted + marked).</summary>
    public class TrapBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area | ActionSection.Traps; } }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }   // what springs it
        public override void Describe(AbilityTip tip) { base.Describe(tip); tip.TargetStatusesTitle = "SPRUNG BY"; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            effects.Add(new TrapEffect
            {
                Source = a.Actor,
                Trap = new Trap
                {
                    OwnerId = a.Actor.Id, OwnerTeam = a.Actor.Team, Position = a.TargetPos,
                    Radius = def.AreaRadius > 0f ? a.Stat(ActionStat.AreaRadius) : 1f,
                    ArmsAt = sim.Now + def.TrapArmDelay, ExpiresAt = sim.Now + def.TrapLifetime,
                    Statuses = new List<StatusSpec>(def.TargetStatusesOnHit), DurationScale = a.Actor.DurationScale(def),
                },
            });
        }
    }

    /// <summary>
    /// Skyward Demise (leap): leap toward the target point (up to Range across, over the nearest walkable ground there) and
    /// DisplaceDistance metres up, and hover there (BattleSimulation.HoverUnit) for as long as the longest of its
    /// SelfStatuses lasts (its damage boost). The unit can act but not move up there. The hover ends early once an ability
    /// used from the air lands, or when damage knocks it down (a fall); its SelfStatuses come off when it ends.
    /// </summary>
    public class LeapBehavior : ActionBehavior
    {
        protected override void DescribeMovement(AbilityTip tip)
        {
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("height", ActionStat.DisplaceDistance);
        }

        public override bool MovesUser { get { return true; } }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            var def = a.Definition;
            if (actor.IsRooted) return;
            Vector3 d = a.TargetPos - actor.Position; d.y = 0f;
            float reach = a.Stat(ActionStat.Range);
            if (d.magnitude > reach) d = d.normalized * reach;
            Vector3 to = sim.WalkablePointNear(actor.Position + d, actor.Position) + Vector3.up * a.Stat(ActionStat.DisplaceDistance);
            float lasts = 0f;
            var ids = new List<string>();
            foreach (var s in def.SelfStatuses) { lasts = Mathf.Max(lasts, s.Duration * actor.DurationScale(def)); ids.Add(s.Id); }
            sim.HoverUnit(actor, to, sim.Now + lasts, ids);
        }
    }

    /// <summary>
    /// Extricate (recoil_shot): a shot like any other, and its kick blasts the shooter 'recoil' metres (5) straight away
    /// from the target, hit or miss (a shove: off a ledge it falls, a wall stops it short).
    /// </summary>
    public class RecoilShotBehavior : BasicAttackBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Escape; }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("recoil", 5f); } }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("recoil", Param(tip.Def, "recoil"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            base.OnResolve(sim, a, effects);
            var actor = a.Actor;
            Vector3 away = actor.Position - target.Position; away.y = 0f;
            away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.back;
            Vector3 to = sim.ClampShove(actor.Position, actor.Position + away * Param(a.Definition, "recoil"));
            sim.PushUnit(actor, to, BattleSimulation.DisplaceDuration, actor);
        }
    }

    /// <summary>
    /// Mark of the Unmaker (unmaker): a shot that puts a stack of Unmake on what it hits (lasting 'mark_seconds', 30;
    /// each one refreshes it). A target already at 'stacks' (3) instead has its marks spent: Fated (its actions slowed to
    /// 'fated_speed', 0.35) for 'fated_seconds' (1), then it Unravels, whatever its strain. Transcended: the shooter is
    /// Hidden (untargetable; damage reveals it) while it winds up.
    /// </summary>
    public class UnmakerBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("stacks", 3f);
                yield return new BehaviorParam("mark_seconds", 30f);
                yield return new BehaviorParam("fated_seconds", 1f);
                yield return new BehaviorParam("fated_speed", 0.35f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("stacks", Param(tip.Def, "stacks"));
            tip.Stat("status_duration", Param(tip.Def, "fated_seconds"), "Fated");
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            if (!a.Transcended) return;
            sim.ApplyStatus(a.Actor, new StatusEffect
            {
                Id = StatusIds.Hidden, SourceId = a.Actor.Id, ExpiresAt = a.ResolveAt + BattleSimulation.TickLength,
                Flags = StatusFlags.Untargetable | StatusFlags.BreaksOnDamage,
            }, a.Actor);
        }

        public override void OnInterrupted(BattleSimulation sim, ActionInstance a) { EndHidden(sim, a); }

        private static void EndHidden(BattleSimulation sim, ActionInstance a)
        {
            var hidden = a.Actor.GetStatus(StatusIds.Hidden);
            if (a.Transcended && hidden != null && hidden.SourceId == a.Actor.Id && hidden.ExpiresAt <= a.ResolveAt + 2f * BattleSimulation.TickLength)
                sim.RemoveStatus(a.Actor, StatusIds.Hidden);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            EndHidden(sim, a);   // seen again as it fires
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor;
            var def = a.Definition;
            var mark = target.GetStatus(StatusIds.Unmake);
            if (mark != null && mark.Stacks >= Mathf.RoundToInt(Param(def, "stacks")))
                sim.EmitFx(actor, target, "unmade", def, target.Position, 1.5f);   // the unmaking shot: hit or miss, it looks the part
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                OnLanded = (s, t) => Mark(s, actor, t, def),
            });
        }

        private void Mark(BattleSimulation sim, Unit actor, Unit target, ActionDefinition def)
        {
            var mark = target.GetStatus(StatusIds.Unmake);
            int stacks = mark != null ? mark.Stacks : 0;
            if (stacks >= Mathf.RoundToInt(Param(def, "stacks")))
            {
                sim.RemoveStatus(target, StatusIds.Unmake);
                sim.ApplyStatus(target, new StatusEffect
                {
                    Id = StatusIds.Fated, SourceId = actor.Id, Origin = def, ExpiresAt = sim.Now + Param(def, "fated_seconds") * actor.DurationScale(def),
                    Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, Param(def, "fated_speed")) },
                    Flags = StatusFlags.UnravelsOnExpire,
                }, actor);
                return;
            }
            var next = new StatusEffect { Id = StatusIds.Unmake, SourceId = actor.Id, ExpiresAt = sim.Now + Param(def, "mark_seconds") };
            sim.ApplyStatus(target, next, actor);
            sim.SetStacks(target, next, stacks + 1);
        }
    }

    // ------------------------------------------------------------------ the chain kit
    // The Sharpshooter's later abilities that need rules beyond data. Refraction Cloak is data (self_buff: Hidden, broken by
    // damage). Fate Encumbers Its Prey and Witness To The End are sky_shot linked abilities (ActionDefinition.LinkedAbilities,
    // RequiresLink): each usable straight after the one before it; Witness's missing-health damage is MissingHealthDamage.

    /// <summary>
    /// Soulseeker: a shot (rolled, cover and all) at the target, then a channel (ChannelSeconds at most) in which the bullet
    /// can be sent on up to 'max_redirects' times, each 'redirect_delay' seconds after its last hit, to an enemy within
    /// 'redirect_range' of the bullet that the bullet can see, other than the one it just hit (IRedirectable). Each redirect
    /// hits for the ability's damage and stun. A player's unit picks each target (a Redirect decision, the battle held); an
    /// AI's goes for the nearest. It ends when the redirects are spent, nothing is left to hit, the player stops it, or damage
    /// breaks the channel.
    /// </summary>
    public class SoulseekerBehavior : ActionBehavior, IRedirectable
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("redirect_range", 15f);
                yield return new BehaviorParam("redirect_delay", 0.25f);
                yield return new BehaviorParam("max_redirects", 4f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("redirects", Param(tip.Def, "max_redirects"));
            tip.Stat("redirect_range", Param(tip.Def, "redirect_range"));
            tip.Stat("delay", Param(tip.Def, "redirect_delay"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.Steps = 0;
            a.NextStepAt = sim.Now + Param(a.Definition, "redirect_delay");
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            a.TargetPos = target.Position;   // where the bullet is
            effects.Add(new AttackEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag });
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var actor = a.Actor;
            if (RedirectsLeft(a) <= 0) { sim.EndChannel(actor, null); return true; }
            if (actor.RedirectPending || sim.Now + 1e-4f < a.NextStepAt) return true;
            var last = sim.GetUnit(a.TargetUnitId);
            if (last != null && last.IsAlive) a.TargetPos = last.Position;   // the bullet rides in whoever it hit
            string why;
            var options = sim.EnemiesOf(actor).Where(e => CanRedirect(sim, a, e, out why)).ToList();
            if (options.Count == 0) { sim.EndChannel(actor, null); return true; }
            if (actor.Team == Team.Player) { actor.RedirectPending = true; return true; }   // the player picks (DecisionKind.Redirect)
            Redirect(sim, a, options.OrderBy(e => Flat(e.Position, a.TargetPos)).ThenBy(e => e.Id).First());
            return true;
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken) { a.Actor.RedirectPending = false; }

        public int RedirectsLeft(ActionInstance a) { return Mathf.Max(0, Mathf.RoundToInt(Param(a.Definition, "max_redirects")) - a.Steps); }

        public bool CanRedirect(BattleSimulation sim, ActionInstance a, Unit target, out string reason)
        {
            reason = null;
            if (target == null || !target.IsAlive || target.Team == a.Actor.Team) { reason = "not an enemy"; return false; }
            if (target.Id == a.TargetUnitId) { reason = "it just hit them"; return false; }
            if (!sim.IsTargetableBy(target, a.Actor)) { reason = "target hidden"; return false; }
            if (Flat(target.Position, a.TargetPos) > Param(a.Definition, "redirect_range")) { reason = "too far from the bullet"; return false; }
            if (!sim.Visibility.HasLineOfSight(Bullet(sim, a), target)) { reason = "the bullet can't see them"; return false; }
            return true;
        }

        public void Redirect(BattleSimulation sim, ActionInstance a, Unit target)
        {
            Vector3 from = a.TargetPos + Vector3.up * 1f;
            a.Steps++;
            a.TargetUnitId = target.Id;
            a.TargetPos = target.Position;
            a.NextStepAt = sim.Now + Param(a.Definition, "redirect_delay");
            a.Actor.RedirectPending = false;
            sim.EmitFx(a.Actor, target, "redirect", a.Definition, target.Position, 0f, from);
            sim.StrikeNow(new AttackEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true, IgnoreCover = true });
        }

        /// <summary>Who the bullet "sees" from: the unit it last hit (its own body aside), or, if it is gone, a stand-in there.</summary>
        private static Unit Bullet(BattleSimulation sim, ActionInstance a)
        {
            var last = sim.GetUnit(a.TargetUnitId);
            if (last != null && last.IsAlive && Flat(last.Position, a.TargetPos) < 0.01f) return last;
            var ghost = a.Actor.Snapshot();
            ghost.Position = a.TargetPos;
            return ghost;
        }

        private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
    }

    /// <summary>
    /// A shot from the air (Destiny Closes In and its follow-ups): the user rises DisplaceDistance over the windup (or, already
    /// up from the shot before it, stays there) and fires an ordinary ranged shot. An ability with LinkedAbilities keeps the user up
    /// through its recovery, and for 'window' seconds more once the shot lands, so the next shot of the chain (its linked
    /// ability, open with no time limit) can be fired from the air if it comes quickly; otherwise, and after the last one, it comes back down over the
    /// recovery. Struck while up there, it falls (a hover).
    /// </summary>
    public class SkyShotBehavior : FlyingBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("window", 1f); } }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("fly_height", ActionStat.DisplaceDistance);
            if (tip.Def.MissingHealthDamage > 0f) tip.Stat("missing_health_damage", tip.Def.MissingHealthDamage);
        }

        public override void Attach(BattleSimulation sim)
        {
            // The shot landed (blocked or not): stay up a moment for the linked shot (after 'window' it comes down; the link stays).
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var def = ctx.Action; var shooter = ctx.Other;
                if (def == null || def.BehaviorId != "sky_shot" || def.LinkedAbilities == null || def.LinkedAbilities.Count == 0 || shooter == null || !shooter.Hovering) return;
                float recovery = def.Recovery / Mathf.Max(0.1f, shooter.EffectiveActionSpeed());
                shooter.Hover.DropAt = Mathf.Max(shooter.Hover.DropAt, sim.Now + recovery + Param(def, "window"));
            });
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var actor = a.Actor;
            float recovery = Mathf.Max(BattleSimulation.TickLength, a.Stat(ActionStat.Recovery) / actor.EffectiveActionSpeed());
            if (actor.Hovering)
            {
                // Up from the shot before it: hold the hover for this one, and come down over this one's recovery.
                a.OwnsHover = true;
                actor.Hover.DropAt = float.MaxValue;
                actor.Hover.EndsAfterAction = false;   // not Skyward Demise's one-ability-from-the-air: this chain lands itself
                actor.Hover.DescendSeconds = recovery;
                return;
            }
            float h = a.Stat(ActionStat.DisplaceDistance);
            if (h > 0f) TakeOff(sim, a, actor.Position + Vector3.up * h);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target != null && target.IsAlive)
                effects.Add(new AttackEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag });
            bool chain = a.Definition.LinkedAbilities != null && a.Definition.LinkedAbilities.Count > 0;
            if (chain && a.OwnsHover && a.Actor.Hovering)
            {
                // Stay up through the recovery; a landed shot extends it for the follow-up (Attach). Then down by itself.
                a.OwnsHover = false;
                a.Actor.Hover.DropAt = sim.Now + Mathf.Max(BattleSimulation.TickLength, a.Stat(ActionStat.Recovery) / a.Actor.EffectiveActionSpeed());
                return;
            }
            Land(sim, a);
        }
    }

    // ------------------------------------------------------------------ Crippling Pursuit and Mental Weapon
    // Sharpshooter abilities of round AF: Crippling Pursuit, Mental Weapon. Dreadful Fixation is status_spell (a root).

    /// <summary>
    /// Crippling Pursuit: a dash to the target point, at most Range away (a dash: no dashing while CRIPPLED, rooted or in the
    /// air), loading the user's weapon as it lands: its SelfStatuses (a damage penalty, ArmsHits) make every hit the user lands
    /// while they last put this ability's TargetStatusesOnHit (CRIPPLED) on the target.
    /// </summary>
    public class CripplingPursuitBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser; }

        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.StatOf("dash", ActionStat.Range);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            if (actor.IsRooted || actor.HasFlag(StatusFlags.NoDash)) return;
            Vector3 d = a.TargetPos - actor.Position; d.y = 0f;
            float reach = a.Stat(ActionStat.Range);
            if (d.magnitude > reach) d = d.normalized * reach;
            sim.PhaseDashTo(actor, actor.Position + d, BattleSimulation.DashDuration);   // through walls and cover
        }
    }

    /// <summary>
    /// Mental Weapon: a shot into an ally's mind (no hit roll), giving them its TargetStatusesOnHit (MENTAL WEAPON) for their
    /// duration. The first time while it lasts that the ally deals damage with a single-target ability, the stored bullet
    /// fires out of them fire_delay later: this ability's hit (the Sharpshooter's, sure of range and cover) on that target.
    /// </summary>
    public class MentalWeaponBehavior : ActionBehavior
    {
        public const string FxKind = "mental_bullet";

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("fire_delay", 0.5f); } }

        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => OnDamage(ctx.Sim, ctx.Other, ctx.Subject, ctx.Action, ctx.Amount));
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            DescribeHit(tip);
            tip.Stat("delay", Param(tip.Def, "fire_delay"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var ally = sim.GetUnit(a.TargetUnitId);
            if (ally == null || !sim.InReach(a.Actor, a.Definition, ally)) return;
            foreach (var spec in a.Definition.TargetStatusesOnHit)
                if (spec != null && spec.AppliesToUnit(a.Actor, ally))
                    effects.Add(new ApplyStatusEffect { Source = a.Actor, TargetId = ally.Id, Status = spec.Create(sim.Now, a.Actor.Id, a.Definition, a.Actor.DurationScale(a.Definition)) });
        }

        /// <summary>Damage by an ability on one unit: its Targeting picks one unit (enemy or any) and it has no area.</summary>
        public static bool SingleTarget(ActionDefinition def)
        {
            return def != null && (def.Targeting == TargetType.Enemy || def.Targeting == TargetType.AnyUnit) && def.Shape == AreaShape.None;
        }

        private void OnDamage(BattleSimulation sim, Unit dealer, Unit victim, ActionDefinition by, float amount)
        {
            if (dealer == null || victim == null || !victim.IsAlive || amount <= 0f || dealer == victim || victim.Team == dealer.Team) return;
            var st = dealer.GetStatus(StatusIds.MentalWeapon);
            if (st == null || st.LinkedAction == null || by == st.LinkedAction || !SingleTarget(by)) return;
            var def = st.LinkedAction;
            var shooter = sim.GetUnit(st.SourceId);
            sim.RemoveStatus(dealer, StatusIds.MentalWeapon);   // one bullet
            if (shooter == null || !shooter.IsAlive) return;
            sim.ScheduleStrike(new AttackEffect
            {
                Source = shooter, TargetId = victim.Id, Definition = def, DamageMultiplier = shooter.DamageDealtMult(),
                IgnoreRange = true, IgnoreCover = true, Tag = FxKind,
            }, Param(def, "fire_delay"), dealer, FxKind);
        }
    }
}
