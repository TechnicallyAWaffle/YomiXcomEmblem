using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The final boss's always-on rules, as passives (UnitDefinition.Passives) so any unit can carry them:
    ///   unravel_resistance - Unravel stuns it for UnravelResistanceScale (0.5) as long.
    ///   freedoms_embrace   - while it lives, the world held for the player's orders runs on a real-time clock
    ///                        (Rules.Deliverance.FreedomsEmbraceSeconds); when that runs out it takes the moment for itself
    ///                        (UnleashFreedomsEmbrace). The presentation keeps the clock (BattleController).
    ///   split_the_minds    - the blow that would kill it instead leaves it at 1 health, Unkillable and Unstoppable, winding up
    ///                        its Split The Minds ability (behavior split_the_minds): its next phase.
    ///   unbound_time       - while one lives, time no longer stops for orders: it creeps (Rules.Deliverance.DecisionCreepRate).
    ///   hunts_the_squad    - hidden: its AI counts a squad unit as SquadHuntBias (1.25) times nearer when picking a foe
    ///                        (DeliveranceAI.PickTarget), so it goes for the squad unless a reinforcement is clearly closer.
    /// </summary>
    public static class DeliverancePassives
    {
        public const string UnravelResistance = "unravel_resistance";
        public const string FreedomsEmbrace = "freedoms_embrace";
        public const string SplitTheMinds = "split_the_minds";
        public const string UnboundTime = "unbound_time";
        public const string HuntsTheSquad = "hunts_the_squad";

        /// <summary>The status a splitting unit holds through its windup: Unkillable, Unstoppable, no dodging, no stun lands.</summary>
        public const string SplittingStatus = "splitting";

        /// <summary>
        /// The HoldingOn hook (BattleSimulation.HoldsOn): a unit with Split The Minds still to come holds on at 1 health, and
        /// the split starts (once).
        /// </summary>
        internal static bool SplitAtDeath(BattleSimulation sim, Unit u)
        {
            if (!u.Passives.Contains(SplitTheMinds) || u.SpentOnce.Contains(SplitTheMinds)) return false;
            var split = u.Actions.FirstOrDefault(a => a != null && a.BehaviorId == "split_the_minds");
            if (split == null) return false;
            u.SpentOnce.Add(SplitTheMinds);
            sim.BackToOne(u);
            BeginSplit(sim, u, split);
            return true;
        }

        /// <summary>Split The Minds starts: Unkillable, Unstoppable, unable to dodge, and nothing stops the windup. Every other
        /// unit on the map, either side's, is stunned for the windup (nothing resists it), and it rises SplitRiseHeight into
        /// the air over it.</summary>
        private static void BeginSplit(BattleSimulation sim, Unit u, ActionDefinition split)
        {
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = SplittingStatus, SourceId = u.Id, ExpiresAt = float.MaxValue,
                Flags = StatusFlags.Unkillable | StatusFlags.Unstoppable | StatusFlags.StunImmune,
                Modifiers = new List<Modifier> { Modifier.Mult(StatId.Dodge, 0f) },
            }, u);
            sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Unkillable, SourceId = u.Id, ExpiresAt = float.MaxValue }, u);   // shown as UNKILLABLE
            sim.ForceAction(u, split, u.Id);
            float windup = u.ActiveAction != null ? Mathf.Max(BattleSimulation.TickLength, u.ActiveAction.ResolveAt - sim.Now) : BattleSimulation.TickLength;
            sim.StunAllBut(u, windup);
            sim.HoverUnit(u, sim.Terrain.OnGround(u.Position) + Vector3.up * sim.Rules.Deliverance.SplitRiseHeight, float.MaxValue, windup, outlastsActions: true);
        }

        /// <summary>Is 'u' winding up its split (no stun, not even Unravel, stops it)?</summary>
        public static bool IsSplitting(Unit u) { return u != null && u.HasStatus(SplittingStatus); }

        /// <summary>The side Deliverance's parts fight on in phase two: the enemies' (phase one, Deliverance itself is on a side
        /// of its own, Team.Rogue, against everyone).</summary>
        public const Team PartsTeam = Team.Enemy;

        /// <summary>
        /// Split The Minds lands: the parts (the ability's SummonUnits) appear around 'u' on PartsTeam (the enemies' side), on
        /// the ground under it, and each dashes out its own way (ScatterLanes). A pulse takes 'healthShare' of its maximum health
        /// from every unit that was on the field before them and is neither the squad's nor 'u''s (the other enemies; never the
        /// parts), and shoves every other unit, the squad's too, the ability's DisplaceDistance straight away from 'u'. The
        /// endless reinforcements stop, and 'u' itself is gone.
        /// </summary>
        public static void Split(BattleSimulation sim, Unit u, ActionDefinition def, float healthShare)
        {
            if (u == null) return;
            sim.EmitFx(u, null, "split", def, u.Position, 30f);
            var parts = def.SummonUnits != null ? def.SummonUnits.Where(p => p != null).ToList() : new List<UnitDefinition>();
            Vector3 body = sim.Terrain.OnGround(u.Position);   // it hangs in the air: the parts land below
            var lanes = ScatterLanes(sim, body, parts.Count);
            // Who the pulse hits, taken before the parts arrive: they come on the other enemies' side, and the pulse isn't theirs.
            var pulsed = new HashSet<Unit>(sim.State.Units.Where(o => o != u && o.IsAlive && o.Team != Team.Player && o.Team != u.Team));
            for (int i = 0; i < parts.Count; i++)
            {
                var dir = lanes[i];
                sim.SpawnUnit(parts[i], PartsTeam, body + dir * sim.Rules.Deliverance.SplitSpread, u, null, p => sim.SlideUnitTo(p, ScatterEnd(sim, body, dir), sim.Rules.Deliverance.PartScatterSeconds));
            }
            sim.Reinforcements.StopWaves(true);
            sim.Reinforcements.CancelDrops(d => d.Team != Team.Player && d.Team != u.Team);
            float shove = u.ActionStat(def, ActionStat.DisplaceDistance);
            foreach (var o in sim.State.Units.ToArray())
            {
                if (o == u || !o.IsAlive) continue;
                if (pulsed.Contains(o)) PulseDamage(sim, u, o, def, healthShare);   // every other enemy that isn't the squad (not the parts)
                if (!o.IsAlive || o.GetState<DropState>() != null) continue;   // still in the sky: nothing to shove yet
                Vector3 away = o.Position - body; away.y = 0f;
                sim.PushUnit(o, o.Position + (away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.forward) * shove, sim.Rules.Deliverance.PartScatterSeconds, u);
            }
            // It is gone into its parts: not a kill anyone made.
            sim.RemoveStatus(u, SplittingStatus);
            sim.RemoveStatus(u, StatusIds.Unkillable);
            u.Health = 0f;
            u.LastAttackerId = u.Id; u.LastHitAction = def; u.LastHitTag = "split";
        }

        /// <summary>The pulse's blow on 'o': 'share' of its maximum health, whatever its guard. It may kill.</summary>
        private static void PulseDamage(BattleSimulation sim, Unit u, Unit o, ActionDefinition def, float share)
        {
            float amount = Mathf.Min(o.Health, o.MaxHealth * share);
            if (amount >= o.Health) o.RemoveState<DropState>();   // killed on its way down: it never lands
            o.Health -= amount;
            o.LastAttackerId = u.Id; o.LastHitAction = def; o.LastHitTag = "split";
            sim.Emit(EventType.Damage, u.Id, o.Id, new DamageInfo { ActionId = def.Id, Amount = amount, Impact = ImpactType.Heavy, RemainingHealth = o.Health });
        }

        /// <summary>Where a part dashing out of 'body' along 'dir' stops: a little past PartScatterDistance, or at the map's edge.</summary>
        private static Vector3 ScatterEnd(BattleSimulation sim, Vector3 body, Vector3 dir) { return sim.Paths.ClampDash(body, body + dir * (sim.Rules.Deliverance.PartScatterDistance + 2f)); }

        /// <summary>
        /// The way each of 'count' parts dashes out of 'body', no two the same. Each starts from its own share of the circle
        /// and takes the nearest direction with PartScatterDistance of room; where none has, the one with the most room. A
        /// direction taken closes its neighbours, so the parts stay at least 45 degrees apart even in a corner.
        /// </summary>
        private static List<Vector3> ScatterLanes(BattleSimulation sim, Vector3 body, int count)
        {
            const int Rays = 16;
            var dirs = new Vector3[Rays]; var reach = new float[Rays]; var closed = new bool[Rays];
            for (int k = 0; k < Rays; k++)
            {
                float ang = k * Mathf.PI * 2f / Rays + Mathf.PI / 4f;
                dirs[k] = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 off = ScatterEnd(sim, body, dirs[k]) - body; off.y = 0f;
                reach[k] = off.magnitude;
            }
            var lanes = new List<Vector3>(count);
            for (int i = 0; i < count; i++)
            {
                int home = Mathf.RoundToInt(i * (float)Rays / count) % Rays, best = -1;
                for (int t = 0; t < Rays; t++)
                {
                    int k = (home + ((t + 1) / 2) * (t % 2 == 0 ? 1 : -1) + Rays) % Rays;   // home, one to the right, one to the left, ...
                    if (closed[k]) continue;
                    if (reach[k] >= sim.Rules.Deliverance.PartScatterDistance) { best = k; break; }
                    if (best < 0 || reach[k] > reach[best]) best = k;
                }
                if (best < 0) best = home;   // more parts than directions
                closed[(best + Rays - 1) % Rays] = closed[best] = closed[(best + 1) % Rays] = true;
                lanes.Add(dirs[best]);
            }
            return lanes;
        }

        /// <summary>The living unit whose Freedom's Embrace runs the order clock (null: none; the world waits as usual).</summary>
        public static Unit FreedomsEmbraceHolder(BattleSimulation sim)
        {
            return sim.State.Units.FirstOrDefault(u => u.IsAlive && u.Passives.Contains(FreedomsEmbrace) && !IsSplitting(u));
        }

        /// <summary>
        /// The order clock ran out: 'u' takes the moment. Every other unit on the map, either side's, is stunned
        /// (FreedomsEmbraceStun; nothing resists it, Unstoppable included), the squad's unfinished orders are dropped, and 'u'
        /// is Unstoppable for FreedomsEmbraceUnstoppable and free to act at once.
        /// </summary>
        public static void UnleashFreedomsEmbrace(BattleSimulation sim, Unit u)
        {
            sim.Recording(BattleCall.Unit(BattleCallKind.UnleashFreedomsEmbrace, u != null ? u.Id : null));
            try
            {
            if (u == null || !u.IsAlive || sim.Outcome != BattleOutcome.InProgress) return;
            sim.EmitFx(u, null, "freedoms_embrace", null, u.Position, 30f);
            foreach (var p in sim.State.Units.ToArray())
            {
                if (p == u || !p.IsAlive) continue;
                sim.Plans.Drop(p);
                sim.DropDodgeDecision(p);
            }
            sim.StunAllBut(u, sim.Rules.Deliverance.FreedomsEmbraceStun);
            sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Unstoppable, SourceId = u.Id, Origin = "freedoms_embrace", ExpiresAt = sim.Now + sim.Rules.Deliverance.FreedomsEmbraceUnstoppable, Flags = StatusFlags.Unstoppable }, u);
            if (u.Phase == UnitPhase.Recovery || u.Phase == UnitPhase.Stunned) { u.PhaseEndsAt = sim.Now; u.Phase = UnitPhase.Ready; u.Waiting = false; }
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>Does time keep moving while the player gives orders (a living UnboundTime unit)?</summary>
        public static bool DecisionCreepActive(BattleSimulation sim) { return sim.State.Units.Any(u => u.IsAlive && u.Passives.Contains(UnboundTime)); }
    }
}
