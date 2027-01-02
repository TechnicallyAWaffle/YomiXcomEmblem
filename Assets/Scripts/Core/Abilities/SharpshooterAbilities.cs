using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    // Sharpshooter abilities that need rules beyond data. The rest are plain data on basic_attack:
    //   Snapshot      - short windup, low BaseAccuracy.
    //   Deadshot      - low BaseAccuracy, and a CritChance of its own.
    //   Century Caliber - self_buff: slower, more FORCE, and Schemas gained come twice (StatusFlags.DoublesSchemas).
    //   Tracking Shot - long windup, InterruptedByDamage + InterruptedByStun, PiercesTerrain, BlockPierce 0.5.
    //   Dreadful Fixation - status_spell (a root).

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
    /// Take Aim: a killing ground, for as long as it is channeled: its cone (ConeAngle, AreaRadius long), the way it was aimed.
    /// Each enemy in it, in sight, that starts an ability is shot with the user's basic attack, as a Heavy impact, with that
    /// attack's own windup and recovery; enemies acting while one shot is on its way or being recovered from are let be.
    /// The shots have the Schemas it used up.
    /// </summary>
    public class TakeAimBehavior : ActionBehavior
    {
        /// <summary>A Take Aim's shots: how far they reach until the last has landed, and when the next can go off.</summary>
        private class KillZoneState : ControlState
        {
            public BattleSimulation Sim;
            public ActionDefinition Zone, Shot;
            public float ReadyAt, LandsAt = -1f;
            public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }

            public override float AdjustActionStat(ActionDefinition def, ActionStat stat, float value)
            {
                if (def != Shot || stat != ActionStat.Range) return value;
                bool on = Unit.Channel != null && Unit.Channel.Action.Definition == Zone;
                return on || Sim.Now <= LandsAt + BattleSimulation.TickLength ? Mathf.Max(value, Unit.ActionStat(Zone, ActionStat.AreaRadius)) : value;
            }
        }

        public override ActionSection Sections { get { return base.Sections | ActionSection.Area | ActionSection.Channel; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool UsesSchemas(ActionDefinition def) { return true; }
        public override bool ChannelLinks { get { return false; } }

        private static ActionDefinition ShotOf(Unit u) { return u.Actions.Find(a => a != null && a.Id == u.BasicAttackId); }

        public override IEnumerable<ActionDefinition> AlsoCasts(ActionDefinition def, UnitDefinition user) { if (user != null && user.BasicAttack != null) yield return user.BasicAttack; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.Actor.RemoveState<KillZoneState>();
            a.Actor.AddState(new KillZoneState { Sim = sim, Zone = a.Definition, Shot = ShotOf(a.Actor) });
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                foreach (var aimer in sim.State.Units) if (aimer.IsAlive && aimer.Team != ctx.Subject.Team) React(sim, aimer, ctx.Subject);
            });
        }

        private void React(BattleSimulation sim, Unit aimer, Unit actor)
        {
            var zone = aimer.GetState<KillZoneState>();
            var channel = aimer.Channel;
            if (zone == null || zone.Shot == null || channel == null || channel.Action.Behavior != this || sim.Now + 1e-4f < zone.ReadyAt) return;
            if (!sim.AreaCatches(aimer, zone.Zone, channel.Action.TargetPos, actor.Position, actor.BodyRadius, actor.BodyHeight) || !sim.InReach(aimer, zone.Shot, actor)) return;
            var shot = sim.QueueFreeAction(aimer, zone.Shot, actor.Id, -1f, 1f, true, true, sim.Schemas.Of(aimer, zone.Zone));
            if (shot == null) return;
            zone.LandsAt = shot.ResolveAt;
            zone.ReadyAt = shot.ResolveAt + aimer.ActionStat(zone.Shot, ActionStat.Recovery) / aimer.EffectiveActionSpeed();
        }
    }

    /// <summary>
    /// Elusive Redress: the "retaliate" status adds dodge and dash distance, and every dodge fires its LinkedAction (Redress)
    /// back for free, as the dodge begins, at an attacker it can reach and see. Each is a damaging ability of its own: it uses a
    /// Schema up.
    /// </summary>
    public class RetaliateBehavior : SelfBuffBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.LinkedAction; } }
        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Dodged, ctx =>
            {
                var stance = ctx.Subject.GetStatus(StatusIds.Retaliate);
                if (stance == null || stance.LinkedAction == null || ctx.Other == null || !ctx.Other.IsAlive || ctx.Subject.Phase == UnitPhase.Channeling) return;
                if (!sim.InReach(ctx.Subject, stance.LinkedAction, ctx.Other)) return;
                sim.QueueFreeAction(ctx.Subject, stance.LinkedAction, ctx.Other.Id, schemas: sim.Schemas.TakeFor(ctx.Subject, stance.LinkedAction));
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
    /// DisplaceDistance metres up, and fly there (FlightSystem.TakeOffFor) for as long as the longest of its SelfStatuses lasts
    /// (its damage boost): the user can move about at that height. An ability used from the air brings it back down once it
    /// lands; its SelfStatuses come off then.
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
            Vector3 to = sim.WalkablePointNear(actor.Position + d, actor.Position);
            float lasts = 0f, rise = sim.Rules.HoverRiseSeconds;
            var ids = new List<string>();
            foreach (var s in def.SelfStatuses) { lasts = Mathf.Max(lasts, s.Duration * actor.DurationScale(def)); ids.Add(s.Id); }
            sim.Flights.TakeOffFor(actor, a.Stat(ActionStat.DisplaceDistance), rise, sim.Now + lasts, ids);
            sim.SlideUnitTo(actor, to, rise, to);   // over whatever is in between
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
    /// Mark of the Unmaker (unmaker): a shot that puts a stack of UNMAKE on what it hits (lasting 'mark_seconds', 30; each one
    /// refreshes it). Each stack is 'threshold' (0.2) of the target's max health: damage that leaves it at no more than its
    /// stacks come to, taken while it has them, spends them all and Unravels it, whatever its strain.
    /// </summary>
    public class UnmakerBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("threshold", 0.2f);
                yield return new BehaviorParam("mark_seconds", 30f);
            }
        }

        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Unmake; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("unravel_threshold", Param(tip.Def, "threshold"));
        }

        /// <summary>The share of its max health a unit with 'stacks' of UNMAKE from 'def' Unravels at.</summary>
        public float UnravelsAt(ActionDefinition def, int stacks) { return stacks * Param(def, "threshold"); }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var u = ctx.Subject;
                var mark = ctx.Amount > 0f ? u.GetStatus(StatusIds.Unmake) : null;
                if (mark == null || u.Health <= 0f || u.Health > UnravelsAt(mark.FromAction, mark.Stacks) * u.MaxHealth + 1e-3f) return;
                sim.RemoveStatus(u, StatusIds.Unmake);
                var by = sim.GetUnit(mark.SourceId);
                sim.EmitFx(by, u, "unmade", mark.FromAction, u.Position, 1.5f);
                sim.After(u, 0f, () => sim.UnravelUnit(u, by));   // once the hit that did it is over
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            if (effects.Count > first) ((AttackEffect)effects[first]).AfterHit = Mark;
        }

        private void Mark(BattleSimulation sim, HitContext hit)
        {
            var target = hit.Target;
            if (target.Health <= 0f) return;
            var mark = target.GetStatus(StatusIds.Unmake);
            int stacks = mark != null ? mark.Stacks : 0;
            float seconds = Param(hit.Definition, "mark_seconds") * hit.Source.DurationScale(hit.Definition) * hit.Effect.Effectiveness;
            var next = new StatusEffect { Id = StatusIds.Unmake, SourceId = hit.Source.Id, FromAction = hit.Definition, ExpiresAt = Mathf.Max(sim.Now + seconds, mark != null ? mark.ExpiresAt : 0f) };
            sim.ApplyStatus(target, next, hit.Source);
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
    /// A shot from the air (Destiny Closes In and its follow-ups): the user takes off over the windup, DisplaceDistance up (or,
    /// already up from the shot before it, stays there), and fires an ordinary ranged shot. While it is up it flies
    /// (FlightSystem.TakeOffFor): it can move about at that height. An ability with LinkedAbilities keeps the user up
    /// through its recovery, and for 'window' seconds more once the shot lands, so the next shot of the chain (its linked
    /// ability, open with no time limit) can be fired from the air if it comes quickly; otherwise, and after the last one, it
    /// comes back down over the recovery.
    /// </summary>
    public class SkyShotBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("window", 1f); } }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (tip.Def.MissingHealthDamage > 0f) tip.Stat("missing_health_damage", tip.Def.MissingHealthDamage);
        }

        protected override void DescribeMovement(AbilityTip tip)
        {
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("fly_height", ActionStat.DisplaceDistance);
        }

        private static bool Chains(ActionDefinition def) { return def.LinkedAbilities != null && def.LinkedAbilities.Count > 0; }

        private static float RecoveryOf(Unit u, ActionDefinition def) { return Mathf.Max(BattleSimulation.TickLength, u.ActionStat(def, ActionStat.Recovery) / u.EffectiveActionSpeed()); }

        public override void Attach(BattleSimulation sim)
        {
            // The shot landed (blocked or not): stay up a moment for the linked shot (after 'window' it comes down; the link stays).
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var def = ctx.Action; var shooter = ctx.Other;
                if (def == null || def.BehaviorId != "sky_shot" || !Chains(def) || shooter == null || shooter.TemporaryFlight == null) return;
                shooter.TemporaryFlight.EndsAt = Mathf.Max(shooter.TemporaryFlight.EndsAt, sim.Now + RecoveryOf(shooter, def) + Param(def, "window"));
            });
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var actor = a.Actor;
            float h = a.Stat(ActionStat.DisplaceDistance);
            var flight = actor.TemporaryFlight ?? (h > 0f ? sim.Flights.TakeOffFor(actor, h, a.ResolveAt - sim.Now, float.MaxValue) : null);
            if (flight == null) return;   // it flies anyway
            // Up from the shot before it or not: up there for this one, and down over this one's recovery.
            a.OwnsHover = true;
            flight.EndsAt = float.MaxValue;
            flight.EndsAfterAction = false;   // not Skyward Demise's one-ability-from-the-air: this chain lands itself
            flight.DescendSeconds = RecoveryOf(actor, a.Definition);
        }

        public override void OnInterrupted(BattleSimulation sim, ActionInstance a) { Land(sim, a); }

        private static void Land(BattleSimulation sim, ActionInstance a)
        {
            if (a.OwnsHover) sim.Flights.EndTemporary(a.Actor);
            a.OwnsHover = false;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            base.OnResolve(sim, a, effects);
            if (!Chains(a.Definition) || a.Actor.TemporaryFlight == null) { Land(sim, a); return; }
            // Stay up through the recovery; a landed shot extends it for the follow-up (Attach). Then down by itself.
            a.OwnsHover = false;
            a.Actor.TemporaryFlight.EndsAt = sim.Now + RecoveryOf(a.Actor, a.Definition);
        }
    }

    /// <summary>
    /// Mental Weapon: a shot into an ally's mind (no hit roll), lending them its LinkedAction (Pull The Trigger) for 'seconds':
    /// one use, theirs in every way.
    /// </summary>
    public class MentalWeaponBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.LinkedAction; } }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("seconds", 8f); } }

        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Lasting("duration", Param(tip.Def, "seconds"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var ally = sim.GetUnit(a.TargetUnitId);
            if (ally == null || !sim.InReach(a.Actor, a.Definition, ally)) return;
            sim.Grants.Lend(a.Actor, a.Definition, a.Definition.LinkedAction, ally, ally.Position, 0f, Param(a.Definition, "seconds") * a.Actor.DurationScale(a.Definition), oneUse: true, only: ally);
        }
    }

    // ------------------------------------------------------------------ Schemas (SchemaSystem)

    /// <summary>Gains the Schemas the ability lists. Their numbers are in their own popups, beside the ability's.</summary>
    public class GainSchemaBehavior : SelfBuffBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Schemas; } }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            foreach (var s in a.Definition.Schemas) sim.Schemas.Gain(a.Actor, s);
        }
    }

    /// <summary>Random Schemas: 'count' Schemas, each picked at random from those it lists. Transcended: that many of the one its
    /// user gained last (of one picked at random, if it has had none this battle).</summary>
    public class RandomSchemasBehavior : SelfBuffBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Schemas; } }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("count", 3f); } }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("schemas_gained", Param(tip.Def, "count"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var pool = a.Definition.Schemas.FindAll(s => s != null);
            if (pool.Count == 0) return;
            var same = a.Transcended ? sim.Schemas.LastGainedBy(a.Actor) ?? Pick(sim, pool) : null;
            int count = Mathf.RoundToInt(Param(a.Definition, "count"));
            for (int i = 0; i < count; i++) sim.Schemas.Gain(a.Actor, same ?? Pick(sim, pool));
        }

        private static SchemaDefinition Pick(BattleSimulation sim, List<SchemaDefinition> pool) { return pool[Mathf.Min(pool.Count - 1, (int)(sim.RandomValue() * pool.Count))]; }
    }

    // ------------------------------------------------------------------ shots

    /// <summary>
    /// Strain Reduction Shot (relief_shot): a shot at anyone else, friend or foe, that takes strain off them (its negative
    /// StrainOnTarget). Transcended, it deals 'transcend_damage' more of its damage and takes off 'transcend_relief' more strain. It
    /// never Unravels an ally.
    /// </summary>
    public class ReliefShotBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("transcend_damage", -0.5f);
                yield return new BehaviorParam("transcend_relief", 0.5f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return AbilityRole.None; }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            DescribeStrainOnTarget(tip);
            tip.Stat("transcend_damage_share", Param(tip.Def, "transcend_damage"));
            tip.Stat("transcend_strain_relief", Param(tip.Def, "transcend_relief"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            if (effects.Count == first) return;
            var shot = (AttackEffect)effects[first];
            shot.CannotUnravel = sim.GetUnit(shot.TargetId).Team == a.Actor.Team;
            if (!a.Transcended) return;
            shot.DamageMultiplier *= Mathf.Max(0f, 1f + Param(a.Definition, "transcend_damage"));
            shot.StrainMultiplier *= Mathf.Max(0f, 1f + Param(a.Definition, "transcend_relief"));
        }
    }

    /// <summary>
    /// Dodging Shot: as its windup starts it settles on the closest enemy; then a dash to the target point (at most Range away),
    /// and, as that arrives, a shot at that enemy from there, if it is within 'shot_range' and in sight.
    /// </summary>
    public class DodgingShotBehavior : QuickDashBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("shot_range", 10f); } }

        public override bool HitsOnArrival(ActionDefinition def) { return false; }   // it fires its own
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("shot_range", Param(tip.Def, "shot_range"));
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            var closest = sim.NearestEnemy(a.Actor);
            a.SettledOnId = closest != null ? closest.Id : null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            var target = sim.GetUnit(a.SettledOnId);
            base.OnResolve(sim, a, effects);
            if (target == null || !target.IsAlive) return;
            float reach = Param(a.Definition, "shot_range") + SchemaSystem.RangeBonus(sim.Schemas.Of(u, a.Definition));
            var shot = new AttackEffect { Source = u, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier * u.DamageDealtMult(), Reach = reach, Tag = a.Tag };
            float left = sim.IsGliding(u) ? u.GlideEnd - sim.Now : 0f, lead = Mathf.Min(left, sim.Rules.DodgeLead);
            // The target's dodge comes just before the shot, as with any: from then on it goes where the target was.
            sim.After(u, left - lead, () =>
            {
                if (!Sees(sim, u, target, reach + 1f)) return;
                shot.HasLineOfFire = true;
                shot.LineOfFire = target.Position + Vector3.up * (target.BodyHeight * 0.5f);
                sim.RollDodgeAgainst(u, target, a.Definition, null, sim.Now + lead);
            });
            sim.After(u, left, () =>
            {
                if (u.Phase == UnitPhase.Stunned) return;
                if (!Sees(sim, u, target, reach)) { sim.EmitMiss(u, target, "out_of_range", a.Definition); return; }
                sim.StrikeNow(shot);
            });
        }

        private static bool Sees(BattleSimulation sim, Unit u, Unit target, float reach)
        {
            return target.IsAlive && sim.IsTargetableBy(target, u) && Vector3.Distance(u.Position, target.Position) <= reach && sim.Visibility.HasLineOfSight(u, target);
        }
    }

    /// <summary>What Execution has added to its user's maximum Grasp in this battle, for the campaign to keep (Campaign.Finish).</summary>
    public class GraspGainState : ControlState { public int Amount; }

    /// <summary>
    /// Execution: a shot that kills an enemy it leaves at no more than 'threshold' (0.3) of its max health. Each enemy the ability
    /// kills, that way or by its damage, adds 'grasp' (30) to its user's maximum Grasp.
    /// </summary>
    public class ExecutionShotBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("threshold", 0.3f);
                yield return new BehaviorParam("grasp", 30f);
            }
        }

        public override float ExecutesBelow(Unit actor, ActionDefinition def) { return Param(def, "threshold"); }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("execute_threshold", Param(tip.Def, "threshold"));
            tip.Stat("max_grasp", Param(tip.Def, "grasp"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Killed, ctx =>
            {
                if (ctx.Action != null && ctx.Other != null && ctx.Other.Team != ctx.Subject.Team && ActionBehaviors.Get(ctx.Action.BehaviorId) == this) Reward(ctx.Other, ctx.Action);
            });
        }

        private void Reward(Unit u, ActionDefinition def)
        {
            var gain = u.GetState<GraspGainState>() ?? u.AddState(new GraspGainState());
            gain.Amount += Mathf.RoundToInt(Param(def, "grasp"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            if (effects.Count > first) ((AttackEffect)effects[first]).AfterHit = Finish;
        }

        private void Finish(BattleSimulation sim, HitContext hit)
        {
            var target = hit.Target;
            if (target.Team == hit.Source.Team) return;
            if (!hit.Negated && target.Health > 0f && target.Health <= Param(hit.Definition, "threshold") * target.MaxHealth + 1e-3f) sim.Kill(target, hit.Source, hit.Definition);
            if (sim.Executions.SetOffBy(target, hit.Source)) Reward(hit.Source, hit.Definition);   // the last one: the squad finishes what this started
        }
    }

    /// <summary>Banish: a shot that costs strain, and fires again at the same target as soon as its user has recovered, until that
    /// user is at maximum strain. An interrupted windup, a stun or a target it can't hit any more ends it early.</summary>
    public class BanishBehavior : BasicAttackBehavior
    {
        public override bool AllowsStrainOverflow { get { return true; } }   // the last one takes it to its maximum

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Stunned, ctx =>
            {
                var again = ctx.Subject.GetState<RepeatState>();
                if (again != null && ActionBehaviors.Get(again.Order.Action.BehaviorId) == this) ctx.Subject.RemoveState(again);
            });
        }

        private static bool Spent(Unit u) { return u.Strain >= u.MaxStrain - 0.001f; }

        public override string Unusable(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId) { return Spent(actor) ? "too much strain" : null; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            base.OnResolve(sim, a, effects);
            if (!a.IsFree && !Spent(a.Actor)) sim.RepeatAction(a.Actor, UnitCommand.UseAction(a.Actor.Id, a.Definition, a.TargetUnitId));
        }

        public override bool Repeats(BattleSimulation sim, Unit actor, UnitCommand order)
        {
            return !Spent(actor) && sim.InReach(actor, order.Action, sim.GetUnit(order.TargetUnitId));
        }
    }
}
