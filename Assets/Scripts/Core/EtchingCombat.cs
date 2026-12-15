using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Per battle counts an Etching keeps on its unit: uses of an ability (Burst), times a once-a-battle effect went off
    /// (Buffer Overflow), the auto follow-up waiting for the unit to be ready (Followup Link).</summary>
    public class EtchingUseState : ControlState
    {
        public readonly Dictionary<string, int> Counts = new Dictionary<string, int>();
        public UnitCommand AutoPending;   // Followup Link: the partner's use, once the unit is ready
        public string AutoUse;            // the ability now being used as an auto follow-up: it leads to nothing more
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }

        public int Count(string key) { int n; return Counts.TryGetValue(key, out n) ? n : 0; }
        public void Add(string key) { Counts[key] = Count(key) + 1; }
    }

    /// <summary>
    /// The walk under way was Transcended (UnitCommand.Transcend on a Move, allowed by BattleHooks.WalkTranscends): it can't be
    /// cancelled (BattleSimulation.CanCancelMove), and rules give it its effects while it lasts (EtchingCombat).
    /// </summary>
    public class TranscendedWalkState : ControlState
    {
        public bool Voided;   // Void Move put it in the void for the walk
        public bool Ending;   // a new walk, not Transcended, starts: this one's effects end (WalkStarting)
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// The rules of the content pass's Etchings that aren't just numbers (EtchingDefinition.Trait; their numbers in Params):
    ///   lifesteal        LIFESTEAL of 'share' (0.2) for the battle (StatusIds.Lifesteal; its health cost is a UnitModifier).
    ///   clear_minded     HASTE (action speed) up to 'haste' (0.5) at no strain, FORCE up to 'force' (0.5) at max strain, in step.
    ///   red_haze         HASTE of 'per_missing' (1) for each share of missing health (1% per 1%).
    ///   buffer_overflow  once a battle per copy, at max strain: a 'radius' (15m) wave sheds 'share' (0.5) of max strain, split
    ///                    evenly as strain among the enemies it reaches.
    ///   weights          damage it deals makes the enemy WEIGHTED for 'seconds' (1): walking 'move_slow' (0.3) slower, and a
    ///                    flyer held 'height_slow' (0.6) lower.
    ///   break            its Heavy impacts lose 'force_loss' (0.2) FORCE and stun 'stun_bonus' (0.4) longer.
    ///   commitment       a plan of 'min_abilities' (3) or more abilities (walks don't count; a dash isn't one) gives them all
    ///                    'haste' (0.5) HASTE (StatusIds.Committed, spent by each).
    ///   transcend_move   a Transcended walk: 'speed' (1: +100%) move speed, reaction time 0 (it stops for danger at once), and it
    ///                    can't be cancelled.
    ///   void_move        a Transcended walk: VOIDED while it lasts, for 'strain_per_second' (5) strain a second; VOIDED, it doesn't
    ///                    look out for danger (BattleSimulation.WatchesWalk), so nothing stops the walk.
    ///   void_dash        VOIDED while it dashes.
    ///   heavy_dash       a Transcended Dash hits every enemy along its path with a Heavy impact, stunning 'stun' (1s).
    /// Lifesteal and Strain Heal on hits (StatId.Lifesteal, ActionStat.Lifesteal, ActionStat.StrainHeal) and Followup Link's
    /// auto follow-up (FollowupGrant.Auto) are here too.
    /// </summary>
    public static class EtchingCombat
    {
        public const string Lifesteal = "lifesteal";
        public const string ClearMinded = "clear_minded";
        public const string RedHaze = "red_haze";
        public const string BufferOverflow = "buffer_overflow";
        public const string Weights = "weights";
        public const string Break = "break";
        public const string Commitment = "commitment";
        public const string TranscendMove = "transcend_move";
        public const string VoidMove = "void_move";
        public const string VoidDash = "void_dash";
        public const string HeavyDash = "heavy_dash";

        public const string ClearMindedStatus = "clear_minded";
        public const string RedHazeStatus = "red_haze";
        public const string TranscendedWalkStatus = "transcended_walk";

        public static void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => Drain(sim, ctx));
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => Weigh(sim, ctx));
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx => NoteUse(ctx.Subject, ctx.Action));
            sim.Triggers.Subscribe(TriggerType.ActionResolved, ctx => NoteAutoLink(sim, ctx.Subject, ctx.Action));
            sim.Triggers.Subscribe(TriggerType.UnitReady, ctx => FireAutoLink(sim, ctx.Subject));
            sim.AddHitRule(HitStage.Damage, (s, hit) => BreakHeavy(hit));
            var h = sim.Hooks;
            h.AbilityStarting.Add((s, c) => Empowerment.Tick(s, c.Unit));   // conditions as they stand now, before its windup (a use at the start, before any tick)
            h.AbilityStarting.Add((s, c) => Commit(s, c.Unit, c.Def));
            h.WalkTranscends.Add((s, c) => { if (Has(c.Unit, TranscendMove) || Has(c.Unit, VoidMove)) c.Result = true; });
            h.WalkStarting.Add((s, u) => BeginTranscendedWalk(s, u));
            h.Dashing.Add((s, c) => Dash(s, c));
        }

        /// <summary>Every tick: the effects that follow the unit's state (HASTE and FORCE from strain or health, LIFESTEAL,
        /// Buffer Overflow, a Transcended walk's), and EMPOWERED (Empowerment).</summary>
        public static void Tick(BattleSimulation sim)
        {
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive) continue;
                TickWalk(sim, u);
                if (u.Traits.Count > 0)
                {
                    TickLifesteal(sim, u);
                    TickClearMinded(sim, u);
                    TickRedHaze(sim, u);
                    TickOverflow(sim, u);
                    TickCommitment(sim, u);
                }
                Empowerment.Tick(sim, u);
            }
        }

        private static bool Has(Unit u, string trait) { return u != null && u.TraitCount(trait) > 0; }

        private static float Sum(Unit u, string trait, string key, float fallback)
        {
            float v = 0f;
            foreach (var t in u.Traits) if (t.Id == trait) v += t.Param(key, fallback);
            return v;
        }

        private static float First(Unit u, string trait, string key, float fallback)
        {
            foreach (var t in u.Traits) if (t.Id == trait) return t.Param(key, fallback);
            return fallback;
        }

        private static EtchingUseState Uses(Unit u) { return u.GetState<EtchingUseState>() ?? u.AddState(new EtchingUseState()); }

        // ------------------------------------------------------------------ statuses held while a condition holds

        /// <summary>
        /// Keep 'u' holding the status 'id' from 'origin' with these modifiers, until removed (Hold again with none to take it
        /// off). Changed numbers retune it in place, so a value that moves each tick makes no events.
        /// </summary>
        public static void Hold(BattleSimulation sim, Unit u, string id, object origin, List<Modifier> mods, List<ActionModifier> actionMods = null)
        {
            StatusEffect held = null;
            foreach (var s in u.Statuses) if (s.Id == id && Equals(s.Origin, origin)) { held = s; break; }
            bool want = (mods != null && mods.Count > 0) || (actionMods != null && actionMods.Count > 0);
            if (!want) { if (held != null) sim.RemoveStatus(u, held); return; }
            if (held == null)
            {
                sim.ApplyStatus(u, new StatusEffect { Id = id, SourceId = u.Id, Origin = origin, ExpiresAt = float.MaxValue, Modifiers = mods, ActionModifiers = actionMods }, u);
                return;
            }
            if (!Same(held.Modifiers, mods)) sim.RetuneStatus(u, held, mods);
            if (!SameActions(held.ActionModifiers, actionMods)) held.ActionModifiers = actionMods;
        }

        private static bool Same(List<Modifier> a, List<Modifier> b)
        {
            int na = a != null ? a.Count : 0, nb = b != null ? b.Count : 0;
            if (na != nb) return false;
            for (int i = 0; i < na; i++) if (a[i].Stat != b[i].Stat || a[i].Op != b[i].Op || Mathf.Abs(a[i].Value - b[i].Value) > 1e-5f) return false;
            return true;
        }

        private static bool SameActions(List<ActionModifier> a, List<ActionModifier> b)
        {
            int na = a != null ? a.Count : 0, nb = b != null ? b.Count : 0;
            if (na != nb) return false;
            for (int i = 0; i < na; i++)
                if (a[i].ActionId != b[i].ActionId || a[i].Stat != b[i].Stat || a[i].Op != b[i].Op || Mathf.Abs(a[i].Value - b[i].Value) > 1e-5f) return false;
            return true;
        }

        /// <summary>A share rounded to whole percents: a value that drifts every tick only retunes its status as it crosses one.</summary>
        private static float Percent(float share) { return Mathf.Round(share * 100f) / 100f; }

        private static List<Modifier> One(StatId stat, float mult) { return mult > 1f + 1e-4f ? new List<Modifier> { Modifier.Mult(stat, mult) } : null; }

        // ------------------------------------------------------------------ LIFESTEAL and Strain Heal

        private static void TickLifesteal(BattleSimulation sim, Unit u)
        {
            float share = Sum(u, Lifesteal, "share", 0.2f);
            Hold(sim, u, StatusIds.Lifesteal, Lifesteal, share > 1e-4f ? new List<Modifier> { Modifier.Add(StatId.Lifesteal, share) } : null);
        }

        /// <summary>Damage dealt: LIFESTEAL heals the dealer that share of it (its own and the ability's), Strain Heal sheds that share as strain.</summary>
        private static void Drain(BattleSimulation sim, TriggerContext ctx)
        {
            var src = ctx.Other;
            if (src == null || !src.IsAlive || src == ctx.Subject || ctx.Amount <= 0f) return;
            float steal = Mathf.Max(0f, src.Stat(StatId.Lifesteal, 0f)) + (ctx.Action != null ? Mathf.Max(0f, src.ActionStat(ctx.Action, ActionStat.Lifesteal, 0f)) : 0f);
            if (steal > 0f && src.Health < src.MaxHealth) sim.HealUnit(src, ctx.Amount * steal, src);
            float relief = ctx.Action != null ? Mathf.Max(0f, src.ActionStat(ctx.Action, ActionStat.StrainHeal, 0f)) : 0f;
            if (relief > 0f && src.Strain > 0f) sim.AddStrain(src, -Mathf.Min(src.Strain, ctx.Amount * relief), false);
        }

        // ------------------------------------------------------------------ HASTE and FORCE from strain and health

        private static void TickClearMinded(BattleSimulation sim, Unit u)
        {
            float haste = 0f, force = 0f;
            if (Has(u, ClearMinded))
            {
                float strain = u.MaxStrain > 0f ? Mathf.Clamp01(u.Strain / u.MaxStrain) : 0f;
                haste = Percent(Sum(u, ClearMinded, "haste", 0.5f) * (1f - strain));   // the lower the strain, the faster
                force = Percent(Sum(u, ClearMinded, "force", 0.5f) * strain);         // the higher, the harder it hits
            }
            Hold(sim, u, ClearMindedStatus, ClearMinded, One(StatId.ActionSpeed, 1f + haste));
            Hold(sim, u, StatusIds.Force, ClearMinded, One(StatId.DamageDealt, 1f + force));
        }

        private static void TickRedHaze(BattleSimulation sim, Unit u)
        {
            float haste = 0f;
            if (Has(u, RedHaze) && u.MaxHealth > 0f)
                haste = Percent(Sum(u, RedHaze, "per_missing", 1f) * Mathf.Clamp01(1f - u.Health / u.MaxHealth));
            Hold(sim, u, RedHazeStatus, RedHaze, One(StatId.ActionSpeed, 1f + haste));
        }

        // ------------------------------------------------------------------ Buffer Overflow

        private static void TickOverflow(BattleSimulation sim, Unit u)
        {
            int copies = u.TraitCount(BufferOverflow);
            if (copies == 0 || u.MaxStrain <= 0f || u.Strain < u.MaxStrain - 1e-3f) return;
            var uses = Uses(u);
            if (uses.Count(BufferOverflow) >= copies) return;   // once a battle for each copy
            uses.Add(BufferOverflow);
            float shed = Mathf.Clamp01(First(u, BufferOverflow, "share", 0.5f)) * u.MaxStrain;
            float radius = First(u, BufferOverflow, "radius", 15f);
            sim.AddStrain(u, -shed, false);
            var hit = new List<Unit>();
            foreach (var e in sim.EnemiesOf(u))
            {
                if (!e.IsAlive || sim.IsVoided(e)) continue;
                Vector3 d = e.Position - u.Position; d.y = 0f;
                if (d.magnitude <= radius + e.BodyRadius) hit.Add(e);
            }
            foreach (var e in hit) sim.AddStrain(e, shed / hit.Count);   // what it sheds, split evenly
            sim.EmitFx(u, null, "buffer_overflow", null, u.Position, radius);
        }

        // ------------------------------------------------------------------ Weights and Break

        private static void Weigh(BattleSimulation sim, TriggerContext ctx)
        {
            var src = ctx.Other; var target = ctx.Subject;
            if (src == null || target == null || !target.IsAlive || target.Team == src.Team || ctx.Amount <= 0f || !Has(src, Weights)) return;
            float move = Mathf.Clamp01(First(src, Weights, "move_slow", 0.3f)), lower = Mathf.Clamp01(First(src, Weights, "height_slow", 0.6f));
            sim.ApplyStatus(target, new StatusEffect
            {
                Id = StatusIds.Weighted, SourceId = src.Id, Origin = Weights, ExpiresAt = sim.Now + First(src, Weights, "seconds", 1f),
                Modifiers = new List<Modifier> { Modifier.Mult(StatId.MoveSpeed, 1f - move), Modifier.Mult(StatId.FlightHeight, 1f - lower) },
            }, src);
        }

        /// <summary>Break: a Heavy impact deals as if its FORCE were 'force_loss' lower, and stuns 'stun_bonus' longer.</summary>
        private static void BreakHeavy(HitContext hit)
        {
            var src = hit.Source;
            if (src == null || hit.Impact != ImpactType.Heavy || !Has(src, Break)) return;
            float force = src.DamageDealtMult();
            if (force > 1e-4f) hit.DamageMultiplier *= Mathf.Max(0f, force - Sum(src, Break, "force_loss", 0.2f)) / force;
            hit.StunScale *= 1f + Sum(src, Break, "stun_bonus", 0.4f);
        }

        // ------------------------------------------------------------------ Commitment

        /// <summary>A plan of min_abilities or more abilities (the one starting and those queued behind it): each gets 'haste'
        /// HASTE, spent one use per ability (StatusIds.Committed).</summary>
        private static void Commit(BattleSimulation sim, Unit u, ActionDefinition def)
        {
            if (!Has(u, Commitment) || ActionBehaviors.Get(def.BehaviorId).CountsAsMove || u.HasStatus(StatusIds.Committed)) return;
            int plan = 1 + sim.Plans.Abilities(u);
            if (plan < Mathf.RoundToInt(First(u, Commitment, "min_abilities", 3f))) return;
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusIds.Committed, SourceId = u.Id, Origin = Commitment, ExpiresAt = float.MaxValue, Flags = StatusFlags.SpentOnAbility, UsesLeft = plan,
                ActionModifiers = new List<ActionModifier> { new ActionModifier("", ActionStat.Haste, ModOp.Add, Sum(u, Commitment, "haste", 0.3f)) },
            }, u);
        }

        /// <summary>The plan is over (the unit stands ready with nothing queued): what is left of its HASTE goes.</summary>
        private static void TickCommitment(BattleSimulation sim, Unit u)
        {
            if (u.Phase == UnitPhase.Ready && sim.Plans.Count(u.Id) == 0 && u.HasStatus(StatusIds.Committed)) sim.RemoveStatus(u, StatusIds.Committed);
        }

        // ------------------------------------------------------------------ Transcended walks and dashes

        private static void BeginTranscendedWalk(BattleSimulation sim, Unit u)
        {
            var walk = u.GetState<TranscendedWalkState>();
            if (walk == null) return;
            if (walk.Ending) { EndWalk(sim, u, walk); return; }
            if (Has(u, TranscendMove) && !u.HasStatus(TranscendedWalkStatus))
                sim.ApplyStatus(u, new StatusEffect { Id = TranscendedWalkStatus, SourceId = u.Id, ExpiresAt = float.MaxValue,
                    Modifiers = new List<Modifier> { Modifier.Mult(StatId.MoveSpeed, 1f + Sum(u, TranscendMove, "speed", 1f)), Modifier.Mult(StatId.ReactionSpeed, 0f) } }, u);   // and it reacts to danger at once (BattleSimulation.WatchesWalk)
            if (Has(u, VoidMove) && !sim.IsVoided(u)) walk.Voided = sim.Voids.Begin(u, float.MaxValue, u);
        }

        /// <summary>A Transcended walk: strain while VOIDED by it; all of it ends with the walk.</summary>
        private static void TickWalk(BattleSimulation sim, Unit u)
        {
            var walk = u.GetState<TranscendedWalkState>();
            if (walk == null) return;
            if (u.Move != null && u.Phase == UnitPhase.Moving)
            {
                if (walk.Voided) sim.AddStrain(u, First(u, VoidMove, "strain_per_second", 5f) * BattleSimulation.TickLength);
                return;
            }
            EndWalk(sim, u, walk);
        }

        private static void EndWalk(BattleSimulation sim, Unit u, TranscendedWalkState walk)
        {
            u.RemoveState(walk);
            sim.RemoveStatus(u, TranscendedWalkStatus);
            if (walk.Voided) sim.Voids.End(u);
        }

        private static void Dash(BattleSimulation sim, Dashing c)
        {
            var u = c.Unit;
            if (c.Blink) return;   // a blink is there at once: nothing on the way
            float seconds = sim.DashSeconds(c.Transcended, c.Speedup);
            if (Has(u, VoidDash) && !sim.IsVoided(u)) sim.Voids.Begin(u, seconds, u);   // VOIDED for the dash
            if (!c.Transcended || !Has(u, HeavyDash)) return;
            Vector3 d = c.To - u.Position; d.y = 0f;
            var dash = u.DashAction();
            float stun = First(u, HeavyDash, "stun", 1f);
            sim.StartSweep(new Sweep
            {
                Source = u, Definition = dash, Origin = u.Position, Dir = d, Range = d.magnitude, HalfWidth = u.BodyRadius, Rider = u,
                OnHit = (s, e) => s.StrikeNow(new AttackEffect
                {
                    Source = u, TargetId = e.Id, Definition = dash, FlatDamage = 0f, FlatStun = stun, Heavy = true,
                    IgnoreRange = true, IgnoreCover = true, Unerring = true, Tag = HeavyDash,
                }),
            });
        }

        // ------------------------------------------------------------------ Burst's count, Followup Link

        private static void NoteUse(Unit u, ActionDefinition def)
        {
            if (u == null || def == null || u.GrantedConditions.Count == 0) return;
            Uses(u).Add("use:" + def.Id);
        }

        /// <summary>Followup Link: one of a linked pair landed (not as an auto follow-up itself): its partner is used once the
        /// unit is ready, at the same target.</summary>
        private static void NoteAutoLink(BattleSimulation sim, Unit u, ActionDefinition def)
        {
            if (u == null || def == null || !u.IsAlive) return;
            var uses = u.GetState<EtchingUseState>();
            if (uses != null && uses.AutoUse == def.Id) { uses.AutoUse = null; return; }   // an auto follow-up leads to nothing more
            GrantedFollowup g;
            if (!u.GrantedFollowups.TryGetValue(def.Id, out g) || g.Kind != FollowupGrant.Auto || string.IsNullOrEmpty(g.PartnerId)) return;
            ActionDefinition partner = null;
            foreach (var a in u.KnownActions()) if (a != null && a.Id == g.PartnerId) { partner = a; break; }
            if (partner == null) return;
            var cmd = u.LastActionTargetId != null ? UnitCommand.UseAction(u.Id, partner, u.LastActionTargetId) : UnitCommand.UseActionAt(u.Id, partner, u.LastActionPos);
            Uses(u).AutoPending = cmd;
        }

        private static void FireAutoLink(BattleSimulation sim, Unit u)
        {
            var uses = u != null ? u.GetState<EtchingUseState>() : null;
            if (uses == null || uses.AutoPending == null) return;
            var cmd = uses.AutoPending;
            uses.AutoPending = null;
            if (!u.IsAlive || !u.PlayerOrdered) return;
            var target = cmd.TargetUnitId != null ? sim.GetUnit(cmd.TargetUnitId) : null;
            if (cmd.TargetUnitId != null && (target == null || !target.IsAlive || sim.IsVoided(target))) return;   // its target is gone
            string why;
            if (!sim.CanUse(u, cmd.Action, target, out why)) return;   // on cooldown, unaffordable, out of reach
            uses.AutoUse = cmd.Action.Id;
            sim.Plans.PushFront(cmd);
        }
    }
}
