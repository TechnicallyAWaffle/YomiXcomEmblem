using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>The Schemas a unit holds, first in first out, and those its abilities are using (SchemaSystem).</summary>
    public class SchemaState : ControlState
    {
        internal SchemaSystem System;
        public readonly List<SchemaDefinition> Held = new List<SchemaDefinition>();
        /// <summary>The one it gained last in this battle, used up or not.</summary>
        public SchemaDefinition LastGained;
        /// <summary>What the latest use of each ability (by id) took: every hit of that use carries it, however late.</summary>
        internal readonly Dictionary<string, List<SchemaDefinition>> Uses = new Dictionary<string, List<SchemaDefinition>>();
        // While something is worked out for one use of an ability (SchemaSystem.Judge): that ability, and what the use has.
        internal ActionDefinition JudgedDef;
        internal List<SchemaDefinition> Judged;

        public override float AdjustActionStat(ActionDefinition def, ActionStat stat, float value) { return System.Adjust(this, def, stat, value); }
    }

    /// <summary>
    /// Schemas (SchemaDefinition), owned by the battle (BattleSimulation.Schemas). A unit's damaging ability takes the first
    /// one it holds as it starts, or all of them if Transcended, and every hit of that ability carries them: its later hits,
    /// what it brings with it (its LinkedAction), and the uses that go on from it (a linked ability, a follow-up, a repeat).
    /// A basic attack is given the first one too (all, Transcended) but leaves them where they are.
    /// </summary>
    public sealed class SchemaSystem
    {
        public const string RicochetFx = "ricochet";
        private const float RicochetDelay = 0.1f;
        private static readonly List<SchemaDefinition> None = new List<SchemaDefinition>();
        private readonly BattleSimulation sim;

        internal SchemaSystem(BattleSimulation sim)
        {
            this.sim = sim;
            sim.Hooks.AbilityStarting.Add((s, start) => OnStarting(start));
            sim.AddHitRule(HitStage.Landed, (s, hit) => Land(hit));
        }

        // ------------------------------------------------------------------ holding them

        /// <summary>The Schemas 'u' holds, the next one used first.</summary>
        public IList<SchemaDefinition> HeldBy(Unit u) { var st = u != null ? u.GetState<SchemaState>() : null; return st != null ? st.Held : None; }

        /// <summary>The one 'u' gained last in this battle (null: none yet).</summary>
        public SchemaDefinition LastGainedBy(Unit u) { var st = u != null ? u.GetState<SchemaState>() : null; return st != null ? st.LastGained : null; }

        /// <summary>'u' gains 'schema', after those it holds; twice under a status that DoublesSchemas.</summary>
        public void Gain(Unit u, SchemaDefinition schema)
        {
            if (u == null || !u.IsAlive || schema == null) return;
            var st = u.GetState<SchemaState>() ?? u.AddState(new SchemaState { System = this });
            st.Held.Add(schema);
            if (u.HasFlag(StatusFlags.DoublesSchemas)) st.Held.Add(schema);
            st.LastGained = schema;
            Announce(st);
        }

        private void Announce(SchemaState st)
        {
            var ids = new string[st.Held.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = st.Held[i].Id;
            sim.Emit(EventType.SchemasChanged, st.Unit.Id, null, ids);
        }

        /// <summary>A copy of a unit made to ask about (one of its plan's: where it will be) has the Schemas 'from' does.</summary>
        public void CopyTo(Unit copy, Unit from)
        {
            var st = from != null ? from.GetState<SchemaState>() : null;
            if (st == null) return;
            var made = copy.AddState(new SchemaState { System = this, LastGained = st.LastGained });
            made.Held.AddRange(st.Held);
        }

        // ------------------------------------------------------------------ using them

        private void OnStarting(AbilityStart start)
        {
            var st = start.Unit.GetState<SchemaState>();
            if (st == null || ActionBehaviors.Get(start.Def.BehaviorId).CountsAsMove) return;
            int spent;
            var takes = WouldTake(st, start.Def, start.Cmd.TargetUnitId, start.Transcend, out spent);
            st.Uses[start.Def.Id] = takes;
            Spend(st, spent);
        }

        /// <summary>A reaction of 'u's ('def', cast for it outside its own orders) uses its next Schema up, as an ability it ordered would.</summary>
        public List<SchemaDefinition> TakeFor(Unit u, ActionDefinition def)
        {
            var st = u.GetState<SchemaState>();
            if (st == null) return None;
            int spent;
            var takes = Fresh(st, def, false, out spent);
            Spend(st, spent);
            return takes;
        }

        private void Spend(SchemaState st, int count)
        {
            if (count <= 0) return;
            st.Held.RemoveRange(0, count);
            Announce(st);
        }

        /// <summary>What a use of 'def' starting now would have, and how many of those held it would use up.</summary>
        private List<SchemaDefinition> WouldTake(SchemaState st, ActionDefinition def, string targetId, bool transcended, out int spent)
        {
            spent = 0;
            List<SchemaDefinition> going;
            if (!GoesOn(st.Unit, def, targetId) || st.Unit.LastActionId == null || !st.Uses.TryGetValue(st.Unit.LastActionId, out going) || going.Count == 0)
                return Fresh(st, def, transcended, out spent);
            if (!transcended || !TakesThem(def)) return going;
            var all = new List<SchemaDefinition>(going);   // Transcended, it adds the rest
            all.AddRange(st.Held);
            spent = st.Held.Count;
            return all;
        }

        private static List<SchemaDefinition> Fresh(SchemaState st, ActionDefinition def, bool transcended, out int spent)
        {
            spent = 0;
            if (st.Held.Count == 0 || !TakesThem(def)) return None;
            var takes = st.Held.GetRange(0, transcended ? st.Held.Count : 1);
            if (def.Id != st.Unit.BasicAttackId) spent = takes.Count;
            return takes;
        }

        private static bool TakesThem(ActionDefinition def) { return ActionBehaviors.Get(def.BehaviorId).UsesSchemas(def); }

        /// <summary>Is a use of 'def' starting now part of the ability before it: linked to it, its follow-up, its recast or its repeat?</summary>
        private bool GoesOn(Unit u, ActionDefinition def, string targetId)
        {
            if (sim.LinkedOpenFor(u, def) || sim.RecastOpenFor(u, def)) return true;
            var repeat = u.GetState<RepeatState>();
            if (repeat != null && repeat.Order.Action == def) return true;
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            string window = behavior.FollowupStatusOf(def);
            if (window != null && u.LastActionId == def.Id && u.HasStatus(window) && behavior.FollowupStillOpen(sim, u, def, targetId ?? u.LastActionTargetId)) return true;
            var last = u.LastActionId != def.Id ? u.Actions.Find(a => a != null && a.Id == u.LastActionId) : null;
            return last != null && last.FollowUps != null && last.FollowUps.Contains(def);
        }

        /// <summary>What the latest use of 'def' by 'u' took.</summary>
        internal List<SchemaDefinition> Of(Unit u, ActionDefinition def)
        {
            var st = u.GetState<SchemaState>();
            List<SchemaDefinition> list;
            return st != null && st.Uses.TryGetValue(def.Id, out list) ? list : None;
        }

        /// <summary>What a reaction of 'u' made with 'def' has when nothing says: that of the ability it belongs to (its LinkedAction).</summary>
        internal List<SchemaDefinition> ForReaction(Unit u, ActionDefinition def)
        {
            var st = u.GetState<SchemaState>();
            return st != null ? OfRoot(st, def) ?? None : null;
        }

        private static List<SchemaDefinition> OfRoot(SchemaState st, ActionDefinition def)
        {
            List<SchemaDefinition> list;
            foreach (var a in st.Unit.Actions)
                if (a != null && a != def && a.LinkedAction == def && st.Uses.TryGetValue(a.Id, out list) && list.Count > 0) return list;
            return null;
        }

        // ------------------------------------------------------------------ range

        /// <summary>Metres 'schemas' add to an ability's range.</summary>
        public static float RangeBonus(List<SchemaDefinition> schemas)
        {
            float bonus = 0f;
            if (schemas != null) foreach (var s in schemas) bonus += s.Range;
            return bonus;
        }

        /// <summary>
        /// The unit's reach with 'def', with what this use of it has: the one under way, else the next (so its aiming shows
        /// it). A cone is as long as its AreaRadius. A dash goes no further for it.
        /// </summary>
        internal float Adjust(SchemaState st, ActionDefinition def, ActionStat stat, float value)
        {
            if (def == null || value <= 0f || !(stat == ActionStat.Range || (stat == ActionStat.AreaRadius && def.Shape == AreaShape.Cone))) return value;
            if (def.Targeting == TargetType.Self || ActionBehaviors.Get(def.BehaviorId).MovesUser) return value;
            return value + RangeBonus(Current(st, def));
        }

        /// <summary>What the use of 'def' under way has, or, with none, what the next would.</summary>
        internal List<SchemaDefinition> Current(SchemaState st, ActionDefinition def)
        {
            if (st == null) return None;
            if (st.Judged != null && st.JudgedDef == def) return st.Judged;
            var u = st.Unit;
            List<SchemaDefinition> list;
            bool busy = u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Channeling || u.Phase == UnitPhase.Recovery;
            if (busy && !u.Waiting && u.LastActionId == def.Id && st.Uses.TryGetValue(def.Id, out list)) return list;
            int spent;
            return WouldTake(st, def, null, false, out spent);
        }

        /// <summary>Until it is disposed, 'u's numbers for 'def' are those of a use Transcended or not, or of one that has 'schemas'.
        /// For questions only: it changes nothing in the battle.</summary>
        public Judgement Judge(Unit u, ActionDefinition def, bool transcended)
        {
            var st = u != null && transcended && def != null ? u.GetState<SchemaState>() : null;
            int spent;
            return new Judgement(st, def, st != null && u.CanTranscend(def) ? WouldTake(st, def, null, true, out spent) : null);
        }

        internal Judgement Judge(AttackEffect atk)
        {
            var st = atk.Source != null && atk.Schemas != null ? atk.Source.GetState<SchemaState>() : null;
            return new Judgement(st, atk.Definition, atk.Schemas);
        }

        public struct Judgement : System.IDisposable
        {
            private readonly SchemaState st;
            private readonly ActionDefinition wasDef;
            private readonly List<SchemaDefinition> was;

            internal Judgement(SchemaState st, ActionDefinition def, List<SchemaDefinition> with)
            {
                this.st = with != null ? st : null;
                wasDef = null; was = null;
                if (this.st == null) return;
                wasDef = st.JudgedDef; was = st.Judged;
                st.JudgedDef = def; st.Judged = with;
            }

            public void Dispose()
            {
                if (st == null) return;
                st.JudgedDef = wasDef; st.Judged = was;
            }
        }

        // ------------------------------------------------------------------ on a hit

        /// <summary>A hit about to be made takes on its ability's Schemas (BattleSimulation.ApplyAttack).</summary>
        internal void Empower(AttackEffect atk)
        {
            var src = atk.Source;
            if (src == null || atk.Definition == null || atk.Empowered) return;
            atk.Empowered = true;
            if (atk.Schemas == null)
            {
                var st = src.GetState<SchemaState>();
                if (st == null) return;
                List<SchemaDefinition> list;
                atk.Schemas = st.Uses.TryGetValue(atk.Definition.Id, out list) ? list : OfRoot(st, atk.Definition);
            }
            if (atk.Schemas == null || atk.Schemas.Count == 0) return;
            float crit = 0f;
            foreach (var s in atk.Schemas)
            {
                atk.DamageMultiplier *= Mathf.Max(0f, 1f + s.Force);
                atk.BlockPierceBonus += s.BlockPierce;
                crit += s.CritChance;
            }
            if (crit <= 0f) return;
            atk.CritChance = Mathf.Clamp01((atk.CritChance >= 0f ? atk.CritChance : sim.CritChanceFor(src, atk.Definition, false)) + crit);
            atk.MinCritDamage = Mathf.Max(atk.MinCritDamage, 1f);
        }

        /// <summary>It landed on an enemy: what the Schemas put on it. Two of the same add their times up.</summary>
        private void Land(HitContext hit)
        {
            var list = hit.Effect.Schemas;
            if (list == null || list.Count == 0 || hit.Target.Team == hit.Source.Team) return;
            float scale = hit.Source.DurationScale(hit.Definition) * hit.Effect.Effectiveness;
            float guard = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                guard += s.GuardBreakSeconds * hit.Effect.Effectiveness;
                if (s.TargetStatusesOnHit == null || list.IndexOf(s) != i) continue;
                int copies = 0;
                foreach (var o in list) if (o == s) copies++;
                foreach (var spec in s.TargetStatusesOnHit)
                    if (spec != null && spec.AppliesToUnit(hit.Source, hit.Target)) sim.ApplyStatus(hit.Target, spec.Create(sim.Now, hit.Source.Id, null, scale * copies), hit.Source);
            }
            if (guard > 0f) sim.BreakGuard(hit.Target, guard);
        }

        /// <summary>A hit is over, everything it does done: it ricochets, and turns its damage into time on the target's debuffs.</summary>
        internal void Finish(HitContext hit)
        {
            var list = hit.Effect.Schemas;
            if (!hit.Connected || list == null || list.Count == 0 || hit.Target.Team == hit.Source.Team) return;
            float share = 0f, reach = 0f, perDamage = 0f;
            foreach (var s in list)
            {
                share += s.RicochetEffectiveness;
                if (s.RicochetEffectiveness > 0f) reach = Mathf.Max(reach, s.RicochetRange);
                perDamage += s.DebuffSecondsPerDamage;
            }
            if (share > 0f && !hit.Effect.Ricochet) Ricochet(hit, share, reach);
            if (perDamage > 0f && hit.Target.IsAlive && hit.Target.Health > 0f) sim.ExtendDebuffs(hit.Target, perDamage * (hit.Dealt + hit.Shielded), hit.Source);
        }

        /// <summary>From the unit it hit to every enemy within 'reach' it can see: the same hit at 'share' of its effectiveness.</summary>
        private void Ricochet(HitContext hit, float share, float reach)
        {
            var atk = hit.Effect;
            var from = hit.Target;
            foreach (var e in new List<Unit>(sim.EnemiesOf(hit.Source)))
            {
                if (e == from || Vector3.Distance(e.Position, from.Position) > reach + e.BodyRadius || !sim.Visibility.HasLineOfSight(from, e)) continue;
                var bounce = atk.Copy();
                bounce.TargetId = e.Id;
                bounce.Ricochet = true;
                bounce.Effectiveness = atk.Effectiveness * share;
                bounce.Unerring = bounce.IgnoreRange = bounce.IgnoreCover = true;
                bounce.HasLineOfFire = false;
                bounce.Swing = null;
                bounce.HasPush = false;
                bounce.From = from.Position;
                sim.ScheduleStrike(bounce, RicochetDelay, from, RicochetFx);
            }
        }
    }
}
