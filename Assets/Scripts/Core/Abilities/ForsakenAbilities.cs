using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The Forsaken: a class with two forms. Its Strain works as Strain in every way, except that it never Unravels: when it reaches maximum, Entropy Beast interrupts what the Forsaken is doing
    /// (but not the ability whose cost took it there) and casts its DivergeAction (NEUROSIS: UNSTOPPABLE over the windup, then Diverged). Diverged (StatusIds.Diverged,
    /// NEUROSIS's SelfStatuses: faster, more Block, no Dash or Block), its Entropy drains 'drain' (15) a second and it gains
    /// HYSTERIA every 'hysteria_every' (1) second; at 'hysteria_limit' (20) stacks, as soon as it can act, its InsanityAction
    /// is cast (SHATTERED MIND: UNSTOPPABLE over the windup, then INSANE until it leaves the form: ForsakenRules.BecomeInsane), and once
    /// INSANE it drains 'frenzied_drain' (30) a second instead. At 0 Entropy its RegressAction is cast (REGRESSION:
    /// UNSTOPPABLE over the windup, then Composed). Each ability with a DivergedVersion is that one while Diverged; the
    /// numbers above are NEUROSIS's Params.
    /// </summary>
    public static class ForsakenRules
    {
        /// <summary>The Forsaken's innate passive.</summary>
        public const string EntropyBeast = "entropy_beast";

        /// <summary>
        /// Composed, the Forsaken can use any ability (Transcended too), whatever its Entropy: a cost that would take it past
        /// maximum just leaves it at maximum (AddStrain stops there), and NEUROSIS follows once it is done (NoteSpending).
        /// Diverged, it needs the room under maximum.
        /// </summary>
        public static bool CapsEntropy(Unit u)
        {
            return u != null && u.Passives.Contains(EntropyBeast) && !u.HasStatus(StatusIds.Diverged);
        }

        /// <summary>'u' is about to pay 'cost' Entropy for an ability. One that takes it to maximum or past it is still cast:
        /// NEUROSIS waits until it can act again (Tick), instead of cutting in.</summary>
        internal static void NoteSpending(Unit u, float cost)
        {
            if (cost > 0f && CapsEntropy(u) && !u.HasFlag(StatusFlags.InvertsStrainGain) && u.Strain + cost >= u.MaxStrain - 1e-3f) u.Psyche.DivergePending = true;
        }

        /// <summary>A Diverged Forsaken: no ability takes it past maximum Entropy, Block included (which any other unit may
        /// use past its maximum: BlockBehavior.AllowsStrainOverflow).</summary>
        public static bool HeldToLimit(Unit u)
        {
            return u != null && u.Passives.Contains(EntropyBeast) && u.HasStatus(StatusIds.Diverged);
        }

        private static FormShiftBehavior FormRules(Unit u)
        {
            var d = u.Definition != null ? u.Definition.DivergeAction : null;
            return d != null ? ActionBehaviors.Get(d.BehaviorId) as FormShiftBehavior : null;
        }

        /// <summary>Is 'u' winding up a change of form right now?</summary>
        private static bool Shifting(Unit u)
        {
            var a = u.ActiveAction; var def = u.Definition;
            return a != null && def != null && (a.Definition == def.DivergeAction || a.Definition == def.RegressAction);
        }

        /// <summary>The Forsaken's rules each tick: NEUROSIS at max Entropy; Diverged, Entropy draining, HYSTERIA building, REGRESSION at 0.</summary>
        internal static void Tick(BattleSimulation sim)
        {
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive || u.Definition == null || u.Definition.DivergeAction == null || !u.Passives.Contains(ForsakenRules.EntropyBeast)) continue;
                var rules = FormRules(u);
                if (rules == null) continue;
                bool shifting = Shifting(u);
                bool waitForVisions = ForsakenPsyche.Tick(sim, u);   // Wretched Visions' shockwave lands before NEUROSIS
                if (!u.HasStatus(StatusIds.Diverged))
                {
                    bool due = u.Psyche.DivergePending ? sim.FreeToAct(u) : u.Strain >= u.MaxStrain - 1e-3f;   // its own cost took it there: what it paid for comes first
                    if (!shifting && !waitForVisions && due) Shift(sim, u, u.Definition.DivergeAction);
                    continue;
                }
                if (shifting) continue;   // REGRESSION under way: the form holds still until it lands
                var div = u.Definition.DivergeAction;
                var hysteria = u.GetStatus(StatusIds.Hysteria);
                int limit = rules.HysteriaLimit(div);
                u.Psyche.FormSeconds += BattleSimulation.TickLength;
                float every = rules.HysteriaEvery(div);
                while (u.Psyche.FormSeconds >= every - 1e-4f)
                {
                    u.Psyche.FormSeconds -= every;
                    // HYSTERIA hurts: its damage per stack per second, for the stacks it had over this stretch, straight off its
                    // health (no Block, dodge or shield), then the next stack.
                    if (hysteria != null && hysteria.Stacks > 0) sim.LoseHealth(u, hysteria.Stacks * rules.HysteriaDamage(div) * every, StatusIds.Hysteria);
                    if (!u.IsAlive) break;
                    AddHysteria(sim, u, 1);
                    hysteria = u.GetStatus(StatusIds.Hysteria);
                }
                if (!u.IsAlive) continue;
                bool frenzied = hysteria != null && hysteria.Stacks >= limit;
                // Full HYSTERIA: SHATTERED MIND, the moment it is free to act (not cut into what it is doing).
                var shatter = u.Definition.InsanityAction;
                if (frenzied && !u.HasStatus(StatusIds.Insanity))
                {
                    if (shatter == null) BecomeInsane(sim, u);
                    else if ((u.ActiveAction == null || u.ActiveAction.Definition != shatter) && sim.FreeToAct(u)) Shift(sim, u, shatter);
                }
                sim.AddStrain(u, -rules.Drain(div, u.HasStatus(StatusIds.Insanity)) * BattleSimulation.TickLength);   // the faster drain once INSANE, not at full HYSTERIA
                if (u.Strain <= 1e-3f && u.Definition.RegressAction != null) Shift(sim, u, u.Definition.RegressAction);
            }
        }

        /// <summary>
        /// Entropy Beast casts 'def' (NEUROSIS or REGRESSION) for 'u' now: what it was doing is interrupted (a windup, a walk, a
        /// recovery, its orders). Stunned, held or in the air, it waits for the moment it is free.
        /// </summary>
        private static void Shift(BattleSimulation sim, Unit u, ActionDefinition def)
        {
            if (def == null || u.Phase == UnitPhase.Stunned || u.Phase == UnitPhase.Channeling || u.HeldById != null || u.IsHeldAloft || u.Grapple != null
                || u.GlideEnd >= 0f || u.FallLandAt >= 0f || u.HasStatus(StatusIds.Voided)) return;
            if (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Charging) sim.Interrupt(u, "entropy beast", false);
            if (u.Phase == UnitPhase.Moving) sim.EndMove(u, false);
            if (u.Phase == UnitPhase.Recovery) { u.Waiting = false; u.Phase = UnitPhase.Ready; u.PhaseEndsAt = sim.Now; }
            sim.ForceStart(u, UnitCommand.UseAction(u.Id, def, u.Id));
        }

        /// <summary>Add HYSTERIA stacks to the Forsaken, up to the limit (where Tick casts SHATTERED MIND, Diverged);
        /// once INSANE it builds no more. Stacks gained while Composed (Wretched Visions) do no harm until it is Diverged.</summary>
        public static void AddHysteria(BattleSimulation sim, Unit u, int n)
        {
            if (u == null || !u.IsAlive || n <= 0 || u.HasStatus(StatusIds.Insanity) || !u.Passives.Contains(ForsakenRules.EntropyBeast)) return;
            var rules = FormRules(u);
            if (rules == null) return;
            var h = u.GetStatus(StatusIds.Hysteria);
            if (h == null) { sim.ApplyStatus(u, h = new StatusEffect { Id = StatusIds.Hysteria, SourceId = u.Id, ExpiresAt = float.MaxValue }, u); }
            int limit = rules.HysteriaLimit(u.Definition.DivergeAction);
            if (h.Stacks < limit) sim.SetStacks(u, h, Mathf.Min(limit, h.Stacks + n));
        }

        /// <summary>
        /// INSANITY: MADNESS's rules (faster and stronger, out of its side's control: it basic-attacks the nearest target), and
        /// for as long as it lasts it is on no side: Team.Rogue, everyone's enemy, so both sides can hit it and the nearest unit
        /// of either side is its target. Its own side is kept (Unit.HomeTeam) and given back with REGRESSION (EndInsanity).
        /// </summary>
        public static void BecomeInsane(BattleSimulation sim, Unit u)
        {
            if (u == null || !u.IsAlive) return;
            if (!u.HomeTeam.HasValue) { u.HomeTeam = u.Team; u.Team = Team.Rogue; }
            var madness = sim.Rules.Madness;
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Insanity, SourceId = u.Id, ExpiresAt = float.MaxValue, Flags = StatusFlags.Maddened,
                Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, madness.ActionSpeed), Modifier.Mult(StatId.MoveSpeed, madness.MoveSpeed), Modifier.Mult(StatId.Dodge, madness.Dodge) }, Force = madness.Force,
            }, u);
            sim.Emit(EventType.TeamChanged, u.Id, null, u.Team);
        }

        /// <summary>INSANITY ends: the unit is back on its own side.</summary>
        public static void EndInsanity(BattleSimulation sim, Unit u)
        {
            if (u == null) return;
            if (u.HasStatus(StatusIds.Insanity)) sim.RemoveStatus(u, StatusIds.Insanity);
            if (!u.HomeTeam.HasValue) return;
            u.Team = u.HomeTeam.Value; u.HomeTeam = null;
            sim.Emit(EventType.TeamChanged, u.Id, null, u.Team);
        }

        /// <summary>
        /// The Forsaken changes form: each ability with a DivergedVersion swaps for it (or back), its basic attack included.
        /// Back to Composed, its HYSTERIA, its own MADNESS and the Diverged form's status go. Announced as FormChanged.
        /// </summary>
        public static void SetForm(BattleSimulation sim, Unit u, bool diverged)
        {
            if (u == null || !u.IsAlive) return;
            for (int i = 0; i < u.Actions.Count; i++)
            {
                var a = u.Actions[i];
                if (a == null) continue;
                if (diverged && a.DivergedVersion != null) u.Actions[i] = a.DivergedVersion;
                else if (!diverged) { var composed = ComposedOf(u, a); if (composed != null) u.Actions[i] = composed; }
            }
            var basic = u.Definition != null ? u.Definition.BasicAttack : null;
            if (basic != null) u.BasicAttackId = diverged && basic.DivergedVersion != null ? basic.DivergedVersion.Id : basic.Id;
            u.Psyche.FormSeconds = 0f;
            u.Psyche.DivergePending = false;
            if (!diverged)
            {
                sim.RemoveStatus(u, StatusIds.Diverged);
                sim.RemoveStatus(u, StatusIds.Hysteria);
                EndInsanity(sim, u);
                u.Psyche.BerserkLeft = 0;
                ForsakenPsyche.EndFrenzy(sim, u);
            }
            sim.Emit(EventType.FormChanged, u.Id, null, diverged);
        }

        /// <summary>The Composed ability whose Diverged form 'a' is, among 'u's class's abilities (null: 'a' isn't a Diverged form).</summary>
        private static ActionDefinition ComposedOf(Unit u, ActionDefinition a)
        {
            var def = u.Definition;
            if (def == null) return null;
            if (def.BasicAttack != null && def.BasicAttack.DivergedVersion == a) return def.BasicAttack;
            foreach (var c in def.Actions) if (c != null && c.DivergedVersion == a) return c;
            return null;
        }
    }

    /// <summary>NEUROSIS / REGRESSION (forsaken_form): the change of form, as it lands ('diverge' 1: to Diverged, 0: to Composed).</summary>
    public class FormShiftBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("diverge", 1f);
                yield return new BehaviorParam("drain", 15f);
                yield return new BehaviorParam("frenzied_drain", 30f);
                yield return new BehaviorParam("hysteria_every", 1f);
                yield return new BehaviorParam("hysteria_limit", 20f);
                yield return new BehaviorParam("hysteria_damage", 0.5f);   // per stack per second, straight off its health
            }
        }

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            if (Param(tip.Def, "diverge") <= 0.5f) return;
            tip.Stat("self_strain_per_second", -Param(tip.Def, "drain"));
            tip.Stat("frenzied_drain", -Param(tip.Def, "frenzied_drain"));
            tip.Stat("hysteria_interval", Param(tip.Def, "hysteria_every"));
            tip.Stat("hysteria_limit", Param(tip.Def, "hysteria_limit"));
            if (Param(tip.Def, "hysteria_damage") > 0f) tip.Stat("hysteria_damage", Param(tip.Def, "hysteria_damage"));
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            sim.EmitFx(a.Actor, null, Param(a.Definition, "diverge") > 0.5f ? "neurosis" : "regression", a.Definition, a.Actor.Position, a.ResolveAt - sim.Now);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            ForsakenRules.SetForm(sim, a.Actor, Param(a.Definition, "diverge") > 0.5f);
        }

        /// <summary>Strain it drains a second while Diverged: 'frenzied_drain' once INSANE, 'drain' before.</summary>
        public float Drain(ActionDefinition def, bool insane) { return Param(def, insane ? "frenzied_drain" : "drain"); }
        public float HysteriaEvery(ActionDefinition def) { return Mathf.Max(0.05f, Param(def, "hysteria_every")); }
        public int HysteriaLimit(ActionDefinition def) { return Mathf.Max(1, Mathf.RoundToInt(Param(def, "hysteria_limit"))); }
        public float HysteriaDamage(ActionDefinition def) { return Mathf.Max(0f, Param(def, "hysteria_damage")); }
    }

    /// <summary>SHATTERED MIND (shattered_mind): cast for the Forsaken once its HYSTERIA is full; as it lands, INSANITY.</summary>
    public class ShatteredMindBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip) { }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { ForsakenRules.BecomeInsane(sim, a.Actor); }
    }

    /// <summary>
    /// A single straight shot (projectile_shot: Divulge): one of the ability's projectiles fired the way it was aimed (a
    /// direction, like a line ability; given a unit instead, as the AI may, toward that unit), flying straight until it hits
    /// someone or its ProjectileLifetime runs out.
    /// </summary>
    public class ProjectileShotBehavior : ProjectileBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip);
            DescribeFlight(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            FireAlong(sim, a, this);
        }

        /// <summary>Fire one of 'a's projectiles straight the way it was aimed (its target unit if it has one, else its point); returns the direction.</summary>
        public static Vector3 FireAlong(BattleSimulation sim, ActionInstance a, ProjectileBehavior shooter)
        {
            var u = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            Vector3 from, dir;
            StraightShot(u, target, a.TargetPos, out from, out dir);   // at a unit: straight at it, height and all
            sim.Projectiles.Launch(u, def, from, dir, shooter.SpecFor(def), target != null && target != u ? target.Id : null, a.Tag);
            return dir;
        }
    }

    /// <summary>
    /// Fray The Mind (fray): one of the ability's projectiles toward the aimed point, flying straight, while the user is
    /// knocked DisplaceDistance (5m) the opposite way.
    /// </summary>
    public class FrayBehavior : ProjectileBehavior
    {
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike | AbilityRole.Escape; }
        public override bool MovesUser { get { return true; } }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip);
            DescribeFlight(tip);
            tip.StatOf("recoil", ActionStat.DisplaceDistance);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            Vector3 dir = ProjectileShotBehavior.FireAlong(sim, a, this);
            float back = a.Stat(ActionStat.DisplaceDistance);
            if (back > 0.01f && !u.IsRooted) sim.PushUnit(u, sim.ClampShove(u.Position, u.Position - dir * back), BattleSimulation.DisplaceDuration, u);
        }
    }

    /// <summary>
    /// Rampage (rampage): Gouge's dash down the aimed line (Range long, LineWidth wide), hitting every enemy on it; each one
    /// it strikes gives the user a HYSTERIA stack.
    /// </summary>
    public class RampageBehavior : GougeBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("hysteria_per_hit", 1f);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int before = effects.Count;
            base.OnResolve(sim, a, effects);
            var actor = a.Actor;
            for (int i = before; i < effects.Count; i++)
            {
                var atk = effects[i] as AttackEffect;
                if (atk == null) continue;
                var prev = atk.AfterHit;
                atk.AfterHit = (s, hit) => { if (prev != null) prev(s, hit); ForsakenRules.AddHysteria(s, actor, 1); };
            }
        }
    }

    // ------------------------------------------------------------------ the psyche kit
    /// <summary>
    /// The Forsaken's abilities that run on between casts (ForsakenPsyche.Tick) and its time in Diverged form: what
    /// each is still to do. On Unit.States (Unit.Psyche), made when first needed; no other unit has one.
    /// </summary>
    public class PsycheState : ControlState
    {
        public float FormSeconds;            // time in Diverged form toward its next HYSTERIA stack (ForsakenAbilities)
        public bool DivergePending;          // an ability's cost took it to maximum strain: NEUROSIS as soon as it can act
        public int BerserkLeft;              // Berserk: rampages still to come
        public Vector3 BerserkOrigin;        // ... aimed back toward here
        public ActionDefinition BerserkAction;   // ... Blind Rampage
        public float BerserkRadius;
        public string FrenzyTargetId;        // Madness Spills Forth: the unit it strikes (ally or enemy: BattleSimulation.CanUse lets it)
        public int FrenzyStrikes;            // ... basic attacks still to start
        public ActionInstance FrenzyCounted; // ... the last one counted
        public ActionDefinition FrenzyAction;   // ... the ability itself, whose SelfStatuses end with it
        public bool CacophonyPending;        // Miserable Cacophony: it took damage, and casts it once free
        public float PsycheHysteria;         // Wretched Visions: HYSTERIA building toward its next stack
    }

    // The Forsaken's second set of abilities. Pairs swap with the form (DivergedVersion);
    // the others are one form's only (ActionDefinition.Form). The rules that run between casts (Berserk's rampages,
    // Madness Spills Forth's strikes, Miserable Cacophony's auto-cast, Wretched Visions' charge) are in
    // ForsakenPsyche.Tick, called from ForsakenRules.Tick.

    /// <summary>
    /// A spread of homing shots (burst_volley: Controlled Burst): as it lands, 'count' (5) of its projectiles leave at once,
    /// each turned off the aimed direction by a random 0..'spread' (60) degrees in any direction (never into the ground),
    /// then homing as the definition says (the nearest enemy). Damage and stun are per projectile.
    /// </summary>
    public class BurstVolleyBehavior : ProjectileBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("count", 5f); yield return new BehaviorParam("spread", 60f); }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip, "damage_per_hit", "stun_per_hit");
            tip.Stat("projectiles", Param(tip.Def, "count"));
            tip.Stat("spread", Param(tip.Def, "spread"));
            DescribeFlight(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor; var def = a.Definition;
            var target = sim.GetUnit(a.TargetUnitId);
            Vector3 from, dir;
            StraightShot(u, target, a.TargetPos, out from, out dir);   // the spread is about the line straight at the unit, height and all
            int count = Mathf.Max(1, Mathf.RoundToInt(Param(def, "count")));
            float spread = Mathf.Clamp(Param(def, "spread"), 0f, 89f) * Mathf.Deg2Rad;
            for (int i = 0; i < count; i++)
                sim.Projectiles.Launch(u, def, from, Deviate(dir, sim.RandomValue() * spread, sim.RandomValue() * Mathf.PI * 2f), SpecFor(def), null, a.Tag);
        }

        /// <summary>'dir' (level) turned 'angle' radians off itself toward 'around' (0: to its right, PI/2: up), never below level.</summary>
        public static Vector3 Deviate(Vector3 dir, float angle, float around)
        {
            Vector3 right = new Vector3(dir.z, 0f, -dir.x);
            Vector3 off = right * Mathf.Cos(around) + Vector3.up * Mathf.Abs(Mathf.Sin(around));   // the lower half folded up: into the air, not the ground
            return (dir * Mathf.Cos(angle) + off * Mathf.Sin(angle)).normalized;
        }
    }

    /// <summary>
    /// A channelled barrage (channel_barrage): as it lands the user channels (ChannelSeconds), firing one of its projectiles
    /// every 'every' (0.2) seconds. 'aim' 0 (Porcupine): each leaves in a random direction around the user and homes as the
    /// definition says; 'aim' 1 (Agitation): each flies straight at where its target unit stands as it is fired, not
    /// leading it (the channel ends if the target is lost). Damage and stun are per projectile.
    /// </summary>
    public class ChannelBarrageBehavior : ProjectileBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("every", 0.2f); yield return new BehaviorParam("aim", 0f); }
        }

        public override bool ChannelLinks { get { return false; } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }

        public override void Describe(AbilityTip tip)
        {
            DescribeHit(tip, "damage_per_hit", "stun_per_hit");
            tip.Stat("interval", Param(tip.Def, "every"));
            DescribeFlight(tip);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            a.NextPulseAt = sim.Now;   // the first shot as the channel starts
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var u = a.Actor; var def = a.Definition;
            bool atTarget = Param(def, "aim") > 0.5f;
            var target = sim.GetUnit(a.TargetUnitId);
            if (atTarget && (target == null || !target.IsAlive || target == u)) return false;
            if (sim.Now + 1e-4f < a.NextPulseAt) return true;
            a.NextPulseAt += Mathf.Max(BattleSimulation.TickLength, Param(def, "every"));
            Vector3 from, dir;
            if (atTarget) StraightShot(u, target, target.Position, out from, out dir);   // straight at it, height and all (Agitation)
            else
            {
                float t = sim.RandomValue() * Mathf.PI * 2f; dir = new Vector3(Mathf.Cos(t), 0f, Mathf.Sin(t));
                from = u.Position + Vector3.up * (u.BodyHeight * 0.7f) + dir * u.BodyRadius;
            }
            sim.Projectiles.Launch(u, def, from, dir, SpecFor(def), atTarget ? target.Id : null, a.Tag);
            return true;
        }
    }

    /// <summary>
    /// A charged blast down a line (howling_end: Howling End): released toward a point, it hits every enemy on the line
    /// (LineWidth wide) and knocks each one back DisplaceDistance. Its range, damage, stun and knockback all grow with the
    /// charge, from x1 to x'max_scale' (3: +200%) at full charge.
    /// </summary>
    public class HowlingEndBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("max_scale", 3f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }
        public override bool RollsToHit(ActionDefinition def) { return true; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.StatOf("knockback", ActionStat.DisplaceDistance);
            tip.Stat("full_charge", Param(tip.Def, "max_scale"));
        }

        public static float Scale(ActionInstance a) { return a.Behavior.ChargeRangeScale(a.Definition, a.Charge); }

        /// <summary>Its reach (and its damage, stun and push) grow with the charge, up to 'max_scale' at full.</summary>
        public override float ChargeRangeScale(ActionDefinition def, float charge) { return Mathf.Lerp(1f, Mathf.Max(1f, Param(def, "max_scale")), Mathf.Clamp01(charge)); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor; var def = a.Definition;
            float scale = Scale(a);
            Vector3 dir = a.TargetPos - u.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            float length = a.Stat(ActionStat.Range) * scale, half = def.LineWidth * 0.5f, push = a.Stat(ActionStat.DisplaceDistance) * scale;
            foreach (var t in sim.State.Units)
            {
                if (!t.IsAlive || t == u || t.Team == u.Team || !sim.IsTargetableBy(t, u)) continue;
                Vector3 v = t.Position - u.Position; v.y = 0f;
                float along = Vector3.Dot(v, dir);
                if (along < -t.BodyRadius || along > length + t.BodyRadius) continue;
                if ((v - dir * along).magnitude > half + t.BodyRadius) continue;
                var atk = new AttackEffect { Source = u, TargetId = t.Id, Definition = def, Tag = a.Tag, DamageMultiplier = a.DamageMultiplier * scale, StunMultiplier = scale, IgnoreRange = true };
                if (push > 0.01f) { atk.HasPush = true; atk.PushTo = sim.ClampShove(t.Position, t.Position + dir * push); }
                effects.Add(atk);
            }
        }
    }

    /// <summary>
    /// Berserk (berserk): UNSTOPPABLE through the windup (SelfStatusesDuringWindup); as it lands the user is set on 'casts'
    /// (5) uses of its LinkedAction (Blind Rampage), each aimed toward where Berserk was cast from, turned a random -90..90
    /// degrees. They follow one another as soon as it is free to act (ForsakenPsyche.Tick): a cast cut short
    /// still counts, and one it can't start yet (stunned) waits.
    /// </summary>
    public class BerserkBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("casts", 5f); } }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Strike; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override IEnumerable<ActionDefinition> ActsThrough(ActionDefinition def) { if (def.LinkedAction != null) yield return def.LinkedAction; }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("casts", Param(tip.Def, "casts"));
            tip.Stat("radius", tip.Def.AreaRadius);
            var r = tip.Def.LinkedAction;
            if (r == null) return;
            tip.StatOf("damage_per_hit", r, ActionStat.Damage);
            if (r.StunDuration > 0f) tip.StatOf("stun_per_hit", r, ActionStat.StunDuration);
            tip.StatOf("dash", r, ActionStat.Range);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            if (a.Definition.LinkedAction == null) return;
            u.Psyche.BerserkLeft = Mathf.Max(0, Mathf.RoundToInt(Param(a.Definition, "casts")));
            u.Psyche.BerserkOrigin = u.Position;
            u.Psyche.BerserkAction = a.Definition.LinkedAction;
            u.Psyche.BerserkRadius = a.Definition.AreaRadius;
        }
    }

    /// <summary>
    /// Blind Rampage (blind_rampage): Rampage's dash down the aimed line, but blind: it strikes everyone on the line, allies
    /// as well as enemies, and each unit struck gives the user a HYSTERIA stack.
    /// </summary>
    public class BlindRampageBehavior : GougeBehavior
    {
        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("hysteria_per_hit", 1f);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor; var def = a.Definition;
            if (actor.IsRooted) return;
            Vector3 dir = a.TargetPos - actor.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            float range = a.Stat(ActionStat.Range), half = def.LineWidth * 0.5f;
            Vector3 end = sim.PhaseLanding(actor.Position, actor.Position + dir * range);
            foreach (var t in sim.State.Units)
            {
                if (!t.IsAlive || t == actor) continue;
                Vector3 v = t.Position - actor.Position; v.y = 0f;
                float along = Vector3.Dot(v, dir);
                if (along < -t.BodyRadius || along > range + t.BodyRadius || (v - dir * along).magnitude > half + t.BodyRadius) continue;
                effects.Add(new AttackEffect
                {
                    Source = actor, TargetId = t.Id, Definition = def, DamageMultiplier = a.DamageMultiplier, Tag = a.Tag, IgnoreRange = true, IgnoreCover = true,
                    AfterHit = (s, hit) => ForsakenRules.AddHysteria(s, actor, 1),
                });
            }
            sim.SlideUnitTo(actor, end, BattleSimulation.DashDuration, end);
        }
    }

    /// <summary>
    /// A channel on the user (withdrawal: Withdrawal): it channels (ChannelSeconds) with 'weakpoints' (4) of its own
    /// weakpoints open, the first behind it, for as long as the channel lasts; its SelfStatuses (the strain it sheds) last
    /// the channel too, and come off when it ends however it ends.
    /// </summary>
    public class WithdrawalBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("weakpoints", 4f); } }

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("self_weakpoints", Param(tip.Def, "weakpoints"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            int n = Mathf.RoundToInt(Param(a.Definition, "weakpoints"));
            if (n > 0) sim.Weakpoints.Add(u, n, sim.Weakpoints.Behind(a), a.Definition.ChannelSeconds, u, a);   // bound to the channel (WeakpointSystem.Tick)
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken) { ChannelSelf.EndSelfStatuses(sim, a); }
    }

    /// <summary>The SelfStatuses a channel holds up come off when it ends (Withdrawal, Paranoia).</summary>
    public static class ChannelSelf
    {
        public static void EndSelfStatuses(BattleSimulation sim, ActionInstance a)
        {
            sim.RemoveStatusesFrom(a.Actor, a.Definition.SelfStatuses, a.Actor.Id);
        }
    }

    /// <summary>
    /// Paranoia (strain_siphon): a channel on an enemy (ChanneledStatus: its TargetStatusesOnHit, the strain it gains and
    /// CRIPPLED, last the channel) while the user's SelfStatuses (the strain it sheds) last it too.
    /// </summary>
    public class StrainSiphonBehavior : ChanneledStatusBehavior
    {
        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            base.OnChannelEnd(sim, a, broken);
            ChannelSelf.EndSelfStatuses(sim, a);
        }
    }

    /// <summary>
    /// Madness Spills Forth (madness_spills): 'hysteria' (5) HYSTERIA as the windup starts; as it lands, the user dashes
    /// at the nearest unit within Range, ally or enemy, and sets on it: 'strikes' (3) basic attacks with its SelfStatuses
    /// (the burst of action speed), chasing it as it goes (ForsakenPsyche.Tick), until they are done or it is lost.
    /// </summary>
    public class MadnessSpillsBehavior : ActionBehavior
    {
        public override IEnumerable<ActionDefinition> AlsoCasts(ActionDefinition def, UnitDefinition user) 
        {
            if (user == null || user.BasicAttack == null) yield break;
            var struck = user.BasicAttack;   // the one of the form it is used in
            yield return def.Form == FormLock.Diverged && struck.DivergedVersion != null ? struck.DivergedVersion : struck;
        }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("hysteria", 5f); yield return new BehaviorParam("strikes", 3f); }
        }

        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Gapcloser | AbilityRole.Strike; }
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }
        public override bool MovesUser { get { return true; } }
        public override bool Dashes { get { return true; } }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("hysteria", Param(tip.Def, "hysteria"));
            tip.StatOf("dash", ActionStat.Range);
            tip.Stat("strikes", Param(tip.Def, "strikes"));
        }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = actor.IsRooted ? "immobilized" : null;
            return reason == null;
        }

        public override void OnWindupStart(BattleSimulation sim, ActionInstance a)
        {
            ForsakenRules.AddHysteria(sim, a.Actor, Mathf.RoundToInt(Param(a.Definition, "hysteria")));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor;
            Unit nearest = null; float best = a.Stat(ActionStat.Range);
            foreach (var t in sim.State.Units)
            {
                if (!t.IsAlive || t == u || !sim.IsTargetableBy(t, u) || t.IsMakina) continue;
                float d = Vector3.Distance(u.Position, t.Position);
                if (d <= best) { best = d; nearest = t; }
            }
            u.Psyche.FrenzyAction = a.Definition;
            if (nearest == null) return;
            if (!u.IsRooted) sim.PhaseDashBeside(u, nearest, BattleSimulation.DashDuration);
            u.Psyche.FrenzyTargetId = nearest.Id;
            u.Psyche.FrenzyStrikes = Mathf.Max(0, Mathf.RoundToInt(Param(a.Definition, "strikes")));
            u.Psyche.FrenzyCounted = null;
        }
    }

    /// <summary>
    /// Feast (feast): a bite (the basic attack's hit) dealing its Damage plus 'missing_share' (0.25) of the target's missing
    /// health. A bite that kills heals the user 'heal_on_kill' (35) and gives it 'hysteria_on_kill' (5) HYSTERIA.
    /// </summary>
    public class FeastBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("missing_share", 0.25f); yield return new BehaviorParam("heal_on_kill", 35f); yield return new BehaviorParam("hysteria_on_kill", 5f); }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("missing_health_damage", Param(tip.Def, "missing_share"));
            tip.Stat("heal_on_kill", Param(tip.Def, "heal_on_kill"));
            tip.Stat("hysteria_on_kill", Param(tip.Def, "hysteria_on_kill"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            var actor = a.Actor; var def = a.Definition;
            float baseDamage = Mathf.Max(0.01f, a.Stat(ActionStat.Damage));
            for (int i = first; i < effects.Count; i++)
            {
                var atk = effects[i] as AttackEffect;
                var t = atk != null ? sim.GetUnit(atk.TargetId) : null;
                if (t == null) continue;
                float bonus = Param(def, "missing_share") * Mathf.Max(0f, t.MaxHealth - t.Health);
                atk.DamageMultiplier *= (baseDamage + bonus) / baseDamage;
                var prev = atk.AfterHit;
                atk.AfterHit = (s, hit) =>
                {
                    if (prev != null) prev(s, hit);
                    if (hit.Target == null || hit.Target.IsAlive) return;
                    s.RestoreHealth(actor, Param(def, "heal_on_kill"));
                    ForsakenRules.AddHysteria(s, actor, Mathf.RoundToInt(Param(def, "hysteria_on_kill")));
                };
            }
        }
    }

    /// <summary>
    /// Shatter The Foundations (shatter_foundations): a heavy blow (the basic attack's hit) that gives the user 'hysteria'
    /// (3) HYSTERIA; Transcended, it deals 'transcend_damage' (30) more and gives 'transcend_hysteria' (6) instead.
    /// </summary>
    public class ShatterFoundationsBehavior : BasicAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("hysteria", 3f); yield return new BehaviorParam("transcend_damage", 30f); yield return new BehaviorParam("transcend_hysteria", 6f); }
        }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("hysteria", Param(tip.Def, "hysteria"));
            tip.Stat("transcend_damage", Param(tip.Def, "transcend_damage"));
            tip.Stat("transcend_hysteria", Param(tip.Def, "transcend_hysteria"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            int first = effects.Count;
            base.OnResolve(sim, a, effects);
            var def = a.Definition;
            if (a.Transcended)
            {
                float baseDamage = Mathf.Max(0.01f, a.Stat(ActionStat.Damage));
                for (int i = first; i < effects.Count; i++)
                {
                    var atk = effects[i] as AttackEffect;
                    if (atk != null) atk.DamageMultiplier *= (baseDamage + Param(def, "transcend_damage")) / baseDamage;
                }
            }
            ForsakenRules.AddHysteria(sim, a.Actor, Mathf.RoundToInt(Param(def, a.Transcended ? "transcend_hysteria" : "hysteria")));
        }
    }

    /// <summary>
    /// Miserable Cacophony (cacophony): heals the user its Heal and puts 'ally_strain' (15) strain on every ally within
    /// AreaRadius (its own strain is its StrainOnSelf). It casts itself when the user takes damage and it is off cooldown,
    /// as soon as the user is free to act (ForsakenPsyche.Tick).
    /// </summary>
    public class CacophonyBehavior : ActionBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("ally_strain", 15f); } }

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            tip.StatOf("heal", ActionStat.Heal);
            tip.StatOf("radius", ActionStat.AreaRadius);
            tip.Stat("ally_strain", Param(tip.Def, "ally_strain"));
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx =>
            {
                var u = ctx.Subject;
                if (u != null && u.IsAlive && ctx.Amount > 0f && u.Actions.Exists(x => x != null && x.BehaviorId == "cacophony")) u.Psyche.CacophonyPending = true;
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var u = a.Actor; var def = a.Definition;
            float heal = a.Stat(ActionStat.Heal);
            if (heal > 0f) sim.RestoreHealth(u, heal);
            float radius = a.Stat(ActionStat.AreaRadius), strain = Param(def, "ally_strain");
            foreach (var t in sim.State.Units)
                if (t.IsAlive && t != u && t.Team == u.Team && Vector3.Distance(t.Position, u.Position) <= radius) sim.AddStrain(t, strain);
        }
    }

    /// <summary>
    /// Wretched Visions (wretched_visions): a charge (ChargeStrainPerSecond: strain building) that gives the user
    /// 'hysteria_per_second' (3) HYSTERIA while it charges (harmless until Diverged). Released, a shockwave of AreaRadius
    /// around the user stuns every enemy in it (AreaAttack). It releases itself at MaxChargeSeconds, and at maximum strain,
    /// after which NEUROSIS follows (ForsakenPsyche.Tick).
    /// </summary>
    public class WretchedVisionsBehavior : AreaAttackBehavior
    {
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("hysteria_per_second", 3f); } }
        public override IEnumerable<ActionDefinition> AlsoCasts(ActionDefinition def, UnitDefinition user) { if (user != null) yield return user.DivergeAction; }

        public override void Describe(AbilityTip tip)
        {
            base.Describe(tip);
            tip.Stat("hysteria_per_second", Param(tip.Def, "hysteria_per_second"));
        }
    }

    /// <summary>The Forsaken's abilities that run on between casts, each tick (ForsakenRules.Tick runs this per Forsaken).</summary>
    public static class ForsakenPsyche
    {
        /// <summary>
        /// The Forsaken's abilities that go on between casts, each tick: Wretched Visions' charge (its HYSTERIA, releasing at
        /// its limit or maximum strain), Berserk's rampages, Madness Spills Forth's strikes, Miserable Cacophony's auto-cast.
        /// Returns true if it released Wretched Visions this tick (NEUROSIS waits for the shockwave to land).
        /// </summary>
        internal static bool Tick(BattleSimulation sim, Unit u)
        {
            // Wretched Visions charging.
            if (u.Phase == UnitPhase.Charging && u.ActiveAction != null && u.ActiveAction.Behavior is WretchedVisionsBehavior)
            {
                var a = u.ActiveAction;
                u.Psyche.PsycheHysteria += a.Behavior.Param(a.Definition, "hysteria_per_second") * BattleSimulation.TickLength;
                if (u.Psyche.PsycheHysteria >= 1f) { int n = Mathf.FloorToInt(u.Psyche.PsycheHysteria); u.Psyche.PsycheHysteria -= n; ForsakenRules.AddHysteria(sim, u, n); }
                bool full = sim.ChargeLevel(u) >= 1f - 1e-4f;   // at its user's action speed
                if (full || u.Strain >= u.MaxStrain - 1e-3f)
                {
                    u.Psyche.PsycheHysteria = 0f;
                    string why;
                    sim.ReleaseCharge(u, UnitCommand.UseAction(u.Id, a.Definition, u.Id), out why);
                    return true;
                }
                return false;
            }
            if (u.ActiveAction != null && u.ActiveAction.Behavior is WretchedVisionsBehavior) return true;   // the shockwave is about to land

            // Berserk: the next rampage as soon as it is free (a cast cut short counts; Composed again, the rest are off).
            if (u.Psyche.BerserkLeft > 0)
            {
                if (!u.HasStatus(StatusIds.Diverged) || u.Psyche.BerserkAction == null) u.Psyche.BerserkLeft = 0;
                else if (sim.FreeToAct(u))
                {
                    Vector3 to = u.Psyche.BerserkOrigin - u.Position; to.y = 0f;
                    float turn = (sim.RandomValue() * 2f - 1f) * Mathf.PI * 0.5f;
                    float baseAngle = to.sqrMagnitude > 0.25f ? Mathf.Atan2(to.z, to.x) : sim.RandomValue() * Mathf.PI * 2f;
                    Vector3 dir = new Vector3(Mathf.Cos(baseAngle + turn), 0f, Mathf.Sin(baseAngle + turn));
                    var rampage = u.Psyche.BerserkAction;
                    u.Psyche.BerserkLeft--;
                    sim.ForceStart(u, UnitCommand.UseActionAt(u.Id, rampage, u.Position + dir * u.ActionStat(rampage, ActionStat.Range)));
                    return false;
                }
            }

            // Madness Spills Forth: strike the target with the basic attack until the strikes are done or it is lost.
            if (u.Psyche.FrenzyStrikes > 0 || u.Psyche.FrenzyTargetId != null)
            {
                var t = sim.GetUnit(u.Psyche.FrenzyTargetId);
                if (u.Phase == UnitPhase.Windup && u.ActiveAction != null && u.ActiveAction.Definition.Id == u.BasicAttackId && u.ActiveAction != u.Psyche.FrenzyCounted)
                {
                    u.Psyche.FrenzyCounted = u.ActiveAction;
                    u.Psyche.FrenzyStrikes--;
                }
                bool lost = t == null || !t.IsAlive || !sim.IsTargetableBy(t, u) || !u.HasStatus(StatusIds.Diverged);
                bool striking = u.ActiveAction != null && u.ActiveAction == u.Psyche.FrenzyCounted;
                if (lost || (u.Psyche.FrenzyStrikes <= 0 && !striking)) EndFrenzy(sim, u);
                else if (u.Psyche.FrenzyStrikes > 0 && u.Phase == UnitPhase.Ready && u.HeldById == null && !u.IsHeldAloft)
                {
                    var basic = u.Actions.Find(x => x != null && x.Id == u.BasicAttackId);
                    string why;
                    if (basic != null) { sim.DropOrders(u); sim.TryStartCommand(u, UnitCommand.UseAction(u.Id, basic, t.Id), out why); }
                }
            }

            // Miserable Cacophony: cast for it once it is free, if still off cooldown.
            if (u.Psyche.CacophonyPending)
            {
                var cac = u.Actions.Find(x => x != null && x.BehaviorId == "cacophony");
                if (cac == null || !FormAllows(u, cac) || u.CooldownReadyAt.ContainsKey(cac.Id) && u.CooldownReadyAt[cac.Id] > sim.Now + 1e-4f) u.Psyche.CacophonyPending = false;
                else if (sim.FreeToAct(u) && !u.Psyche.DivergePending && u.Psyche.FrenzyStrikes <= 0 && u.Psyche.BerserkLeft <= 0)
                {
                    u.Psyche.CacophonyPending = false;
                    sim.ForceStart(u, UnitCommand.UseAction(u.Id, cac, u.Id));
                }
            }
            return false;
        }

        internal static void EndFrenzy(BattleSimulation sim, Unit u)
        {
            u.Psyche.FrenzyStrikes = 0; u.Psyche.FrenzyTargetId = null; u.Psyche.FrenzyCounted = null;
            if (u.Psyche.FrenzyAction != null) sim.RemoveStatusesFrom(u, u.Psyche.FrenzyAction.SelfStatuses, u.Id);   // its HASTE, and no other's
            u.Psyche.FrenzyAction = null;
        }

        /// <summary>Does 'u's form let it use 'def' (ActionDefinition.Form)?</summary>
        private static bool FormAllows(Unit u, ActionDefinition def)
        {
            bool diverged = u.HasStatus(StatusIds.Diverged);
            return def.Form == FormLock.Any || (def.Form == FormLock.Diverged) == diverged;
        }
    }
}
