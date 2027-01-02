using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Enemy AI with a few general tactical rules, decided each time a unit is ready: React first (a hard reflex), then the
    /// best of its options (BasicEnemyAI.Options.cs: scored by its style's weights and its AI Tactics tier), what its role
    /// switches turn on included (BasicEnemyAI.Roles.cs). What it remembers is the battle's (TacticalMap, SquadBook):
    ///   Everyone:  an attack winding up on the unit is met with Block (timed so the guard covers the hit; Transcended
    ///              against a heavy blow when strain allows), or, for a ranged unit facing a melee swing, a Dash out of
    ///              its reach (Transcended if a plain dash wouldn't make it).
    ///              Strain at HighStrain or more: get somewhere safe (out of shooters' sight, away from brawlers) and
    ///              Focus until strain is back under RestedStrain. Focus happens only there: every other pause is an Idle. Whenever it would run, it may make a last stand
    ///              instead (StandsGround): likelier the weaker the enemies around it, and for good.
    ///   Ranged:    keeps KeepDistance from melee enemies (backs off to a spot that still has a shot), otherwise takes
    ///              the shot with the best expected damage, or moves to where it can see someone.
    ///   Melee:     prefers targets it can combo (still stunned when the hit lands), then near and hurt ones; closes in
    ///              through spots out of sight of enemy shooters, short hops at a time, unless the target is close or a
    ///              combo is on (then it chases straight in).
    /// The sim wakes waiting enemies when something starts winding up on them (BattleSimulation.AlertTarget), so the
    /// reactions get their chance.
    /// </summary>
    public partial class BasicEnemyAI : IUnitAI, IDropPreference, IHazardEvader
    {
        /// <summary>Where it wants to land as a reinforcement (IDropPreference): by default the most hurt enemy if it fights up
        /// close, else nowhere in particular (a clear spot). Styles override it to pick their kind of target.</summary>
        public virtual Unit DropNear(BattleSimulation sim, Unit unit) { return sim.Reinforcements.DefaultDropTarget(unit); }

        public const float ReleaseAtCharge = 0.6f;

        /// <summary>This style's numbers (AIWeights), set by its constructor. A unit's AI Style asset replaces them for it (W).</summary>
        public AIWeights Defaults = new AIWeights();
        /// <summary>The style id this instance plays (AIRouter sets it); "" for the basic AI.</summary>
        public string StyleId = "";

        /// <summary>The numbers 'unit' is played by: its AI Style asset, when that is for this style, else this style's defaults.</summary>
        protected AIWeights W(Unit unit)
        {
            var def = unit != null ? unit.Definition : null;
            var asset = def != null ? def.StyleWeights : null;
            return asset != null && asset.Weights != null && (asset.Style ?? "") == StyleId ? asset.Weights : Defaults;
        }


        private static readonly List<Vector3> scratch = new List<Vector3>();

        public virtual UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (unit.Phase == UnitPhase.Charging) return DecideCharge(sim, unit, sim.NearestEnemy(unit));
            if (unit.Grapple != null) return UnitCommand.HoldGrapple(unit.Id);   // headbutt until the stun runs out, then throw
            if (sim.NearestEnemy(unit) == null) return UnitCommand.Idle(unit.Id, 1f);
            if (unit.IsHeldAloft) return FromTheAir(sim, unit);
            return React(sim, unit) ?? Choose(sim, unit, Options(sim, unit));
        }

        /// <summary>Up in the air (hovering) it can't move: the best shot it has from there, or hold.</summary>
        protected UnitCommand FromTheAir(BattleSimulation sim, Unit unit)
        {
            ActionDefinition shot; Unit target;
            BestShot(sim, unit, unit.Position, out shot, out target, d => !ActionBehaviors.Get(d.BehaviorId).MovesUser);
            return shot != null ? UnitCommand.UseAction(unit.Id, shot, target.Id) : UnitCommand.Idle(unit.Id, 0.3f);
        }

        // ------------------------------------------------------------------ focus (resting off strain)

        /// <summary>
        /// High strain: Focus (Wait) where it is if that is safe, else move somewhere safer first. A unit already focusing
        /// keeps at it until strain is down to RestedStrain (its run of focus is the only memory it needs). Null = fight on.
        /// </summary>
        protected UnitCommand Rest(BattleSimulation sim, Unit unit)
        {
            if (unit.HasStatus(StatusIds.LastStand)) return null;   // fights to the death: never breaks off
            float strain = unit.Strain / Mathf.Max(1f, unit.MaxStrain);
            bool focusing = unit.FocusSince >= 0f;
            if (strain < W(unit).HighStrain && !(focusing && strain > W(unit).RestedStrain)) return null;
            // Focus only where it is safe (no enemy can shoot it or is close enough to strike); otherwise retreat toward safety
            // first, or, with nowhere safer in reach, fight on. Focusing in the open just hands the enemy free hits.
            // Caution: a ready enemy area attack that could reach it counts as danger too (Focus is a long time to stand still).
            System.Func<Vector3, int> danger = p => Danger(sim, unit, p) + AreaDanger(sim, unit, p);
            int here = danger(unit.Position);
            if (here == 0 && TacticalCost(sim, unit, unit.Position, 0f) <= 0f) return UnitCommand.Wait(unit.Id, 0.5f);   // not in a hazard it sees, nor bunched up for an area attack
            Vector3 spot;
            if (!unit.IsRooted && BestSpot(sim, unit, p => -3f * danger(p) + 0.25f * Mathf.Min(12f, NearestEnemyDistance(sim, unit, p)), out spot) &&
                (danger(spot) < here || (here == 0 && danger(spot) == 0)) && !BrawlerFollows(sim, unit, spot))   // safe already, but in a hazard: a safe spot out of it
                return StandsGround(sim, unit) ? null : UnitCommand.MoveTo(unit.Id, spot);
            return null;
        }

        /// <summary>
        /// Would a brawler simply follow it to 'spot'? It could strike there within 2s of the unit arriving, and the move wins
        /// less than EscapeGain seconds over standing here: a faster melee enemy close behind. Retreating from that only gives
        /// up time it could spend fighting (Rest then fights on).
        /// </summary>
        protected bool BrawlerFollows(BattleSimulation sim, Unit unit, Vector3 spot)
        {
            if (!Pursued(sim, unit)) return false;   // no brawler coming after it: stepping away to rest gains real ground
            float there = SecondsUntilStruck(sim, unit, spot) - WalkCost(sim, unit, spot, true);
            return there < 2f && there - SecondsUntilStruck(sim, unit, unit.Position) < W(unit).EscapeGain;
        }

        // ------------------------------------------------------------------ last stand


        /// <summary>
        /// Called where the unit would run away. True if it stands its ground: it then has the "last_stand" status for the
        /// rest of the battle (it never runs or rests again, see Rest). The roll is a hash of the unit and the time window,
        /// so it is deterministic and leaves the simulation's random numbers alone.
        /// </summary>
        protected bool StandsGround(BattleSimulation sim, Unit unit)
        {
            if (unit.HasStatus(StatusIds.LastStand)) return true;
            int window = Mathf.FloorToInt(sim.Now / Mathf.Max(0.1f, W(unit).LastStandRollSeconds));
            if (Roll01(unit.Id, window) >= ChanceToStand(sim, unit)) return false;
            sim.ApplyStatus(unit, new StatusEffect { Id = StatusIds.LastStand, SourceId = unit.Id, ExpiresAt = float.MaxValue }, unit);
            return true;
        }

        public float ChanceToStand(BattleSimulation sim, Unit unit)
        {
            float weakness = 0f;
            int n = 0;
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (Flat(unit.Position, e.Position) > W(unit).LastStandSenseRange) continue;
                weakness += 0.6f * (1f - Mathf.Clamp01(e.Health / Mathf.Max(1f, e.MaxHealth))) + 0.4f * Mathf.Clamp01(e.Strain / Mathf.Max(1f, e.MaxStrain));
                n++;
            }
            return Mathf.Clamp01(W(unit).LastStandChance + W(unit).LastStandWeaknessBonus * (n > 0 ? weakness / n : 0f));
        }

        /// <summary>A stable number in [0, 1) for this unit and window (FNV-1a, then a final mix).</summary>
        protected static float Roll01(string id, int window)
        {
            uint h = 2166136261u;
            foreach (char c in id) { h ^= c; h *= 16777619u; }
            h ^= (uint)window * 2654435761u;
            h ^= h >> 15; h *= 0x2c1b3c6du; h ^= h >> 12; h *= 0x297a2d39u; h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216f;
        }

        /// <summary>How many enemies threaten 'p': shooters that could see and reach it, brawlers close by.</summary>
        protected int Danger(BattleSimulation sim, Unit unit, Vector3 p)
        {
            var map = TacticalMap.Of(sim);
            int n = 0;
            foreach (var e in sim.EnemiesOf(unit))
            {
                float d = Flat(p, e.Position);
                if (IsRangedUnit(e)) { if (d <= MaxRange(e) * 1.1f && map.SeenBy(unit, p, e)) n++; }
                else if (d < W(unit).BrawlerDangerDistance) n++;
            }
            return n;
        }

        protected static float NearestEnemyDistance(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float d = float.MaxValue;
            foreach (var e in sim.EnemiesOf(unit)) d = Mathf.Min(d, Flat(p, e.Position));
            return d;
        }

        /// <summary>Charging: build up to ReleaseAtCharge (or the charge's max), then let fly at the nearest enemy.</summary>
        protected virtual UnitCommand DecideCharge(BattleSimulation sim, Unit unit, Unit target)
        {
            if (W(unit).Supports) { var heal = SupportCharge(sim, unit); if (heal != null) return heal; }
            var def = unit.ActiveAction != null ? unit.ActiveAction.Definition : null;
            // A charged heal goes to a hurt friend; one that doesn't heal (Luminous Masses' sparks) to whoever is hurt, else the unit itself.
            if (def != null && def.Targeting == TargetType.Ally) target = MostHurtAlly(sim, unit, def) ?? (def.Heal <= 0f ? unit : null);
            if (target == null || sim.ChargeLevel(unit) < ReleaseAtCharge) return UnitCommand.ContinueCharge(unit.Id, 0.25f);
            return UnitCommand.ReleaseCharge(unit.Id, target.Id, target.Position);
        }

        /// <summary>The ally (or the unit itself) missing the largest share of its health that 'def' can reach now; null if none is hurt.</summary>
        public static Unit MostHurtAlly(BattleSimulation sim, Unit unit, ActionDefinition def, float below = 0.999f)
        {
            Unit best = null;
            float worst = below;
            foreach (var u in sim.State.Units)
            {
                string why;
                if (!u.IsAlive || u.Team != unit.Team || !sim.CanUse(unit, def, u, out why, false)) continue;
                float frac = u.Health / Mathf.Max(1f, u.MaxHealth);
                if (frac < worst) { worst = frac; best = u; }
            }
            return best;
        }

        // ------------------------------------------------------------------ reactions

        /// <summary>The attack winding up on this unit that lands first, or null.</summary>
        public static ActionInstance IncomingAttack(BattleSimulation sim, Unit unit)
        {
            ActionInstance first = null;
            foreach (var u in sim.State.Units)
            {
                if (!u.IsAlive || u.Team == unit.Team || u.LandingAction == null) continue;
                var a = u.LandingAction;
                if (a.TargetUnitId != unit.Id || a.Definition.Targeting != TargetType.Enemy || a.Definition.Damage <= 0f) continue;
                if (first == null || a.ResolveAt < first.ResolveAt) first = a;
            }
            return first;
        }

        protected UnitCommand React(BattleSimulation sim, Unit unit)
        {
            var buff = DodgeBuffReaction(sim, unit);
            if (buff != null) return buff;
            var incoming = IncomingAttack(sim, unit);
            if (incoming == null) return null;
            string why;

            // A shooter facing a melee swing: dash out of its reach, Transcended if a plain dash falls short. Only while
            // the dash leaves its strain under HighStrain: dashing again and again from a brawler that keeps coming would
            // spend it all and leave it nothing but resting, so past that it guards instead.
            var dash = AbilityRoles.Find(unit, AbilityRole.Dash);
            float reach = incoming.Stat(ActionStat.Range) * BattleSimulation.RangeTolerance;
            if (dash != null && IsRangedUnit(unit) && !incoming.Definition.IsRanged && !unit.IsRooted &&
                unit.Strain + sim.StrainCostOf(unit, dash, null) <= unit.MaxStrain * W(unit).HighStrain)
            {
                Vector3 to;
                if (sim.CanAfford(unit, dash, out why) && EscapeDash(sim, unit, incoming.Actor, reach, false, out to))
                    return UnitCommand.UseActionAt(unit.Id, dash, to);
                if (Affordable(sim, unit, dash, true) && EscapeDash(sim, unit, incoming.Actor, reach, true, out to))
                    return UnitCommand.UseActionAt(unit.Id, dash, to).Transcended();
            }

            // Otherwise guard. A heavy blow (which would break a plain Block, or unravel at max strain) gets a Transcended
            // guard when the strain allows.
            var block = AbilityRoles.Find(unit, AbilityRole.Guard);
            if (block == null || GuardedAgainst(sim, unit, incoming) || !Affordable(sim, unit, block, false)) return null;
            return GuardInTime(sim, unit, block, incoming, incoming.Definition.Impact == ImpactType.Heavy && Affordable(sim, unit, block, true));
        }

        /// <summary>
        /// Raise 'block' against 'incoming', once 'unit' has reacted to it (BattleSimulation.BlockReactionLeft) and late enough
        /// that it is still up when the hit lands: until then it waits. Null: the hit lands before it can react.
        /// </summary>
        protected static UnitCommand GuardInTime(BattleSimulation sim, Unit unit, ActionDefinition block, ActionInstance incoming, bool transcend)
        {
            float guard = GuardSeconds(block), until = incoming.ResolveAt - sim.Now, react = sim.BlockReactionLeft(unit, incoming);
            if (react >= until) return null;
            float wait = Mathf.Max(react, until > guard * 0.85f ? until - guard * 0.6f : 0f);
            if (wait > 1e-3f) return UnitCommand.Idle(unit.Id, Mathf.Max(BattleSimulation.TickLength, wait));
            return UnitCommand.Guard(unit, block, incoming.Actor).Transcended(transcend);
        }

        /// <summary>Has 'unit' a shield up already that will meet 'incoming' as it lands? (Nothing more to do about it: Block costs it no time.)</summary>
        protected static bool GuardedAgainst(BattleSimulation sim, Unit unit, ActionInstance incoming) { return ShieldedUntil(sim, unit, incoming.ResolveAt, incoming.Actor); }

        /// <summary>Has 'unit' a shield up toward 'source' that lasts past 'time'?</summary>
        private static bool ShieldedUntil(BattleSimulation sim, Unit unit, float time, Unit source)
        {
            var g = sim.Guards.Of(unit);
            var up = g != null ? unit.GetStatus(g.StatusId) : null;
            return up != null && source != null && up.ExpiresAt > time && sim.Guards.Covers(unit, source.Position);
        }

        // ------------------------------------------------------------------ getting out of the way (BattleSimulation.Evasion)


        /// <summary>
        /// Out of the area attacks and projectile paths it has reacted to (BattleSimulation.DueHazards), toward where it wants
        /// to be (EvadeGoal), by the first of these that works:
        ///   walking (flying, for a flyer) out, if it is out before the hit lands;
        ///   a ground-aimed blink or dash ability of its own whose windup is shorter than the time left;
        ///   Dashing, Transcended first: one dash that gets it out, else as many as the strain and time allow toward the
        ///   nearest way out (it is asked again as each dash lands);
        ///   else Block (Transcended against a heavy one, as React does).
        /// Its tactics temper this. EvasionJudgment: a minor hit (Harm) isn't worth strain, so it only walks out of one, else
        /// takes it; a plain Dash is tried before a Transcended one; and it won't dash itself
        /// past high strain over anything less than a major hit. Spacing: of the ways out, it leans to ones away from its
        /// allies. A lingering zone (HazardAwareness) has no moment it lands: it walks out, and no guard helps there.
        /// Null if it has nothing on it, or nothing it can do.
        /// </summary>
        public virtual UnitCommand Evade(BattleSimulation sim, Unit unit)
        {
            var due = sim.DueHazards(unit);
            if (due.Count == 0) return null;
            var tactics = AITactics.Of(unit);
            float landsAt = float.MaxValue;
            Hazard first = null;
            foreach (var h in due) if (!h.IsLingering && h.LandsAt < landsAt) { landsAt = h.LandsAt; first = h; }
            bool zonesOnly = first == null;   // only zones on it: no moment they land
            float time = zonesOnly ? W(unit).ZoneWalkSeconds : landsAt - sim.Now - W(unit).EvadeMargin;
            System.Func<Vector3, bool> clear = p => { foreach (var h in due) if (h.Catches(p, unit)) return false; return true; };
            Vector3 goal = EvadeGoal(sim, unit);
            System.Func<Vector3, float> score = p => -Flat(p, goal) - W(unit).EvadeDetour * Flat(p, unit.Position);
            if (tactics.Spacing > 0f)
            {
                var plain = score;
                score = p => plain(p) - tactics.Spacing * W(unit).SpacingPenalty * CrowdCost(sim, unit, p);
            }

            // Is it worth strain? (EvasionJudgment; at 0 everything is.)
            bool minor = false, major = true;
            if (tactics.EvasionJudgment > 0f)
            {
                float harm;
                Harm(unit, due, out harm, out major);
                minor = !major && harm < tactics.EvasionJudgment * W(unit).MinorHarmShare * unit.MaxHealth;
            }
            float strainCap = tactics.EvasionJudgment > 0f && !major ? unit.MaxStrain * Mathf.Lerp(1f, W(unit).HighStrain, tactics.EvasionJudgment) : unit.MaxStrain;

            bool canMove = !unit.IsRooted && !unit.CannotMove && !unit.IsHeldAloft;
            var exits = canMove ? Exits(sim, unit, clear) : new List<Vector3>();

            // Walk (or fly) out in time.
            Vector3 best = unit.Position;
            float bestScore = float.MinValue;
            float speed = Mathf.Max(0.01f, sim.WalkSpeedOf(unit));
            foreach (var p in exits)
            {
                float walk = PathLength(sim, unit, p);
                if (walk < 0f || walk / speed > time) continue;
                float s = score(p);
                if (s > bestScore) { bestScore = s; best = p; }
            }
            if (bestScore > float.MinValue) return UnitCommand.MoveTo(unit.Id, best);

            if (minor) return null;   // not worth strain (a blink, a dash or a guard): it takes the hit and gets on with it

            if (canMove)
            {
                // A blink or dash of its own aimed at the ground, quick enough.
                var dashRole = AbilityRoles.Find(unit, AbilityRole.Dash);
                string why;
                foreach (var def in unit.Actions)
                {
                    if (def == dashRole || def.Targeting != TargetType.Position || !ActionBehaviors.Get(def.BehaviorId).MovesUser) continue;
                    if (!sim.CanAfford(unit, def, out why) || sim.WindupOf(unit, def) >= time) continue;
                    float range = unit.ActionStat(def, ActionStat.Range) * 0.95f;
                    best = unit.Position; bestScore = float.MinValue;
                    foreach (var p in exits)
                    {
                        if (Flat(unit.Position, p) > range) continue;
                        float s = score(p);
                        if (s > bestScore) { bestScore = s; best = p; }
                    }
                    if (bestScore > float.MinValue) return UnitCommand.UseActionAt(unit.Id, def, best);
                }

                // Dash: Transcended first. With EvasionJudgment, the cheapest that does it: one plain dash, one Transcended,
                // then a string of plain ones, then of Transcended ones; all keeping under strainCap.
                if (dashRole != null && !unit.HasFlag(StatusFlags.NoDash) && sim.WindupOf(unit, dashRole) < time)
                {
                    var cmd = tactics.EvasionJudgment > 0f
                        ? DashOut(sim, unit, dashRole, false, clear, score, exits, time, strainCap, false) ?? DashOut(sim, unit, dashRole, true, clear, score, exits, time, strainCap, false)
                          ?? DashOut(sim, unit, dashRole, false, clear, score, exits, time, strainCap) ?? DashOut(sim, unit, dashRole, true, clear, score, exits, time, strainCap)
                        : DashOut(sim, unit, dashRole, true, clear, score, exits, time, strainCap) ?? DashOut(sim, unit, dashRole, false, clear, score, exits, time, strainCap);
                    if (cmd != null) return cmd;
                }
            }

            // Can't get out: guard, timed so the block is still up when it lands (Transcended against one that goes round a shield:
            // GuardSystem.GoesRound). Nothing to guard against in a zone.
            if (zonesOnly) return null;
            var block = AbilityRoles.Find(unit, AbilityRole.Guard);
            bool allRound = block != null && ActionBehaviors.Get(block.BehaviorId).AimsDirection && (first.Source == null || first.Definition == null || GuardSystem.GoesRound(first.Definition));
            if (!allRound && ShieldedUntil(sim, unit, first.LandsAt, first.Source)) return null;   // it has one up toward it: on with what it was doing
            if (block != null && Affordable(sim, unit, block, allRound))
            {
                float guard = GuardSeconds(block);
                float until = landsAt - sim.Now;
                if (until > guard * 0.85f) return UnitCommand.Idle(unit.Id, Mathf.Max(BattleSimulation.TickLength, until - guard * 0.6f));
                bool transcend = allRound || (first.Definition != null && first.Definition.Impact == ImpactType.Heavy && Affordable(sim, unit, block, true));
                return UnitCommand.Guard(unit, block, first.Source).Transcended(transcend);
            }
            return null;
        }

        /// <summary>
        /// Where it would rather be as it gets out of the way: away from its enemies when it is breaking off to rest, its
        /// shooting distance from the nearest one for a ranged unit, else right at it. Styles may say otherwise.
        /// </summary>
        protected virtual Vector3 EvadeGoal(BattleSimulation sim, Unit unit)
        {
            var target = sim.NearestEnemy(unit);
            if (target == null) return unit.Position;
            Vector3 away = unit.Position - target.Position; away.y = 0f;
            away = away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.back;
            float strain = unit.Strain / Mathf.Max(1f, unit.MaxStrain);
            bool resting = !unit.HasStatus(StatusIds.LastStand) && (strain >= W(unit).HighStrain || (unit.FocusSince >= 0f && strain > W(unit).RestedStrain));
            if (resting) return unit.Position + away * 12f;
            if (IsRangedUnit(unit)) return target.Position + away * Mathf.Max(W(unit).KeepDistance, MaxRange(unit) * 0.7f);
            return target.Position;
        }

        /// <summary>The nearest spot out of it in each of 16 directions (walkable, still out once put on the map, and not where
        /// an ally stands or is walking to: a crowd at one way out would shove some of them back in).</summary>
        protected List<Vector3> Exits(BattleSimulation sim, Unit unit, System.Func<Vector3, bool> clear)
        {
            var taken = new List<Vector3>();
            foreach (var o in sim.State.Units)
            {
                if (o == unit || !o.IsAlive || o.Team != unit.Team) continue;
                taken.Add(o.Position);
                if (o.Move != null && o.Move.Path.Count > 0) taken.Add(o.Move.Path[o.Move.Path.Count - 1]);
            }
            System.Func<Vector3, bool> free = p => { foreach (var t in taken) if (Flat(p, t) < unit.BodyRadius * 2f + 0.2f) return false; return true; };
            var exits = new List<Vector3>();
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI / 8f;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                for (float d = W(unit).EvadeStep; d <= W(unit).EvadeSearch + 1e-3f; d += W(unit).EvadeStep)
                {
                    Vector3 p = unit.Position + dir * d;
                    if (!clear(p)) continue;
                    Vector3 past = p + dir * W(unit).EvadeClearance;
                    if (clear(past)) p = past;
                    p = sim.WalkablePointNear(p, unit.Position);
                    if (!clear(p)) continue;
                    if (!free(p)) continue;
                    exits.Add(p);
                    break;
                }
            }
            return exits;
        }

        /// <summary>The walking distance to 'p' along its path, or -1 if there is no way there.</summary>
        protected static float PathLength(BattleSimulation sim, Unit unit, Vector3 p)
        {
            scratch.Clear();
            if (!sim.PlanPath(unit, unit.Position, p, scratch)) return -1f;
            return unit.IsFlyer ? FlightSystem.Length(scratch) : PathLength(scratch);
        }

        /// <summary>
        /// A Dash (Transcended or not) out of it: the best landing that is out, if one is; else, if the strain and the time
        /// allow enough dashes to reach the nearest way out, the first of them toward it ('chain' false: not that). Null if
        /// neither. Its strain stays at or under 'strainCap' (its max, unless its tactics keep it lower: Evade).
        /// </summary>
        private UnitCommand DashOut(BattleSimulation sim, Unit unit, ActionDefinition dash, bool transcended, System.Func<Vector3, bool> clear,
                                    System.Func<Vector3, float> score, List<Vector3> exits, float time, float strainCap, bool chain = true)
        {
            string why;
            if (transcended && !dash.CanTranscend) return null;
            if (!sim.CanAfford(unit, dash, out why, null, transcended)) return null;
            float cost = sim.StrainCostOf(unit, dash, null, transcended);
            if (unit.Strain + cost > strainCap) return null;
            Vector3 best = unit.Position;
            float bestScore = float.MinValue, longest = 0f;
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI / 8f;
                Vector3 p = sim.DashDestination(unit, unit.Position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 100f, transcended);
                longest = Mathf.Max(longest, Flat(unit.Position, p));
                if (!clear(p)) continue;
                float s = score(p);
                if (s > bestScore) { bestScore = s; best = p; }
            }
            var cmd = UnitCommand.UseActionAt(unit.Id, dash, best).Transcended(transcended);
            if (bestScore > float.MinValue) return cmd;

            // No one dash does it: a string of them toward the nearest way out, if there is time and strain for them all.
            if (!chain || exits.Count == 0 || longest < 0.5f) return null;
            Vector3 exit = exits[0];
            foreach (var p in exits) if (Flat(unit.Position, p) < Flat(unit.Position, exit)) exit = p;
            int needed = Mathf.CeilToInt(Flat(unit.Position, exit) / longest);
            float each = sim.WindupOf(unit, dash) + (transcended ? sim.Rules.TranscendDashSeconds : BattleSimulation.DashDuration);
            if (needed * each > time || unit.Strain + needed * cost > strainCap) return null;
            Vector3 d = exit - unit.Position; d.y = 0f;
            return UnitCommand.UseActionAt(unit.Id, dash, sim.DashDestination(unit, unit.Position + d.normalized * 100f, transcended)).Transcended(transcended);
        }

        /// <summary>Usable now, and leaves strain BlockStrainMargin under max (Block may overflow; the AI won't).</summary>
        protected bool Affordable(BattleSimulation sim, Unit unit, ActionDefinition def, bool transcend)
        {
            string why;
            if (transcend && !def.CanTranscend) return false;
            return sim.CanAfford(unit, def, out why, null, transcend) &&
                   unit.Strain + sim.StrainCostOf(unit, def, null, transcend) <= unit.MaxStrain - W(unit).BlockStrainMargin;
        }

        protected static float GuardSeconds(ActionDefinition block)
        {
            float d = 0f;
            foreach (var s in block.SelfStatuses) d = Mathf.Max(d, s.Duration);
            return d > 0f ? d : Mathf.Max(0.3f, block.Recovery);
        }

        /// <summary>The dash landing (of 16 directions) furthest from the attacker; true if it ends out of 'reach'.</summary>
        protected static bool EscapeDash(BattleSimulation sim, Unit unit, Unit attacker, float reach, bool transcended, out Vector3 to)
        {
            to = unit.Position;
            float best = Flat(unit.Position, attacker.Position);
            for (int i = 0; i < 16; i++)
            {
                float a = i * Mathf.PI / 8f;
                Vector3 p = sim.DashDestination(unit, unit.Position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * 100f, transcended);
                float d = Flat(p, attacker.Position) - 0.4f * MeleeThreats(sim, unit, p, attacker);   // not into another brawler
                if (d > best) { best = d; to = p; }
            }
            return Flat(to, attacker.Position) > reach + 0.2f;
        }

        // ------------------------------------------------------------------ ranged

        /// <summary>A shooter's best option (RangedOptions), resting aside: for styles that play a shooter as their fallback.</summary>
        protected UnitCommand DecideRanged(BattleSimulation sim, Unit unit)
        {
            var list = new List<Option>();
            RangedOptions(sim, unit, list);
            return Choose(sim, unit, list);
        }

        /// <summary>
        /// A ranged unit closing in on 'target' to stand 'standOff' from it, one step (ApproachStepLength) at a time: it is
        /// asked again after each, so it shoots the moment someone comes into reach rather than walking on into them (the
        /// enemy is closing too).
        /// </summary>
        protected UnitCommand ApproachStep(BattleSimulation sim, Unit unit, Unit target, float standOff)
        {
            Vector3 want = sim.ApproachSpot(unit, target, standOff);
            Vector3 step = sim.StepToward(unit, want, W(unit).ApproachStepLength);
            if (Flat(step, unit.Position) > 0.3f) return UnitCommand.MoveTo(unit.Id, step);
            return TranscendedMoveSystem.Has(unit) ? UnitCommand.MoveTo(unit.Id, want) : UnitCommand.Idle(unit.Id, 0.4f);   // no nearer on foot: up there, if it can Transcend its Move
        }

        /// <summary>
        /// A ranged unit keeping its distance, by time rather than metres: how many seconds until a melee enemy could strike
        /// it (SecondsUntilStruck) against what it needs: the windup of the shot it means to take plus ShotMargin, or
        /// SafeSeconds with no shot ready. Enough: null, it stays and shoots (or holds). Not enough: a move to the nearby spot
        /// that leaves the most time once its own walk there is paid for (preferring one with a shot from it), if that wins at
        /// least EscapeGain seconds; else null too: running from a faster brawler only loses shots, so it fights.
        /// </summary>
        protected UnitCommand Reposition(BattleSimulation sim, Unit unit, ActionDefinition shot)
        {
            if (unit.IsRooted) return null;
            float here = SecondsUntilStruck(sim, unit, unit.Position);
            float need = shot != null ? sim.LandsIn(unit, shot) + W(unit).ShotMargin : W(unit).SafeSeconds;
            if (here > need) return null;
            bool pursued = Pursued(sim, unit);
            Vector3 spot;
            if (BestSpot(sim, unit, p => EscapeScore(sim, unit, p, pursued), out spot) &&
                SecondsUntilStruck(sim, unit, spot) - WalkCost(sim, unit, spot, pursued) - here >= W(unit).EscapeGain) return UnitCommand.MoveTo(unit.Id, spot);
            return pursued ? TranscendAway(sim, unit, here) : null;
        }

        /// <summary>
        /// No getting away from a brawler on foot: a Transcended Move, if there is the strain for one and the time to set off
        /// ('here': seconds until it is struck), to wherever leaves the most time, up on a ledge best of all. Null: it isn't worth it.
        /// </summary>
        private UnitCommand TranscendAway(BattleSimulation sim, Unit unit, float here)
        {
            var moves = sim.TranscendedMoves;
            var rules = sim.Rules.TranscendedMoves;
            if (!moves.CanSpare(unit) || here < rules.WindupSeconds * 0.25f) return null;
            UnitCommand best = null;
            float most = here + TranscendGain, reach = rules.AiMaxDistance * 0.9f;
            string why;
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI / 6f;
                Vector3 p = unit.Position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * reach;
                var route = moves.Plan(unit, unit.Position, sim.Terrain.NearestFloor(p + Vector3.up * 2f), out why, null, false);
                if (route == null || Flat(route.End, unit.Position) < reach * 0.5f) continue;
                if (route.Air && here < moves.WindupFor(route)) continue;   // it stands until it takes off: struck before it is away
                float left = SecondsUntilStruck(sim, unit, route.End) - moves.SecondsFor(unit, route) * 0.5f;   // those after it are on their way meanwhile, but have to turn
                if (route.End.y > unit.Position.y + TerrainMap.StepHeight) left += LedgeSeconds;
                if (left <= most) continue;
                most = left; best = UnitCommand.MoveTo(unit.Id, route.End).Transcended();
            }
            return best;
        }
        private const float TranscendGain = 0.4f;   // seconds it has to win it
        private const float LedgeSeconds = 1f;      // ...and what being up on a ledge is worth: it has to be flown up to or walked around to

        /// <summary>A spot to step away to: the seconds it leaves before a brawler could strike once the walk there is paid for
        /// (WalkCost; capped: past 4s all are safe), and a little for still having someone in range and sight from it.</summary>
        private float EscapeScore(BattleSimulation sim, Unit unit, Vector3 p, bool pursued)
        {
            float t = Mathf.Min(4f, SecondsUntilStruck(sim, unit, p) - WalkCost(sim, unit, p, pursued));
            var map = TacticalMap.Of(sim);
            float range = MaxRange(unit);
            foreach (var e in sim.EnemiesOf(unit))
                if (Flat(p, e.Position) <= range && map.Sees(unit, p, e)) return 3f * t + 1.5f;
            return 3f * t;
        }

        /// <summary>
        /// What walking to 'spot' costs in safety: its walking time while a brawler is coming after it (Pursued: the brawler
        /// closes in all the while, so outrunning a faster one wins nothing), nothing while none is (stepping back from a
        /// brawler that isn't coming gains the whole distance).
        /// </summary>
        protected float WalkCost(BattleSimulation sim, Unit unit, Vector3 spot, bool? pursued = null)
        {
            if (!(pursued ?? Pursued(sim, unit))) return 0f;
            return Flat(unit.Position, spot) / Mathf.Max(0.5f, unit.EffectiveMoveSpeed());
        }

        /// <summary>Is a melee enemy coming after the unit: chasing it to strike, or walking to somewhere within a few metres of it?</summary>
        protected static bool Pursued(BattleSimulation sim, Unit unit)
        {
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (IsRangedUnit(e)) continue;
                if (e.Chase != null && e.Chase.TargetUnitId == unit.Id) return true;
                if (e.Phase == UnitPhase.Moving && e.Move != null && e.Move.Path != null && e.Move.Path.Count > 0 &&
                    Flat(e.Move.Path[e.Move.Path.Count - 1], unit.Position) < 4f) return true;
            }
            return false;
        }

        /// <summary>
        /// Seconds until a melee enemy could strike a unit standing at 'p', if it came straight at it: the gap past its reach
        /// over its walking speed, after whatever holds it (a stun; an action on someone else). One winding up on this unit
        /// counts from now. float.MaxValue with no melee enemy.
        /// </summary>
        protected static float SecondsUntilStruck(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float best = float.MaxValue;
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (IsRangedUnit(e)) continue;
                float reach = MeleeReach(sim, e) + unit.BodyRadius + e.BodyRadius;
                float gap = Mathf.Max(0f, Flat(p, e.Position) - reach);
                float held = 0f;
                if (e.Phase == UnitPhase.Stunned) held = Mathf.Max(0f, e.PhaseEndsAt - sim.Now);
                else if ((e.Phase == UnitPhase.Windup || e.Phase == UnitPhase.Recovery || e.Phase == UnitPhase.Channeling) && e.LastActionTargetId != unit.Id)
                    held = Mathf.Max(0f, sim.NextFreeAt(e) - sim.Now);
                best = Mathf.Min(best, held + gap / Mathf.Max(0.5f, e.EffectiveMoveSpeed()));
            }
            return best;
        }

        /// <summary>How far a unit's melee strikes reach now: its longest melee ability aimed at enemies that it can use now (off
        /// cooldown, affordable: a lunge on cooldown is no threat from afar); 1.5m without one.</summary>
        protected static float MeleeReach(BattleSimulation sim, Unit u)
        {
            float r = 0f;
            string why;
            foreach (var a in u.Actions)
                if (a.Targeting == TargetType.Enemy && !a.IsRanged && sim.CanAfford(u, a, out why)) r = Mathf.Max(r, u.ActionStat(a, ActionStat.Range));
            return r > 0f ? r : 1.5f;
        }

        /// <summary>The quickest shot it has ready on someone in reach now (its windup decides how much time it needs).</summary>
        protected static ActionDefinition QuickestShot(BattleSimulation sim, Unit unit)
        {
            ActionDefinition best = null;
            float windup = float.MaxValue;
            foreach (var def in unit.Actions)
            {
                if (def.Targeting != TargetType.Enemy || !def.IsRanged) continue;
                float w = sim.LandsIn(unit, def);
                if (w >= windup) continue;
                foreach (var e in sim.EnemiesOf(unit))
                {
                    string why;
                    if (!sim.CanUse(unit, def, e, out why)) continue;
                    best = def; windup = w;
                    break;
                }
            }
            return best;
        }

        /// <summary>The usable shot with the best expected damage (damage x chance to land) from 'from'. 0 if none.</summary>
        protected static float BestShot(BattleSimulation sim, Unit unit, Vector3 from, out ActionDefinition shot, out Unit target, System.Func<ActionDefinition, bool> allow = null)
        {
            shot = null; target = null;
            float best = 0f;
            var shooter = Ghost(unit, from);
            foreach (var def in unit.Actions)
            {
                if (def.Targeting != TargetType.Enemy || (allow != null && !allow(def))) continue;
                foreach (var e in sim.EnemiesOf(unit))
                {
                    string why;
                    if (!sim.CanUse(shooter, def, e, out why)) continue;
                    float v = Mathf.Max(1f, shooter.ActionStat(def, ActionStat.Damage)) * (0.1f + HitChance(sim, shooter, def, e)) / sim.TargetWeight(unit, e);   // a long shot still beats no shot
                    if (v > best) { best = v; shot = def; target = e; }
                }
            }
            return best;
        }

        protected static float HitChance(BattleSimulation sim, Unit attacker, ActionDefinition def, Unit target)
        {
            float exposure = def.IsRanged && !def.PiercesTerrain ? sim.Visibility.GetExposure(attacker, target, false) : 1f;
            float bonus = sim.HeightAccuracyBonus(attacker, target, def);
            bonus += target.IncomingAccuracyBonus();
            float dodge = target.Phase == UnitPhase.Stunned ? 0f : target.UnstunnedDodge();
            return Mathf.Clamp01(attacker.ActionStat(def, ActionStat.Accuracy) * exposure + bonus) * (1f - dodge);
        }

        /// <summary>A firing position: away from brawlers, with someone in range and sight (better from high ground).</summary>
        protected float RangedSpotScore(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float score = Mathf.Min(NearestMeleeThreat(sim, unit, p), W(unit).KeepDistance * 1.5f);
            var map = TacticalMap.Of(sim);
            float range = MaxRange(unit);
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (Flat(p, e.Position) > range || !map.Sees(unit, p, e)) continue;
                score += 6f + (sim.HasHighGround(Ghost(unit, p), e) ? 2f : 0f);
                break;
            }
            return score;
        }

        protected static bool AnyTargetInSight(BattleSimulation sim, Unit unit, Vector3 from)
        {
            var map = TacticalMap.Of(sim);
            float range = MaxRange(unit);
            foreach (var e in sim.EnemiesOf(unit))
                if (Flat(from, e.Position) <= range && map.Sees(unit, from, e)) return true;
            return false;
        }

        // ------------------------------------------------------------------ melee

        /// <summary>A brawler's best option (MeleeOptions; 'allow' limits its abilities), resting aside: for styles that play a
        /// brawler as their fallback.</summary>
        protected UnitCommand DecideMelee(BattleSimulation sim, Unit unit, System.Func<ActionDefinition, bool> allow = null)
        {
            var list = new List<Option>();
            MeleeOptions(sim, unit, list, allow);
            return Choose(sim, unit, list);
        }

        protected static bool LandsInStun(BattleSimulation sim, Unit unit, ActionDefinition def, Unit target)
        {
            if (target.Phase != UnitPhase.Stunned) return false;
            float travel = Mathf.Max(0f, Flat(unit.Position, target.Position) - unit.ActionStat(def, ActionStat.Range)) / unit.EffectiveMoveSpeed();
            float lands = sim.Now + travel + sim.LandsIn(unit, def);
            return target.PhaseEndsAt >= lands + 0.05f;
        }

        /// <summary>How many enemy shooters could see (and reach) the unit standing at 'p'.</summary>
        protected static int Exposure(BattleSimulation sim, Unit unit, Vector3 p)
        {
            var map = TacticalMap.Of(sim);
            int n = 0;
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (!IsRangedUnit(e) || Flat(p, e.Position) > MaxRange(e) * 1.2f) continue;
                if (map.SeenBy(unit, p, e)) n++;
            }
            return n;
        }

        protected static bool AnyEnemyShooters(BattleSimulation sim, Unit unit)
        {
            foreach (var e in sim.EnemiesOf(unit)) if (IsRangedUnit(e)) return true;
            return false;
        }

        // ------------------------------------------------------------------ tactics (AITactics: how sharply it plays, per unit)
        //
        // Each knob of the unit's AI Tactics tier (0..1) scales one of these; at 0 the AI plays exactly as it did before tiers.
        //   HazardAwareness: spots (BestSpot) and melee targets inside a hazard cost it; it holds off a target standing in one
        //                    (HoldOff); lingering zones that hurt are hazards it notices (BattleSimulation.HazardsAgainst).
        //   Spacing:         spots near allies cost it while an enemy area attack is ready that could reach them (CrowdCost);
        //                    a target others are already on counts further away (Engaged).
        //   EvasionJudgment: small hits aren't worth strain (Harm), a plain Dash before a Transcended one, no dashing itself
        //                    into high strain over anything but a big hit (Evade, DashOut).
        //   Caution, Opportunism, Coordination: terms on every attack option and a few plays of their own (BasicEnemyAI.Options.cs).
        // The numbers here are the unit's weights (W). The shared parts of what it looks at (sight lines, ready enemy area attacks) come from the battle's TacticalMap.

        // One decision's look at the hazards, reused while nothing has happened since (same battle, unit, moment and events).
        private BattleSimulation lookSim;
        private string lookUnit;
        private float lookAt = -1f;
        private int lookEvents = -1;
        private List<Hazard> lookHazards;

        /// <summary>Every hazard against the unit, wherever it would catch (BattleSimulation.HazardsAgainst), once per decision.</summary>
        protected List<Hazard> HazardsAround(BattleSimulation sim, Unit unit)
        {
            int events = sim.Timeline.Events.Count;
            if (lookSim != sim || lookUnit != unit.Id || lookAt != sim.Now || lookEvents != events)
            {
                lookSim = sim; lookUnit = unit.Id; lookAt = sim.Now; lookEvents = events;
                lookHazards = null;
            }
            return lookHazards ?? (lookHazards = sim.HazardsAgainst(unit));
        }

        /// <summary>The widest ready enemy area attack that could come down on 'p' (0: none).</summary>
        protected float AreaThreatRadius(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float r = 0f;
            foreach (var t in TacticalMap.Of(sim).AreaThreats(unit)) if (Flat(p, t.From) <= t.Reach + W(unit).AreaThreatMargin) r = Mathf.Max(r, t.Radius);
            return r;
        }

        /// <summary>
        /// How many allies one enemy area attack could catch along with the unit standing at 'p': each ally (where it is walking
        /// to, if it is) counts 1 on the same spot, less further off, nothing at twice the attack's radius. 0 while no area attack
        /// is ready that reaches 'p'.
        /// </summary>
        protected float CrowdCost(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float r = AreaThreatRadius(sim, unit, p);
            if (r <= 0f) return 0f;
            float cost = 0f;
            foreach (var o in sim.State.Units)
            {
                if (o.Id == unit.Id || !o.IsAlive || o.Team != unit.Team) continue;
                Vector3 q = o.Phase == UnitPhase.Moving && o.Move != null && o.Move.Path != null && o.Move.Path.Count > 0 ? o.Move.Path[o.Move.Path.Count - 1] : o.Position;
                float d = Flat(p, q);
                if (d < 2f * r) cost += 1f - d / (2f * r);
            }
            return cost;
        }

        /// <summary>How many hazards would catch the unit at 'p', reached after walking 'walk' metres: zones, and attacks,
        /// blasts and projectiles that haven't landed by the time it gets there (once there, it stays).</summary>
        protected float HazardCost(BattleSimulation sim, Unit unit, Vector3 p, float walk)
        {
            float arrive = sim.Now + walk / Mathf.Max(0.5f, sim.WalkSpeedOf(unit));
            float cost = 0f;
            foreach (var h in HazardsAround(sim, unit))
            {
                if (!h.IsLingering && arrive > h.LandsAt + 0.1f) continue;   // over before it gets there
                if (h.Catches(p, unit)) cost += 1f;
            }
            return cost;
        }

        /// <summary>What the unit's tactics make standing at 'p' (after walking 'walk' metres) cost: hazards there, allies an area
        /// attack would catch with it. 0 with both knobs at 0.</summary>
        protected float TacticalCost(BattleSimulation sim, Unit unit, Vector3 p, float walk)
        {
            var t = AITactics.Of(unit);
            float c = 0f;
            if (t.HazardAwareness > 0f) c += t.HazardAwareness * W(unit).HazardSpotPenalty * HazardCost(sim, unit, p, walk);
            if (t.Spacing > 0f) c += t.Spacing * W(unit).SpacingPenalty * CrowdCost(sim, unit, p);
            return c;
        }

        /// <summary>Its allies (melee ones) already on 'target': chasing it, winding up on it, or standing at arm's length from it.</summary>
        protected static int Engaged(BattleSimulation sim, Unit unit, Unit target)
        {
            int n = 0;
            foreach (var o in sim.State.Units)
            {
                if (o.Id == unit.Id || !o.IsAlive || o.Team != unit.Team || IsRangedUnit(o)) continue;
                if ((o.Chase != null && o.Chase.TargetUnitId == target.Id) || (o.ActiveAction != null && o.ActiveAction.TargetUnitId == target.Id) ||
                    Flat(o.Position, target.Position) <= o.BodyRadius + target.BodyRadius + 1.5f) n++;
            }
            return n;
        }

        /// <summary>
        /// HazardAwareness: closing in on 'target' to strike with 'def' means standing in a hazard (a zone, or an attack that
        /// lands after it would get there): it holds off, as near as is clear, until that is over, rather than walk into it.
        /// Whether it sees it coming is a roll against its HazardAwareness, fixed for each unit and hazard. Null: it goes in.
        /// </summary>
        protected UnitCommand HoldOff(BattleSimulation sim, Unit unit, Unit target, ActionDefinition def)
        {
            var t = AITactics.Of(unit);
            if (t.HazardAwareness <= 0f || unit.IsRooted) return null;
            float now = Flat(unit.Position, target.Position);
            Vector3 back = unit.Position - target.Position; back.y = 0f;
            back = back.sqrMagnitude > 1e-6f ? back.normalized : Vector3.back;
            Vector3 strikeFrom = target.Position + back * Mathf.Min(now, unit.ActionStat(def, ActionStat.Range) * 0.9f + target.BodyRadius);
            float arrive = sim.Now + Flat(unit.Position, strikeFrom) / Mathf.Max(0.5f, sim.WalkSpeedOf(unit));
            Hazard hold = null;
            foreach (var h in HazardsAround(sim, unit))
            {
                if (!h.IsLingering && (h.LandsAt <= sim.Now || arrive > h.LandsAt + 0.1f)) continue;
                if (!h.Catches(strikeFrom, unit) || Roll01(unit.Id + "|" + h.Id, 0) >= t.HazardAwareness) continue;
                if (hold == null || h.EndsAt > hold.EndsAt) hold = h;
            }
            if (hold == null) return null;
            Vector3 spot;
            if (BestSpot(sim, unit, p => (now - Flat(p, target.Position)) - 100f * HazardCost(sim, unit, p, Flat(unit.Position, p)), out spot) && Flat(spot, target.Position) < now - 0.5f)
                return UnitCommand.MoveTo(unit.Id, spot);
            return UnitCommand.Idle(unit.Id, Mathf.Clamp(hold.EndsAt - sim.Now + 0.05f, 0.1f, 0.6f));
        }

        /// <summary>
        /// What staying put under 'due' costs it: their damage less its chance to dodge (a zone's for ZoneHarmSeconds), and
        /// whether any is major: a stun of MajorStunSeconds or more, a Heavy blow, one with no known damage, or half its health.
        /// </summary>
        protected void Harm(Unit unit, List<Hazard> due, out float harm, out bool major)
        {
            harm = 0f; major = false;
            float dodge = unit.Phase == UnitPhase.Stunned ? 0f : unit.UnstunnedDodge();
            foreach (var h in due)
            {
                if (h.IsLingering) { harm += h.DamagePerSecond * W(unit).ZoneHarmSeconds; continue; }
                var def = h.Definition;
                if (def == null) { major = true; continue; }
                if (def.StunDuration >= W(unit).MajorStunSeconds || def.Impact == ImpactType.Heavy) major = true;
                float damage = h.Source != null ? h.Source.ActionStat(def, ActionStat.Damage) * h.Source.DamageDealtMult() : def.Damage;
                harm += damage * (1f - dodge);
            }
            if (harm >= unit.Health * 0.5f) major = true;
        }

        // ------------------------------------------------------------------ shared

        /// <summary>
        /// Samples reachable spots a hop away (16 directions, two distances), scores each, and returns the best if it beats
        /// standing still. The spot is where the walk would really end (path end), so scoring and the move agree. The unit's
        /// tactics weigh in on every spot, standing still included (TacticalCost).
        /// </summary>
        protected bool BestSpot(BattleSimulation sim, Unit unit, System.Func<Vector3, float> score, out Vector3 spot)
        {
            spot = unit.Position;
            float best = score(unit.Position) + 0.25f;   // moving has to be worth it
            best -= TacticalCost(sim, unit, unit.Position, 0f);
            bool found = false;
            for (int r = 1; r <= 2; r++)
                for (int i = 0; i < 16; i++)
                {
                    float a = i * Mathf.PI / 8f + (r == 2 ? Mathf.PI / 16f : 0f);
                    Vector3 want = unit.Position + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (W(unit).HopDistance * r / 2f);
                    Vector3 free = sim.FreeSpotNear(unit, want, unit.Position, true);
                    if (!sim.PlanPath(unit, unit.Position, free, scratch)) continue;
                    Vector3 end = scratch[scratch.Count - 1];
                    if (PathLength(scratch) > W(unit).HopDistance * 1.8f || Flat(end, unit.Position) < 0.75f) continue;   // no long detours
                    float s = score(end), walk = PathLength(scratch);
                    s -= 0.05f * walk + TacticalCost(sim, unit, end, walk);
                    if (s > best) { best = s; spot = end; found = true; }
                }
            return found;
        }

        /// <summary>A unit whose damaging abilities (aimed at enemies or at points) are mostly ranged, or that has none (a
        /// support unit stays back like a shooter).</summary>
        public static bool IsRangedUnit(Unit u)
        {
            int ranged = 0, melee = 0;
            foreach (var a in u.Actions)
            {
                if ((a.Targeting != TargetType.Enemy && a.Targeting != TargetType.Position) || a.Damage <= 0f) continue;
                if (a.IsRanged) ranged++; else melee++;
            }
            return ranged > melee || (ranged == 0 && melee == 0);
        }

        protected static float MaxRange(Unit u)
        {
            float r = 0f;
            foreach (var a in u.Actions) if (a.Targeting == TargetType.Enemy && a.IsRanged) r = Mathf.Max(r, u.ActionStat(a, ActionStat.Range));
            return r;
        }

        /// <summary>Distance from 'p' to the nearest melee enemy of 'unit' (float.MaxValue if none).</summary>
        protected static float NearestMeleeThreat(BattleSimulation sim, Unit unit, Vector3 p)
        {
            float d = float.MaxValue;
            foreach (var e in sim.EnemiesOf(unit))
                if (!IsRangedUnit(e)) d = Mathf.Min(d, Flat(p, e.Position));
            return d;
        }

        /// <summary>Is any melee enemy inside KeepDistance free to close in (not stunned, not winding up or recovering on someone else)?</summary>
        protected bool BrawlerPressing(BattleSimulation sim, Unit unit)
        {
            foreach (var e in sim.EnemiesOf(unit))
            {
                if (IsRangedUnit(e) || Flat(unit.Position, e.Position) >= W(unit).KeepDistance) continue;
                if (e.Phase == UnitPhase.Stunned) continue;
                bool busyElsewhere = (e.Phase == UnitPhase.Windup || e.Phase == UnitPhase.Recovery) && !e.Waiting &&
                                     e.LastActionTargetId != unit.Id;
                if (!busyElsewhere) return true;
            }
            return false;
        }

        /// <summary>Melee enemies (other than 'except') within striking distance of 'p'.</summary>
        protected static int MeleeThreats(BattleSimulation sim, Unit unit, Vector3 p, Unit except)
        {
            int n = 0;
            foreach (var e in sim.EnemiesOf(unit))
                if (e != except && !IsRangedUnit(e) && Flat(p, e.Position) < 3f) n++;
            return n;
        }

        /// <summary>The unit's first ability for 'role' (see AbilityRole): the AI never looks abilities up by name or behavior.</summary>
        protected static ActionDefinition Find(Unit unit, AbilityRole role, System.Predicate<ActionDefinition> also = null) { return AbilityRoles.Find(unit, role, also); }

        /// <summary>A stand-in for the unit at 'p' (same Id, so sight checks still skip its own body).</summary>
        protected static Unit Ghost(Unit unit, Vector3 p)
        {
            if ((p - unit.Position).sqrMagnitude < 1e-6f) return unit;
            var g = unit.Snapshot();
            g.Position = p;
            g.Statuses = unit.Statuses;
            g.CooldownReadyAt = unit.CooldownReadyAt;
            return g;
        }

        protected static float PathLength(List<Vector3> path)
        {
            float l = 0f;
            for (int i = 1; i < path.Count; i++) l += Flat(path[i - 1], path[i]);
            return l;
        }

        protected static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }
    }
}
