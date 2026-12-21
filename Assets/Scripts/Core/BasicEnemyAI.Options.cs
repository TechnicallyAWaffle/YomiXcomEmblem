using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// How BasicEnemyAI picks what to do (after React, which always comes first): it gathers options (rest, step away, a
    /// shot at each target, closing in on each melee target, the plays its role switches turn on), scores each (AIWeights:
    /// what the kind of option is worth, plus what its target is worth, plus the unit's tactics), and takes the best one
    /// that can be carried out now. Choosing is by score; carrying an option out (Make) is a fixed procedure.
    /// Tactics on every attack option (each scaled by its AI Tactics knob):
    ///   Caution:      it would still be locked in the action when a ready enemy area attack could land on it (CaughtCommitted);
    ///   Opportunism:  its target is busy (winding up, channelling, charging, recovering, focusing) when it lands, more
    ///                 so for an area attack, more again when the hit would break it (Opening);
    ///   Coordination: its side's focus and priority targets, and attack slots around a melee target (Squad);
    ///   Spacing and Hazard Awareness: piling on, and targets standing in a hazard (melee).
    /// </summary>
    public partial class BasicEnemyAI
    {
        /// <summary>One thing the unit could do: what kind, how much it is worth, and how to carry it out (null: it can't now).</summary>
        protected class Option
        {
            public string Kind;
            public float Score;
            public Unit Target;
            public System.Func<UnitCommand> Make;
        }

        /// <summary>The kind of option the unit last carried out (for tests and debugging).</summary>
        public string LastKind { get; private set; }

        protected static Option Offer(List<Option> list, string kind, float score, System.Func<UnitCommand> make, Unit target = null)
        {
            var o = new Option { Kind = kind, Score = score, Make = make, Target = target };
            list.Add(o);
            return o;
        }

        /// <summary>The best option that can be carried out now (ties: the one offered first); Idle if none can.</summary>
        protected UnitCommand Choose(BattleSimulation sim, Unit unit, List<Option> options)
        {
            var tried = new bool[options.Count];
            for (int n = 0; n < options.Count; n++)
            {
                int best = -1;
                for (int i = 0; i < options.Count; i++)
                    if (!tried[i] && (best < 0 || options[i].Score > options[best].Score)) best = i;
                tried[best] = true;
                var cmd = options[best].Make();
                if (cmd != null) { LastKind = options[best].Kind; return cmd; }
            }
            LastKind = "idle";
            return UnitCommand.Idle(unit.Id, 0.3f);
        }

        /// <summary>Everything the unit could do now (after React): resting, then what its role and kind of fighter offer.</summary>
        protected virtual List<Option> Options(BattleSimulation sim, Unit unit)
        {
            var list = new List<Option>();
            var w = W(unit);
            RestOptions(sim, unit, list);
            if (w.Supports) { SupportOption(sim, unit, list); return list; }
            if (w.AreaBlasts) BlastOption(sim, unit, list);
            if (w.ComboFollowUps) FollowUpOption(sim, unit, list);
            if (w.PinCharges) RushOption(sim, unit, list);
            if (w.MarkThenSnipe) SniperOptions(sim, unit, list);
            else if (w.Hunts) HuntOptions(sim, unit, list);
            else if (w.DivesIn) DiveOptions(sim, unit, list);
            else if (w.AreaBlasts || (IsRangedUnit(unit) && !w.ComboFollowUps && !w.PinCharges)) RangedOptions(sim, unit, list);
            else
            {
                var follow = w.ComboFollowUps ? Find(unit, AbilityRole.Combo) : null;
                MeleeOptions(sim, unit, list, follow != null ? (System.Func<ActionDefinition, bool>)(a => a != follow) : null);
            }
            return list;
        }

        // ------------------------------------------------------------------ resting

        private void RestOptions(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var w = W(unit);
            float strain = StrainFraction(unit);
            if (unit.HasStatus(StatusIds.LastStand) || !(strain >= w.HighStrain || (unit.FocusSince >= 0f && strain > w.RestedStrain))) return;
            if (w.Hunts) Offer(list, "escape", w.RestScore + 1f, () => EscapeJump(sim, unit));
            Offer(list, "rest", w.RestScore, () => Rest(sim, unit));
        }

        /// <summary>Hunts: at high strain and threatened, a jump (its Escape ability) to the safest spot it reaches.</summary>
        private UnitCommand EscapeJump(BattleSimulation sim, Unit unit)
        {
            var escape = Find(unit, AbilityRole.Escape);
            Vector3 away;
            if (Danger(sim, unit, unit.Position) > 0 && !unit.IsRooted && Ready(sim, unit, escape) && SafeJump(sim, unit, unit.ActionStat(escape, ActionStat.Range), out away) &&
                !StandsGround(sim, unit))
                return UnitCommand.UseActionAt(unit.Id, escape, away);
            return null;
        }

        // ------------------------------------------------------------------ shooting

        /// <summary>
        /// A shooter's options: a shot at each target in reach (the one with the best expected damage worth ShotSpread over
        /// the attack score, the rest in proportion, plus tactics); stepping away from a brawler that would strike before the
        /// best shot lands (Reposition); spreading out from its allies first (Caution); with no shot, holding while someone is
        /// in sight, else a firing spot, else a step closer. 'allow' limits the shots.
        /// </summary>
        protected void RangedOptions(BattleSimulation sim, Unit unit, List<Option> list, System.Func<ActionDefinition, bool> allow = null, ActionDefinition kiteBy = null, bool kiteByQuickest = false)
        {
            var w = W(unit);
            float bestValue = 0f, bestScore = float.MinValue;
            ActionDefinition bestShot = null;
            var shots = new List<KeyValuePair<ActionDefinition, Unit>>();
            var values = new List<float>();
            foreach (var def in unit.Actions)
            {
                if (def.Targeting != TargetType.Enemy || (allow != null && !allow(def))) continue;
                foreach (var e in sim.EnemiesOf(unit))
                {
                    string why;
                    if (!sim.CanUse(unit, def, e, out why)) continue;
                    float v = ShotValue(sim, unit, def, e);
                    shots.Add(new KeyValuePair<ActionDefinition, Unit>(def, e)); values.Add(v);
                    if (v > bestValue) { bestValue = v; bestShot = def; }
                }
            }
            for (int i = 0; i < shots.Count; i++)
            {
                var def = shots[i].Key; var e = shots[i].Value;
                float score = w.AttackScore + w.ShotSpread * values[i] / Mathf.Max(1e-4f, bestValue) + Tactics(sim, unit, e, def, unit.Position, 0f, false);
                bestScore = Mathf.Max(bestScore, score);
                Offer(list, "shoot", score, () => UnitCommand.UseAction(unit.Id, def, e.Id), e);
            }

            var by = kiteBy ?? (kiteByQuickest ? QuickestShot(sim, unit) : bestShot);
            Offer(list, "kite", w.KiteScore, () => Reposition(sim, unit, by));
            if (shots.Count > 0)
            {
                SpreadOption(sim, unit, list, bestScore + 1f);
                return;
            }
            if (AnyTargetInSight(sim, unit, unit.Position) || unit.IsRooted) { Offer(list, "hold", w.HoldScore, () => UnitCommand.Idle(unit.Id, 0.4f)); return; }
            Offer(list, "firing_spot", w.FiringSpotScore, () =>
            {
                Vector3 move;
                return BestSpot(sim, unit, p => RangedSpotScore(sim, unit, p), out move) ? UnitCommand.MoveTo(unit.Id, move) : null;
            });
            Offer(list, "approach", w.ApproachScore, () => ApproachStep(sim, unit, sim.NearestEnemy(unit), Mathf.Max(w.KeepDistance, MaxRange(unit) * w.ApproachShare)));
        }

        /// <summary>A shot's expected damage (damage x chance to land, a long shot still beating none), over the target's weight.</summary>
        protected static float ShotValue(BattleSimulation sim, Unit shooter, ActionDefinition def, Unit e)
        {
            return Mathf.Max(1f, shooter.ActionStat(def, ActionStat.Damage)) * (0.1f + HitChance(sim, shooter, def, e)) / sim.TargetWeight(shooter, e);
        }

        // ------------------------------------------------------------------ melee

        /// <summary>
        /// A brawler's options: closing in on each target with the first ability it can afford on it (or, for a combo, the
        /// hardest hitting one that lands inside the stun), worth the attack score less its distance, plus a little for hurt
        /// targets, much more for a combo, plus tactics. With none affordable: waiting it out, out of the shooters' sight.
        /// </summary>
        protected void MeleeOptions(BattleSimulation sim, Unit unit, List<Option> list, System.Func<ActionDefinition, bool> allow = null)
        {
            var w = W(unit);
            bool any = false;
            foreach (var e in sim.EnemiesOf(unit))
            {
                ActionDefinition first = null, comboDef = null;
                foreach (var a in unit.Actions)
                {
                    string why;
                    if (a.Targeting != TargetType.Enemy || (allow != null && !allow(a)) || !sim.CanAfford(unit, a, out why, e.Id)) continue;
                    if (first == null) first = a;
                    if (a.Damage > 0f && !a.IsCharge && LandsInStun(sim, unit, a, e) && (comboDef == null || a.Damage > comboDef.Damage)) comboDef = a;
                }
                if (first == null) continue;
                any = true;
                var def = comboDef ?? first;
                bool combo = comboDef != null;
                float dist = Flat(unit.Position, e.Position);
                float travel = Mathf.Max(0f, dist - unit.ActionStat(def, ActionStat.Range)) / Mathf.Max(0.5f, unit.EffectiveMoveSpeed());
                float score = w.AttackScore - dist * sim.TargetWeight(unit, e) + w.HurtTargetWeight * (1f - e.Health / Mathf.Max(1f, e.MaxHealth)) + (combo ? w.ComboBonus : 0f);
                score += Tactics(sim, unit, e, def, e.Position, travel, true, combo);
                Offer(list, combo ? "combo" : "melee", score, () => Engage(sim, unit, e, def, combo, allow), e);
            }
            if (!any) Offer(list, "wait", 0f, () => WaitItOut(sim, unit));
        }

        /// <summary>Nothing affordable yet: wait it out, out of the shooters' sight if possible.</summary>
        private UnitCommand WaitItOut(BattleSimulation sim, Unit unit)
        {
            Vector3 hide;
            var near = sim.NearestEnemy(unit);
            if (!unit.IsRooted && near != null && Exposure(sim, unit, unit.Position) > 0 &&
                BestSpot(sim, unit, p => -W(unit).ExposurePenalty * Exposure(sim, unit, p) - 0.2f * Flat(p, near.Position), out hide))
                return UnitCommand.MoveTo(unit.Id, hide);
            return UnitCommand.Idle(unit.Id, 0.4f);
        }

        /// <summary>
        /// Closing in on 'target' to hit it with 'def': in reach, the hit; out of a ranged ability's reach, its first melee one
        /// instead; a hazard where it would strike from, holding off (HazardAwareness); its attack slot round the target, a hop
        /// toward it (Coordination); close, a combo, or nobody to hide from, straight in; else a hop through spots the enemy
        /// shooters can't see.
        /// </summary>
        protected UnitCommand Engage(BattleSimulation sim, Unit unit, Unit target, ActionDefinition def, bool combo, System.Func<ActionDefinition, bool> allow)
        {
            var w = W(unit);
            string why;
            if (sim.CanUse(unit, def, target, out why)) return UnitCommand.UseAction(unit.Id, def, target.Id);
            if (!BattleSimulation.ChaseMends(why)) return UnitCommand.Idle(unit.Id, 0.3f);
            if (unit.IsRooted) return UnitCommand.Idle(unit.Id, 0.3f);
            if (def.IsRanged)
            {
                def = unit.Actions.Find(a => a.Targeting == TargetType.Enemy && !a.IsRanged && a.Damage > 0f && !a.IsCharge && (allow == null || allow(a)) && sim.CanAfford(unit, a, out why, target.Id));
                if (def == null) return UnitCommand.Idle(unit.Id, 0.3f);
                if (sim.CanUse(unit, def, target, out why)) return UnitCommand.UseAction(unit.Id, def, target.Id);
            }

            var hold = HoldOff(sim, unit, target, def);
            if (hold != null) return hold;

            var slot = SlotApproach(sim, unit, target, def);
            if (slot != null) return slot;

            float gap = Flat(unit.Position, target.Position) - unit.ActionStat(def, ActionStat.Range);
            if (combo || gap <= w.DirectChaseGap || !AnyEnemyShooters(sim, unit))
                return UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id);

            float now = Flat(unit.Position, target.Position);
            Vector3 spot;
            if (BestSpot(sim, unit, p => (now - Flat(p, target.Position)) - w.ExposurePenalty * Exposure(sim, unit, p), out spot) &&
                Flat(spot, target.Position) < now - 0.5f)
                return UnitCommand.MoveTo(unit.Id, spot);
            return UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id);
        }

        // ------------------------------------------------------------------ tactics on an option

        /// <summary>
        /// What its tactics add to attacking 'e' with 'def', standing at 'spot' to do it after 'travel' seconds of walking:
        /// melee piling on and hazards round the target (Spacing, HazardAwareness), being caught committed (Caution), the
        /// target's opening (Opportunism), and the side's calls and slots (Coordination).
        /// </summary>
        protected float Tactics(BattleSimulation sim, Unit unit, Unit e, ActionDefinition def, Vector3 spot, float travel, bool melee, bool combo = false)
        {
            var t = AITactics.Of(unit);
            var w = W(unit);
            float s = 0f;
            if (melee && t.Spacing > 0f)
            {
                int crowd = Engaged(sim, unit, e) - 1;   // a second one on it is fine: a third piles on
                if (crowd > 0)
                {
                    s -= t.Spacing * w.DogpilePenalty * crowd * (AreaThreatRadius(sim, unit, e.Position) > 0f ? 2f : 1f);
                    if (combo) s -= w.ComboBonus * t.Spacing * 0.8f * Mathf.Clamp01(crowd / 2f);
                }
            }
            if (melee && t.HazardAwareness > 0f && HazardCost(sim, unit, e.Position, Flat(unit.Position, e.Position)) > 0f) s -= t.HazardAwareness * w.HazardTargetPenalty;
            if (t.Caution > 0f) s -= t.Caution * CaughtCommitted(sim, unit, spot, sim.Now + travel + BusyFor(sim, unit, def), e, sim.Now + travel + sim.LandsIn(unit, def));
            if (t.Opportunism > 0f) s += t.Opportunism * Opening(sim, unit, e, def, travel);
            if (t.Coordination > 0f) s += t.Coordination * SquadValue(sim, unit, e, def, melee);
            return s;
        }

        /// <summary>How long 'def' keeps its user busy once it starts: windup, channel and recovery.</summary>
        protected static float BusyFor(BattleSimulation sim, Unit unit, ActionDefinition def)
        {
            return sim.WindupOf(unit, def) + Mathf.Max(0f, def.ChannelSeconds) + unit.ActionStat(def, ActionStat.Recovery);
        }

        /// <summary>
        /// Caution: what being at 'spot', busy until 'busyUntil', costs: CautionPenalty (more with allies an area attack would
        /// catch along with it) if a ready enemy area attack could land there before then (its user walking into reach
        /// first, if it must). Not one from 'target' when this lands ('landsAt') before it could (it would be broken or
        /// beaten to it). 0: nothing could.
        /// </summary>
        protected float CaughtCommitted(BattleSimulation sim, Unit unit, Vector3 spot, float busyUntil, Unit target = null, float landsAt = float.MaxValue)
        {
            var w = W(unit);
            foreach (var t in TacticalMap.Of(sim).AreaThreats(unit))
            {
                float d = Flat(spot, t.From);
                if (d > t.Reach + w.AreaThreatMargin) continue;
                float arrive = t.LandsAt + Mathf.Max(0f, d - t.Reach) / Mathf.Max(0.5f, t.Source.EffectiveMoveSpeed());
                if (t.Source == target && landsAt < arrive) continue;
                if (busyUntil > arrive) return w.CautionPenalty * (1f + CrowdCost(sim, unit, spot));
            }
            return 0f;
        }

        /// <summary>
        /// Opportunism: what hitting 'e' with 'def' (landing after 'travel' seconds of walking and its windup) is worth while
        /// 'e' is busy: PunishBonus if it is still busy then (winding up, channelling, charging, recovering, focusing), plus
        /// CasterBonus if what it is busy with is an area attack, plus InterruptBonus if the hit breaks it (a Heavy hit on a
        /// windup, or one that breaks on damage; any hit on a charge or a channel; not an Unstoppable unit). 0 otherwise.
        /// </summary>
        protected float Opening(BattleSimulation sim, Unit unit, Unit e, ActionDefinition def, float travel)
        {
            if (def == null || def.Damage <= 0f) return 0f;
            var w = W(unit);
            float lands = sim.Now + travel + sim.LandsIn(unit, def);
            float freeAt;
            switch (e.Phase)
            {
                case UnitPhase.Windup: case UnitPhase.Channeling: case UnitPhase.Recovery: freeAt = sim.NextFreeAt(e); break;
                case UnitPhase.Charging: freeAt = sim.Now + 1.5f; break;   // until it lets go: it may hold a while
                default: if (e.FocusSince >= 0f) { freeAt = sim.Now + 0.75f; break; } return 0f;
            }
            if (lands >= freeAt) return 0f;
            float v = w.PunishBonus;
            var act = e.ActiveAction;
            var busy = act != null ? act.Definition : null;
            if (busy != null && e.Phase != UnitPhase.Recovery && busy.Shape != AreaShape.None && (busy.Damage > 0f || busy.StunDuration > 0f)) v += w.CasterBonus;
            bool breaks = !e.IsUnstoppable && (e.Phase == UnitPhase.Charging || e.Phase == UnitPhase.Channeling ||
                          (e.Phase == UnitPhase.Windup && act != null && lands < act.ResolveAt && (busy.InterruptedByDamage || (def.Impact == ImpactType.Heavy && !sim.Guards.Meets(e, def, unit.Position)))));
            if (breaks) v += w.InterruptBonus;
            return v;
        }

        /// <summary>Coordination: the side's focus target (FocusBonus), its priority target (PriorityBonus), and for a brawler, a
        /// target whose attack slots are all taken by others (SlotPenalty, unless one hit could finish it).</summary>
        protected float SquadValue(BattleSimulation sim, Unit unit, Unit e, ActionDefinition def, bool melee)
        {
            var w = W(unit);
            var squad = SquadBook.Of(sim, unit);
            float v = 0f;
            if (e.Id == squad.FocusId) v += w.FocusBonus;
            if (e.Id == squad.PriorityId) v += w.PriorityBonus;
            if (melee && e.Health > unit.ActionStat(def, ActionStat.Damage) * 1.5f && squad.SlotsTaken(sim, unit, e) >= SlotCount(sim, unit, e, def)) v -= w.SlotPenalty;
            return v;
        }

        /// <summary>How many brawlers fit round 'e' (at most MaxSlots): its strike ring over the spacing, the radius of the widest
        /// enemy area attack ready that reaches it (body widths with none).</summary>
        protected int SlotCount(BattleSimulation sim, Unit unit, Unit e, ActionDefinition def)
        {
            float ring = RingRadius(unit, e, def);
            float gap = Mathf.Max(unit.BodyRadius * 2f + 0.4f, AreaThreatRadius(sim, unit, e.Position));
            return Mathf.Clamp(Mathf.FloorToInt(2f * Mathf.PI * ring / gap), 1, Mathf.Max(1, W(unit).MaxSlots));
        }

        private static float RingRadius(Unit unit, Unit e, ActionDefinition def)
        {
            return e.BodyRadius + unit.BodyRadius + Mathf.Max(0.5f, unit.ActionStat(def, ActionStat.Range) * 0.8f);
        }

        /// <summary>
        /// Coordination: closing in on 'target', it takes an attack slot round it (Squad) and, while still more than a hop's
        /// width from the target and the slot is well round from where it would arrive going straight in, hops toward the slot
        /// instead. Null: straight in will do. Whether it plays along is a roll against its Coordination, fixed per target.
        /// </summary>
        private UnitCommand SlotApproach(BattleSimulation sim, Unit unit, Unit target, ActionDefinition def)
        {
            var t = AITactics.Of(unit);
            if (t.Coordination <= 0f || def.IsRanged || Roll01(unit.Id + "|slot|" + target.Id, 0) >= t.Coordination) return null;
            float ring = RingRadius(unit, target, def);
            float angle;
            if (!SquadBook.Of(sim, unit).Claim(sim, unit, target, SlotCount(sim, unit, target, def), out angle)) return null;
            Vector3 slot = target.Position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * ring;
            Vector3 straight = unit.Position - target.Position; straight.y = 0f;
            straight = target.Position + (straight.sqrMagnitude > 1e-6f ? straight.normalized : Vector3.back) * ring;
            if (Flat(unit.Position, target.Position) < ring * 2f + 1f || Flat(slot, straight) < 1.5f) return null;
            if (TacticalCost(sim, unit, slot, Flat(unit.Position, slot)) > TacticalCost(sim, unit, straight, Flat(unit.Position, straight))) return null;
            Vector3 step = sim.StepToward(unit, slot, W(unit).HopDistance);
            return Flat(step, unit.Position) > 0.5f ? UnitCommand.MoveTo(unit.Id, step) : null;
        }

        /// <summary>
        /// Caution: a shooter bunched up with its allies where a ready enemy area attack could reach steps to a spot that
        /// spreads them out (and still has a shot) before shooting, worth 'score'. Whether it sees the need is a roll against
        /// its Caution, again each second.
        /// </summary>
        private void SpreadOption(BattleSimulation sim, Unit unit, List<Option> list, float score)
        {
            var t = AITactics.Of(unit);
            if (t.Caution <= 0f || unit.IsRooted) return;
            float here = CrowdCost(sim, unit, unit.Position);
            if (here < 0.5f || Roll01(unit.Id + "|spread", Mathf.FloorToInt(sim.Now)) >= t.Caution) return;
            Offer(list, "spread", score, () =>
            {
                Vector3 spot;
                if (BestSpot(sim, unit, p => RangedSpotScore(sim, unit, p) - 3f * CrowdCost(sim, unit, p), out spot) &&
                    CrowdCost(sim, unit, spot) < here - 0.25f && AnyTargetInSight(sim, unit, spot))
                    return UnitCommand.MoveTo(unit.Id, spot);
                return null;
            });
        }

        /// <summary>Caution: a ready enemy area attack could reach 'p' (1) or not (0), if the unit thinks of it: a roll against its
        /// Caution, fixed for two seconds at a time. Where it Focuses (a long time to stand still), this counts as danger.</summary>
        protected int AreaDanger(BattleSimulation sim, Unit unit, Vector3 p)
        {
            var t = AITactics.Of(unit);
            if (t.Caution <= 0f || Roll01(unit.Id + "|caution", Mathf.FloorToInt(sim.Now / 2f)) >= t.Caution) return 0;
            return AreaThreatRadius(sim, unit, p) > 0f ? 1 : 0;
        }
    }
}
