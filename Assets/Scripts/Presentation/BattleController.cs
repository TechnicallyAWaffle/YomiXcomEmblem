using System.Collections;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Runs the battle loop:
    ///   simulate to the next decision point (instant) -> play that stretch back (real time by default, see PlaybackDirector.playbackSpeed) ->
    ///   hold the world and ask the player for orders -> repeat until the battle ends.
    /// After the battle, PlayReplay() re-plays the whole timeline at real-time speed.
    /// </summary>
    public class BattleController : MonoBehaviour, IBattleBound
    {
        private BattleServices services;

        /// <summary>Wired by the composition root (BattleScene). The input provider stays as set (an AI stand-in, say);
        /// without one it is the order panel.</summary>
        public void Bind(BattleServices s)
        {
            services = s;
            Context = s.Context;
            Director = s.Director;
            if (Input == null) Input = s.Orders;
        }

        public BattleContext Context;
        public PlaybackDirector Director;
        public PlayerInputProvider Input;
        public int Seed = 12345;

        [Header("Unity-backed services")]
        public bool UseUnityServices = true;
        [Tooltip("Layers of STATIC level geometry that blocks sight. Do not include unit layers.")]
        public LayerMask EnvironmentMask = ~0;

        public BattleSimulation Sim { get; private set; }

        /// <summary>Freedom's Embrace (a living unit with the freedoms_embrace passive): how far the order clock has run, 0..1,
        /// while the world is held for orders (0 otherwise). The screen distortion follows it.</summary>
        public float EmbraceProgress { get; private set; }
        /// <summary>Phase two (unbound_time): time creeps on while orders are given, at Rules.Deliverance.DecisionCreepRate.</summary>
        public bool TimeUnbound { get; private set; }
        public event System.Action<BattleOutcome> OnBattleFinished;
        /// <summary>A battle's simulation was just made, before it runs a single tick (a tutorial sets its rules here).</summary>
        public event System.Action<BattleSimulation> OnSimCreated;

        [Tooltip("Start as soon as the scene plays. Off when the campaign screens start it instead.")]
        public bool StartOnPlay = true;

        [Tooltip("A dodge: battle seconds before the strike over which time slows gradually to a stop (0: it stops at once).")]
        [Min(0f)] public float DodgeEaseSeconds = 0.5f;
        [Tooltip("Decisions answered without the player (a tutorial waiting out the squad's turns) don't stop the clock: the battle runs at most this many seconds ahead of what is shown, so playback never eases down for them.")]
        [Min(0.05f)] public float AutoAnswerLead = 0.5f;

        /// <summary>The unit about to dodge (the stretch now playing ends in its dodge, or its dodge is being ordered), or
        /// null. DodgeMoment darkens the screen and holds the camera on it.</summary>
        public string DodgingUnitId { get; private set; }
        /// <summary>The unit whose attack that dodge is from (null: none, or a blast of the world's).</summary>
        public string DodgeAttackerId { get; private set; }

        private void Start() { if (StartOnPlay) StartBattle(); }

        public void StartBattle()
        {
            var state = Context.BuildBattleState();
            IStaticOcclusion staticOcclusion; IPathService paths;
            Services(out staticOcclusion, out paths);
            var tuning = Resources.Load<BattleTuning>(BattleTuning.ResourceName);   // battle rule numbers (Tools > Combat Test > Tuning & Text)
            Sim = new BattleSimulation(state, Seed, staticOcclusion, paths, rules: tuning != null ? tuning.Rules : null);
            if (OnSimCreated != null) OnSimCreated(Sim);
            SetUpScene();
            StartCoroutine(BattleLoop());
        }

        /// <summary>
        /// Play a saved battle back (BattleRecord): its units are already placed (BattleLauncher.PlayRecord); the battle is made
        /// again from the record, its calls made in order to the end, and the whole timeline is played as a replay. Nothing
        /// is asked of the player, and the campaign isn't told (OnBattleFinished doesn't fire).
        /// </summary>
        public void PlayRecord(BattleRecord record, IContentResolver resolver)
        {
            StopAllCoroutines();
            var state = Context.BuildRecordedState(record, resolver);
            IStaticOcclusion staticOcclusion; IPathService paths;
            Services(out staticOcclusion, out paths);
            Sim = record.Replay(state, resolver, staticOcclusion, paths);
            SetUpScene();
            Director.PlayReplay(1f);
        }

        private void Services(out IStaticOcclusion staticOcclusion, out IPathService paths)
        {
            staticOcclusion = null;
            paths = null;
            if (!UseUnityServices) return;
            staticOcclusion = new PhysicsStaticOcclusion(EnvironmentMask);
            paths = new NavMeshPathService();
        }

        /// <summary>The battle's presentation pieces, bound to this battle, and the timeline loaded into the director.</summary>
        private void SetUpScene()
        {
            // The displays (distortion, dodge, replay controls, Temperance...) are on the battle root, bound by BattleScene.
            var s = services ?? new BattleServices();
            if (s.Summons != null) s.Summons.Bind(Director, Context);   // views for units that join mid-battle; before Load, so a reset clears them
            UiDeclutter.Set(false);   // every battle starts in the normal view, never the tactical one (Alt) left on from before
            Director.Load(Sim.Timeline, Context.Registry);
            foreach (var view in Context.Registry.Values) { view.Director = Director; view.Vfx = s.Vfx; }
        }

        // Freedom's Embrace: real seconds its order clock has run. Plain moves that run for less than
        // Rules.Deliverance.FreedomsEmbraceResetAfter before the next call for orders leave it running. Any other order starts it again the
        // moment it is given, however short (an ability, Block or a Dash whose targeting was just finished); so does a longer
        // move, or the clock running out. onlyMoves: every squad order given in the last hold was a Move.
        private float embraceClock;
        private bool onlyMoves;

        private void NoteOrder(UnitCommand cmd)
        {
            if (cmd.Type == CommandType.Move) return;
            onlyMoves = false;
            embraceClock = 0f;
        }

        private IEnumerator BattleLoop()
        {
            embraceClock = 0f;
            onlyMoves = true;
            Sim.CommandSubmitted += NoteOrder;
            while (true)
            {
                float ordersAt = Sim.Now;
                SimSegmentResult seg = Sim.RunUntilDecision();   // instant: no waiting on animation
                if (!onlyMoves || seg.Time - ordersAt >= Sim.Rules.Deliverance.FreedomsEmbraceResetAfter) embraceClock = 0f;
                onlyMoves = true;

                // A stretch ending in a dodge eases to its stop, the screen darkening on the dodger (DodgeMoment).
                var dodge = seg.End == SegmentEnd.DecisionNeeded && seg.Decisions != null ? seg.Decisions.Find(d => d.Kind == DecisionKind.DodgeDash) : null;
                DodgingUnitId = dodge != null ? dodge.UnitId : null;
                DodgeAttackerId = dodge != null ? dodge.AttackerId : null;
                // Every decision answered without the player (a tutorial waiting out the squad's turns): the clock plays on
                // through it, at full speed, the battle kept AutoAnswerLead ahead of what is shown instead of stopping there.
                if (dodge == null && seg.End == SegmentEnd.DecisionNeeded && Input != null && Input.TryAnswerAll(Sim, seg.Decisions))
                {
                    Director.PlayUntil(seg.Time);
                    yield return new WaitUntil(() => Director.ReachedTarget || Director.PlaybackClock >= seg.Time - AutoAnswerLead);
                    continue;
                }
                Director.PlayUntil(seg.Time, dodge != null ? DodgeEaseSeconds : 0f);   // present that stretch at playbackSpeed
                yield return new WaitUntil(() => Director.ReachedTarget);

                if (seg.End == SegmentEnd.BattleOver) break;
                if (seg.End != SegmentEnd.DecisionNeeded) continue;

                bool done = false;
                Input.RequestDecisions(Sim, seg.Decisions, () => done = true);
                yield return HoldForOrders(seg, () => done);
                DodgingUnitId = null;
                DodgeAttackerId = null;
                EmbraceProgress = 0f;
                if (!done) Input.CancelDecisions();   // ended from outside (the dev menu), or taken by Freedom's Embrace: the next segment plays on
            }

            Sim.CommandSubmitted -= NoteOrder;
            Director.ReleaseTimescale();   // results screen runs at normal engine time
            if (OnBattleFinished != null) OnBattleFinished(Sim.Outcome);
        }

        /// <summary>
        /// The world held for orders until they are in. With Freedom's Embrace on the field the hold has a real-time clock
        /// (Rules.Deliverance.FreedomsEmbraceSeconds), carried over from the last hold when the orders since were
        /// only moves that ran under Rules.Deliverance.FreedomsEmbraceResetAfter: when it runs out, the orders are dropped and the boss takes the moment
        /// (UnleashFreedomsEmbrace). With time unbound (phase two) it isn't held at all: it creeps on at Rules.Deliverance.DecisionCreepRate
        /// (a flat share of normal speed), played as it goes, while every decision is an order (a dodge's direction still holds it).
        /// </summary>
        private IEnumerator HoldForOrders(SimSegmentResult seg, System.Func<bool> done)
        {
            bool canCreep = seg.Decisions != null && seg.Decisions.TrueForAll(d => d.Kind == DecisionKind.Action);
            while (!done() && Sim.Outcome == BattleOutcome.InProgress)
            {
                yield return null;
                FollowDodge(seg);
                if (Director.Paused) continue;   // a tutorial popup being read stops every clock
                var embrace = DeliverancePassives.FreedomsEmbraceHolder(Sim);
                if (embrace != null) embraceClock += Time.unscaledDeltaTime;
                EmbraceProgress = embrace != null ? Mathf.Clamp01(embraceClock / Mathf.Max(0.1f, Sim.Rules.Deliverance.FreedomsEmbraceSeconds)) : 0f;
                if (embrace != null && embraceClock >= Sim.Rules.Deliverance.FreedomsEmbraceSeconds && !done())
                {
                    embraceClock = 0f;
                    DeliverancePassives.UnleashFreedomsEmbrace(Sim, embrace);
                    yield break;   // the loop drops the orders and plays on
                }
                TimeUnbound = DeliverancePassives.DecisionCreepActive(Sim);
                if (TimeUnbound && canCreep && !Director.InBranch)   // not under a prediction (it plays a branch on the views)
                {
                    float rate = Sim.Rules.Deliverance.DecisionCreepRate;
                    Sim.CreepWhileDeciding(Time.unscaledDeltaTime * rate);
                    Director.CreepTo(Sim.Now, rate);
                }
            }
        }

        /// <summary>The dodge being ordered now: the next one still to answer, or none once each has its dash (the others' orders
        /// may still be coming in, with the clock held).</summary>
        private void FollowDodge(SimSegmentResult seg)
        {
            if (DodgingUnitId == null || Sim.AwaitsDodge(DodgingUnitId)) return;
            var next = seg.Decisions.Find(d => d.Kind == DecisionKind.DodgeDash && Sim.AwaitsDodge(d.UnitId));
            DodgingUnitId = next != null ? next.UnitId : null;
            DodgeAttackerId = next != null ? next.AttackerId : null;
        }

        /// <summary>Call after the battle ends (e.g. from a results-screen button).</summary>
        public void PlayReplay() { Director.PlayReplay(1f); }
    }
}
