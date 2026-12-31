using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Applying effects: attacks, dodges, dodge dashes and resumed actions.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ effects

        /// <summary>Heal 'target' by 'amount' (up to its max), credited to 'source'.</summary>
        public void HealUnit(Unit target, float amount, Unit source)
        {
            if (target == null || !target.IsAlive) return;
            target.Health = Mathf.Min(target.MaxHealth, target.Health + amount);
            Emit(EventType.Heal, source != null ? source.Id : null, target.Id, amount);
        }

        private void ApplyEffect(SimEffect effect, Dictionary<string, CombatSnapshot> snapshot)
        {
            var attack = effect as AttackEffect;
            if (attack != null) { ApplyAttack(attack, snapshot); return; }

            var heal = effect as HealEffect;
            if (heal != null)
            {
                HealUnit(GetUnit(heal.TargetId), heal.Amount, heal.Source);
                return;
            }

            var deploy = effect as DeployEffect;
            if (deploy != null)
            {
                var o = deploy.Occluder;
                if (string.IsNullOrEmpty(o.Id)) o.Id = "deployable_" + (++deployCounter);
                State.Occluders.Add(o);
                Emit(EventType.DeployableSpawned, deploy.Source != null ? deploy.Source.Id : null, null,
                    new DeployableInfo { Id = o.Id, Position = o.Position, Radius = o.Radius, Height = o.Height, ExpiresAt = o.ExpiresAt });
                return;
            }

            var status = effect as ApplyStatusEffect;
            if (status != null)
            {
                ApplyStatus(GetUnit(status.TargetId), status.Status, status.Source);
                return;
            }

            var displace = effect as DisplaceEffect;
            if (displace != null)
            {
                DisplaceUnit(GetUnit(displace.TargetId), displace.Source, displace.Definition);
                return;
            }

            var trap = effect as TrapEffect;
            if (trap != null)
            {
                var t = trap.Trap;
                if (string.IsNullOrEmpty(t.Id)) t.Id = "trap_" + (++trapCounter);
                State.Traps.Add(t);
                Emit(EventType.TrapPlaced, t.OwnerId, null,
                    new TrapInfo { Id = t.Id, Position = t.Position, Radius = t.Radius, ArmsAt = t.ArmsAt, OwnerTeam = t.OwnerTeam });
            }
        }

        // ------------------------------------------------------------------ the hit pipeline

        private readonly Dictionary<HitStage, List<HitRule>> hitRules = new Dictionary<HitStage, List<HitRule>>();

        /// <summary>
        /// Add a rule every hit passes through at 'stage' (in the order added): a passive, an upgrade or a behavior that changes
        /// hits in general ("+20% damage on marked targets") without a case in ApplyAttack.
        /// </summary>
        public void AddHitRule(HitStage stage, HitRule rule)
        {
            List<HitRule> list;
            if (!hitRules.TryGetValue(stage, out list)) hitRules[stage] = list = new List<HitRule>();
            list.Add(rule);
        }

        private void RunHitRules(HitStage stage, HitContext hit)
        {
            List<HitRule> list;
            if (!hitRules.TryGetValue(stage, out list)) return;
            for (int i = 0; i < list.Count; i++) list[i](this, hit);
        }

        /// <summary>The rules every battle has (added once, in the constructor).</summary>
        private void AddBuiltInHitRules()
        {
            // An ability's StunnedDamageMultiplier (Lethal Prescience): more against a target stunned as the hit lands.
            AddHitRule(HitStage.Damage, (sim, hit) => { if (hit.Target.Phase == UnitPhase.Stunned) hit.DamageMultiplier *= hit.Definition.StunnedDamageMultiplier; });
            // A status that arms its holder's hits (ArmsHits: Crippling Pursuit's rounds): damage they deal puts that ability's
            // TargetStatusesOnHit on the target too.
            AddHitRule(HitStage.Landed, (sim, hit) =>
            {
                var src = hit.Source;
                if (src == null || hit.Dealt <= 0f) return;
                foreach (var s in src.Statuses.ToArray())
                {
                    if (!s.Has(StatusFlags.ArmsHits) || s.FromAction == null || s.FromAction.TargetStatusesOnHit == null) continue;
                    foreach (var spec in s.FromAction.TargetStatusesOnHit)
                        if (spec != null && spec.AppliesToUnit(src, hit.Target)) sim.ApplyStatus(hit.Target, spec.Create(sim.Now, src.Id, null, src.DurationScale(s.FromAction)), src);
                }
            });
            // A reflecting status (Wrathful Reflection): its share of what the attack dealt (shields and all) and of its stun goes
            // back at the attacker a moment later, with the attack's impact. A reflected hit isn't reflected again.
            AddHitRule(HitStage.Resolved, (sim, hit) => sim.Reflect(hit));
        }

        /// <summary>Tag on a reflected hit (Wrathful Reflection): it isn't reflected again.</summary>
        public const string ReflectedTag = "reflected";

        private void Reflect(HitContext hit)
        {
            var r = hit.Reflector; var src = hit.Source; var target = hit.Target;
            if (r == null || src == null || target == null || src == target || src.Team == target.Team || hit.Negated) return;
            if (hit.Effect != null && hit.Effect.Tag == ReflectedTag) return;
            float taken = hit.Dealt + hit.Shielded;
            if (taken <= 1e-3f) return;
            var def = r.FromAction ?? hit.Definition;
            var back = new AttackEffect
            {
                Source = target, TargetId = src.Id, Definition = def, FlatDamage = taken * r.ReflectShare, FlatStun = hit.StunFor * r.ReflectShare,
                ImpactOverride = hit.Impact, Unerring = true, IgnoreRange = true, IgnoreCover = true, NoStatuses = true, CritChance = 0f, Tag = ReflectedTag,
            };
            ScheduleStrike(back, r.ReflectDelay, target, "reflect", true);
        }

        /// <summary>
        /// One attack on one unit, in order: who it really reaches (a dome redirects, hidden or out-of-range targets are
        /// missed), the hit roll, the dodge roll, damage through block, strain and Unravel, then the target's reactions
        /// (statuses, pushes, interrupts) and the stun. Each step is its own method; HitRules hook in between.
        /// </summary>
        private void ApplyAttack(AttackEffect atk, Dictionary<string, CombatSnapshot> snapshot)
        {
            ApplyGrantedTranscend(atk);
            Schemas.Empower(atk);
            var hit = new HitContext { Source = atk.Source, Definition = atk.Definition, Effect = atk, Target = GetUnit(atk.TargetId) };
            if (hit.Target == null || hit.Target.Phase == UnitPhase.Dead) return;
            using (Schemas.Judge(atk)) if (!ReachTarget(hit)) return;
            try
            {
                if (!RollToHit(hit)) return;
                if (!RollDodge(hit, snapshot)) return;
                DealDamage(hit);
                if (atk.AfterHit != null) atk.AfterHit(this, hit);
                GainOnHit(hit);
                if (hit.Target.Health <= 0f) return;   // a dead unit needs no reactions or stun
                RunHitRules(HitStage.Landed, hit);
                ReactToHit(hit);
                StunFromHit(hit);
                if (atk.OnLanded != null && hit.Target.IsAlive) atk.OnLanded(this, hit.Target);
            }
            finally
            {
                RunHitRules(HitStage.Resolved, hit);
                Schemas.Finish(hit);   // last: it goes by all the hit did
            }
        }

        /// <summary>The attacker's SelfStatusesOnHit, now that the hit has landed (a block doesn't stop them; a dodge would have).</summary>
        private void GainOnHit(HitContext hit)
        {
            var src = hit.Source; var def = hit.Definition;
            if (src == null || !src.IsAlive || def.SelfStatusesOnHit == null || def.SelfStatusesOnHit.Count == 0) return;
            foreach (var spec in def.SelfStatusesOnHit)
            {
                var s = spec.Create(Now, src.Id, def.LinkedAction, src.DurationScale(def));
                s.TargetId = hit.Target.Id;   // whom it was earned on (RequiredStatusOnTarget follow-ups go at them)
                MarkFollowupWindow(src, s);
                ApplyStatus(src, s, src);
            }
        }

        /// <summary>Who the attack reaches: a dome's owner instead (Sanctity), nobody if the target hid or moved out of reach.</summary>
        private bool ReachTarget(HitContext hit)
        {
            var src = hit.Source; var def = hit.Definition; var atk = hit.Effect;
            // Someone steps in and takes the hit (the HitIntercepting hook: COUNTERSIGN's Duelist blinking in front of its ally;
            // Karranos Sigil's parry meets it, against its NEMESIS: that rule runs as the hit is aimed, after this).
            var signer = Hooks.HitIntercepting.Count > 0 ? Hooks.HitIntercepting.Run(this, new Intercepting { Source = src, Target = hit.Target, Def = def, Effect = atk }).By : null;
            if (signer != null)
            {
                Emit(EventType.HitRedirected, signer.Id, hit.Target.Id, new RedirectInfo { ActionId = def.Id, AttackerId = src.Id });
                hit.Target = signer;
                atk.IgnoreRange = true;
            }
            // A dome (Sanctity) takes projectiles and melee hits meant for those sheltering in it.
            var guard = RedirectTarget(src, def, hit.Target);
            if (guard == null) { Emit(EventType.Miss, src.Id, hit.Target.Id, new MissInfo { Reason = "absorbed", ActionId = def.Id }); return false; }
            if (guard != hit.Target)
            {
                Emit(EventType.HitRedirected, guard.Id, hit.Target.Id, new RedirectInfo { ActionId = def.Id, AttackerId = src.Id });
                hit.Target = guard;
                atk.IgnoreRange = true;   // it reaches the dome's owner wherever it stands
            }
            var target = hit.Target;

            // A target that went hidden during the windup can't be found.
            if (!IsTargetableBy(target, src))
            {
                Emit(EventType.Miss, src.Id, target.Id, new MissInfo { Reason = "hidden" });
                return false;
            }
            // Range: melee whiffs if the target moved away during the windup; area hits only need to be in the area.
            if (!atk.IgnoreRange && ReachTo(src, target, atk.Swing != null && atk.Swing.Leaping) > (atk.Reach > 0f ? atk.Reach : src.ActionStat(def, ActionStat.Range)) * RangeTolerance)
            {
                Emit(EventType.Miss, src.Id, target.Id, new MissInfo { Reason = "out_of_range" });
                return false;
            }
            // A hitscan shot fires along the line it locked onto: a target that has left it (a dodge, a blink) is missed.
            if (atk.HasLineOfFire && !atk.Unerring && target.Id == atk.TargetId && !LineOfFireCatches(src, def, atk.LineOfFire, target, atk.Reach))
            {
                Emit(EventType.Miss, src.Id, target.Id, new MissInfo { Reason = "off_line", ActionId = def.Id });
                return false;
            }
            // A melee strike lands in the cone it committed to: a target that had left it, or has since (a dodge), is missed.
            if (atk.Swing != null && !atk.Unerring && !atk.IgnoreRange && target.Id == atk.TargetId && (!atk.Swing.OnTarget || !InFreeAimCone(src.Position, atk.Swing.Direction, target.Position)))
            {
                Emit(EventType.Miss, src.Id, target.Id, new MissInfo { Reason = "off_line", ActionId = def.Id });
                return false;
            }
            return true;
        }

        /// <summary>The hit roll: accuracy x body exposure (ranged vs cover) + bonuses (high ground, Marked, rules).</summary>
        private bool RollToHit(HitContext hit)
        {
            var src = hit.Source; var target = hit.Target; var def = hit.Definition; var atk = hit.Effect;
            hit.Exposure = (!atk.IgnoreCover && def.IsRanged && !def.PiercesTerrain) ? Visibility.GetExposure(src, target, false) : 1f;
            hit.AccuracyBonus = atk.AccuracyBonus + HeightAccuracyBonus(src, target, def);
            hit.AccuracyBonus += target.IncomingAccuracyBonus();
            RunHitRules(HitStage.Aiming, hit);
            if (atk.Unerring) { hit.HitChance = 1f; return true; }
            float accuracy = src.ActionStat(def, ActionStat.Accuracy);
            hit.HitChance = Mathf.Clamp01(accuracy * hit.Exposure + hit.AccuracyBonus);
            if (HitsLand && hit.HitChance > 0f) return true;
            double roll;
            if (!TakePreRoll(src, def, target, out roll)) roll = rng.NextDouble();   // drawn already if the target rolled its dodge
            if (roll < hit.HitChance) return true;

            // A roll that would have hit in the open was stopped by cover: the shot strikes that cover. Where on it comes
            // from the same roll (no extra draw), so the outcome stays seeded.
            var miss = new MissInfo { Reason = "miss", ActionId = def.Id };
            float openChance = Mathf.Clamp01(accuracy + hit.AccuracyBonus);
            if (hit.Exposure < 0.999f && roll < openChance)
            {
                miss.Reason = "cover";
                var sight = Visibility as SimVisibility;
                float pick = (float)((roll - hit.HitChance) / Mathf.Max(1e-6f, openChance - hit.HitChance));
                Vector3 at;
                if (sight != null && sight.TryCoverPoint(src, target, pick, out at)) { miss.HitCover = true; miss.CoverPoint = at; }
            }
            Emit(EventType.Miss, src.Id, target.Id, miss);
            return false;
        }

        /// <summary>
        /// As the hit lands: a counter stance on the target (Mesmerize evades it; Parry takes it). There is no dodge roll here
        /// any more: dodges are rolled DodgeLead before an attack lands (RollIncomingDodges) and are a dash out of its way, so
        /// a unit that dodged but is still in reach is hit. False: countered.
        /// </summary>
        private bool RollDodge(HitContext hit, Dictionary<string, CombatSnapshot> snapshot)
        {
            CombatSnapshot snap;
            if (!snapshot.TryGetValue(hit.Target.Id, out snap)) snap = new CombatSnapshot { Dodge = hit.Target.EffectiveDodge(), Block = hit.Target.EffectiveBlock() };
            hit.Dodge = snap.Dodge; hit.Block = snap.Block;
            bool takesIt;
            if (MeetsWithCounter(hit, out takesIt)) return false;   // a counter stance comes first: it evades the hit
            return true;
        }

        /// <summary>
        /// DodgeLead before they land: every attack winding up (and every free action) rolls the dodges of the enemies it is
        /// going to hit (its target, or those in its area as they stand now), once. A projectile does as it is about to
        /// touch someone (TickProjectiles), a delayed blast as it is about to go off.
        /// </summary>
        private void RollIncomingDodges()
        {
            DropStalePreRolls();
            foreach (var u in State.Units)
                if (u.IsAlive && u.LandingAction != null) RollDodgesFor(u.LandingAction);
            foreach (var f in freeActions.ToArray()) RollDodgesFor(f);   // a dodge may answer with one more (Elusive Redress)
        }

        private void RollDodgesFor(ActionInstance a)
        {
            if (a.DodgesRolled || a.ResolveAt - Now > Rules.DodgeLead + 1e-4f) return;
            a.DodgesRolled = true;
            LockAim(a);   // before the dodges: a dodge dashes off the line it is now set on
            if (!LockSwing(a)) return;   // a melee strike that is already missing: nothing to dodge
            if (a.Actor == null || !a.Behavior.RollsToHit(a.Definition)) return;
            foreach (var t in IncomingTargets(a)) RollDodgeAgainst(a.Actor, t, a.Definition, null, a.ResolveAt);
        }

        // ------------------------------------------------------------------ hit rolls drawn early (for dodges)

        /// <summary>A hit roll drawn as its target rolled its dodge: the hit uses that number when it lands (RollToHit), so a
        /// unit only dodges an attack that was going to hit it. Kept until 'Until' (a little past when it should land).</summary>
        private struct PreRoll { public double Roll; public float Until; }

        /// <summary>By attacker, ability and target (PreRollKey).</summary>
        private readonly Dictionary<string, PreRoll> preRolls = new Dictionary<string, PreRoll>();

        private static string PreRollKey(Unit src, ActionDefinition def, Unit target) { return src.Id + "|" + def.Id + "|" + target.Id; }

        /// <summary>The hit roll drawn early for this attack on this target, used up (false: none, roll it now).</summary>
        private bool TakePreRoll(Unit src, ActionDefinition def, Unit target, out double roll)
        {
            roll = 0d;
            if (preRolls.Count == 0 || src == null || def == null || target == null) return false;
            string key = PreRollKey(src, def, target);
            PreRoll pre;
            if (!preRolls.TryGetValue(key, out pre)) return false;
            preRolls.Remove(key);
            if (Now > pre.Until) return false;
            roll = pre.Roll;
            return true;
        }

        private void DropStalePreRolls()
        {
            if (preRolls.Count == 0) return;
            List<string> stale = null;
            foreach (var kv in preRolls) if (Now > kv.Value.Until) (stale ?? (stale = new List<string>())).Add(kv.Key);
            if (stale != null) foreach (var k in stale) preRolls.Remove(k);
        }

        /// <summary>
        /// Draws the hit roll of 'attacker''s 'def' on 'target' now (kept for when it lands: TakePreRoll) and says whether it
        /// is going to miss. The chance is the one RollToHit will use as far as can be known before the hit exists: accuracy,
        /// cover (single-target ranged attacks), height and the target's incoming bonuses; not a hit's own bonuses or the
        /// HitRules (they act as it lands). Abilities that never roll to hit, or always connect, are never going to miss.
        /// </summary>
        private bool HitWouldMiss(Unit attacker, Unit target, ActionDefinition def, float landsAt)
        {
            if (attacker == null || def == null) return false;
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            if (!behavior.RollsToHit(def) || behavior.AlwaysConnects(def)) return false;
            double roll = rng.NextDouble();
            float lands = landsAt >= 0f ? landsAt : Now + Rules.DodgeLead;
            preRolls[PreRollKey(attacker, def, target)] = new PreRoll { Roll = roll, Until = lands + 2f * TickLength };
            bool cover = def.IsRanged && !def.PiercesTerrain && def.Shape == AreaShape.None;
            float exposure = cover ? Visibility.GetExposure(attacker, target, false) : 1f;
            float bonus = HeightAccuracyBonus(attacker, target, def) + target.IncomingAccuracyBonus();
            float chance = Mathf.Clamp01(attacker.ActionStat(def, ActionStat.Accuracy) * exposure + bonus);
            return roll >= chance;
        }


        /// <summary>A hitscan shot stops tracking: from now it fires at where its target's chest is now.</summary>
        private void LockAim(ActionInstance a)
        {
            if (a.AimLocked || a.Actor == null || !a.Behavior.IsHitscan(a.Definition)) return;
            var t = GetUnit(a.TargetUnitId);
            if (t == null || !t.IsAlive) return;
            a.AimLocked = true;
            a.AimPoint = t.Position + Vector3.up * (t.BodyHeight * 0.5f);
            Emit(EventType.AimLocked, a.Actor.Id, t.Id, a.AimPoint);
        }

        /// <summary>
        /// A melee strike commits: from now it goes the way its target is (a FreeAimCone toward it, out to the strike's reach).
        /// False: it has no target there any more, so it is going to miss. Anything else than a melee strike: true.
        /// A freely aimed one committed to its direction as it was ordered; it only needs somebody in its cone.
        /// </summary>
        private bool LockSwing(ActionInstance a)
        {
            if (a.Actor == null || !a.Behavior.IsMeleeStrike(a.Definition)) return true;
            if (a.FreeAimed) return FreeAimTarget(a.Actor, a.Definition, a.TargetPos) != null;
            var t = GetUnit(a.TargetUnitId);
            if (t == null || !t.IsAlive) return true;
            Vector3 d = t.Position - a.Actor.Position; d.y = 0f;
            a.Swing = new SwingAim
            {
                Direction = d.sqrMagnitude > 1e-6f ? d.normalized : Vector3.zero,
                Leaping = a.FromFlight,
                OnTarget = ReachTo(a.Actor, t, a.FromFlight) <= a.Stat(ActionStat.Range) * RangeTolerance,
            };
            return a.Swing.OnTarget;
        }

        /// <summary>How far 'src' has to reach for 'target'. Leaping (a strike begun in a Transcended Move's flight): only over the ground, so it follows
        /// through on its way down.</summary>
        private static float ReachTo(Unit src, Unit target, bool leaping)
        {
            return leaping ? Flat(src.Position, target.Position) : Vector3.Distance(src.Position, target.Position);
        }

        /// <summary>
        /// Is 'target' on the line 'src' fires along toward 'aim' (from its chest, out to the shot's range, or 'range' if above 0)? Within its body
        /// radius (plus HitscanTolerance) of the line, at a height its body covers there.
        /// </summary>
        public bool LineOfFireCatches(Unit src, ActionDefinition def, Vector3 aim, Unit target, float range = 0f)
        {
            Vector3 from = src.Position + Vector3.up * (src.BodyHeight * 0.5f);
            Vector3 dir = aim - from;
            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            if (flat.sqrMagnitude < 1e-6f) return true;   // straight up or down: nothing to step off
            float reach = (range > 0f ? range : src.ActionStat(def, ActionStat.Range)) * RangeTolerance + target.BodyRadius;
            Vector3 f = flat.normalized;
            Vector3 v = target.Position - from; v.y = 0f;
            float along = Vector3.Dot(v, f);
            if (along < -target.BodyRadius || along > reach) return false;
            float side = (v - f * along).magnitude;
            if (side > target.BodyRadius + Rules.HitscanTolerance) return false;
            float h = from.y + dir.y * (along / flat.magnitude);   // the line's height over the target
            return h >= target.Position.y - Rules.HitscanTolerance && h <= target.Position.y + target.BodyHeight + Rules.HitscanTolerance;
        }

        /// <summary>Who 'a' is going to hit, as things stand: those in its area, else its target unit.</summary>
        private List<Unit> IncomingTargets(ActionInstance a)
        {
            var def = a.Definition;
            if (def.Shape != AreaShape.None && def.Targeting != TargetType.Enemy) return UnitsInArea(a.Actor, def, a.TargetPos);
            var list = new List<Unit>();
            var t = a.FreeAimed && a.Behavior.IsMeleeStrike(def) ? FreeAimTarget(a.Actor, def, a.TargetPos) : GetUnit(a.TargetUnitId);
            if (t != null) list.Add(t);
            if (def.Shape != AreaShape.None) foreach (var o in UnitsInArea(a.Actor, def, t != null ? t.Position : a.TargetPos)) if (!list.Contains(o)) list.Add(o);
            return list;
        }

        /// <summary>
        /// 'target' rolls its dodge against 'attacker''s 'def' about to land: on a success it dodges (a Dodge event, and a dash
        /// out of the way: picked by its player, or by itself). Not against an ally or itself, not while it can't dash
        /// (rooted, a state that keeps it where it is), and not with a counter stance up (that answers the hit as it lands).
        /// </summary>
        /// <param name="from">With no attacker (a blast of the world's: Temperance), where it comes from: the dash goes away from it.</param>
        /// <summary>A miss for a behavior that checks its own target (out of reach, hidden): the Miss event.</summary>
        public void EmitMiss(Unit source, Unit target, string reason, ActionDefinition def)
        {
            Emit(EventType.Miss, source != null ? source.Id : null, target != null ? target.Id : null, new MissInfo { Reason = reason, ActionId = def != null ? def.Id : null });
        }

        /// <param name="landsAt">When the attack lands (-1: DodgeLead from now): how long its early hit roll is kept.</param>
        public void RollDodgeAgainst(Unit attacker, Unit target, ActionDefinition def, Vector3? from = null, float landsAt = -1f)
        {
            if (NoDodges) return;   // a prediction: nothing is dodged
            if (target == null || !target.IsAlive || target == attacker || IsVoided(target)) return;
            if (attacker == null ? !from.HasValue : target.Team == attacker.Team || !IsTargetableBy(target, attacker)) return;
            if (target.CannotDodge) return;
            if (target.IsRooted || target.AnyState(s => s.BlocksDodgeDash)) return;   // no dodging in place
            if (target.Statuses.Exists(s => s.Has(StatusFlags.Counters))) return;
            if (pendingDashes.Exists(d => d.UnitId == target.Id)) return;   // already dodging this moment
            bool forced = PlayersAlwaysDodge && target.Team == Team.Player;   // the tutorial's dodge lesson
            float dodge = target.EffectiveDodge();
            if (!forced && dodge <= 0f) return;   // no roll at all for no chance (the random stream is left as it was)
            // Only an attack that would have hit is dodged: its hit roll is drawn now and kept for when it lands. (The
            // tutorial's forced dodge skips this: its lesson needs the dodge.)
            if (!forced && HitWouldMiss(attacker, target, def, landsAt)) return;
            if (!forced && rng.NextDouble() >= dodge) return;
            OnDodged(attacker, target, def, from);
        }

        /// <summary>
        /// A counter stance (StatusFlags.Counters) takes priority over a dodge: an attack on its holder never rolls dodge.
        /// A stance that also NegatesDamage takes the hit itself (Parry: it lands for nothing, and the parry answers the
        /// damage taken): 'takesIt', and the hit goes on with no dodge roll. Any other evades it as its counter begins
        /// (Mesmerize): the attack misses ("countered") and TriggerType.Countered fires; returns true.
        /// </summary>
        private bool MeetsWithCounter(HitContext hit, out bool takesIt)
        {
            takesIt = false;
            var target = hit.Target; var src = hit.Source;
            var stance = target.Statuses.Find(s => s.Has(StatusFlags.Counters));
            if (stance == null || src == null || src == target || src.Team == target.Team) return false;
            if (stance.Has(StatusFlags.NegatesDamage)) { hit.Dodge = 0f; takesIt = true; return false; }
            Emit(EventType.Miss, src.Id, target.Id, new MissInfo { Reason = "countered", ActionId = hit.Definition.Id });
            Triggers.Fire(new TriggerContext { Type = TriggerType.Countered, Sim = this, Subject = target, Other = src, Action = hit.Definition });
            return true;
        }

        /// <summary>
        /// The Transcend an Etching gave an ability (Brute Force, Unwind Their Self, Critical...) goes with every hit of a
        /// Transcended use of it: those it lands as it resolves, and the later ones too (a channel's, a projectile's, a
        /// redirect's, a delayed strike's), and those of what it brings with it (its LinkedAction). Its numbers go on top of
        /// what the hit already carries.
        /// </summary>
        private void ApplyGrantedTranscend(AttackEffect atk)
        {
            var src = atk.Source;
            if (src == null || atk.Definition == null || atk.GrantApplied) return;
            var root = GrantRoot(src, atk.Definition);
            if (root == null || !src.TranscendedUses.Contains(root.Id)) return;
            atk.GrantApplied = true;
            switch (src.GrantOf(root))
            {
                case TranscendGrant.BreakWeakpoints:
                    atk.BreakWeakpoints = Mathf.Max(atk.BreakWeakpoints, Mathf.RoundToInt(src.GrantParam(root, "breaks", 2f)));
                    break;
                case TranscendGrant.ExposeWeakpoints:
                    atk.ExtraWeakpoints = Mathf.Max(atk.ExtraWeakpoints, Mathf.RoundToInt(src.GrantParam(root, "count", 4f)));
                    atk.ExtraWeakpointSeconds = Mathf.Max(atk.ExtraWeakpointSeconds, src.GrantParam(root, "seconds", 3f));
                    break;
                case TranscendGrant.CritChance:
                    atk.CritChance = Mathf.Max(atk.CritChance, CritChanceFor(src, root, true));
                    break;
            }
        }

        /// <summary>The ability of 'u' whose granted Transcend a hit made with 'def' carries: 'def' itself if it has one, else the
        /// ability that brings 'def' with it (its LinkedAction: a bullet, a follow-up strike). Null: none.</summary>
        private static ActionDefinition GrantRoot(Unit u, ActionDefinition def)
        {
            if (u.GrantOf(def) != TranscendGrant.None) return def;
            foreach (var a in u.Actions)
                if (a != null && a != def && a.LinkedAction == def && u.GrantOf(a) != TranscendGrant.None) return a;
            return null;
        }

        /// <summary>Damage through block (hits don't wear it down), shields, strain and Unravel, the Damage event, and fragile statuses breaking.</summary>
        private void DealDamage(HitContext hit)
        {
            var src = hit.Source; var target = hit.Target; var def = hit.Definition; var atk = hit.Effect;
            // A Transcended Block (NegatesDamage) stops all of it, pierce or not: no damage, no strain, no wear on block.
            hit.Negated = target.HasFlag(StatusFlags.NegatesDamage);
            hit.Connected = true;
            RunHitRules(HitStage.Damage, hit);
            Weakpoints.BreakOnHit(hit);
            Guards.Meet(hit);
            // A critical strike: CritDamage more. No roll at all for an ability that can't crit, so other battles' draws don't move.
            float crit = atk.CritChance >= 0f ? atk.CritChance : CritChanceFor(src, def, false);
            if (crit > 0f && !hit.Negated && (HitsLand ? crit >= 1f : rng.NextDouble() < crit))
            {
                hit.Critical = true;
                hit.DamageMultiplier *= 1f + Mathf.Max(atk.MinCritDamage, src.ActionStat(def, ActionStat.CritDamage));
            }
            float missing = def.MissingHealthDamage > 0f ? def.MissingHealthDamage * Mathf.Max(0f, target.MaxHealth - target.Health) : 0f;   // Witness To The End
            float baseDamage = atk.FlatDamage >= 0f ? atk.FlatDamage : src.ActionStat(def, ActionStat.Damage);   // a reflected share: its own number
            hit.Raw = (baseDamage + missing) * atk.DamageMultiplier * atk.Effectiveness * hit.DamageMultiplier * target.DamageTakenMult();
            float effectiveBlock = hit.Negated ? 1f : Mathf.Clamp01(hit.Block * (1f - Mathf.Clamp01(src.ActionStat(def, ActionStat.BlockPierce) + atk.BlockPierceBonus)));
            hit.Dealt = hit.Raw * (1f - effectiveBlock);
            float dealt = hit.Dealt; DevAdjustDamage(src, target, ref dealt); hit.Dealt = dealt;
            Hooks.Blocked.Run(this, new BlockedDamage { Target = target, Amount = hit.Raw - hit.Dealt });   // what Block stopped (Dissipation)
            hit.Reflector = target.Statuses.Find(s => s.ReflectShare > 0f);   // as the hit came in: a shield it breaks still reflects it
            hit.Shielded = AbsorbWithShields(target, hit.Dealt);
            hit.Dealt -= hit.Shielded;
            float asStrain;
            float lost = TakeAsStrain(target, hit.Dealt, out asStrain);   // Strange Axis: it still counts as dealt (triggers, reflects), as strain
            lost = Executions.Struck(target, src, lost);   // a blow that sets off its execution leaves it standing
            target.Health -= lost;
            target.LastAttackerId = src.Id;
            target.LastHitAction = def;
            target.LastHitTag = atk.Tag;

            // Strain and Unravel (checked against strain BEFORE this hit adds to it). Nothing is immune to Unravel: not Block,
            // not a Transcended Block that stops the damage, not Unstoppable.
            bool atMaxStrain = target.Strain >= target.MaxStrain - 0.001f;
            hit.Unravel = atMaxStrain && !atk.CannotUnravel && hit.Impact == ImpactType.Heavy && Hooks.CanUnravel.Run(this, new UnravelCheck { Target = target, Source = src }).Unravels;   // rules may say no (the Forsaken turns Diverged instead)
            float strain = src.ActionStat(def, ActionStat.StrainOnTarget) * atk.StrainMultiplier;
            if (!hit.Negated) AddStrain(target, strain > 0f ? strain * src.StrainDealtMult() * Weakpoints.BonusOf(hit) : strain);   // relief isn't scaled

            Emit(EventType.Damage, src.Id, target.Id, new DamageInfo
            {
                ActionId = def.Id, Amount = lost, BlockedAmount = hit.Raw - hit.Dealt - hit.Shielded, ShieldedAmount = hit.Shielded, Impact = hit.Impact,
                RemainingHealth = target.Health, CausedUnravel = hit.Unravel, Critical = hit.Critical, WeakpointsBroken = hit.WeakpointsBroken, AsStrain = asStrain,
            });
            Guards.Met(hit);
            Triggers.Fire(new TriggerContext { Type = TriggerType.DamageTaken, Sim = this, Subject = target, Other = src, Amount = hit.Dealt, Impact = hit.Impact, Action = def });

            // Taking damage breaks fragile statuses (Marking Shot's stealth); a seal that breaks (BreakStun) stuns the enemy who broke it.
            for (int i = target.Statuses.Count - 1; i >= 0; i--)
            {
                if (i >= target.Statuses.Count || !target.Statuses[i].Has(StatusFlags.BreaksOnDamage)) continue;
                var broken = target.Statuses[i];
                RemoveStatus(target, broken);
                if (broken.BreakStun > 0f && src.IsAlive && src.Team != target.Team) ApplyStun(src, broken.BreakStun, target);
            }
        }

        /// <summary>
        /// What the hit does to a living target besides damage: out of a jump or hover, its on-hit statuses, pulls and pushes,
        /// and breaking what it was doing (a charge or channel on any damage, a windup on a Heavy one) unless it is Unstoppable.
        /// </summary>
        private void ReactToHit(HitContext hit)
        {
            var src = hit.Source; var target = hit.Target; var def = hit.Definition; var atk = hit.Effect;
            // A hit its shields soaked whole leaves an airborne unit up there: no knocking it down, no stun, no shove.
            bool steady = hit.Soaked && target.WillComeDown;
            if (!steady) BreakJump(target, src);   // any other hit that lands knocks a jumping unit out of the air
            foreach (var s in target.States.ToArray()) s.OnStruck(this, hit);   // damage knocks a hovering unit down (ControlState.OnStruck)
            // A status that strikes when it runs out (RUPTURED) carries the ability's LinkedAction: the blow it lands then.
            if (!atk.NoStatuses) foreach (var spec in def.TargetStatusesOnHit) if (spec.AppliesToUnit(src, target)) ApplyStatus(target, spec.Create(Now, src.Id, spec.Has(StatusFlags.StrikesOnExpire) ? def.LinkedAction : null, src.DurationScale(def) * atk.Effectiveness), src);
            if (def.RandomStatusesOnHit != null && def.RandomStatusesOnHit.Count > 0)   // one of these, at random (Joyous Dance)
            {
                var pick = def.RandomStatusesOnHit[Mathf.Min(def.RandomStatusesOnHit.Count - 1, (int)(rng.NextDouble() * def.RandomStatusesOnHit.Count))];
                if (pick != null && pick.AppliesToUnit(src, target)) ApplyStatus(target, pick.Create(Now, src.Id, null, src.DurationScale(def) * atk.Effectiveness), src);
            }
            if (!steady && (def.Displace == DisplaceMode.TowardSource || def.Displace == DisplaceMode.AwayFromSource)) DisplaceUnit(target, src, def);
            hit.StunFor = (atk.FlatStun >= 0f ? atk.FlatStun : src.ActionStat(def, ActionStat.StunDuration)) * atk.StunMultiplier * atk.Effectiveness * Weakpoints.BonusOf(hit) * hit.StunScale;
            // A unit winding up, charging or channeling whose shields soaked the hit whole carries on: the shield takes its stun too.
            bool guarded = hit.Soaked && (target.Phase == UnitPhase.Windup || target.Phase == UnitPhase.Charging || target.Phase == UnitPhase.Channeling);
            if (steady || guarded) hit.StunFor = 0f;
            // Weakpoints the hit opens: the ability's own (when its hits carry them), what its user's Etchings add (on enemies:
            // Gaps In Their Mind), and a granted Transcend's (Unwind Their Self).
            int own = ActionBehaviors.Get(def.BehaviorId).WeakpointsOnHit(def) ? def.WeakpointsOnTarget : 0;
            int etched = target.Team != src.Team ? Mathf.Max(0, Mathf.RoundToInt(src.ActionStat(def, ActionStat.Weakpoints)) - def.WeakpointsOnTarget) : 0;
            if (own + etched > 0) Weakpoints.AddOnTarget(src, target, def, own + etched);
            if (atk.ExtraWeakpoints > 0 && target.Team != src.Team && target != src) Weakpoints.Add(target, atk.ExtraWeakpoints, target.Position - src.Position, atk.ExtraWeakpointSeconds, src);
            bool willStun = hit.WillStun;
            if (atk.HasPush) { if (!steady) Relocate(target, atk.PushTo, DisplaceDuration, true, src, null, false, 0f, atk.PushHeight); }
            else if (!steady && !MovesWhatItHits(def)) GuardKnockback(hit);
            // Any damage breaks a charge or a channel, and a Heavy one a windup, unless the unit is Unstoppable (Unravel, below,
            // still does) or its shields soaked the hit whole. A Heavy one a Block's shield met breaks
            // the shield, not the windup.
            bool unstoppable = target.IsUnstoppable, heavy = hit.Impact == ImpactType.Heavy && !hit.Guarded;
            if (target.Phase == UnitPhase.Charging && !unstoppable && !hit.Soaked) Interrupt(target, "charge broken", !willStun);
            foreach (var s in target.States.ToArray()) s.OnDamaged(this, hit);   // breaks a channel, knocks a slam out of the air (ControlState.OnDamaged)
            if (target.Phase == UnitPhase.Windup && target.ActiveAction != null && !unstoppable && !hit.Soaked &&
                (heavy || target.ActiveAction.Definition.InterruptedByDamage))
                Interrupt(target, heavy ? "heavy impact" : "damage", !willStun);
            if (heavy && !unstoppable && !hit.Soaked) TranscendedMoves.BreakWindup(target);
        }

        /// <summary>Does 'def' move what it hits by itself (a pull, a knockback, a line push)? Its own move is all a Block gets.</summary>
        private static bool MovesWhatItHits(ActionDefinition def)
        {
            if ((def.Displace == DisplaceMode.TowardSource || def.Displace == DisplaceMode.AwayFromSource) && def.DisplaceDistance > 0f) return true;
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            return behavior != null && behavior.MovesTargets(def);
        }

        /// <summary>
        /// A hit a shield met (HitContext.Guarded) shoves its holder straight away from the attacker, BlockKnockbackPerDamage
        /// metres per point of the hit's damage before block (not an Unstoppable unit, nor one behind a Transcended Block).
        /// </summary>
        private void GuardKnockback(HitContext hit)
        {
            var target = hit.Target; var src = hit.Source;
            if (src == null || src == target || hit.Raw <= 0f || !hit.Guarded) return;
            Vector3 away = target.Position - hit.Origin; away.y = 0f;
            if (away.sqrMagnitude < 1e-6f) return;
            float distance = hit.Raw * Rules.BlockKnockbackPerDamage;
            if (distance < 0.05f) return;
            Relocate(target, target.Position + away.normalized * distance, DisplaceDuration, true, src);
        }

        /// <summary>'u''s chance to strike critically with 'def': the ability's CritChance (Eye For Weakness), and when it was
        /// Transcended through a granted CritChance Transcend, at least that grant's crit_chance.</summary>
        public float CritChanceFor(Unit u, ActionDefinition def, bool transcended)
        {
            if (u == null || def == null) return 0f;
            float chance = u.ActionStat(def, ActionStat.CritChance);
            if (transcended && u.GrantOf(def) == TranscendGrant.CritChance) chance = Mathf.Max(chance, u.GrantParam(def, "crit_chance", 0.5f));
            return Mathf.Clamp01(chance);
        }

        /// <summary>The hit's stun, or an Unravel in its place.</summary>
        private void StunFromHit(HitContext hit)
        {
            if (hit.Unravel) UnravelUnit(hit.Target, hit.Source);
            else if (hit.StunFor > 0f) ApplyStun(hit.Target, hit.StunFor, hit.Source);
        }

        private void OnDodged(Unit attacker, Unit target, ActionDefinition def, Vector3? from = null)
        {
            Emit(EventType.Dodge, attacker != null ? attacker.Id : null, target.Id, new MissInfo { Reason = "dodge" });
            Triggers.Fire(new TriggerContext { Type = TriggerType.Dodged, Sim = this, Subject = target, Other = attacker, Action = def });
            if (!target.IsAlive || target.IsRooted) return;   // (RollDodgeAgainst rolls none for a unit that can't dash)
            if (target.AnyState(s => s.BlocksDodgeDash)) return;

            if (Hooks.Dodging.Run(this, new Dodging { Unit = target, Attacker = attacker }).Handled) return;   // a rule dashed it itself (Instinct Overtakes Methods)
            var request = new DecisionRequest { Kind = DecisionKind.DodgeDash, UnitId = target.Id, AttackerId = attacker != null ? attacker.Id : null, ThreatPoint = attacker == null ? from : null,
                                                Sidestep = attacker != null && def != null && ActionBehaviors.Get(def.BehaviorId).IsHitscan(def) };
            if (target.PlayerOrdered) pendingDashes.Add(request);
            else ExecuteDash(target, DodgeDirection(target, request));
        }

        /// <summary>The 8-way direction most nearly across the line from 'attacker' (to whichever side a dash gets further).</summary>
        public int SidestepDirection(Unit unit, Unit attacker)
        {
            Vector3 away = unit.Position - attacker.Position; away.y = 0f;
            away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.forward;
            Vector3 side = Vector3.Cross(Vector3.up, away);
            int best = 0; float bestScore = float.MinValue;
            for (int i = 0; i < Directions8.Length; i++)
            {
                float across = Mathf.Abs(Vector3.Dot(side, Directions8[i]));
                if (across < 0.6f) continue;   // across the line, give or take 45 degrees
                Vector3 to = Paths.ClampDash(unit.Position, unit.Position + Directions8[i] * unit.DashDistanceNow());
                float s = across + 0.5f * Flat(unit.Position, to) + 0.2f * Vector3.Dot(away, Directions8[i]);   // a little away rather than toward, all else equal
                if (s > bestScore) { bestScore = s; best = i; }
            }
            return best;
        }

        /// <summary>Where a dodge dashes by default: away from its attacker, or from the point a blast of the world's came from.</summary>
        public int DodgeDirection(Unit unit, DecisionRequest dodge)
        {
            var attacker = GetUnit(dodge.AttackerId);
            if (attacker != null && dodge.Sidestep) return SidestepDirection(unit, attacker);
            if (attacker != null) return BestDashDirection(unit, attacker);
            return dodge.ThreatPoint.HasValue ? BestDashDirection(unit, dodge.ThreatPoint.Value) : 0;
        }

        /// <summary>
        /// Instinct Overtakes Methods: where a dodge dashes, straight at the unit's own target: what its windup is aimed at
        /// (a unit, else the point), else what it chases or has queued, else the attacker it dodged. It stops at arm's length
        /// from a unit (no dash if already there), and goes no further than a dash reaches.
        /// </summary>
        internal Vector3 InstinctDodgeSpot(Unit unit, Unit attacker)
        {
            var a = unit.ActiveAction;
            string id = a != null ? a.TargetUnitId : unit.Chase != null ? unit.Chase.TargetUnitId : null;
            var aim = GetUnit(id);
            if (aim == unit || (aim != null && !aim.IsAlive)) aim = null;
            if (aim == null && a != null && a.Definition.Targeting == TargetType.Position) return DashDestination(unit, a.TargetPos);
            if (aim == null) aim = attacker;
            if (aim == null) return unit.Position;
            Vector3 d = aim.Position - unit.Position; d.y = 0f;
            float stop = unit.BodyRadius + aim.BodyRadius + StandingGap;
            if (d.magnitude <= stop + 0.05f) return unit.Position;
            return DashDestination(unit, unit.Position + d.normalized * (d.magnitude - stop));
        }

        private void ExecuteDash(Unit unit, int direction8)
        {
            int idx = ((direction8 % 8) + 8) % 8;
            Vector3 from = unit.Position;
            DodgeTo(unit, Paths.ClampDash(from, from + Directions8[idx] * unit.DashDistanceNow()));
        }

        /// <summary>
        /// Dodge dash. A windup goes on through it, on its own clock: the ability lands when it would have, from wherever the
        /// dash has taken the unit by then.
        /// </summary>
        internal void DodgeTo(Unit unit, Vector3 to, Vector3? lane = null)
        {
            if ((to - unit.Position).sqrMagnitude <= 1e-4f) return;
            Relocate(unit, to, DodgeDuration, false, null, lane);
        }
    }
}
