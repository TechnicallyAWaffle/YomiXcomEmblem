using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The plays a style's role switches turn on (AIWeights "Role play"), found by ability role, so any kit with the roles
    /// plays them: the generic styles (sniper, assassin, skirmisher, healer, caster, brutebeast) are these switches and
    /// their numbers (EnemyProfiles.cs), nothing more.
    /// </summary>
    public partial class BasicEnemyAI
    {
        // ------------------------------------------------------------------ sniper: mark, then snipe the marked

        /// <summary>
        /// MarkThenSnipe: snipe a marked target (the likeliest hit, hurt ones first), else mark the one most worth sniping, else
        /// a plain shot (never an unmarked snipe). It steps away by its quickest shot. With nothing to shoot and its mark ready,
        /// it closes in until someone is in the mark's reach instead of holding.
        /// </summary>
        private void SniperOptions(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var w = W(unit);
            var snipe = Find(unit, AbilityRole.Snipe);
            var mark = Find(unit, AbilityRole.Mark);
            if (Ready(sim, unit, snipe))
                foreach (var e in sim.EnemiesOf(unit))
                {
                    if (!e.HasStatus(StatusIds.Marked) || !Reach(sim, unit, snipe, e)) continue;
                    float v = (HitChance(sim, unit, snipe, e) + 0.5f * (1f - e.Health / Mathf.Max(1f, e.MaxHealth))) / sim.TargetWeight(unit, e);
                    var target = e;
                    Offer(list, "snipe", w.SnipeScore + 10f * v + Tactics(sim, unit, e, snipe, unit.Position, 0f, false), () => UnitCommand.UseAction(unit.Id, snipe, target.Id), e);
                }
            if (Ready(sim, unit, mark))
                foreach (var e in sim.EnemiesOf(unit))
                {
                    if (e.HasStatus(StatusIds.Marked) || !Reach(sim, unit, mark, e)) continue;
                    float v = (HitChance(sim, unit, mark, e) + (snipe != null && Reach(sim, unit, snipe, e) ? 0.5f : 0f) + 0.3f * (1f - e.Health / Mathf.Max(1f, e.MaxHealth))) / sim.TargetWeight(unit, e);
                    var target = e;
                    Offer(list, "mark", w.MarkScore + 10f * v + Tactics(sim, unit, e, mark, unit.Position, 0f, false), () => UnitCommand.UseAction(unit.Id, mark, target.Id), e);
                }
            int before = list.Count;
            RangedOptions(sim, unit, list, d => d != snipe && d != mark, null, true);
            if (Ready(sim, unit, mark) && !unit.IsRooted)
            {
                // Nothing in reach but its mark is ready: close in rather than hold (else it would wait forever on targets
                // only the snipe reaches).
                list.RemoveAll(o => o.Kind == "hold" || o.Kind == "firing_spot" || o.Kind == "approach");
                Offer(list, "mark_spot", w.HoldScore, () =>
                {
                    Vector3 spot;
                    if (BestSpot(sim, unit, p => MarkSpotScore(sim, unit, mark, p), out spot)) return UnitCommand.MoveTo(unit.Id, spot);
                    return ApproachStep(sim, unit, sim.NearestEnemy(unit), unit.ActionStat(mark, ActionStat.Range) * 0.85f);
                });
            }
        }

        /// <summary>A spot to mark from: someone in the mark's reach and sight scores high, and brawlers stay far.</summary>
        private float MarkSpotScore(BattleSimulation sim, Unit unit, ActionDefinition mark, Vector3 p)
        {
            float score = Mathf.Min(NearestMeleeThreat(sim, unit, p), W(unit).KeepDistance * 1.5f);
            var ghost = Ghost(unit, p);
            foreach (var e in sim.EnemiesOf(unit))
                if (Reach(sim, ghost, mark, e)) { score += 8f; break; }
            return score;
        }

        // ------------------------------------------------------------------ assassin: hunting

        /// <summary>
        /// Hunts: each enemy is a prey worth the attack score less its distance, RangedTargetBonus more for a shooter, a little
        /// for a hurt one, plus tactics; going after it (Hunt) is its Opener in reach, else its Strike in reach, else a blink
        /// (Gapcloser) beside a prey beyond a dash, else a Dash beside it when one dash puts it in reach and keeps its strain
        /// under DashStrainCeiling, else walking in.
        /// </summary>
        private void HuntOptions(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var w = W(unit);
            var strike = MeleeStrike(unit);
            if (strike == null) { Offer(list, "idle", 0f, () => UnitCommand.Idle(unit.Id, 0.4f)); return; }
            foreach (var e in sim.EnemiesOf(unit))
            {
                float dist = Flat(unit.Position, e.Position);
                float travel = Mathf.Max(0f, dist - unit.ActionStat(strike, ActionStat.Range)) / Mathf.Max(0.5f, unit.EffectiveMoveSpeed());
                float score = w.AttackScore - dist * sim.TargetWeight(unit, e) + (IsRangedUnit(e) ? w.RangedTargetBonus : 0f) + w.HurtTargetWeight * (1f - e.Health / Mathf.Max(1f, e.MaxHealth));
                score += Tactics(sim, unit, e, strike, e.Position, travel, true);
                var prey = e;
                Offer(list, "hunt", score, () => Hunt(sim, unit, prey, strike), e);
            }
            Offer(list, "idle", 0f, () => UnitCommand.Idle(unit.Id, 0.4f));
        }

        private UnitCommand Hunt(BattleSimulation sim, Unit unit, Unit prey, ActionDefinition strike)
        {
            var w = W(unit);
            var blink = Find(unit, AbilityRole.Gapcloser);
            var hidden = Find(unit, AbilityRole.Opener);
            var dash = Find(unit, AbilityRole.Dash);
            if (Ready(sim, unit, hidden) && Reach(sim, unit, hidden, prey)) return UnitCommand.UseAction(unit.Id, hidden, prey.Id);
            if (Reach(sim, unit, strike, prey)) return UnitCommand.UseAction(unit.Id, strike, prey.Id);
            if (!unit.IsRooted)
            {
                float d = Flat(unit.Position, prey.Position);
                float dashReach = dash != null ? sim.DashReach(unit) : 0f;
                float reach = unit.ActionStat(strike, ActionStat.Range);
                if (Ready(sim, unit, blink) && d > dashReach + reach && d <= unit.ActionStat(blink, ActionStat.Range) + reach)
                    return UnitCommand.UseActionAt(unit.Id, blink, Beside(unit, prey));
                float within = w.DashWithin > 0f ? w.DashWithin : dashReach + reach;
                if (dash != null && d > reach + 0.5f && d <= within && Affordable(sim, unit, dash, false) &&
                    (unit.Strain + sim.StrainCostOf(unit, dash)) / Mathf.Max(1f, unit.MaxStrain) <= w.DashStrainCeiling)
                    return UnitCommand.UseActionAt(unit.Id, dash, Beside(unit, prey));
            }
            return UnitCommand.UseActionWhenInRange(unit.Id, strike, prey.Id);
        }

        // ------------------------------------------------------------------ skirmisher: diving in

        /// <summary>DivesIn: each enemy is worth the attack score less its distance, plus tactics; going after it is its Chain
        /// ability, else its Strike: in reach, used; else straight in, cover or not.</summary>
        private void DiveOptions(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var w = W(unit);
            var flow = Find(unit, AbilityRole.Chain);
            var strike = MeleeStrike(unit);
            var lead = Ready(sim, unit, flow) ? flow : strike;
            foreach (var e in sim.EnemiesOf(unit))
            {
                float dist = Vector3.Distance(unit.Position, e.Position) * sim.TargetWeight(unit, e);
                float travel = lead != null ? Mathf.Max(0f, Flat(unit.Position, e.Position) - unit.ActionStat(lead, ActionStat.Range)) / Mathf.Max(0.5f, unit.EffectiveMoveSpeed()) : 0f;
                float score = w.AttackScore - dist + (lead != null ? Tactics(sim, unit, e, lead, e.Position, travel, true) : 0f);
                var target = e;
                Offer(list, "dive", score, () =>
                {
                    foreach (var def in new[] { flow, strike })
                    {
                        if (!Ready(sim, unit, def)) continue;
                        if (Reach(sim, unit, def, target)) return UnitCommand.UseAction(unit.Id, def, target.Id);
                        if (!unit.IsRooted) return UnitCommand.UseActionWhenInRange(unit.Id, def, target.Id);
                    }
                    return null;
                }, e);
            }
            Offer(list, "idle", 0f, () => UnitCommand.Idle(unit.Id, 0.3f));
        }

        /// <summary>DodgeBuffReactions: an attack winding up on it, its Dodge Buff ready, and the buff would take hold before the
        /// hit lands and still be up when it does: the buff. Null otherwise.</summary>
        private UnitCommand DodgeBuffReaction(BattleSimulation sim, Unit unit)
        {
            if (!W(unit).DodgeBuffReactions) return null;
            var incoming = IncomingAttack(sim, unit);
            var currents = Find(unit, AbilityRole.DodgeBuff);
            if (incoming == null || !Ready(sim, unit, currents)) return null;
            float lasts = 0f;
            foreach (var s in currents.SelfStatuses) lasts = Mathf.Max(lasts, s.Duration);
            float lands = incoming.ResolveAt - sim.Now, takesHold = sim.WindupOf(unit, currents);
            return lands >= takesHold && lands <= lasts * 0.9f ? UnitCommand.UseAction(unit.Id, currents, unit.Id) : null;
        }

        // ------------------------------------------------------------------ caster: area blasts

        /// <summary>AreaBlasts: its Area Blast where it catches the most (BestBlast), worth BlastScore; a brawler that would strike
        /// before it lands is stepped away from first.</summary>
        private void BlastOption(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var blast = Find(unit, AbilityRole.AreaBlast);
            Vector3 at;
            if (!Ready(sim, unit, blast) || !BestBlast(sim, unit, blast, out at)) return;
            float caution = AITactics.Of(unit).Caution;
            float score = W(unit).BlastScore - (caution > 0f ? caution * CaughtCommitted(sim, unit, unit.Position, sim.Now + BusyFor(sim, unit, blast)) : 0f);
            Offer(list, "blast", score, () => Reposition(sim, unit, blast) ?? UnitCommand.UseActionAt(unit.Id, blast, at));
        }

        /// <summary>The enemy position whose circle catches the most: someone who can't step out before it lands (stunned,
        /// winding up, recovering, charging or focusing past that moment) counts in full, anyone else half. False if none
        /// scores a full target.</summary>
        private static bool BestBlast(BattleSimulation sim, Unit unit, ActionDefinition def, out Vector3 at)
        {
            at = unit.Position;
            float best = 0.99f, lands = sim.Now + sim.LandsIn(unit, def);
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (Vector3.Distance(unit.Position, e.Position) > unit.ActionStat(def, ActionStat.Range)) continue;
                float score = 0f;
                foreach (var o in sim.EnemiesOf(unit))
                    if (Flat(o.Position, e.Position) <= unit.ActionStat(def, ActionStat.AreaRadius) + o.BodyRadius * 0.5f) score += StaysPut(o, lands) ? 1f : 0.5f;
                if (score > best) { best = score; at = e.Position; }
            }
            return best > 0.99f;
        }

        private static bool StaysPut(Unit e, float until)
        {
            if (e.FocusSince >= 0f || e.Phase == UnitPhase.Charging) return true;
            return (e.Phase == UnitPhase.Stunned || e.Phase == UnitPhase.Windup || e.Phase == UnitPhase.Channeling || e.Phase == UnitPhase.Recovery) && e.PhaseEndsAt >= until;
        }

        // ------------------------------------------------------------------ brutebeast: follow-ups and pinning rushes

        /// <summary>ComboFollowUps: its Combo follow-up on the target it just hit, only while it would land inside that one's stun.</summary>
        private void FollowUpOption(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var follow = Find(unit, AbilityRole.Combo);
            var last = sim.GetUnit(unit.LastActionTargetId);
            if (follow == null || last == null || !last.IsAlive || last.Team == unit.Team || !Ready(sim, unit, follow) ||
                !Reach(sim, unit, follow, last) || !LandsInStun(sim, unit, follow, last)) return;
            Offer(list, "follow_up", W(unit).FollowUpScore, () => UnitCommand.UseAction(unit.Id, follow, last.Id), last);
        }

        /// <summary>PinCharges: its Rush toward the enemy (in reach and sight) whose charge would slam the most into a wall.</summary>
        private void RushOption(BattleSimulation sim, Unit unit, List<Option> list)
        {
            var charge = Find(unit, AbilityRole.Rush);
            Vector3 aim;
            if (unit.IsRooted || !Ready(sim, unit, charge) || !PinCharge(sim, unit, charge, out aim)) return;
            Offer(list, "rush", W(unit).RushScore, () => UnitCommand.UseActionAt(unit.Id, charge, aim));
        }

        private static bool PinCharge(BattleSimulation sim, Unit unit, ActionDefinition charge, out Vector3 aim)
        {
            aim = unit.Position;
            int best = 0;
            foreach (var e in sim.EnemiesOf(unit))
            {
                Vector3 d = e.Position - unit.Position; d.y = 0f;
                float dist = d.magnitude;
                if (dist < 0.1f || dist > unit.ActionStat(charge, ActionStat.Range) || !sim.HasSightOf(unit, charge, e)) continue;
                Vector3 at = unit.Position + d / dist * Mathf.Min(dist, unit.ActionStat(charge, ActionStat.Range) - 0.2f);
                var plan = ChargeBehavior.PlanCharge(sim, unit, charge, at);
                if (plan.Walled && plan.Caught.Count > best) { best = plan.Caught.Count; aim = at; }
            }
            return best > 0;
        }

        // ------------------------------------------------------------------ healer: support

        /// <summary>Supports: keeping its allies up (Support), one option worth the attack score.</summary>
        private void SupportOption(BattleSimulation sim, Unit unit, List<Option> list)
        {
            Offer(list, "support", W(unit).AttackScore, () => Support(sim, unit));
        }

        private bool InDanger(BattleSimulation sim, Unit unit)
        {
            return NearestMeleeThreat(sim, unit, unit.Position) < W(unit).DangerDistance || IncomingAttack(sim, unit) != null;
        }

        /// <summary>
        /// Keeps near its allies and away from enemies. Pressed (a brawler close, an attack winding up on it): Peels the nearest
        /// enemy off, or runs. Someone hurt in reach: it charges its charged Heal (released to whoever is worst off, early only in
        /// danger: DecideCharge); a channeled Heal goes to hurt allies, those it hasn't linked first, then links the rest.
        /// Someone hurt out of reach: it goes to them. Otherwise it stays with the team, Peels whoever is in its line, and the
        /// last one standing (or one making a last stand) goes after them. Caution: it won't start a charged heal where an
        /// enemy area attack could land on it before it is done.
        /// </summary>
        private UnitCommand Support(BattleSimulation sim, Unit unit)
        {
            var w = W(unit);
            var repel = Find(unit, AbilityRole.Peel);
            var deluge = Find(unit, AbilityRole.Heal, a => a.IsCharge);
            var close = sim.NearestEnemy(unit);
            bool danger = InDanger(sim, unit);
            Vector3 spot;

            if (danger)
            {
                if (Ready(sim, unit, repel) && Flat(unit.Position, close.Position) <= unit.ActionStat(repel, ActionStat.Range)) return UnitCommand.UseActionAt(unit.Id, repel, close.Position);
                if (!unit.IsRooted && !unit.HasStatus(StatusIds.LastStand) && BestSpot(sim, unit, p => SupportSpotScore(sim, unit, p, null), out spot) &&
                    !StandsGround(sim, unit))
                    return UnitCommand.MoveTo(unit.Id, spot);
            }

            float caution = AITactics.Of(unit).Caution;
            bool exposed = deluge != null && caution > 0f && Roll01(unit.Id + "|charge", Mathf.FloorToInt(sim.Now)) < caution &&
                           CaughtCommitted(sim, unit, unit.Position, sim.Now + sim.WindupOf(unit, deluge) + 1.5f) > 0f;
            if (!danger && !exposed && Ready(sim, unit, deluge) && MostHurtAlly(sim, unit, deluge, w.HealBelow) != null) return UnitCommand.UseAction(unit.Id, deluge, unit.Id);

            if (deluge == null)
            {
                deluge = Find(unit, AbilityRole.Heal, a => !a.IsCharge);
                var mend = !danger && Ready(sim, unit, deluge) ? ToMend(sim, unit, deluge) : null;
                if (mend != null) return UnitCommand.UseAction(unit.Id, deluge, mend.Id);
            }

            var hurt = WorstAlly(sim, unit, w.HealBelow);
            if (hurt != null && deluge != null && !unit.IsRooted && Flat(unit.Position, hurt.Position) > unit.ActionStat(deluge, ActionStat.Range) * 0.8f &&
                BestSpot(sim, unit, p => SupportSpotScore(sim, unit, p, hurt), out spot))
                return UnitCommand.MoveTo(unit.Id, spot);

            var ally = NearestAlly(sim, unit);
            if (ally != null && !unit.IsRooted && Flat(unit.Position, ally.Position) > w.StayNearAllies &&
                BestSpot(sim, unit, p => SupportSpotScore(sim, unit, p, ally), out spot))
                return UnitCommand.MoveTo(unit.Id, spot);

            if (Ready(sim, unit, repel) && Flat(unit.Position, close.Position) <= unit.ActionStat(repel, ActionStat.Range)) return UnitCommand.UseActionAt(unit.Id, repel, close.Position);
            if ((ally == null || unit.HasStatus(StatusIds.LastStand)) && repel != null && !unit.IsRooted && Flat(unit.Position, close.Position) > unit.ActionStat(repel, ActionStat.Range) * 0.7f)
                return UnitCommand.MoveTo(unit.Id, sim.ApproachSpot(unit, close, unit.ActionStat(repel, ActionStat.Range) * 0.7f));
            return UnitCommand.Idle(unit.Id, 0.4f);
        }

        /// <summary>Supports, charging a heal: full (or in danger) it lets go at whoever is worst off.</summary>
        private UnitCommand SupportCharge(BattleSimulation sim, Unit unit)
        {
            var def = unit.ActiveAction != null ? unit.ActiveAction.Definition : null;
            if (def == null || def.Targeting != TargetType.Ally) return null;
            bool danger = InDanger(sim, unit);
            bool full = sim.ChargeLevel(unit) >= 1f - 1e-3f;
            if (!full && !danger) return UnitCommand.ContinueCharge(unit.Id, 0.25f);
            var heal = MostHurtAlly(sim, unit, def) ?? MostHurtAlly(sim, unit, def, 1.01f);
            return heal != null ? UnitCommand.ReleaseCharge(unit.Id, heal.Id, heal.Position) : UnitCommand.ContinueCharge(unit.Id, 0.25f);
        }

        /// <summary>Whom a channeled heal is for now: the worst off of the hurt allies in reach it hasn't linked, else of those it has;
        /// with no ally hurt at all, one it can still link. Null: nobody.</summary>
        private Unit ToMend(BattleSimulation sim, Unit unit, ActionDefinition def)
        {
            var w = W(unit);
            Unit best = null;
            float worst = float.MaxValue;
            bool anyHurt = false;
            foreach (var u in sim.State.Units)
            {
                if (u == unit || !u.IsAlive || u.Team != unit.Team || u.IsMapObjective) continue;
                float frac = u.Health / Mathf.Max(1f, u.MaxHealth);
                if (frac < w.HealBelow) anyHurt = true;
                string why;
                if (!sim.CanUse(unit, def, u, out why, false)) continue;
                bool linked = SoulLinkHealBehavior.Linked(u, unit);
                if (frac >= w.HealBelow && linked) continue;
                float score = frac < w.HealBelow ? frac + (linked ? 1f : 0f) : frac + 2f;
                if (score < worst) { worst = score; best = u; }
            }
            return worst >= 2f && anyHurt ? null : best;   // someone hurt is out of reach: go to them first
        }

        /// <summary>A spot for a healer: safe (few threats, away from brawlers) and, if given, near 'ally'.</summary>
        private float SupportSpotScore(BattleSimulation sim, Unit unit, Vector3 p, Unit ally)
        {
            var w = W(unit);
            float s = -3f * Danger(sim, unit, p) + 0.3f * Mathf.Min(w.KeepDistance * 1.5f, NearestMeleeThreat(sim, unit, p));
            if (ally != null) s -= 0.8f * Mathf.Max(0f, Flat(p, ally.Position) - w.StayNearAllies * 0.6f);
            return s;
        }

        private static Unit WorstAlly(BattleSimulation sim, Unit unit, float below)
        {
            Unit best = null;
            float worst = below;
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive || u.Team != unit.Team) continue;
                float frac = u.Health / Mathf.Max(1f, u.MaxHealth);
                if (frac < worst) { worst = frac; best = u; }
            }
            return best;
        }

        protected static Unit NearestAlly(BattleSimulation sim, Unit unit)
        {
            Unit best = null;
            float d = float.MaxValue;
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive || u.Team != unit.Team || u == unit) continue;
                float dd = Flat(unit.Position, u.Position);
                if (dd < d) { d = dd; best = u; }
            }
            return best;
        }

        // ------------------------------------------------------------------ helpers the roles (and the styles) share

        /// <summary>The unit's plain melee strike.</summary>
        protected static ActionDefinition MeleeStrike(Unit unit) { return Find(unit, AbilityRole.Strike, a => !a.IsRanged); }

        protected static bool Ready(BattleSimulation sim, Unit unit, ActionDefinition def)
        {
            string why;
            return def != null && sim.CanAfford(unit, def, out why);
        }

        protected static bool Reach(BattleSimulation sim, Unit unit, ActionDefinition def, Unit target)
        {
            string why;
            return def != null && target != null && sim.CanUse(unit, def, target, out why);
        }

        /// <summary>Where to stand to hit 'target' from 'unit''s side, a body's width off it.</summary>
        protected static Vector3 Beside(Unit unit, Unit target)
        {
            Vector3 d = unit.Position - target.Position; d.y = 0f;
            d = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.forward;
            return target.Position + d * (unit.BodyRadius + target.BodyRadius + 0.3f);
        }

        /// <summary>The safest point a blink (or dash) of up to 'range' can reach: fewest threats, then furthest from enemies.
        /// False if nowhere beats staying put.</summary>
        protected bool SafeJump(BattleSimulation sim, Unit unit, float range, out Vector3 to)
        {
            to = unit.Position;
            float best = -3f * Danger(sim, unit, unit.Position) + 0.3f * Mathf.Min(15f, NearestEnemyDistance(sim, unit, unit.Position)) + 0.5f;
            bool found = false;
            for (int r = 1; r <= 2; r++)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI / 8f + (r == 2 ? Mathf.PI / 16f : 0f);
                    Vector3 p = sim.WalkablePointNear(unit.Position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * range * (r == 1 ? 1f : 0.6f));
                    float s = -3f * Danger(sim, unit, p) + 0.3f * Mathf.Min(15f, NearestEnemyDistance(sim, unit, p));
                    if (s > best) { best = s; to = p; found = true; }
                }
            return found;
        }

        protected static float StrainFraction(Unit unit) { return unit.Strain / Mathf.Max(1f, unit.MaxStrain); }
    }
}
