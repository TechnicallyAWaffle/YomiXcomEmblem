using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // Paradigm User abilities that need rules beyond data. Reconstruct is heal_displace; Rift Line and Cataclysm are area_attack;
    // Second Mind is status_spell.

    /// <summary>Stutter: a near-instant jolt that breaks the target's windup or charge. No damage, no hit roll; costs the user strain.</summary>
    public class StutterBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.GuardBreak; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }   // no hit roll, no damage: it just interrupts

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(a.Actor, a.Definition, target)) return;
            sim.InterruptUnit(target, "stutter");
            if (a.Definition.GuardBreakSeconds > 0f) sim.BreakGuard(target, a.Definition.GuardBreakSeconds);
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (tip.Def.GuardBreakSeconds > 0f) tip.Stat("status_duration", tip.Def.GuardBreakSeconds, "Guard Break");
        }
    }

    /// <summary>
    /// Second Mind (and any status-only spell): puts TargetStatusesOnHit on the target unit as it lands, no hit roll. Each
    /// status's AppliesTo picks whom it is for, so one spell can haste an ally and slow an enemy. Fizzles if the target
    /// left its range or sight during the windup. Its StrainOnTarget lands too: negative relieves the target's strain
    /// (Minutes Turn To Centuries), positive adds to it.
    /// </summary>
    public class StatusSpellBehavior : ActionBehavior
    {
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            DescribeStrainOnTarget(tip);
            foreach (var s in tip.Def.TargetStatusesOnHit)   // a delayed heal (Unmake The Harm)
            {
                if (s == null || (s.HealOnExpire <= 0f && s.HealMissingOnExpire <= 0f)) continue;
                if (s.HealOnExpire > 0f) tip.Stat("heal", s.HealOnExpire);
                if (s.HealMissingOnExpire > 0f) tip.Stat("heal_missing", s.HealMissingOnExpire);
                tip.Stat("delay", s.Duration);
            }
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(a.Actor, a.Definition, target)) return;
            StrainTarget(sim, a, target);   // Minutes Turn To Centuries
            foreach (var spec in a.Definition.TargetStatusesOnHit)
                if (spec.AppliesToUnit(a.Actor, target))
                    effects.Add(new ApplyStatusEffect { Source = a.Actor, TargetId = target.Id, Status = spec.Create(sim.Now, a.Actor.Id, a.Definition.LinkedAction, a.Actor.DurationScale(a.Definition)) });
        }
    }

    /// <summary>
    /// Wrinkles of Reality: teleport the target unit (ally, enemy or the caster) to the chosen point (the command's TargetPos),
    /// at most DestinationRange from where the target stands when it lands, onto the nearest walkable ground. No hit roll.
    /// </summary>
    public class TeleportBehavior : ActionBehavior
    {
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(a.Actor, a.Definition, target)) return;
            Vector3 d = a.TargetPos - target.Position; d.y = 0f;
            float reach = a.Definition.DestinationRange;
            if (reach > 0f && d.magnitude > reach) d = d.normalized * reach;
            sim.TeleportUnit(target, sim.WalkablePointNear(target.Position + d, target.Position), a.Actor);
        }
    }

    /// <summary>
    /// Amblivate: a stun (a hit for this action's Damage, 0 by default) that lifts the target DisplaceDistance metres into
    /// the air for as long as the stun lasts, then drops it to take fall damage (BattleSimulation.LiftUnit).
    /// </summary>
    public class LevitateBehavior : ActionBehavior
    {
        protected override void DescribeMovement(AbilityTip tip)
        {
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("lift", ActionStat.DisplaceDistance);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor;
            float height = a.Stat(ActionStat.DisplaceDistance);
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                OnLanded = (s, t) => s.LiftUnit(t, height, actor),
            });
        }
    }

    /// <summary>
    /// Lance of Destiny: a charge ability. Released toward a point, the lance hits the first enemy along its line (Range
    /// long, LineWidth wide); damage and stun grow from x1 to ChargeDamageMultiplier / ChargeStunMultiplier with charge.
    /// </summary>
    public class LanceBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            Unit first = null;
            float best = float.MaxValue;
            foreach (var u in sim.UnitsInArea(a.Actor, def, a.TargetPos))
            {
                float d = Vector3.Distance(a.Actor.Position, u.Position);
                if (d < best) { best = d; first = u; }
            }
            if (first == null) return;
            effects.Add(new AttackEffect
            {
                Source = a.Actor, TargetId = first.Id, Definition = def, Tag = a.Tag,
                DamageMultiplier = a.DamageMultiplier * Mathf.Lerp(1f, def.ChargeDamageMultiplier, a.Charge),
                StunMultiplier = Mathf.Lerp(1f, def.ChargeStunMultiplier, a.Charge),
                IgnoreRange = true, IgnoreCover = true,
            });
        }
    }

    /// <summary>
    /// A status held up by a channel (True Inversion): as it lands, TargetStatusesOnHit go on the target unit (each per its
    /// AppliesTo) for the channel's length (ChannelSeconds); the user then channels, and they come off when the channel
    /// ends, however it ends (damage on the user breaks it). No hit roll; fizzles if the target left range during the windup.
    /// </summary>
    public class ChanneledStatusBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Channel; } }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !sim.InReach(a.Actor, a.Definition, target)) return;
            foreach (var spec in a.Definition.TargetStatusesOnHit)
            {
                if (spec == null || !spec.AppliesToUnit(a.Actor, target)) continue;
                var status = spec.Create(sim.Now, a.Actor.Id, a.Definition.LinkedAction);
                status.ExpiresAt = sim.Now + Mathf.Max(a.Definition.ChannelSeconds, BattleSimulation.TickLength) + BattleSimulation.TickLength;
                sim.ApplyStatus(target, status, a.Actor);
            }
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null) return;
            foreach (var spec in a.Definition.TargetStatusesOnHit)
            {
                if (spec == null) continue;
                var s = target.GetStatus(spec.Id, spec);
                if (s != null && s.SourceId == a.Actor.Id) sim.RemoveStatus(target, s);
            }
        }
    }

    // ------------------------------------------------------------------ the mind kit
    // Paradigm User abilities of round AF: Withering End, Splinters, Baneful Domain, Mindshatter. Madness is status_spell
    // (its MADNESS status is Maddened: BattleSimulation.MaddenedAI plays the unit while it lasts).

    /// <summary>
    /// Withering End: a channel of decay on an enemy (ChanneledStatusBehavior: its TargetStatusesOnHit, the slow, last as long
    /// as the channel). Every tick_seconds of it the target takes tick_damage (no hit roll; the ability's damage modifiers and
    /// the user's damage bonuses scale it). It holds while the target stays in sight and range (ChannelNeedsSight); run to its
    /// end, a final burst lands: the ability's own hit (Damage, StunDuration, Heavy), sure to connect.
    /// </summary>
    public class WitheringEndBehavior : ChanneledStatusBehavior
    {
        public override bool WeakpointsOnHit(ActionDefinition def) { return true; }   // its final burst is a hit: that opens them
        public override bool ChannelEndsInHit(ActionDefinition def) { return true; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("tick_damage", 1f);
                yield return new BehaviorParam("tick_seconds", 0.1f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Describe(AbilityTip tip)
        {
            var def = tip.Def;
            float tick = Param(def, "tick_damage"), every = Param(def, "tick_seconds");
            tip.StatOf("damage_per_hit", def, ActionStat.Damage, tick);
            tip.Stat("interval", every);
            DescribeHit(tip, "burst_damage", "burst_stun", false);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            base.OnResolve(sim, a, effects);   // the slow, for the channel's length
            a.NextStepAt = sim.Now + Mathf.Max(BattleSimulation.TickLength, Param(a.Definition, "tick_seconds"));
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return true;   // the channel's sight check ends it
            var def = a.Definition;
            float every = Mathf.Max(BattleSimulation.TickLength, Param(def, "tick_seconds"));
            while (sim.Now + 1e-4f >= a.NextStepAt && target.IsAlive)
            {
                float dmg = a.Actor.ActionStat(def, ActionStat.Damage, Param(def, "tick_damage")) * a.Actor.DamageDealtMult();
                sim.DealTickDamage(a.Actor, target, dmg, def);
                a.NextStepAt += every;
            }
            return true;
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (!broken && a.Actor.IsAlive && target != null && target.IsAlive)
                sim.StrikeNow(new AttackEffect
                {
                    Source = a.Actor, TargetId = target.Id, Definition = a.Definition, Tag = a.Tag,
                    DamageMultiplier = a.DamageMultiplier * a.Actor.DamageDealtMult(),
                    IgnoreRange = true, IgnoreCover = true, Unerring = true,   // the decay is already in them
                });
            base.OnChannelEnd(sim, a, broken);   // the slow comes off (after the burst, whose hit would put it back on)
        }
    }

    /// <summary>
    /// Splinters: a hit that lodges a SPLINTER in its target (one more stack each time; max_stacks above 0 caps them). They
    /// stay until the target Unravels: then each one deals unravel_damage (the ability's damage modifiers scale it) and makes
    /// the Unravel's stun unravel_stun longer, and they are gone.
    /// </summary>
    public class SplinterBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("unravel_damage", 15f);
                yield return new BehaviorParam("unravel_stun", 0.2f);
                yield return new BehaviorParam("max_stacks", 0f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Unraveled, ctx => Shatter(ctx.Sim, ctx.Subject));
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("unravel_damage", Param(tip.Def, "unravel_damage"));
            tip.Stat("unravel_stun", Param(tip.Def, "unravel_stun"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor; var def = a.Definition;
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag,
                OnLanded = (s, t) => Lodge(s, actor, t, def),
            });
        }

        private void Lodge(BattleSimulation sim, Unit actor, Unit target, ActionDefinition def)
        {
            var st = target.GetStatus(StatusIds.Splinter);
            if (st == null)
            {
                st = new StatusEffect { Id = StatusIds.Splinter, SourceId = actor.Id, ExpiresAt = BattleSimulation.UntimedStatus, LinkedAction = def };
                sim.ApplyStatus(target, st, actor);
            }
            else { st.SourceId = actor.Id; st.LinkedAction = def; }   // the latest Splinters' numbers count
            int max = Mathf.RoundToInt(Param(def, "max_stacks"));
            sim.SetStacks(target, st, max > 0 ? Mathf.Min(max, st.Stacks + 1) : st.Stacks + 1);
        }

        /// <summary>'u' just Unraveled: its splinters burst (damage and a longer stun) and are gone.</summary>
        private void Shatter(BattleSimulation sim, Unit u)
        {
            if (u == null) return;
            var st = u.GetStatus(StatusIds.Splinter);
            if (st == null) return;
            int n = st.Stacks;
            var def = st.LinkedAction;
            var src = sim.GetUnit(st.SourceId);
            sim.RemoveStatus(u, StatusIds.Splinter);
            if (n <= 0 || def == null || !u.IsAlive) return;
            float per = Param(def, "unravel_damage");
            float dmg = n * (src != null ? src.ActionStat(def, ActionStat.Damage, per) * src.DamageDealtMult() : per);
            sim.EmitFx(src, u, "splinters_burst", def, u.Position, n);
            sim.DealTickDamage(src, u, dmg, def);
            sim.ExtendStun(u, n * Param(def, "unravel_stun"), src);
        }
    }

    /// <summary>
    /// Baneful Domain: a zone left at the target point (AuraBehavior with AuraAtTarget), hurting the enemies inside more the
    /// longer it is up (AuraDamageGrowth). Cast again while it is up, it renews the zone instead (same place, its growth
    /// kept) and costs followup_strain: the first cast costs its StrainOnSelf (none).
    /// </summary>
    public class BanefulDomainBehavior : AuraBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("followup_strain", 15f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.AreaBlast; }

        public override bool RollsToHit(ActionDefinition def) { return false; }

        // While its zone is up, the ability is a follow-up: no aiming, it renews that zone.
        public override bool FollowupOpen(BattleSimulation sim, Unit actor, ActionDefinition def) { return sim != null && sim.HasAura(actor, def); }

        /// <summary>The zone's centre, or as near it as the ability reaches from 'from' (a zone left far behind can still be renewed).</summary>
        public override Vector3 FollowupPoint(BattleSimulation sim, Unit actor, ActionDefinition def, Vector3 from)
        {
            Vector3 center;
            if (!sim.TryGetAuraCenter(actor, def, out center)) return from;
            float reach = actor.ActionStat(def, ActionStat.Range) * 0.98f;
            return Vector3.Distance(from, center) <= reach ? center : from + (center - from).normalized * reach;
        }

        public override float StrainCost(BattleSimulation sim, Unit actor, ActionDefinition def, string targetId)
        {
            return sim != null && sim.HasAura(actor, def) ? actor.ActionStat(def, ActionStat.StrainOnSelf, Param(def, "followup_strain")) : base.StrainCost(sim, actor, def, targetId);
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            var def = tip.Def;
            tip.StatOf("radius", ActionStat.AreaRadius);
            tip.Lasting("zone_duration", def.AuraSeconds);
            tip.StatOf("damage_per_second", def, ActionStat.Damage, def.AuraDamagePerSecond);
            if (def.AuraDamageGrowth > 0f) tip.Stat("growth", def.AuraDamageGrowth);
            tip.Stat("recast_cost", Param(def, "followup_strain"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            if (sim.RefreshAura(a.Actor, def, def.AuraSeconds * a.Actor.DurationScale(def))) return;
            base.OnResolve(sim, a, effects);
        }
    }

    /// <summary>
    /// Mindshatter: one heavy hit. Transcended, it hits harder the more strain its target and its user carry as it lands
    /// (target_strain_bonus and own_strain_bonus per point: 0.01 = +1%), and its user Unravels right after (ActionInstance.UnravelsActor).
    /// </summary>
    public class MindshatterBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("target_strain_bonus", 0.01f);
                yield return new BehaviorParam("own_strain_bonus", 0.01f);
            }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            if (!tip.Def.CanTranscend) return;
            tip.Stat("target_strain_bonus", Param(tip.Def, "target_strain_bonus"));
            tip.Stat("own_strain_bonus", Param(tip.Def, "own_strain_bonus"));
        }

        /// <summary>What a Transcended Mindshatter's damage is multiplied by, from 'actor' at 'target' as things stand.</summary>
        public float StrainMultiplier(ActionDefinition def, Unit actor, Unit target)
        {
            return 1f + Mathf.Max(0f, target.Strain) * Param(def, "target_strain_bonus") + Mathf.Max(0f, actor.Strain) * Param(def, "own_strain_bonus");
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            float mult = a.DamageMultiplier;
            if (a.Transcended)
            {
                mult *= StrainMultiplier(a.Definition, a.Actor, target);
                a.UnravelsActor = true;   // once the hit has landed
            }
            effects.Add(new AttackEffect { Source = a.Actor, TargetId = target.Id, Definition = a.Definition, DamageMultiplier = mult, Tag = a.Tag });
        }
    }

    // ------------------------------------------------------------------ the cosmos kit
    // Paradigm Caster abilities: Glimpse Of Infinity, Overload, Peer Across The Cosmos (self_buff: PEERING, with Scry,
    // Spatial Ordinance and Avert Your Gaze as its follow-ups), Flawed and Rampant Divinity, Scattersparks, Lucidity,
    // Luminous Masses.

    /// <summary>
    /// Glimpse Of Infinity (glimpse): a beam channeled one way. As it lands the line in front of the user (Range long,
    /// LineWidth wide) toward the aimed point is fixed; for the channel (ChannelSeconds) every enemy in it takes the
    /// ability's Damage per second, every 'tick_seconds', each tick a hit that always connects. It goes through walls and
    /// cover. Damage on the user breaks the channel, as any channel's.
    /// </summary>
    public class GlimpseBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area | ActionSection.Channel; } }
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("tick_seconds", 0.1f); } }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool AlwaysConnects(ActionDefinition def) { return true; }
        public override bool ChannelLinks { get { return false; } }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip, "damage_per_second", "stun_per_hit", false);
            if (tip.Def.LineWidth > 0f) tip.Stat("width", tip.Def.LineWidth);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            Vector3 dir = a.TargetPos - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            a.TargetPos = actor.Position + dir * a.Stat(ActionStat.Range);   // the beam's far end, fixed from now on
            sim.EmitFx(actor, null, "glimpse", a.Definition, a.TargetPos, a.Definition.LineWidth * 0.5f);   // drawn until the channel ends
            a.Steps = 0;
            a.NextStepAt = sim.Now;
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var actor = a.Actor; var def = a.Definition;
            float every = Mathf.Max(BattleSimulation.TickLength, Param(def, "tick_seconds"));
            while (sim.Now + 1e-4f >= a.NextStepAt)
            {
                foreach (var u in sim.UnitsInArea(actor, def, a.TargetPos))
                    sim.StrikeNow(new AttackEffect
                    {
                        Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = a.DamageMultiplier * every, Tag = a.Tag,
                        IgnoreRange = true, IgnoreCover = true, Unerring = true,
                    });
                a.NextStepAt += every;
                a.Steps++;
            }
            return true;
        }
    }

    /// <summary>
    /// Overload (overload): dash to the target enemy (Range is the dash's reach, like Phantom Strike) and strike it. If the
    /// strike lands, a shockwave bursts from the target: every other enemy within AreaRadius of it is hit for 'aoe_share'
    /// (50%) of the damage and stun.
    /// </summary>
    public class OverloadBehavior : ActionBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Opener; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool UsesAreaRadius(ActionDefinition def) { return true; }   // the shockwave
        public override bool SpreadsFromUser(ActionDefinition def) { return true; }   // the strike; not the shockwave

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("strike_reach", 2f);   // the strike lands if the dash ends this close
                yield return new BehaviorParam("aoe_share", 0.5f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("shockwave_share", Param(tip.Def, "aoe_share"));
        }

        protected override void DescribeMovement(AbilityTip tip) { tip.StatOf("dash", ActionStat.Range); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive) return;
            var actor = a.Actor; var def = a.Definition;
            Vector3 from = target.Position - actor.Position; from.y = 0f;
            from = from.sqrMagnitude > 1e-6f ? from.normalized : Vector3.forward;
            Vector3 beside = target.Position - from * (actor.BodyRadius + target.BodyRadius + 0.3f);
            Vector3 landed = sim.Paths.ClampDash(actor.Position, beside);
            sim.SlideUnitTo(actor, landed, BattleSimulation.DashDuration, target.Position);
            sim.FollowDuringGlide(actor, target);
            if (Vector3.Distance(landed, target.Position) > Param(def, "strike_reach")) return;
            float mult = a.DamageMultiplier, share = Param(def, "aoe_share");
            string tag = a.Tag;
            effects.Add(new AttackEffect
            {
                Source = actor, TargetId = target.Id, Definition = def, DamageMultiplier = mult, Tag = tag, IgnoreRange = true,
                AfterHit = (s, hit) =>
                {
                    Vector3 at = hit.Target.Position;
                    s.EmitFx(actor, null, "crash", def, at, actor.ActionStat(def, ActionStat.AreaRadius));
                    foreach (var u in s.UnitsInArea(actor, def, at, true))
                        if (u != hit.Target)
                            s.StrikeNow(new AttackEffect
                            {
                                Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = mult * share, StunMultiplier = share,
                                Tag = tag, IgnoreRange = true, IgnoreCover = true, PastShields = true,
                            });
                },
            });
        }
    }

    /// <summary>
    /// A status on every unit in an area, no hit (area_status): each of TargetStatusesOnHit (per its AppliesTo, enemies
    /// by default as the area finds them) on every enemy in the ability's area as it lands (Scry's slow).
    /// </summary>
    public class AreaStatusBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            foreach (var u in sim.UnitsInArea(actor, def, a.TargetPos, true))
                foreach (var spec in def.TargetStatusesOnHit)
                    if (spec != null && spec.AppliesToUnit(actor, u))
                        effects.Add(new ApplyStatusEffect { Source = actor, TargetId = u.Id, Status = spec.Create(sim.Now, actor.Id, def.LinkedAction, actor.DurationScale(def)) });
            sim.EmitFx(actor, null, "crash", def, a.TargetPos, actor.ActionStat(def, ActionStat.AreaRadius));
        }
    }

    /// <summary>
    /// Spatial Ordinance (ordnance): as it lands it lobs a shell at the aimed point (ProjectileSystem.Lob) that comes down
    /// 'flight_seconds' (0.5s) later, over a curve 'peak' (15m) high; then every enemy within AreaRadius of the point takes
    /// the ability's hit. Walls don't stop the shell. Its user may be doing anything by then.
    /// </summary>
    public class OrdnanceBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Area; } }
        public override bool RollsToHit(ActionDefinition def) { return true; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("flight_seconds", 0.5f);
                yield return new BehaviorParam("peak", 15f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("delay", Param(tip.Def, "flight_seconds"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            float mult = a.DamageMultiplier;
            string tag = a.Tag;
            Vector3 to = sim.Terrain.OnGround(a.TargetPos);
            Vector3 from = actor.Position + Vector3.up * (actor.BodyHeight * 0.8f);
            sim.Projectiles.Lob(actor, def, from, to, Param(def, "flight_seconds"), Param(def, "peak"), def.ProjectileRadius, (s, at) =>
            {
                foreach (var u in s.UnitsInArea(actor, def, at, true))
                    s.StrikeNow(new AttackEffect { Source = actor, TargetId = u.Id, Definition = def, DamageMultiplier = mult, Tag = tag, IgnoreRange = true, IgnoreCover = true }, true);
                s.EmitFx(actor, null, "crash", def, at, actor.ActionStat(def, ActionStat.AreaRadius));
            });
        }
    }

    /// <summary>
    /// Flawed and Rampant Divinity (divinity): its SelfStatuses (ASCENSION; Rampant's RAMPANT too) as it lands. With a
    /// DisplaceDistance the user rises that high over the windup and floats there for as long as the longest of them lasts,
    /// free to act but not to move; damage knocks it down, as any hover. A unit holding RAMPANT that reaches max strain is
    /// stunned for the StunDuration of the ability that gave it, and its RAMPANT and ASCENSION end.
    /// </summary>
    public class DivinityBehavior : SelfBuffBehavior
    {
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Ascension; }

        protected override void DescribeMovement(AbilityTip tip)
        {
            if (tip.V(ActionStat.DisplaceDistance) > 0f) tip.StatOf("fly_height", ActionStat.DisplaceDistance);
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("duration", Seconds(tip.Def, tip.Who));
            if (HasRampant(tip.Def) && tip.Def.StunDuration > 0f) tip.StatOf("stun", ActionStat.StunDuration);
        }

        private static bool HasRampant(ActionDefinition def) { return def.SelfStatuses.Exists(s => s != null && s.Id == StatusIds.Rampant); }

        /// <summary>How long its statuses last: the longest of them, scaled like them.</summary>
        private static float Seconds(ActionDefinition def, Unit who)
        {
            float longest = 0f;
            foreach (var s in def.SelfStatuses) if (s != null) longest = Mathf.Max(longest, s.Duration);
            return longest * (who != null ? who.DurationScale(def) : 1f);
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Hooks.Tick.Add((s, _) =>
            {
                foreach (var u in s.State.Units)
                {
                    if (!u.IsAlive || u.Strain < u.MaxStrain - 1e-3f) continue;
                    var rampant = u.GetStatus(StatusIds.Rampant);
                    if (rampant == null) continue;
                    float stun = rampant.FromAction != null ? rampant.FromAction.StunDuration : 1f;
                    s.RemoveStatus(u, StatusIds.Rampant);
                    s.RemoveStatus(u, StatusIds.Ascension);
                    s.StunUnit(u, stun, u);
                }
            });
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            float h = a.Stat(ActionStat.DisplaceDistance);
            if (h <= 0f || a.IsFree) return;
            var actor = a.Actor;
            float rise = Mathf.Max(BattleSimulation.TickLength, a.ResolveAt - sim.Now);
            a.OwnsHover = sim.HoverUnit(actor, actor.Position + Vector3.up * h, a.ResolveAt + Seconds(a.Definition, actor), null, rise, 0f, outlastsActions: true);
        }

        public override void OnInterrupted(BattleSimulation sim, ActionInstance a)
        {
            if (!a.OwnsHover) return;
            a.OwnsHover = false;
            sim.EndHover(a.Actor, false, null);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { a.OwnsHover = false; }   // the float runs its own time
    }

    /// <summary>
    /// Lucidity (lucidity): rise DisplaceDistance over the windup, shed all strain as it lands, and glide back down over
    /// the recovery. Damage while it is up knocks it down (a hover's rule), and the windup with it.
    /// </summary>
    public class LucidityBehavior : FlyingBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Text("strain_shed", GameText.Get("tip.all_strain", "all"));
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            float h = a.Stat(ActionStat.DisplaceDistance);
            if (h > 0f) TakeOff(sim, a, a.Actor.Position + Vector3.up * h);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            if (actor.Strain > 0f) sim.AddStrain(actor, -actor.Strain, false);
            Land(sim, a);
        }
    }

    /// <summary>
    /// Scattersparks and Luminous Masses (grant_sparks): give the target ally (or the user) 'sparks' SPARKS, up to
    /// 'max_sparks' held. Charged (IsCharge), 'sparks' at no charge up to 'sparks' x 'full_charge_mult' at full, rounded down.
    /// What a spark is (its damage, stun, flight) is the LinkedAction. See Sparks for how they fire.
    /// </summary>
    public class GrantSparksBehavior : ActionBehavior
    {
        public override ActionSection Sections { get { return base.Sections | ActionSection.Charge; } }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool WeakpointsOnHit(ActionDefinition def) { return false; }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.Sparks; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("sparks", 5f);
                yield return new BehaviorParam("full_charge_mult", 1f);
                yield return new BehaviorParam("max_sparks", 20f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            var def = tip.Def;
            float n = Param(def, "sparks");
            tip.Stat("sparks", n);
            if (def.IsCharge && Param(def, "full_charge_mult") > 1f) tip.Stat("full_charge_sparks", Mathf.Floor(n * Param(def, "full_charge_mult") + 1e-4f));
            tip.Stat("max_sparks", Param(def, "max_sparks"));
            var orb = def.LinkedAction;
            if (orb == null) return;
            tip.StatOf("damage_per_hit", orb, ActionStat.Damage);
            if (orb.StunDuration > 0f) tip.StatOf("stun_per_hit", orb, ActionStat.StunDuration);
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = cmd.Action.LinkedAction == null ? "no spark set" : null;
            return reason == null && base.CanStart(sim, actor, cmd, out reason);
        }

        public override void Attach(BattleSimulation sim) { Sparks.Attach(sim); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId) ?? a.Actor;
            if (!target.IsAlive || def.LinkedAction == null || (target != a.Actor && !sim.InReach(a.Actor, def, target))) return;
            float n = Param(def, "sparks");
            if (def.IsCharge) n = Mathf.Lerp(n, n * Param(def, "full_charge_mult"), a.Charge);
            Sparks.Grant(sim, target, Mathf.FloorToInt(n + 1e-4f), Mathf.RoundToInt(Param(def, "max_sparks")), def.LinkedAction, a.Actor);
        }
    }

    /// <summary>A unit's SPARKS (Sparks): how many, the damage it has dealt toward the next one, and what they are.</summary>
    public class SparkState : ControlState
    {
        public int Count;
        public float Tally;
        public ActionDefinition Orb;
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// SPARKS: homing orbs floating around their holder (SparkState; the SPARKS status shows how many). Each time the holder
    /// damages an enemy, that damage counts toward the next spark: once it adds up to a spark's Damage, a spark fires at
    /// that enemy (and the rest is carried over). A Heavy hit sends them all, one every 'burst_interval' (0.1s). A spark
    /// leaves in a random direction, slow, then speeds up and homes in hard; walls don't stop it, nor dodges: it always
    /// hits its target (or, if that one falls, the nearest enemy). Its numbers and flight are its ActionDefinition (the
    /// granting ability's LinkedAction). Sparks' own damage never fires more.
    /// </summary>
    public static class Sparks
    {
        public const float BurstInterval = 0.1f;

        /// <summary>Give 'holder' 'count' more sparks, up to 'max', of kind 'orb'.</summary>
        public static void Grant(BattleSimulation sim, Unit holder, int count, int max, ActionDefinition orb, Unit source)
        {
            if (holder == null || !holder.IsAlive || count <= 0 || orb == null) return;
            var state = holder.GetState<SparkState>() ?? holder.AddState(new SparkState());
            state.Orb = orb;
            state.Count = Mathf.Min(Mathf.Max(1, max), state.Count + count);
            Show(sim, holder, state, source);
        }

        /// <summary>The SPARKS status: there, with its count, while the unit holds any.</summary>
        private static void Show(BattleSimulation sim, Unit holder, SparkState state, Unit source)
        {
            var st = holder.GetStatus(StatusIds.Sparks);
            if (state.Count <= 0)
            {
                if (st != null) sim.RemoveStatus(holder, st);
                return;
            }
            if (st == null)
            {
                st = new StatusEffect { Id = StatusIds.Sparks, SourceId = (source ?? holder).Id, ExpiresAt = BattleSimulation.UntimedStatus };
                sim.ApplyStatus(holder, st, source ?? holder);
            }
            sim.SetStacks(holder, st, state.Count);
        }

        /// <summary>Subscribe the firing rule (once a battle: the granting behavior's Attach).</summary>
        public static void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => OnDamage(ctx.Sim, ctx.Other, ctx.Subject, ctx.Amount, ctx.Impact, ctx.Action));
        }

        private static void OnDamage(BattleSimulation sim, Unit holder, Unit victim, float amount, ImpactType impact, ActionDefinition def)
        {
            if (holder == null || victim == null || !holder.IsAlive || holder.Team == victim.Team) return;
            var state = holder.GetState<SparkState>();
            if (state == null || state.Count <= 0 || state.Orb == null || def == state.Orb) return;
            if (impact == ImpactType.Heavy)
            {
                int all = state.Count;
                state.Count = 0;
                state.Tally = 0f;
                var orb = state.Orb;
                string targetId = victim.Id;
                sim.Projectiles.StartEmitter(holder, orb, BurstInterval, all, 0f, (s, owner, d) => Fire(s, owner, d, targetId));
                Show(sim, holder, state, null);
                return;
            }
            if (amount <= 0f) return;
            float per = Mathf.Max(0.01f, state.Orb.Damage);
            state.Tally += amount;
            while (state.Tally + 1e-4f >= per && state.Count > 0)
            {
                state.Tally -= per;
                state.Count--;
                Fire(sim, holder, state.Orb, victim.Id);
            }
            if (state.Count <= 0) state.Tally = 0f;
            Show(sim, holder, state, null);
        }

        /// <summary>One spark leaves 'holder' in a random direction, homing on 'targetId'.</summary>
        private static void Fire(BattleSimulation sim, Unit holder, ActionDefinition orb, string targetId)
        {
            if (holder == null || !holder.IsAlive) return;
            float theta = sim.RandomValue() * Mathf.PI * 2f, z = sim.RandomValue() * 2f - 1f;
            float r = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            var dir = new Vector3(r * Mathf.Cos(theta), z, r * Mathf.Sin(theta));
            var spec = new ProjectileSpec
            {
                Speed = orb.ProjectileSpeed, Accel = orb.ProjectileAcceleration, MaxSpeed = Mathf.Max(orb.ProjectileSpeed, orb.ProjectileMaxSpeed),
                Homing = ProjectileHoming.Target, HomingDelay = orb.ProjectileHomingDelay, TurnRate = orb.ProjectileTurnRate, TurnGrowth = orb.ProjectileTurnGrowth,
                HitRadius = orb.ProjectileRadius, Lifetime = orb.ProjectileLifetime, PassesThrough = true, Unerring = true, OnlyTarget = true,
            };
            sim.Projectiles.Launch(holder, orb, holder.Position + Vector3.up * (holder.BodyHeight * 0.75f), dir, spec, targetId);
        }
    }
}
