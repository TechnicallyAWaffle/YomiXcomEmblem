using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// In an execution (ExecutionSystem), as one of the squad performing it or as the enemy it is performed on. It moves only along
    /// the way it was last sent (ExecutionSystem.Fly, Rush), and stays wherever that ends, in the air too (Aloft).
    /// </summary>
    public class StagedState : ControlState
    {
        public bool Victim;
        public bool Aloft;
        public LeapArc Arc;              // Seconds 0: not on one
        public MoveInfo? Rush;           // a Transcended Move into position
        public float Start, EndsAt;
        public AerialSlamInfo? Slam;     // carrying the enemy up and down (Heretic's Ascent)

        public override AirState Air { get { return Aloft ? AirState.Suspended : AirState.Grounded; } }
        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksMesmerCounter { get { return true; } }
        public override bool BlocksTeleport { get { return true; } }
        public override bool Protected { get { return !Victim; } }
        public override bool Defenseless { get { return Victim; } }
        public bool Moving { get { return Arc.Seconds > 0f || Rush.HasValue || Slam.HasValue; } }

        public void Stop() { Arc = default(LeapArc); Rush = null; Slam = null; }
    }

    /// <summary>
    /// Executions, owned by the battle (BattleSimulation.Executions): the squad finishing off the last enemy together. Once its fall
    /// would win the battle (LastFoe: never beside a boss), it is marked; a squad unit's blow that takes it to the mark or under
    /// (ExecutionRules.ThresholdPerUnit for each living unit of the squad) leaves it standing and sets the execution off.
    /// <para>From then on the world stands still but for those in it (BattleSimulation.Step). The enemy is stunned for good, without
    /// Dodge, Block or statuses; the squad can't be killed or stopped. One unit after another plays its part: the STARTER, whose
    /// blow it was (a Makina's counts as its summoner's), then the FOLLOWUPS in a random order, and last the FINISHER, who kills it.
    /// With only one unit alive, that one is the FINISHER.</para>
    /// <para>The whole execution is worked out as it is set off (Plan) by a dry run of every part: how long it takes, how often it hits
    /// and where it leaves the enemy. Each unit sets off so that it arrives where the enemy will be just as its own part starts.</para>
    /// <para>Together the hits take all the health the enemy has as it starts: each part a share (ExecutionRules), split over its hits.</para>
    /// <para>What each does is its class's execution ability for the role (UnitDefinition.ExecutionStarter and so on), played by its
    /// behavior (ExecutionBehavior.Perform). The next part starts the ability's 'delay' after it is done.</para>
    /// </summary>
    public sealed class ExecutionSystem
    {
        private readonly BattleSimulation sim;
        private ExecutionRules Rules { get { return sim.Rules.Executions; } }

        /// <summary>How long something 'seconds' long at normal speed takes in one (ExecutionRules.Speed).</summary>
        internal float Sped(float seconds) { return seconds / Mathf.Max(0.1f, Rules.Speed); }

        private string markedId;
        private float mark;
        private Unit struck, striker;          // the blow that sets it off landed this tick
        private Unit enemy;
        private bool killing;
        private float pool;                    // the enemy's health as it started: what the hits take, all together
        private List<ExecutionTurn> parts;     // who does what, in order
        private IEnumerator<float> script;     // everyone's parts, one after another: each value, seconds until it goes on
        private float resumeAt;
        private struct Cue { public float At; public System.Action Act; }
        private readonly List<Cue> cues = new List<Cue>();   // what a part does on the side (ExecutionTurn.After)

        internal ExecutionSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>Is one playing out now?</summary>
        public bool Running { get { return script != null; } }

        /// <summary>The enemy being executed (null: none is).</summary>
        public Unit Enemy { get { return enemy; } }

        /// <summary>The share of its max health the last enemy is executed at now (0: no enemy is marked).</summary>
        public float Threshold { get { return mark; } }

        // ------------------------------------------------------------------ the mark, and the blow that sets it off

        /// <summary>One of the squad: ordered by the player, not a construct or an AI-played summon.</summary>
        private static bool InSquad(Unit u) { return u.IsAlive && u.Team == Team.Player && !u.AIControlled && !u.IsMakina; }

        /// <summary>One of the squad, of a class that has a part to play, and here to play it.</summary>
        private bool CanTakePart(Unit u) { return InSquad(u) && u.Definition != null && u.Definition.CanExecute && !sim.IsVoided(u); }

        /// <summary>Whose blow it is: 'source''s, or whoever brought it in (a Makina's Strategist). Null: not the squad's.</summary>
        private Unit CreditedTo(Unit source)
        {
            for (int i = 0; i < 4 && source != null; i++)
            {
                if (source.Team == Team.Player && !source.AIControlled && !source.IsMakina) return source;
                var summoned = source.GetState<SummonedState>();
                source = summoned != null ? sim.GetUnit(summoned.SummonerId) : null;
            }
            return null;
        }

        private float ThresholdFor(Unit foe)
        {
            if (foe == null || sim.NoExecutions || !sim.State.Units.Any(CanTakePart)) return 0f;
            if (sim.Hooks.NotExecuted.Count > 0 && sim.Hooks.NotExecuted.Run(sim, new UnitCheck { Unit = foe }).Result) return 0f;
            return Mathf.Clamp01(Rules.ThresholdPerUnit * sim.State.Units.Count(InSquad));
        }

        private void Mark()
        {
            if (sim.NoExecutions) return;   // a prediction: the mark stays as it was
            var foe = sim.LastFoe();
            float share = ThresholdFor(foe);
            string id = share > 0f ? foe.Id : null;
            if (id == markedId && share == mark) return;
            if (markedId != null && id != markedId) sim.Emit(EventType.ExecutionMark, null, markedId, 0f);
            markedId = id; mark = share;
            if (id != null) sim.Emit(EventType.ExecutionMark, null, id, share);
        }

        /// <summary>
        /// 'source''s blow is about to take 'lost' health off 'target': how much it really takes. One that sets off the execution
        /// leaves it some (ExecutionRules.LeftShare), for the execution to take.
        /// </summary>
        internal float Struck(Unit target, Unit source, float lost)
        {
            if (Running) return 0f;
            if (lost <= 0f || target == null || !target.IsAlive || target.Team == Team.Player) return lost;
            float most = Mathf.Max(0f, target.Health - Mathf.Max(1f, Rules.LeftShare * target.MaxHealth));
            if (struck == target) return Mathf.Min(lost, most);   // more blows on the same tick
            var by = CreditedTo(source);
            if (by == null || sim.LastFoe() != target) return lost;
            float share = ThresholdFor(target);
            if (share <= 0f || target.Health - lost > share * target.MaxHealth + 1e-3f) return lost;
            struck = target; striker = by;
            return Mathf.Min(lost, most);
        }

        /// <summary>Did a blow of 'source''s just set off 'target''s execution (it starts as this tick ends)?</summary>
        internal bool SetOffBy(Unit target, Unit source) { return struck != null && struck == target && striker == source; }

        /// <summary>'u', at 0 health, is kept alive by one: about to start or playing out.</summary>
        internal bool Spares(Unit u)
        {
            if (struck != null) return u == struck || u.Team == Team.Player;
            return Running && u.GetState<StagedState>() != null;
        }

        /// <summary>'u' is dying of one: nothing holds it back.</summary>
        internal bool Kills(Unit u) { return killing && u == enemy; }

        // ------------------------------------------------------------------ playing out

        /// <summary>Every tick: the mark, and an execution set off this tick; while one runs, all that happens in it.</summary>
        internal void Tick()
        {
            if (!Running)
            {
                if (struck != null) Begin();
                if (!Running) Mark();
                return;
            }
            float now = sim.Now + 1e-4f;
            foreach (var u in sim.State.Units) { var s = u.GetState<StagedState>(); if (s != null && u.IsAlive) Advance(u, s); }
            for (int i = 0; i < cues.Count; i++)
            {
                if (now < cues[i].At) continue;
                var act = cues[i].Act;
                cues.RemoveAt(i--);
                act();
            }
            while (script != null && now >= resumeAt)
            {
                if (script.MoveNext()) resumeAt += Mathf.Max(0f, script.Current);
                else End();
            }
        }

        private void Begin()
        {
            var foe = struck; var first = striker;
            struck = striker = null;
            var cast = sim.State.Units.Where(CanTakePart).ToList();
            if (!foe.IsAlive || cast.Count == 0 || sim.Outcome != BattleOutcome.InProgress) return;
            enemy = foe;
            killing = false;
            cues.Clear();
            parts = Cast(cast, first);
            sim.ClearIncoming();
            foreach (var u in sim.State.Units.ToArray()) if (u.IsAlive && (u == enemy || u.Team == Team.Player)) Stage(u);
            foreach (var s in enemy.Statuses.ToArray()) sim.RemoveStatus(enemy, s);
            sim.Emit(EventType.ExecutionStarted, parts[0].Actor.Id, enemy.Id);
            sim.Emit(EventType.ExecutionHold, null, enemy.Id, true);
            pool = enemy.Health;
            resumeAt = sim.Now + Mathf.Max(BattleSimulation.TickLength, Rules.OpeningSeconds);
            Plan();
            script = Play();
        }

        /// <summary>Works out every part ahead: what it takes of the enemy, when it starts and where it will find the enemy. Everyone after
        /// the STARTER (or the FINISHER alone) sets off in time to be there right as it does.</summary>
        private void Plan()
        {
            Vector3 at = enemy.Position;
            float starts = resumeAt, left = 1f;
            int followups = 0;
            foreach (var part in parts) if (part.Role == ExecutionRole.Followup) followups++;
            foreach (var part in parts)
            {
                var u = part.Actor;
                part.Share = part.Role == ExecutionRole.Starter ? Rules.StarterShare : part.Role == ExecutionRole.Followup ? Rules.FollowupShare / followups : left;
                left -= part.Share;
                // A Composed Forsaken opens or ends one in its other form.
                part.Shifts = part.Role != ExecutionRole.Followup && u.Definition.DivergeAction != null && !u.HasStatus(StatusIds.Diverged);
                part.SetAbility(part.Shifts);
                if (part.Role == ExecutionRole.Finisher && IsUp(at)) at = Footing(at);   // it is let drop for it
                at = part.Foresee(at);
                if (part.Place.HasValue)
                {
                    part.Travel = RushSeconds(u, part.Place.Value);
                    float leaves = starts - part.Travel - BattleSimulation.TickLength;
                    if (leaves <= sim.Now) part.SetOff(); else After(leaves - sim.Now, part.SetOff);
                }
                starts += (part.Shifts ? Sped(u.ActionStat(u.Definition.DivergeAction, ActionStat.Windup)) : 0f) + part.Seconds + (part.Role != ExecutionRole.Finisher ? part.Delay : 0f);
            }
        }

        /// <summary>Is 'p' somewhere another unit is about to stand, waiting for its turn?</summary>
        internal bool Taken(Unit unit, Vector3 p)
        {
            foreach (var part in parts)
                if (part.Actor != unit && part.Place.HasValue && Mathf.Abs(part.Place.Value.y - p.y) < unit.BodyHeight
                    && BattleSimulation.FlatDistance(part.Place.Value, p) < unit.BodyRadius + part.Actor.BodyRadius + 0.2f) return true;
            return false;
        }

        /// <summary>Who does what, in order. One unit alone: only the FINISHER. Otherwise the STARTER is 'first' (if it fell on the very
        /// tick, anyone), a random other the FINISHER, and the rest follow up in between in a random order.</summary>
        private List<ExecutionTurn> Cast(List<Unit> cast, Unit first)
        {
            for (int i = cast.Count - 1; i > 0; i--) { int k = sim.Rng.Next(i + 1); var t = cast[i]; cast[i] = cast[k]; cast[k] = t; }
            int at = cast.IndexOf(first);
            if (at > 0) { cast.RemoveAt(at); cast.Insert(0, first); }
            var parts = new List<ExecutionTurn>();
            for (int i = 0; i < cast.Count; i++)
                parts.Add(new ExecutionTurn(sim, this, cast[i], enemy, i == cast.Count - 1 ? ExecutionRole.Finisher : i == 0 ? ExecutionRole.Starter : ExecutionRole.Followup));
            return parts;
        }

        /// <summary>'u' drops what it was doing and is held for the execution, where it is. The squad comes down out of the air; the enemy stays up.</summary>
        internal void Stage(Unit u)
        {
            Vector3 was = u.Position;
            if (u.Slam != null) sim.Emit(EventType.AerialSlamEnded, u.Id, u.Slam.HeldId, true);
            sim.Halt(u, "execution");
            foreach (var s in u.States.ToArray())
                if (s is AerialSlamState || s is SlamCarriedState || s is SettleState || s is RestState || s is MesmerState) u.RemoveState(s);
            sim.TranscendedMoves.End(u);
            sim.Tethers.End(u);
            sim.DropOrders(u);
            u.Waiting = false;
            bool victim = u == enemy;
            var staged = u.AddState(new StagedState { Victim = victim });
            u.Phase = victim ? UnitPhase.Stunned : UnitPhase.Recovery;
            u.PhaseEndsAt = float.MaxValue;
            if (victim) sim.Flights.Land(u);   // it doesn't keep itself up any more
            Vector3 ground = Footing(was);
            bool aloft = was.y - ground.y > TerrainMap.StepHeight;
            u.Position = aloft ? was : ground;
            sim.Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
            if (!victim) sim.Emit(EventType.UnitReady, u.Id, null);   // out of a stun, for the views
            staged.Aloft = aloft;
            if (aloft && !victim) Drop(u, Sped(Rules.DropSeconds));
        }

        private IEnumerator<float> Play()
        {
            foreach (var part in parts)
            {
                var u = part.Actor;
                sim.Emit(EventType.ExecutionTurn, u.Id, enemy.Id, new ExecutionTurnInfo { Role = part.Role, ActionId = part.Def.Id });
                if (part.Role == ExecutionRole.Finisher && part.Airborne) Drop(enemy, Sped(Rules.DropSeconds));   // nothing holds it up any more
                if (part.Shifts) { yield return StartDiverging(u); Diverge(u); }
                var way = part.Behavior.Perform(part);
                while (way.MoveNext()) yield return way.Current;
                if (part.Role != ExecutionRole.Finisher) { yield return part.Delay; continue; }
                if (enemy.IsAlive && !killing) Kill(part);
            }
            yield return Rules.AftermathSeconds;
        }

        /// <summary>One of the 'hits' of 'part' lands: its share of what the enemy had, evenly. It takes no roll, Block or shield, and sets off
        /// nothing. The enemy stays up till Kill.</summary>
        internal void Hit(ExecutionTurn part, ActionDefinition def, ImpactType impact)
        {
            if (killing || !enemy.IsAlive) return;
            float amount = pool * part.Share / Mathf.Max(1, part.Hits), rest = enemy.Health - amount;
            enemy.Health = Mathf.Max(0.001f, rest);
            enemy.LastAttackerId = part.Actor.Id;
            sim.Emit(EventType.Damage, part.Actor.Id, enemy.Id, new DamageInfo { ActionId = def.Id, Amount = amount, Impact = impact, RemainingHealth = rest > 0.01f ? rest : 0f });
        }

        /// <summary>NEUROSIS starts, for free: how long it takes.</summary>
        private float StartDiverging(Unit u)
        {
            var def = u.Definition.DivergeAction;
            float seconds = Sped(u.ActionStat(def, ActionStat.Windup));
            sim.Emit(EventType.ActionStarted, u.Id, u.Id, new ActionStartedInfo { ActionId = def.Id, Windup = seconds, TargetPos = u.Position });
            sim.EmitFx(u, null, "neurosis", def, u.Position, seconds);
            return seconds;
        }

        private void Diverge(Unit u)
        {
            var def = u.Definition.DivergeAction;
            sim.Emit(EventType.ActionResolved, u.Id, u.Id, new ActionResolvedInfo { ActionId = def.Id });
            ForsakenRules.SetForm(sim, u, true);
            foreach (var spec in def.SelfStatuses)
                if (!u.HasStatus(spec.Id) && !spec.Has(StatusFlags.Unstoppable)) sim.ApplyStatus(u, spec.Create(sim.Now, u.Id), u);
        }

        /// <summary>The finishing blow: the enemy dies at the end of this tick, and everyone comes down.</summary>
        internal void Kill(ExecutionTurn part)
        {
            if (killing || !enemy.IsAlive) return;
            killing = true;
            enemy.LastAttackerId = part.Actor.Id;
            enemy.LastHitAction = part.Def;
            enemy.LastHitTag = "execution";
            enemy.Health = 0f;
            foreach (var u in sim.State.Units)
            {
                var s = u.GetState<StagedState>();
                if (s != null && !s.Victim && s.Aloft && !s.Moving) Drop(u, Sped(Rules.DropSeconds));
            }
        }

        private void End()
        {
            script = null;
            parts = null;
            cues.Clear();
            enemy = null;
            killing = false;
            markedId = null; mark = 0f;
            foreach (var u in sim.State.Units.ToArray())
            {
                var s = u.GetState<StagedState>();
                if (s == null) continue;
                u.RemoveState(s);
                if (!u.IsAlive) continue;
                u.Position = Footing(u.Position);
                u.Phase = UnitPhase.Ready;
                u.PhaseEndsAt = sim.Now;
                sim.Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
                sim.Emit(EventType.UnitReady, u.Id, null);
            }
            sim.Emit(EventType.ExecutionEnded, null, null);
        }

        // ------------------------------------------------------------------ moving those in it

        internal Vector3 Footing(Vector3 p)
        {
            Vector3 ground = sim.Terrain.OnGround(p);
            return sim.Terrain.OnGround(sim.WalkablePointNear(ground, ground));
        }

        internal bool IsUp(Vector3 p) { return p.y - sim.Terrain.HeightAt(p) > TerrainMap.StepHeight; }

        private void Advance(Unit u, StagedState s)
        {
            if (s.Slam.HasValue)
            {
                var path = s.Slam.Value;
                u.Position = AerialSlamPath.Carrier(path, sim.Now);
                enemy.Position = AerialSlamPath.HeldFeet(path, sim.Now);
                if (sim.Now + 1e-4f < s.EndsAt) return;
                s.Stop();
                u.Position = path.CarrierStart; enemy.Position = path.Landing;
                s.Aloft = false; enemy.GetState<StagedState>().Aloft = false;
                sim.Emit(EventType.AerialSlamEnded, u.Id, enemy.Id, false);
                sim.Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
                sim.Emit(EventType.MoveEnded, enemy.Id, null, new MoveEndedInfo { Position = enemy.Position });
                return;
            }
            if (s.Rush.HasValue)
            {
                var way = s.Rush.Value;
                u.Position = FlightSystem.Along(way.Path, way.DistanceAt(sim.Now - s.Start));
                if (sim.Now + 1e-4f < s.EndsAt) return;
                s.Stop();
                u.Position = way.Path[way.Path.Count - 1];
                sim.Emit(EventType.Landed, u.Id, null, new MoveEndedInfo { Position = u.Position });
                sim.Emit(EventType.ExecutionReady, u.Id, enemy.Id);
                return;
            }
            if (s.Arc.Seconds <= 0f) return;
            u.Position = s.Arc.At(Mathf.Clamp01((sim.Now - s.Start) / s.Arc.Seconds));
            if (sim.Now + 1e-4f < s.EndsAt) return;
            u.Position = s.Arc.To;
            s.Stop();
        }

        /// <summary>Send 'u' along 'arc'. It stays at its end, in the air too. Returns how long it takes.</summary>
        internal float Fly(Unit u, LeapArc arc)
        {
            var s = u.GetState<StagedState>();
            arc.Seconds = Mathf.Max(BattleSimulation.TickLength, arc.Seconds);
            s.Stop();
            s.Arc = arc; s.Start = sim.Now; s.EndsAt = sim.Now + arc.Seconds;
            s.Aloft = IsUp(arc.To);
            sim.Emit(EventType.Dash, u.Id, null, new DashInfo { From = arc.From, To = arc.To, Duration = arc.Seconds, Forced = s.Victim, Curve = arc });
            return arc.Seconds;
        }

        /// <summary>'u' comes straight down, faster and faster, onto the ground under it.</summary>
        internal float Drop(Unit u, float seconds)
        {
            Vector3 land = Footing(u.Position);
            if (u != enemy) land = sim.Terrain.OnGround(sim.FreeSpotNear(u, land, land, false));
            return Fly(u, LeapArc.Crash(u.Position, land, seconds));
        }

        internal void Teleport(Unit u, Vector3 to)
        {
            var s = u.GetState<StagedState>();
            Vector3 from = u.Position;
            s.Stop();
            u.Position = to;
            s.Aloft = IsUp(to);
            sim.Emit(EventType.Dash, u.Id, null, new DashInfo { From = from, To = to, Forced = s.Victim, Teleport = true, Blink = !s.Victim });
        }

        /// <summary>How long RushTo to 'to' takes, from where 'u' is or is just coming down.</summary>
        internal float RushSeconds(Unit u, Vector3 to)
        {
            var s = u.GetState<StagedState>();
            Vector3 from = s.Arc.Seconds > 0f ? s.Arc.To : u.Position;
            if (Vector3.Distance(from, to) < 0.3f) return 0f;
            var way = sim.TranscendedMoves.Rush(u, from, to, Rules.RushMaxSeconds);
            return way.HasValue ? Mathf.Max(BattleSimulation.TickLength, way.Value.SecondsFor(FlightSystem.Length(way.Value.Path))) : 0f;
        }

        /// <summary>A Transcended Move with no windup to 'to'; with no way there, a teleport. 'within': no longer than that
        /// (0: Rules.RushMaxSeconds), however far round it has to go by now. Returns how long it takes.</summary>
        internal float RushTo(Unit u, Vector3 to, float within = 0f)
        {
            if (Vector3.Distance(u.Position, to) < 0.3f) return 0f;
            var way = sim.TranscendedMoves.Rush(u, u.Position, to, within > 0f ? within : Rules.RushMaxSeconds);
            if (!way.HasValue) { Teleport(u, to); return 0f; }
            var s = u.GetState<StagedState>();
            float seconds = Mathf.Max(BattleSimulation.TickLength, way.Value.SecondsFor(FlightSystem.Length(way.Value.Path)));
            s.Stop();
            s.Rush = way; s.Start = sim.Now; s.EndsAt = sim.Now + seconds;
            s.Aloft = IsUp(way.Value.Path[way.Value.Path.Count - 1]);
            sim.Emit(EventType.TranscendedFlight, u.Id, enemy.Id, way.Value);
            return seconds;
        }

        /// <summary>'u' takes the enemy up into the air and slams it down behind itself (Heretic's Ascent's flight). Returns how long it takes.</summary>
        internal float Ascend(Unit u, ActionDefinition def)
        {
            Vector3 f = enemy.Position - u.Position; f.y = 0f;
            f = f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            float radius = GrappleSystem.CarryOffset(u, enemy);
            var path = new AerialSlamInfo
            {
                CarrierStart = u.Position, HeldStart = enemy.Position, Landing = Footing(sim.Paths.ClampDash(u.Position, u.Position - f * radius)), Facing = f,
                Height = def.DisplaceDistance, Radius = radius, PivotHeight = u.BodyHeight * 0.55f, HeldHalfHeight = enemy.BodyHeight * 0.5f,
                Start = sim.Now, Rise = Mathf.Max(BattleSimulation.TickLength, Sped(def.AirRiseSeconds)), Hold = Mathf.Max(0f, Sped(def.AirHoldSeconds)), Slam = Mathf.Max(BattleSimulation.TickLength, Sped(def.AirSlamSeconds)),
            };
            var s = u.GetState<StagedState>(); var held = enemy.GetState<StagedState>();
            s.Stop(); held.Stop();
            s.Slam = path; s.Start = sim.Now; s.EndsAt = AerialSlamPath.End(path);
            s.Aloft = held.Aloft = true;
            sim.Emit(EventType.AerialSlam, u.Id, enemy.Id, path);
            return s.EndsAt - sim.Now;
        }

        internal void After(float seconds, System.Action act) { cues.Add(new Cue { At = sim.Now + Mathf.Max(0f, seconds), Act = act }); }
    }

    /// <summary>
    /// One unit's part in an execution, and what an execution ability (ExecutionBehavior) works with: places around the enemy, moves
    /// (each returns the seconds it takes, to 'yield return'), blows and looks. The hits split the part's Share; only Kill ends the enemy.
    /// <para>Everything in it also works in a dry run (Foresee), where nothing happens but that it keeps track of where the two would be,
    /// for how long, and counts the hits. So an ability goes by EnemyAt, ActorAt and the like, and changes nothing by itself.</para>
    /// </summary>
    public sealed class ExecutionTurn
    {
        public readonly BattleSimulation Sim;
        public readonly Unit Actor, Enemy;
        public readonly ExecutionRole Role;
        public ActionDefinition Def { get; private set; }
        public ExecutionBehavior Behavior { get; private set; }
        /// <summary>NEUROSIS comes first (a Composed Forsaken).</summary>
        internal bool Shifts;
        /// <summary>Where the user is to be as its turn starts; null once it has (or it has none: the STARTER).</summary>
        internal Vector3? Place { get; private set; }
        /// <summary>The share of the enemy's health it takes, and (from the dry run) how many hits that is split over and how long it lasts.</summary>
        internal float Share, Seconds;
        /// <summary>How long its way to its Place is to take.</summary>
        internal float Travel;
        internal int Hits;
        /// <summary>The way a blow is to send the enemy, settled with the user's place.</summary>
        public Vector3 Aim;
        private readonly ExecutionSystem system;
        private Vector3 expected;                  // where the enemy should be for it
        private bool dry;                          // in a dry run
        private bool off;                          // on its way to its Place, or there
        private Vector3? enemyThen, actorThen;     // while it is worked out ahead (Foresee): where they will be by then

        internal ExecutionTurn(BattleSimulation sim, ExecutionSystem system, Unit actor, Unit enemy, ExecutionRole role)
        {
            Sim = sim; this.system = system; Actor = actor; Enemy = enemy; Role = role;
        }

        /// <summary>The class's ability for the role; Diverged (now, or about to be: 'diverging'), its DivergedVersion.</summary>
        internal void SetAbility(bool diverging)
        {
            var d = Actor.Definition;
            var def = Role == ExecutionRole.Starter ? d.ExecutionStarter : Role == ExecutionRole.Finisher ? d.ExecutionFinisher : d.ExecutionFollowup;
            if ((diverging || Actor.HasStatus(StatusIds.Diverged)) && def.DivergedVersion != null) def = def.DivergedVersion;
            Def = def;
            Behavior = ActionBehaviors.Get(def.BehaviorId) as ExecutionBehavior ?? ExecutionBehavior.Plain;
        }

        /// <summary>A number of the ability. One in seconds (its name ends in it) comes as long as it takes here (ExecutionRules.Speed).</summary>
        public float P(string key)
        {
            float value = Behavior.Param(Def, key);
            return key.EndsWith("seconds", System.StringComparison.Ordinal) ? Sped(value) : value;
        }
        /// <summary>How long something 'seconds' long at normal speed takes in an execution.</summary>
        public float Sped(float seconds) { return system.Sped(seconds); }
        internal float Delay { get { return P("delay"); } }

        /// <summary>Worked out ahead, with the enemy at 'enemyAt' as its turn starts: the user's Place, how long it takes, how often it hits,
        /// and where it leaves the enemy (returned).</summary>
        internal Vector3 Foresee(Vector3 enemyAt)
        {
            enemyThen = expected = enemyAt;
            if (Role != ExecutionRole.Starter) actorThen = Place = Behavior.Place(this);
            dry = true;
            Hits = 0; Seconds = 0f;
            var way = Behavior.Perform(this);
            while (way.MoveNext()) Seconds += Mathf.Max(0f, way.Current);
            dry = false;
            Vector3 left = EnemyAt;
            enemyThen = actorThen = null;
            return left;
        }

        // In a dry run: 'u' is at 'to' now.
        private void Then(Unit u, Vector3 to) { if (u == Enemy) enemyThen = to; else if (u == Actor) actorThen = to; }
        private Vector3 At(Unit u) { return u == Enemy ? EnemyAt : u == Actor ? ActorAt : u.Position; }

        /// <summary>The user is off to its Place.</summary>
        internal void SetOff()
        {
            if (off || !Place.HasValue) return;
            off = true;
            system.RushTo(Actor, Place.Value, Travel);
        }

        /// <summary>The user is where its Behavior.Place has it: how long until then. It should be there by now (ExecutionSystem.Plan), unless
        /// the enemy isn't where it was expected to be: then it goes now.</summary>
        public float TakePlace()
        {
            if (dry)
            {
                if (Role != ExecutionRole.Starter) return 0f;
                Vector3 to = Behavior.Place(this);
                float seconds = system.RushSeconds(Actor, to);
                actorThen = to;
                return seconds;
            }
            var staged = Enemy.GetState<StagedState>();
            Vector3 at = staged.Arc.Seconds > 0f ? staged.Arc.To : Enemy.Position;
            if (Place.HasValue && Vector3.Distance(at, expected) < 0.5f)
            {
                SetOff();
                Place = null;
                return Remaining(Actor);
            }
            Place = null;
            if (Role == ExecutionRole.Starter) return Rush(Behavior.Place(this));
            Foresee(at);   // it may do something else now
            Vector3 place = Place.Value;
            Place = null;
            return Rush(place);
        }

        /// <summary>Where the enemy and the user are, or will be by then (Foresee). Places are worked out from these.</summary>
        public Vector3 EnemyAt { get { return enemyThen ?? Enemy.Position; } }
        public Vector3 ActorAt { get { return actorThen ?? Actor.Position; } }

        /// <summary>Is the user up in the air?</summary>
        public bool Aloft { get { return actorThen.HasValue ? system.IsUp(actorThen.Value) : Actor.IsHeldAloft; } }
        /// <summary>Is the enemy up in the air?</summary>
        public bool Airborne { get { return enemyThen.HasValue ? system.IsUp(enemyThen.Value) : Enemy.IsHeldAloft; } }

        // ------------------------------------------------------------------ places

        /// <summary>The ground under the enemy.</summary>
        public Vector3 Under { get { return system.Footing(EnemyAt); } }
        public Vector3 EnemyChest { get { return EnemyAt + Vector3.up * (Enemy.BodyHeight * 0.55f); } }
        public Vector3 Chest { get { return ActorAt + Vector3.up * (Actor.BodyHeight * 0.6f); } }
        /// <summary>How far apart they stand side by side.</summary>
        public float Reach { get { return Actor.BodyRadius + Enemy.BodyRadius + 0.5f; } }

        /// <summary>From the user toward the enemy, flat.</summary>
        public Vector3 Toward
        {
            get { Vector3 d = EnemyAt - ActorAt; d.y = 0f; return d.sqrMagnitude > 1e-4f ? d.normalized : Vector3.forward; }
        }

        public static Vector3 Turned(Vector3 dir, float degrees)
        {
            float a = degrees * Mathf.Deg2Rad, c = Mathf.Cos(a), s = Mathf.Sin(a);
            return new Vector3(dir.x * c - dir.z * s, dir.y, dir.x * s + dir.z * c);
        }

        public float Random01() { return dry ? 0.5f : (float)Sim.Rng.NextDouble(); }
        public Vector3 RandomDirection() { return Turned(Vector3.forward, Random01() * 360f); }

        /// <summary>
        /// The free ground 'distance' from the enemy closest to its 'dir' side. 'sight': with a clear line to it. Nowhere like that: as
        /// near to it as can be stood on.
        /// </summary>
        public Vector3 Spot(Vector3 dir, float distance, bool sight = false)
        {
            Vector3 under = Under;
            for (int shorter = 0; shorter < (sight ? 3 : 1); shorter++)
                for (int k = 0; k < 24; k++)
                {
                    Vector3 c = Sim.Terrain.OnGround(under + Turned(dir, (k + 1) / 2 * (k % 2 == 1 ? 15f : -15f)) * (distance * (1f - 0.3f * shorter)));
                    Vector3 w = Sim.Terrain.OnGround(Sim.WalkablePointNear(c, under));
                    if (BattleSimulation.FlatDistance(w, c) > 0.3f || !Sim.IsSpotFree(Actor, w) || system.Taken(Actor, w)) continue;
                    if (sight ? !Sees(w) : Mathf.Abs(w.y - under.y) > TerrainMap.LowLedge || Walled(under, w)) continue;   // up close: on its level, with nothing between them
                    return w;
                }
            Vector3 near = system.Footing(under + dir * Mathf.Min(distance, Reach));
            return Sim.Terrain.OnGround(Sim.FreeSpotNear(Actor, near, under, false));
        }

        /// <summary>Beside the enemy, on the side the user comes from.</summary>
        public Vector3 Beside() { return Spot(-Toward, Reach); }
        /// <summary>Behind the enemy: past it from where the user is.</summary>
        public Vector3 Behind(float distance = 0f) { return Spot(Toward, Mathf.Max(Reach, distance)); }
        /// <summary>Behind the enemy up in the air, at its height.</summary>
        public Vector3 BehindAloft()
        {
            for (int k = 0; k < 12; k++)
            {
                Vector3 p = TerrainMap.Level(EnemyAt + Turned(Toward, (k + 1) / 2 * (k % 2 == 1 ? 30f : -30f)) * Reach, EnemyAt.y);
                if (!system.Taken(Actor, p)) return p;
            }
            return TerrainMap.Level(EnemyAt + Toward * Reach, EnemyAt.y);
        }

        public bool Sees(Vector3 from) { return !Sim.CoverBlocks(from + Vector3.up * Actor.EyeHeight, EnemyChest); }

        // ------------------------------------------------------------------ moves

        private float Rush(Vector3 to) { return system.RushTo(Actor, to); }
        public void Teleport(Unit u, Vector3 to) { if (dry) Then(u, to); else system.Teleport(u, to); }

        public float Fly(Unit u, LeapArc arc)
        {
            if (!dry) return system.Fly(u, arc);
            Then(u, arc.To);
            return Mathf.Max(BattleSimulation.TickLength, arc.Seconds);
        }

        /// <summary>'u' comes straight down onto the ground under it.</summary>
        public float Drop(Unit u, float seconds)
        {
            if (!dry) return system.Drop(u, seconds);
            Then(u, system.Footing(At(u)));
            return Mathf.Max(BattleSimulation.TickLength, seconds);
        }

        public float Ascend() { return dry ? system.Sped(Def.AirRiseSeconds + Def.AirHoldSeconds + Def.AirSlamSeconds) : system.Ascend(Actor, Def); }

        /// <summary>Straight from where 'u' is to 'to'; 'peak': over an arc that much higher at its middle.</summary>
        public float Dash(Unit u, Vector3 to, float seconds, float peak = 0f)
        {
            Vector3 from = At(u);
            return Fly(u, new LeapArc { From = from, Control = (from + to) * 0.5f + Vector3.up * (peak * 2f), To = to, Seconds = seconds });
        }

        /// <summary>The enemy goes up to 'height' above the ground under it, over 'seconds'.</summary>
        public float Launch(float height, float seconds)
        {
            return Fly(Enemy, LeapArc.Rise(EnemyAt, Top(height), seconds));
        }

        private Vector3 Top(float height) { return TerrainMap.Level(EnemyAt, Mathf.Max(EnemyAt.y, Under.y + height)); }

        /// <summary>Where the enemy ends up knocked 'distance' along 'dir', on the ground: a wall or the map's edge stops it.</summary>
        public Vector3 KnockedTo(Vector3 dir, float distance)
        {
            Vector3 at = Under, to = at;
            const float step = 0.5f;
            for (float d = step; d <= distance; d += step)
            {
                Vector3 next = Sim.Terrain.OnGround(at + dir * d);
                if (Walled(to, next + dir * Enemy.BodyRadius)) break;
                to = next;
            }
            return system.Footing(Sim.ClampShove(at, to));
        }

        // Is there anything between them, a little above the ground, to be knocked into?
        private bool Walled(Vector3 a, Vector3 b)
        {
            Vector3 up = Vector3.up * 0.7f;
            return Sim.Terrain.HeightAt(b) - a.y > TerrainMap.LowLedge || Sim.CoverBlocks(a + up, TerrainMap.Level(b, a.y) + up);
        }

        /// <summary>The way to the nearest wall the enemy can be knocked into within 'distance' (cover, the level, ground too high to go
        /// up), and where that leaves it. False: there is none (the map's edge isn't one).</summary>
        public bool NearestWall(float distance, out Vector3 dir, out Vector3 end)
        {
            dir = Vector3.forward; end = Under;
            float nearest = float.MaxValue;
            Vector3 under = Under;
            for (int i = 0; i < 36; i++)
            {
                Vector3 d = Turned(Vector3.forward, i * 10f), to = KnockedTo(d, distance);
                float reach = BattleSimulation.FlatDistance(under, to);
                if (reach < 1.5f || reach >= nearest || reach > distance - 0.5f) continue;   // right against it already: no blow to see
                if (!Walled(to, to + d * (Enemy.BodyRadius + 1f))) continue;
                nearest = reach; dir = d; end = to;
            }
            return nearest < float.MaxValue;
        }

        /// <summary>How long until the enemy is done moving (it drops as a finisher starts).</summary>
        public float Settling() { return dry ? 0f : Remaining(Enemy); }
        private float Remaining(Unit u) { var s = u.GetState<StagedState>(); return s != null && s.Moving ? Mathf.Max(0f, s.EndsAt - Sim.Now) : 0f; }

        /// <summary>The enemy can move again, for the moment; until Hold.</summary>
        public void Release() { if (!dry) Sim.Emit(EventType.ExecutionHold, Actor.Id, Enemy.Id, false); }
        public void Hold() { if (!dry) Sim.Emit(EventType.ExecutionHold, Actor.Id, Enemy.Id, true); }

        /// <summary>Bring 'def''s SummonUnit in at 'at', held for the execution; 'arrived' runs once it is there (next tick at the latest).</summary>
        public void Summon(Vector3 at, System.Action<Unit> arrived)
        {
            if (dry) return;
            Sim.SpawnUnit(Def.SummonUnit, Actor.Team, at, Actor, null, m => { system.Stage(m); arrived(m); });
        }

        /// <summary>The user's own SummonUnit already on the field (null: none).</summary>
        public Unit Summoned()
        {
            foreach (var u in Sim.State.Units)
            {
                var s = u.GetState<SummonedState>();
                if (u.IsAlive && u.Definition == Def.SummonUnit && s != null && s.SummonerId == Actor.Id && u.GetState<StagedState>() != null) return u;
            }
            return null;
        }

        // ------------------------------------------------------------------ blows and looks

        private string PoseId { get { return Def.LinkedAction != null ? Def.LinkedAction.Id : Def.Id; } }

        /// <summary>The user draws back for a blow 'seconds' away. No windup is shown.</summary>
        public float Pose(float seconds)
        {
            if (dry) return seconds;
            Sim.Emit(EventType.ExecutionPose, Actor.Id, Enemy.Id, new ExecutionPoseInfo { ActionId = Def.Id, PoseId = PoseId, Seconds = seconds });
            return seconds;
        }

        /// <summary>One of the part's hits lands on the enemy, for its split of the Share. 'silent': a projectile or blast already shows it.</summary>
        public void Strike(ImpactType impact = ImpactType.Light, bool silent = false, Unit by = null)
        {
            if (dry) { Hits++; return; }
            Sim.Emit(EventType.ExecutionStrike, (by ?? Actor).Id, Enemy.Id, new ExecutionStrikeInfo { ActionId = Def.Id, PoseId = PoseId, Impact = impact, From = (by ?? Actor).Position, Silent = silent });
            system.Hit(this, Def, impact);
        }

        /// <summary>A projectile from the user curves out to 'side' of the straight way and hits the enemy 'seconds' later.</summary>
        public void Shoot(float seconds, Vector3 side)
        {
            Vector3 from = Chest + Toward * 0.5f, to = EnemyChest;
            if (!dry) Sim.Projectiles.Show(Actor, Def, new LeapArc { From = from, Control = (from + to) * 0.5f + side * 2f, To = to, Seconds = seconds }, Enemy.Id);
            After(seconds, () => Strike(ImpactType.Light, true));
        }

        public void Fx(string kind, Vector3 center, float radius, Unit by = null) { if (!dry) Sim.EmitFx(by ?? Actor, Enemy, kind, Def, center, radius); }

        /// <summary>A blast for show: marked on the ground now, it goes off 'seconds' later.</summary>
        public void Blast(Vector3 center, float radius, float seconds)
        {
            if (dry) return;
            var info = new BlastInfo { Id = "execution_" + Actor.Id, ActionId = Def.Id, Center = center, Radius = radius, At = Sim.Now + seconds };
            Sim.Emit(EventType.BlastPending, Actor.Id, null, info);
            After(seconds, () => Sim.Emit(EventType.BlastDetonated, Actor.Id, null, info));
        }

        /// <summary>Do 'act' 'seconds' from now, alongside what follows.</summary>
        public void After(float seconds, System.Action act) { if (dry) act(); else system.After(seconds, act); }

        /// <summary>The finishing blow: the enemy dies.</summary>
        public void Kill() { if (!dry) system.Kill(this); }
    }
}
