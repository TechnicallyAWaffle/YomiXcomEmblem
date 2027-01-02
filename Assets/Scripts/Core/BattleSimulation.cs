using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Headless, deterministic, fixed-tick battle simulation. Pure C#.
    ///
    /// Loop: RunUntilDecision() advances ticks until a player unit needs input
    /// (or the battle ends), appending events to Timeline. The caller plays that
    /// stretch back (slow motion), collects commands, submits them, and calls
    /// RunUntilDecision() again. Replays just re-play the finished Timeline.
    ///
    /// Actions that come due on the same tick resolve simultaneously: all effects
    /// are computed against a snapshot of dodge/block taken before any of them apply.
    /// </summary>
    public partial class BattleSimulation
    {
        public const float TickLength = 0.025f;
        public const float UnravelStunSeconds = 4f;
        public const float DashDuration = 0.2f;
        /// <summary>Seconds a dodge's dash takes (out of an attack's way; see DodgeTo).</summary>
        public const float DodgeDuration = 0.1f;
        public const float DisplaceDuration = 0.3f;
        public const float StandingGap = 0.2f;     // kept between bodies where units stop (see FreeSpotNear)
        private const float OverlapTolerance = 0.02f;   // bodies this little into each other are only touching (see SettleArrival)
        public const float SettleDuration = 0.2f;  // shuffle out of an overlap (see SettleOutOfBodies)
        /// <summary>
        /// Every "X per second" effect (strain recovery and Clear Mind's drain, heal and strain over time, domes' damage and
        /// strain, charge drain, per-second Etchings) applies in steps of this long: its rate times the step, one event each.
        /// RateTicks is the same in ticks.
        /// </summary>
        public const float RateStepSeconds = 0.25f;
        public const int RateTicks = 10;   // RateStepSeconds / TickLength
        public const float ChaseRepathSeconds = 0.3f;   // a melee chase re-plans its path toward the target this often
        public const float RangeTolerance = 1.15f;

        public readonly BattleState State;
        public readonly BattleTimeline Timeline;
        /// <summary>The rule numbers this battle plays by (BattleRules): its own copy, fixed for the whole battle.</summary>
        public readonly BattleRules Rules;
        public readonly TriggerBus Triggers = new TriggerBus();
        /// <summary>The hook points rule modules add to (RuleModules): the core runs them and never names their content.</summary>
        public readonly BattleHooks Hooks = new BattleHooks();
        public IVisibilityService Visibility;
        public IPathService Paths;
        public IUnitAI EnemyAI;
        /// <summary>Plays the AI-controlled units on the player's side (Unit.AIControlled: Recollections of Self's Wraiths), by their
        /// AIProfile, apart from EnemyAI (which a scripted battle may replace to hold the enemies still).</summary>
        public IUnitAI AllyAI = new AIRouter();
        /// <summary>Plays every Maddened unit (Madness), whichever side it is on: its basic attack on the nearest enemy, or the one MADNESS lends it.</summary>
        public IUnitAI MaddenedAI = new MaddenedAI();
        /// <summary>A player unit was given an order (SubmitCommand), or a walk was stopped (CancelMove): for watchers such as the tutorial.</summary>
        public event System.Action<UnitCommand> CommandSubmitted;
        public event System.Action<Unit> MoveCancelled;
        public event System.Action<Unit> WaitStopped;   // a held Focus stopped early from the stop menu (StopWait)
        // ------------------------------------------------------------------ battle settings (BattleFlag)
        // Per-battle switches the encounter, the tutorial, a prediction or the dev menu set, before or during the battle.
        // Every change goes through SetFlag, which journals it, so a fork or a saved battle makes the same change at the same
        // point. The properties below read and set them by their old names.

        private readonly float[] flags = new float[System.Enum.GetValues(typeof(BattleFlag)).Length];

        public float Flag(BattleFlag flag) { return flags[(int)flag]; }

        /// <summary>Change a battle setting (journaled; nothing happens if it already has that value).</summary>
        public void SetFlag(BattleFlag flag, float value)
        {
            if (flags[(int)flag] == value) return;
            Recording(BattleCall.Flag(flag, value));
            try { flags[(int)flag] = value; }
            finally { EndRecording(); }
        }

        private bool On(BattleFlag flag) { return flags[(int)flag] != 0f; }
        private void Set(BattleFlag flag, bool on) { SetFlag(flag, on ? 1f : 0f); }

        /// <summary>
        /// A scripted battle (the tutorial): defeating every enemy does not end it, so more can arrive (SpawnUnit); it ends
        /// when the squad falls or FinishBattle is called.
        /// </summary>
        public bool HoldVictory { get { return On(BattleFlag.HoldVictory); } set { Set(BattleFlag.HoldVictory, value); } }
        /// <summary>Not won while scheduled reinforcements (ScheduleDrop, not the endless waves) are still to come (EncounterSpec.AwaitReinforcements).</summary>
        public bool AwaitReinforcements { get { return On(BattleFlag.AwaitReinforcements); } set { Set(BattleFlag.AwaitReinforcements, value); } }
        /// <summary>Damage to the player's units is dropped (hits still land: stuns, statuses and knockback still apply). Dev menu.</summary>
        public bool DevInvulnerablePlayers { get { return On(BattleFlag.DevInvulnerablePlayers); } set { Set(BattleFlag.DevInvulnerablePlayers, value); } }
        /// <summary>Any damage the player's units deal kills outright. Dev menu.</summary>
        public bool DevOneHitKills { get { return On(BattleFlag.DevOneHitKills); } set { Set(BattleFlag.DevOneHitKills, value); } }
        /// <summary>Scripted battles (the tutorial): the player's units dodge every attack that rolls to hit.</summary>
        public bool PlayersAlwaysDodge { get { return On(BattleFlag.PlayersAlwaysDodge); } set { Set(BattleFlag.PlayersAlwaysDodge, value); } }
        /// <summary>Scripted battles: damage can't take a player unit below this share of its max health (0 = off).</summary>
        public float PlayerHealthFloor { get { return Flag(BattleFlag.PlayerHealthFloor); } set { SetFlag(BattleFlag.PlayerHealthFloor, value); } }
        /// <summary>No unit rolls to dodge (a prediction: it shows what lands if nothing is dodged).</summary>
        public bool NoDodges { get { return On(BattleFlag.NoDodges); } set { Set(BattleFlag.NoDodges, value); } }
        /// <summary>Scripted battles (the tutorial): the enemy side's units stand still (they idle when they would decide), until
        /// it is set off again.</summary>
        public bool HoldEnemies { get { return On(BattleFlag.HoldEnemies); } set { Set(BattleFlag.HoldEnemies, value); } }

        /// <summary>The last enemy is never executed (a prediction: it shows what the order itself does).</summary>
        public bool NoExecutions { get { return On(BattleFlag.NoExecutions); } set { Set(BattleFlag.NoExecutions, value); } }

        /// <summary>Every hit that could land does, and none is critical by luck (a forecast: what an ability does if it connects).</summary>
        public bool HitsLand { get { return On(BattleFlag.HitsLand); } set { Set(BattleFlag.HitsLand, value); } }

        /// <summary>What a held enemy does when it would decide (HoldEnemies).</summary>
        private readonly IUnitAI heldAI = new IdleAI();

        public BattleOutcome Outcome { get; private set; }
        public float Now { get { return tick * TickLength; } }

        private long tick;
        private readonly System.Random rng;
        /// <summary>The battle's one random stream (subsystems draw from it in tick order, like the rest of the sim).</summary>
        internal System.Random Rng { get { return rng; } }

        /// <summary>Temperance, the ship over the map (TemperanceSystem).</summary>
        public readonly TemperanceSystem Temperance;
        /// <summary>Reinforcements dropping in, and endless waves (ReinforcementSystem).</summary>
        public readonly ReinforcementSystem Reinforcements;
        /// <summary>Projectiles in flight and emitters firing them (ProjectileSystem).</summary>
        public readonly ProjectileSystem Projectiles;
        /// <summary>Chains between units (TetherSystem).</summary>
        public readonly TetherSystem Tethers;
        /// <summary>Grabs and holds: Subjugate, Grasp and Impel (GrappleSystem).</summary>
        public readonly GrappleSystem Grapples;
        /// <summary>VOIDED units and Cross Beyond Thresholds (VoidSystem).</summary>
        public readonly VoidSystem Voids;
        /// <summary>Weakpoints opened on units and broken by hits (WeakpointSystem).</summary>
        public readonly WeakpointSystem Weakpoints;
        /// <summary>Shields held toward one side: Block's (GuardSystem).</summary>
        public readonly GuardSystem Guards;
        /// <summary>Moves made Transcended, on the ground and up to where there is no walking (TranscendedMoveSystem).</summary>
        public readonly TranscendedMoveSystem TranscendedMoves;
        /// <summary>Units that fly (FlightSystem).</summary>
        public readonly FlightSystem Flights;
        /// <summary>Walls raised on the field for a while (Obstruction: WallSystem).</summary>
        public readonly WallSystem Walls;
        /// <summary>Stitch's meld: units inside lifted ones (MeldSystem).</summary>
        public readonly MeldSystem Melds;
        /// <summary>Abilities units are lent for a while by another's (Lead's Follow, Locus of Attention's dash): GrantSystem.</summary>
        public readonly GrantSystem Grants;
        /// <summary>The orders each unit has waiting, and a plan's HASTE (PlanSystem).</summary>
        public readonly PlanSystem Plans;
        /// <summary>The squad finishing off the last enemy together (ExecutionSystem).</summary>
        public readonly ExecutionSystem Executions;
        /// <summary>The Schemas units hold and their abilities use up (SchemaSystem).</summary>
        public readonly SchemaSystem Schemas;
        private bool playerTurnOpen;   // true while the sim is paused on a player unit's turn (move-cancel window)
        private int deployCounter;
        private readonly Dictionary<string, int> serials = new Dictionary<string, int>();

        /// <summary>The next of a numbered kind of thing in this battle (1, 2, ...): for ids rules make up ("ghost").</summary>
        internal int NextSerial(string kind)
        {
            int n; serials.TryGetValue(kind, out n);
            serials[kind] = ++n;
            return n;
        }
        private int trapCounter;





        public TerrainMap Terrain { get { return State.Terrain; } }
        private readonly IStaticOcclusion staticOcclusion;

        /// <summary>Does the segment a-b run into cover or terrain: the level's static geometry, or a cover piece or wall
        /// (State.Occluders)? Bodies don't count. 'leaving': a cover piece 'a' is inside of doesn't count either (a shot fired
        /// from within it).</summary>
        public bool CoverBlocks(Vector3 a, Vector3 b, bool leaving = false)
        {
            if (staticOcclusion != null && staticOcclusion.IsBlocked(a, b)) return true;
            foreach (var o in State.Occluders)
                if (OcclusionMath.SegmentHitsCylinder(a, b, o.Position, o.Radius, o.Height) &&
                    !(leaving && OcclusionMath.SegmentHitsCylinder(a, a, o.Position, o.Radius, o.Height))) return true;
            return false;
        }
        private TerrainPaths terrainPaths;

        private readonly List<DecisionRequest> pendingDashes = new List<DecisionRequest>();
        private readonly List<ActionInstance> freeActions = new List<ActionInstance>();

        private struct CombatSnapshot { public float Dodge; public float Block; }

        private static readonly Vector3[] Directions8 =
        {
            new Vector3(0, 0, 1), new Vector3(0.7071f, 0, 0.7071f), new Vector3(1, 0, 0), new Vector3(0.7071f, 0, -0.7071f),
            new Vector3(0, 0, -1), new Vector3(-0.7071f, 0, -0.7071f), new Vector3(-1, 0, 0), new Vector3(-0.7071f, 0, 0.7071f),
        };

        public BattleSimulation(BattleState start, int seed, IStaticOcclusion staticOcclusion = null,
                                IPathService paths = null, IUnitAI enemyAI = null, BattleRules rules = null)
        {
            Rules = rules != null ? rules.Clone() : new BattleRules();
            Temperance = new TemperanceSystem(this);
            Reinforcements = new ReinforcementSystem(this);
            Projectiles = new ProjectileSystem(this);
            Tethers = new TetherSystem(this);
            Grapples = new GrappleSystem(this);
            Voids = new VoidSystem(this);
            Weakpoints = new WeakpointSystem(this);
            Guards = new GuardSystem(this);
            TranscendedMoves = new TranscendedMoveSystem(this);
            Flights = new FlightSystem(this);
            Walls = new WallSystem(this);
            Melds = new MeldSystem(this);
            Grants = new GrantSystem(this);
            Plans = new PlanSystem(this);
            Executions = new ExecutionSystem(this);
            Schemas = new SchemaSystem(this);
            Timeline = new BattleTimeline { InitialState = start.Clone() };
            State = start.Clone();
            if (State.Terrain == null) State.Terrain = Timeline.InitialState.Terrain = new TerrainMap();
            foreach (var u in State.Units) u.Position = Flights.Place(u, u.Position);   // everyone starts standing on the ground (or flying over it)
            foreach (var u in Timeline.InitialState.Units) { u.Position = Flights.Place(u, u.Position); u.HasteFalloff = Rules.HasteFalloff; }
            rng = new System.Random(seed);
            this.seed = seed;
            pathService = paths;   // kept for Fork
            this.staticOcclusion = staticOcclusion ?? new NoStaticOcclusion();
            Visibility = new SimVisibility(this.staticOcclusion, State) { Blocks = (a, b) => StormSeparates(a.Position, b.Position) };
            Paths = terrainPaths = new TerrainPaths(paths ?? new StraightLinePathService(), State.Terrain);
            EnemyAI = enemyAI ?? new AIRouter();   // each unit's AIProfile (UnitAIs), else BasicEnemyAI
            Outcome = BattleOutcome.InProgress;

            // Reactions, stances and passives subscribe to Triggers once per battle.
            foreach (var u in State.Units) AttachBehaviors(u);
            foreach (var module in RuleModules.All) module.Attach(this);   // passives, Etchings, bosses' and classes' rules
            // Hit while focusing: the count toward FocusDelay starts over.
            Triggers.Subscribe(TriggerType.DamageTaken, ctx => { if (ctx.Subject.FocusSince >= 0f) BreakFocus(ctx.Subject, true); });
            AddBuiltInHitRules();
            foreach (var u in State.Units) Arrive(u);
        }

        private readonly HashSet<ActionBehavior> attached = new HashSet<ActionBehavior>();

        /// <summary>The behaviors a unit's abilities use subscribe their reactions once per battle (a summon's too, on arrival),
        /// and it takes the statuses it comes onto the field with (UnitDefinition.StartingStatuses).</summary>
        internal void AttachBehaviors(Unit u)
        {
            u.HasteFalloff = Rules.HasteFalloff;
            if (u.Definition != null && u.Definition.StartingStatuses != null)
                foreach (var spec in u.Definition.StartingStatuses) if (spec != null) ApplyStatus(u, spec.Create(Now, u.Id, null), u);
            Hooks.UnitArriving.Run(this, u);   // rules that change a unit as it takes the field (Wex's guard)
            foreach (var def in u.Actions)
            {
                AttachBehavior(def);
                if (def != null) AttachBehavior(def.LinkedAction);   // Take Aim's Snipe, Retaliate's shot
                if (def != null) AttachBehavior(def.DivergedVersion);   // the Forsaken's other form of it
            }
            if (u.Definition != null) { AttachBehavior(u.Definition.DivergeAction); AttachBehavior(u.Definition.RegressAction); AttachBehavior(u.Definition.InsanityAction); AttachBehavior(u.Definition.ProximityAction); AttachBehavior(u.Definition.LastStandAction); AttachBehavior(u.Definition.LowHealthAction); }
        }

        private void AttachBehavior(ActionDefinition def)
        {
            if (def == null) return;
            var b = ActionBehaviors.Get(def.BehaviorId);
            if (attached.Add(b)) b.Attach(this);
        }

        /// <summary>A new unit takes the field mid-battle (a summon, a reinforcement): it joins the battle, its behaviors attach,
        /// UnitSpawned (credited to 'byId', if anyone's), and it arrives (Arrive).</summary>
        internal void EnterField(Unit u, string byId, UnitDefinition def)
        {
            State.Units.Add(u);
            AttachBehaviors(u);
            Emit(EventType.UnitSpawned, byId, u.Id, new SpawnInfo { Unit = u.Snapshot(), Definition = def });
            Arrive(u);
        }

        /// <summary>A unit takes the field (the start, or a summon arriving): abilities that start on cooldown go on it, and its
        /// always-on domes go up.</summary>
        private void Arrive(Unit u)
        {
            foreach (var def in u.Actions)
                if (def != null && def.StartsOnCooldown && def.Cooldown > 0f) u.CooldownReadyAt[def.Id] = Now + u.ActionStat(def, ActionStat.Cooldown);
            StartInnateAuras(u);
        }

        // ------------------------------------------------------------------ public API

        public Unit GetUnit(string id) { return id == null ? null : State.GetUnit(id); }

        /// <summary>Is 'u' out of the world (VOIDED: VoidSystem)? Nothing reaches it and it does nothing.</summary>
        public bool IsVoided(Unit u) { return u != null && u.GetState<VoidState>() != null; }

        /// <summary>May nothing stun, void or break open 'u' right now (the Inviolable hook: Split The Minds)?</summary>
        public bool IsInviolable(Unit u) { return u != null && Hooks.Inviolable.Count > 0 && Hooks.Inviolable.Run(this, new UnitCheck { Unit = u }).Result; }

        /// <summary>A dodge decision 'u' was to be asked for is dropped (it can't dash now).</summary>
        /// <summary>Has 'unitId' dodged with the way it dashes still to be picked?</summary>
        public bool AwaitsDodge(string unitId) { return pendingDashes.Exists(d => d.UnitId == unitId); }

        internal void DropDodgeDecision(Unit u) { pendingDashes.RemoveAll(d => d.UnitId == u.Id); }

        /// <summary>Appends an order to the unit's queue. Works for busy units too: queued orders start, in order,
        /// the moment the unit is ready. A queued order that turns out invalid clears the rest of that queue.</summary>
        public void SubmitCommand(UnitCommand cmd)
        {
            Recording(BattleCall.Submit(cmd));
            try
            {
            if (Executions.Running) return;   // the execution has everyone: no orders until it is over
            Plans.Enqueue(cmd);
            var u = GetUnit(cmd.UnitId);
            if (CommandSubmitted != null && u != null && u.Team == Team.Player && !u.AIControlled) CommandSubmitted(cmd);
            }
            finally { EndRecording(); }
        }

        /// <summary>End the battle now with 'outcome' (a scripted battle's end, HoldVictory). Nothing happens once it is over.</summary>
        public void FinishBattle(BattleOutcome outcome)
        {
            if (Outcome != BattleOutcome.InProgress || outcome == BattleOutcome.InProgress) return;
            Outcome = outcome;
            Emit(EventType.BattleEnd, null, null);
        }

        /// <summary>
        /// Can this player unit's walk be cancelled right now? Allowed only while the sim is paused on a friendly unit's turn.
        /// It costs nothing.
        /// </summary>
        public bool CanCancelMove(string unitId, out string reason)
        {
            reason = null;
            var u = GetUnit(unitId);
            if (u == null || !u.IsAlive || u.Team != Team.Player || u.AIControlled) { reason = "invalid unit"; return false; }   // AI-played summons aren't the player's to stop
            if (u.Phase != UnitPhase.Moving || u.Move == null) { reason = "not moving"; return false; }
            if (u.IsJumping) { reason = "mid-jump"; return false; }
            if (u.GetState<TranscendedMoveState>() != null) { reason = "a Transcended Move can't be stopped"; return false; }
            if (!playerTurnOpen) { reason = "only on a friendly unit's turn"; return false; }
            return true;
        }

        /// <summary>
        /// Can this player unit's stoppable Focus (UnitCommand.Stoppable: a held Focus) be stopped right now? Like a walk, only
        /// while the sim is paused on a friendly unit's turn.
        /// </summary>
        public bool CanStopWait(string unitId, out string reason)
        {
            reason = null;
            var u = GetUnit(unitId);
            if (u == null || !u.IsAlive || u.Team != Team.Player || u.AIControlled) { reason = "invalid unit"; return false; }
            if (u.Phase != UnitPhase.Recovery || !u.Waiting || !u.StoppableWait) { reason = "not focusing"; return false; }
            if (!playerTurnOpen) { reason = "only on a friendly unit's turn"; return false; }
            return true;
        }

        /// <summary>Ends the unit's stoppable Focus now (it is asked for orders next), for free; its run of Focus goes on, so
        /// Clear Mind is kept if the next order is Focus too. Clears its queue by default.</summary>
        public bool StopWait(string unitId, bool clearQueue = true)
        {
            Recording(BattleCall.Unit(BattleCallKind.StopWait, unitId, 0, clearQueue));
            try
            {
            string reason;
            if (!CanStopWait(unitId, out reason)) return false;
            var u = GetUnit(unitId);
            if (clearQueue) Plans.Drop(unitId);
            StopFocusNow(u);
            return true;
            }
            finally { EndRecording(); }
        }

        /// <summary>The unit's Focus ends now (it is asked for orders next): StopWait, or a stopped plan (PlanSystem.Stop).</summary>
        internal void StopFocusNow(Unit u)
        {
            u.StoppableWait = false;
            EndRecoveryNow(u);
            if (WaitStopped != null) WaitStopped(u);
        }

        /// <summary>Is the battle held on a friendly unit's turn (an Action decision), when the player may stop its units' orders?</summary>
        internal bool PlayerTurnOpen { get { return playerTurnOpen; } }

        /// <summary>Stops the unit where it stands (it becomes ready for new orders), for free. Clears its queue by default.</summary>
        public bool CancelMove(string unitId, bool clearQueue = true)
        {
            Recording(BattleCall.Unit(BattleCallKind.CancelMove, unitId, 0, clearQueue));
            try
            {
            string reason;
            if (!CanCancelMove(unitId, out reason)) return false;
            var u = GetUnit(unitId);
            if (clearQueue) Plans.Drop(unitId);
            EndMove(u);
            if (MoveCancelled != null) MoveCancelled(u);
            return true;
            }
            finally { EndRecording(); }
        }

        public void SubmitDodgeDash(string unitId, int direction8)
        {
            Recording(BattleCall.Unit(BattleCallKind.SubmitDodgeDash, unitId, direction8));
            try
            {
            int idx = pendingDashes.FindIndex(d => d.UnitId == unitId);
            if (idx < 0) return;
            pendingDashes.RemoveAt(idx);
            var unit = GetUnit(unitId);
            if (unit != null && unit.IsAlive) ExecuteDash(unit, direction8);
            }
            finally { EndRecording(); }
        }

        /// <summary>Dash toward any point: stops there if it is within dash range, otherwise goes the full range that way. A
        /// dodge always moves: a point it can't get anywhere toward (its own spot) dashes the best way instead.</summary>
        public void SubmitDodgeDashTo(string unitId, Vector3 point)
        {
            Recording(BattleCall.At(BattleCallKind.SubmitDodgeDashTo, unitId, point));
            try
            {
            int idx = pendingDashes.FindIndex(d => d.UnitId == unitId);
            if (idx < 0) return;
            var d = pendingDashes[idx];
            pendingDashes.RemoveAt(idx);
            var unit = GetUnit(unitId);
            if (unit == null || !unit.IsAlive) return;
            Vector3 lane, to = DashDestination(unit, point, false, out lane);
            if ((to - unit.Position).sqrMagnitude <= 0.25f) { ExecuteDash(unit, BestDashDirection(unit, GetUnit(d.AttackerId))); return; }
            DodgeTo(unit, to, lane);
            }
            finally { EndRecording(); }
        }

        /// <summary>The Dash ability: slide toward 'point' like a dodge (same speed and reach), or Transcended: further and
        /// much faster. Doesn't touch a windup.</summary>
        public void DashUnitTo(Unit unit, Vector3 point, bool transcended = false)
        {
            if (!unit.IsAlive || unit.IsRooted) return;
            Vector3 lane, to = DashDestination(unit, point, transcended, out lane);
            if ((to - unit.Position).sqrMagnitude <= 1e-4f) return;
            var dash = Hooks.Dashing.Run(this, new Dashing { Unit = unit, To = to, Transcended = transcended });
            if (dash.Blink) { TeleportUnit(unit, to, unit); return; }   // a blink (Acceleration Bypass)
            Relocate(unit, to, DashSeconds(transcended, dash.Speedup), false, null, lane);
        }

        /// <summary>How long a dash takes: DashDuration (Transcended: the rules' TranscendDashSeconds), divided by its speedup.</summary>
        public float DashSeconds(bool transcended, float speedup = 1f) { return (transcended ? Rules.TranscendDashSeconds : DashDuration) / Mathf.Max(1e-3f, speedup); }

        /// <summary>How far the unit's Dash (and its dodge dashes) reach: its dash distance, with the Dash ability's Range
        /// modifiers on it (Unit.RangeOf), further Transcended.</summary>
        public float DashReach(Unit unit, bool transcended = false)
        {
            var dash = unit.DashAction();
            float reach = dash != null ? unit.RangeOf(dash) : unit.DashDistanceNow();
            return reach * (transcended ? Rules.TranscendDashDistanceMult : 1f);
        }

        /// <summary>Where a dash toward 'point' lands: capped at the unit's dash distance and clamped to walkable space.</summary>
        public Vector3 DashDestination(Unit unit, Vector3 point, bool transcended = false)
        {
            Vector3 lane;
            return DashDestination(unit, point, transcended, out lane);
        }

        /// <summary>'lane': where the way there is clear from (Relocate's phaseFrom): the unit's spot, or a step beside it.</summary>
        private Vector3 DashDestination(Unit unit, Vector3 point, bool transcended, out Vector3 lane)
        {
            Vector3 d = point - unit.Position; d.y = 0f;
            float max = DashReach(unit, transcended);
            if (d.magnitude > max) d = d.normalized * max;
            return SlipPast(unit.Position, d, out lane);
        }

        /// <summary>
        /// Where a dash from 'from' along 'd' ends. One that only clips a wall, a corner or a ledge beside it slips past: if it
        /// gets further from a step to one side (up to BattleRules.DashForgiveness, the shortest that will do), it goes the way
        /// it would from there. One that runs straight into something stops at it, as ever.
        /// </summary>
        private Vector3 SlipPast(Vector3 from, Vector3 d, out Vector3 lane)
        {
            const int steps = 3;
            const float worthIt = 0.3f;
            lane = from;
            Vector3 best = Paths.ClampDash(from, from + d);
            float want = d.magnitude;
            if (want < 0.1f || Rules.DashForgiveness <= 0f) return best;
            Vector3 dir = d / want, across = new Vector3(dir.z, 0f, -dir.x);
            float far = Vector3.Dot(best - from, dir);
            for (int i = 1; i <= steps && far < want - 0.05f; i++)
                foreach (float side in new[] { 1f, -1f })
                {
                    Vector3 beside = from + across * (side * Rules.DashForgiveness * i / steps), at = Paths.ClampDash(from, beside);
                    if (FlatDistance(at, beside) > 0.05f) continue;   // no room on that side
                    Vector3 end = Paths.ClampDash(at, at + d);
                    float gets = Vector3.Dot(end - from, dir);
                    if (gets < far + worthIt) continue;
                    far = gets; best = end; lane = at;
                }
            return best;
        }


        /// <summary>How much less 'chooser' wants 'target' than its distance or worth says: 1, or 1 + SquadTargetPreference
        /// for an enemy weighing a unit that isn't the squad's. Divide a target's value by it, multiply its distance.</summary>
        /// A TAUNTED chooser (StatusFlags.Taunted) wants only its taunter while that one can be fought: everyone else counts as
        /// TauntWeight times farther (or worth that much less), the taunter as that much nearer.
        public float TargetWeight(Unit chooser, Unit target)
        {
            float w = chooser != null && target != null && chooser.Team == Team.Enemy && target.Team != Team.Player ? 1f + Rules.SquadTargetPreference : 1f;
            var taunter = TaunterOf(chooser);
            if (taunter != null && target != null) w = target == taunter ? w / TauntWeight : w * TauntWeight;
            return w;
        }

        /// <summary>How strongly a TAUNT pulls its holder's targeting (TargetWeight).</summary>
        public const float TauntWeight = 1000f;

        /// <summary>The unit that TAUNTED 'u' (StatusFlags.Taunted), while it is alive and on another side; else null.</summary>
        public Unit TaunterOf(Unit u)
        {
            if (u == null || u.Statuses.Count == 0) return null;
            foreach (var s in u.Statuses)
            {
                if (!s.Has(StatusFlags.Taunted)) continue;
                var t = GetUnit(s.SourceId);
                if (t != null && t.IsAlive && t.Team != u.Team && IsTargetableBy(t, u)) return t;
            }
            return null;
        }

        /// <summary>How 'def' would land for 'u' now: Heavy while a status makes its damaging abilities so (StatusFlags.HeavyAbilities:
        /// DENSITY), else the ability's own impact. What the order panel shows.</summary>
        public ImpactType ImpactOf(Unit u, ActionDefinition def)
        {
            if (def == null) return ImpactType.Light;
            if (u != null && u.HasFlag(StatusFlags.HeavyAbilities) && u.ActionStat(def, ActionStat.Damage) > 0f) return ImpactType.Heavy;
            return def.Impact;
        }

        /// <summary>The nearest unit 'unit' can target (TargetWeight: an enemy counts a non-squad unit as farther).</summary>
        public Unit NearestEnemy(Unit unit)
        {
            Unit best = null;
            float bestDist = float.MaxValue;
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || u.Team == unit.Team || !IsTargetableBy(u, unit)) continue;
                float d = Vector3.Distance(unit.Position, u.Position) * TargetWeight(unit, u);
                if (d < bestDist) { bestDist = d; best = u; }
            }
            return best;
        }

        /// <summary>Index 0-7 of the dash direction that moves 'unit' furthest from 'threat'.</summary>
        public int BestDashDirection(Unit unit, Unit threat) { return BestDashDirection(unit, threat != null ? threat.Position : unit.Position - Vector3.forward); }

        /// <summary>The 8-way direction most directly away from 'threat' (a point).</summary>
        public int BestDashDirection(Unit unit, Vector3 threat)
        {
            Vector3 away = (unit.Position - threat);
            away.y = 0f;
            away = away.normalized;
            int best = 0;
            float bestDot = float.MinValue;
            for (int i = 0; i < Directions8.Length; i++)
            {
                float dot = Vector3.Dot(away, Directions8[i]);
                if (dot > bestDot) { bestDot = dot; best = i; }
            }
            return best;
        }

        /// <summary>Resources (cooldown, strain, health, required status) plus target validity, range and (for ranged) line of sight.
        /// checkResources = false previews a later queued order, whose resources are only known when it starts.</summary>
        public bool CanUse(Unit actor, ActionDefinition def, Unit target, out string reason, bool checkResources = true, bool transcend = false)
        {
            using (Schemas.Judge(actor, def, transcend)) return CanUseNow(actor, def, target, out reason, checkResources, transcend);
        }

        private bool CanUseNow(Unit actor, ActionDefinition def, Unit target, out string reason, bool checkResources, bool transcend)
        {
            reason = null;
            if (checkResources && !CanAfford(actor, def, out reason, target != null ? target.Id : null, transcend)) return false;
            if (def.Targeting == TargetType.Enemy)
            {
                if (target == null || !target.IsAlive || (target.Team == actor.Team && target.Id != FrenzyTargetOf(actor))) { reason = "invalid target"; return false; }   // Madness Spills Forth strikes whoever it went for
                if (!IsTargetableBy(target, actor)) { reason = "target hidden"; return false; }
                if (Vector3.Distance(actor.Position, target.Position) > actor.ActionStat(def, ActionStat.Range)) { reason = "out of range"; return false; }
                if (def.IsRanged && !def.PiercesTerrain && !Visibility.HasLineOfSight(actor, target)) { reason = "no line of sight"; return false; }
            }
            else if (def.Targeting == TargetType.Ally || def.Targeting == TargetType.AnyUnit)
            {
                if (target == null || !target.IsAlive) { reason = "invalid target"; return false; }
                if (def.Targeting == TargetType.Ally && !AllyTargetable(actor, target)) { reason = "invalid target"; return false; }
                if (def.CannotTargetSelf && target.Id == actor.Id) { reason = "can't target yourself"; return false; }
                if (!IsTargetableBy(target, actor)) { reason = "target hidden"; return false; }
                if (Vector3.Distance(actor.Position, target.Position) > actor.ActionStat(def, ActionStat.Range)) { reason = "out of range"; return false; }
                if (def.Targeting == TargetType.AnyUnit && def.IsRanged && !HasSightOf(actor, def, target)) { reason = "no line of sight"; return false; }
            }
            return true;
        }

        /// <summary>The unit a Maddened Forsaken is striking (Madness Spills Forth: an ally may be it), or null.</summary>
        private static string FrenzyTargetOf(Unit u) { var p = u.GetState<PsycheState>(); return p != null ? p.FrenzyTargetId : null; }

        /// <summary>Cooldown, strain, health and required-status checks only (no target). Drives greyed-out ability buttons.</summary>
        public bool CanAfford(Unit actor, ActionDefinition def, out string reason, string targetId = null, bool transcend = false)
        {
            reason = null;
            float readyAt;
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            if (actor.CooldownReadyAt.TryGetValue(def.Id, out readyAt) && readyAt > Now && !behavior.IgnoresCooldown(this, actor, def, targetId) && !RecastOpenFor(actor, def)) { reason = "cooldown"; return false; }
            if (def.HealthCost > 0f && actor.Health <= actor.ActionStat(def, ActionStat.HealthCost) + 1e-4f) { reason = "not enough health"; return false; }
            if (def.RequiresLink && !LinkedOpenFor(actor, def)) { reason = "only straight after the ability linking to it"; return false; }
            var required = def.RequiredStatuses();
            if (required.Length > 0 && !System.Array.Exists(required, actor.HasStatus)) { reason = "needs " + string.Join(" or ", required); return false; }
            // Tied to a target (RequiredStatusOnTarget): only at the unit the opener hit. With no target given, the button shows it ready.
            if (required.Length > 0 && def.RequiredStatusOnTarget && targetId != null && !actor.Statuses.Exists(s => System.Array.IndexOf(required, s.Id) >= 0 && s.TargetId == targetId)) { reason = "only at the unit it followed up on"; return false; }
            var forbidding = actor.StatusForbidding(def.Id);
            if (forbidding != null) { reason = "not during " + forbidding.Id.Replace('_', ' '); return false; }
            if (def.InnatePassive) { reason = "always on"; return false; }
            reason = behavior.Unusable(this, actor, def, targetId);   // the ability's own rules (no NEMESIS, not that target)
            if (reason != null) return false;
            if (def.Form != FormLock.Any && (def.Form == FormLock.Diverged) != actor.HasStatus(StatusIds.Diverged)) { reason = def.Form == FormLock.Diverged ? "Diverged form only" : "Composed form only"; return false; }
            float strain = StrainCostOf(actor, def, targetId, transcend);
            if (strain > 0f && actor.Strain + strain > actor.MaxStrain + 1e-4f && !def.UnravelsOverMaxStrain)
            {
                // Block may go past max (its behavior says so); rules may forbid it or allow others (StrainLimit).
                var limit = Hooks.StrainLimit.Run(this, new StrainLimit { Unit = actor, Def = def, Cost = strain, Overflows = behavior.AllowsStrainOverflow });
                if (!limit.Overflows && !limit.PastMaxAllowed) { reason = "too much strain"; return false; }
            }
            return true;
        }


        /// <summary>Strain for using 'def', plus its TranscendStrain when Transcended (and it can be). A cost (not relief) is
        /// scaled by the actor's statuses (Wrath makes it free).</summary>
        public float StrainCostOf(Unit actor, ActionDefinition def, string targetId = null, bool transcend = false)
        {
            float cost = ActionBehaviors.Get(def.BehaviorId).StrainCost(this, actor, def, targetId) + (transcend && actor.CanTranscend(def) ? actor.TranscendStrainOf(def) : 0f)
                         + RecastStrainOf(actor, def);   // Incessant's recast
            return cost > 0f ? cost * actor.StrainCostMult() : cost;
        }

        /// <summary>How long 'u' focuses before it enters Clear Mind (FocusDelay, with its FocusDelay modifiers: Mantra of Focus).</summary>
        public float FocusDelayOf(Unit u) { return Mathf.Max(Mathf.Min(Rules.MinFocusDelay, Rules.FocusDelay), u.Stat(StatId.FocusDelay, Rules.FocusDelay)); }

        /// <summary>Strain 'u' sheds per second while in Clear Mind (FocusStrainPerSecond, with its modifiers).</summary>
        public float FocusStrainOf(Unit u) { return Mathf.Max(0f, u.Stat(StatId.FocusStrainRelief, Rules.FocusStrainPerSecond)); }

        /// <summary>Can 'u' shed strain by Focusing? Not a Makina, nor a unit that can't Focus (they only wait).</summary>
        public bool CanFocus(Unit u) { return !u.IsMakina && (u.Definition == null || !u.Definition.CannotFocus); }

        /// <summary>Seconds of Focus until 'u' has no strain left, from where it is (the rest of its FocusDelay, then Clear Mind).
        /// 0: it has none, or can't Focus it off.</summary>
        public float RestSeconds(Unit u)
        {
            float rate = FocusStrainOf(u);
            if (u.Strain <= 0f || rate <= 0f || !CanFocus(u)) return 0f;
            float delay = u.HasStatus(StatusIds.ClearMind) ? 0f : u.FocusSince < 0f ? FocusDelayOf(u) : Mathf.Max(0f, FocusDelayOf(u) - (Now - u.FocusSince));
            return delay + u.Strain / rate;
        }


        /// <summary>Seconds 'def' would wind up for if 'actor' started it now: its behavior's windup (Flowing Death shortens with
        /// stacks) at the actor's action speed.</summary>
        public float WindupOf(Unit actor, ActionDefinition def)
        {
            return ActionBehaviors.Get(def.BehaviorId).WindupSeconds(this, actor, def) / actor.EffectiveActionSpeed();
        }

        /// <summary>Seconds from starting 'def' to it landing: its windup, then its channel if that comes first.</summary>
        public float LandsIn(Unit actor, ActionDefinition def) { return WindupOf(actor, def) + (def.LandsAfterChannel ? def.ChannelSeconds : 0f); }

        /// <summary>Seconds a new walk along 'path' takes the unit: ground distance at its speed now (building up from what its last
        /// walk left it: WalkRamp), plus any jumps.</summary>
        public float MoveSeconds(Unit unit, List<Vector3> path)
        {
            float built = MomentumOf(unit);
            if (unit.IsFlyer) return MoveRamp.SecondsToCover(unit.EffectiveMoveSpeed(), built, FlightSystem.Length(path));
            float length = 0f;
            for (int i = 1; i < path.Count; i++) length += FlatDistance(path[i - 1], path[i]);
            return MoveRamp.SecondsToCover(unit.EffectiveMoveSpeed(), built, length) + Terrain.JumpSecondsAlong(path);
        }

        /// <summary>Hidden (untargetable) units can't be targeted or hit by the other team.</summary>
        public bool IsTargetableBy(Unit target, Unit actor) { return target.Team == actor.Team || !target.IsHidden; }

        /// <summary>Can the actor see this unit to target it with 'def'? Abilities that pierce terrain don't need to.</summary>
        /// <summary>Can an ally-targeted ability of 'actor' go on 'target': its own side's units, and neutral ones (Team.Rogue).</summary>
        public static bool AllyTargetable(Unit actor, Unit target)
        {
            return actor != null && target != null && (target.Team == actor.Team || (target.Team == Team.Rogue && actor.Team != Team.Rogue));
        }

        public bool HasSightOf(Unit actor, ActionDefinition def, Unit target)
        {
            return (def != null && def.PiercesTerrain) || target.Id == actor.Id || Visibility.HasLineOfSight(actor, target);
        }

        /// <summary>Standing at least HighGroundMinHeight above the target.</summary>
        public bool HasHighGround(Unit attacker, Unit target) { return attacker.Position.y - target.Position.y >= Rules.HighGroundMinHeight - 1e-3f; }

        /// <summary>Extra hit chance this attack gets from height: HighGroundAccuracyBonus for a ranged one from high ground.</summary>
        public float HeightAccuracyBonus(Unit attacker, Unit target, ActionDefinition def)
        {
            return def != null && def.IsRanged && HasHighGround(attacker, target) ? Rules.HighGroundAccuracyBonus : 0f;
        }

        internal static float FlatDistance(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        /// <summary>Range, sight and targetability only: can this action land on that unit from where the actor stands?
        /// For reactions that skip cooldown/cost (Take Aim's snipe, Retaliate's shot, Final Cut's follow-up).</summary>
        public bool InReach(Unit actor, ActionDefinition def, Unit target)
        {
            string reason;
            return CanUse(actor, def, target, out reason, false);
        }

        /// <summary>As a dash up to 'target' lands (its windup is over): does it still go? The target was in range as it set out;
        /// one that has moved off since is still caught, as Phantom Strike's is. Not one that fell, hid or changed sides.</summary>
        public bool DashStillGoes(Unit actor, ActionDefinition def, Unit target)
        {
            string reason;
            return target != null && target.IsAlive && (CanUse(actor, def, target, out reason, false) || reason == "out of range");
        }

        public IEnumerable<Unit> EnemiesOf(Unit unit)
        {
            foreach (var u in State.Units)
                if (u.IsAlive && u.Team != unit.Team && IsTargetableBy(u, unit)) yield return u;
        }


        /// <summary>
        /// Height of a ranged Line attack 'along' metres out: a straight line from the actor's feet through the aimed point,
        /// carried on at the same slope past it. So a line aimed onto a ledge tilts up toward it (and keeps climbing), one
        /// aimed down from a ledge tilts down, and one aimed along the ground stays level.
        /// </summary>
        public static float LineHeightAt(Vector3 origin, Vector3 targetPos, float along)
        {
            float aimDist = FlatDistance(origin, targetPos);
            if (aimDist < 1e-3f) return targetPos.y;
            return origin.y + (targetPos.y - origin.y) * (along / aimDist);
        }

        /// <summary>Enemies of the actor caught in the definition's area (see AreaAttackBehavior).</summary>
        /// circleAtTarget: a circle centred on targetPos whatever the targeting (Split Apart The Sky smites around a unit it
        /// aims at); otherwise only ground-targeted circles are, and the rest are around the actor.
        public List<Unit> UnitsInArea(Unit actor, ActionDefinition def, Vector3 targetPos, bool circleAtTarget = false)
        {
            var hits = new List<Unit>();
            foreach (var u in EnemiesOf(actor))
                if (AreaCatches(actor, def, targetPos, u.Position, u.BodyRadius, u.BodyHeight, circleAtTarget)) hits.Add(u);
            return hits;
        }

        /// <summary>
        /// Would the definition's area (as UnitsInArea lays it out) catch a body of 'bodyRadius' and 'bodyHeight' standing at
        /// 'p'? Asked of a unit where it stands, or of a spot it might move to (an enemy getting out of the way: Hazard).
        /// </summary>
        public bool AreaCatches(Unit actor, ActionDefinition def, Vector3 targetPos, Vector3 p, float bodyRadius, float bodyHeight, bool circleAtTarget = false)
        {
            Vector3 origin = actor.Position;
            Vector3 dir = targetPos - origin; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            if (def.Shape == AreaShape.Line)
            {
                Vector3 v = p - origin; v.y = 0f;
                float along = Vector3.Dot(v, dir);
                float side = (v - dir * along).magnitude;
                if (along < -bodyRadius || along > actor.ActionStat(def, ActionStat.Range) + bodyRadius || side > def.LineWidth / 2f + bodyRadius) return false;
                // Ranged lines (spells, projectiles) fly at the aimed elevation; a melee sweep catches anyone in reach.
                float h = def.IsRanged ? LineHeightAt(origin, targetPos, along) : p.y;
                return h >= p.y - Rules.LineReachDown && h <= p.y + bodyHeight * Rules.LineReachUp;
            }
            if (def.Shape == AreaShape.Cone)
            {
                // From the user toward the aimed point: within reach, and within half the cone's angle of that line.
                Vector3 v = p - origin; v.y = 0f;
                float d = v.magnitude;
                if (d > actor.ActionStat(def, ActionStat.AreaRadius) + bodyRadius) return false;
                return d <= bodyRadius + 0.05f || Vector3.Angle(dir, v) <= def.ConeAngle / 2f + Mathf.Asin(Mathf.Clamp01(bodyRadius / d)) * Mathf.Rad2Deg;
            }
            Vector3 center = circleAtTarget || def.Targeting == TargetType.Position ? targetPos : origin;
            Vector3 c = p - center; c.y = 0f;
            return c.magnitude <= actor.ActionStat(def, ActionStat.AreaRadius) + bodyRadius;
        }

        /// <summary>Grant an immediate reaction action (Retaliate's free shot, a Snipe from Take Aim...).
        /// It runs alongside the actor's normal state: it does not require or change the actor's phase.</summary>
        /// <param name="duringChannel">It is the channel's own reaction (a channel that fires reactions): allowed while channeling.</param>
        /// <param name="heavy">Its hits are Heavy impacts, whatever the ability's own (Take Aim's shots).</param>
        /// <param name="schemas">The Schemas its hits have; null: those of the ability it is the LinkedAction of.</param>
        public ActionInstance QueueFreeAction(Unit actor, ActionDefinition def, string targetId, float windupOverride = -1f, float damageMultiplier = 1f, bool duringChannel = false,
                                              bool heavy = false, List<SchemaDefinition> schemas = null)
        {
            if (!actor.IsAlive || (actor.Phase == UnitPhase.Channeling && !duringChannel)) return null;   // a channel allows nothing else, reactions included
            var behavior = ActionBehaviors.Get(def.BehaviorId);
            float windup = windupOverride >= 0f ? windupOverride : actor.ActionStat(def, ActionStat.Windup) / actor.EffectiveActionSpeed() + (def.LandsAfterChannel ? def.ChannelSeconds : 0f);   // no channel of its own: it just takes as long
            var inst = new ActionInstance
            {
                Actor = actor, Definition = def, Behavior = behavior, TargetUnitId = targetId,
                StartedAt = Now, ResolveAt = Now + windup, IsFree = true, DamageMultiplier = damageMultiplier,
                MadeHeavy = heavy, Schemas = schemas ?? Schemas.ForReaction(actor, def),
            };
            freeActions.Add(inst);
            Emit(EventType.ActionStarted, actor.Id, targetId,
                new ActionStartedInfo { ActionId = def.Id, Windup = windup, Recovery = 0f, Free = true, Heavy = heavy, Range = actor.RangeOf(def), Radius = actor.ActionStat(def, ActionStat.AreaRadius) });
            return inst;
        }
    }
}
