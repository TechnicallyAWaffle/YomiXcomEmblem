using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Plays a BattleTimeline into the scene on a custom, unscaled clock, so scheduling,
    /// scrubbing and replay never depend on Time.timeScale. Optionally mirrors playbackSpeed
    /// into Time.timeScale so Animators/particles/physics slow down for free.
    ///
    /// The timeline grows as the simulation advances, so playback is driven in stretches:
    /// PlayUntil(simTime) plays up to that point and stops (ReachedTarget), which is where
    /// the BattleController asks the player for commands.
    /// </summary>
    public class PlaybackDirector : MonoBehaviour
    {
        [Header("Playback")]
        [Tooltip("1 = real time. Lower = slow motion. Lower it for a permanent slow-motion look.")]
        [Range(0.02f, 4f)]
        public float playbackSpeed = 1f;

        [Tooltip("Mirror playbackSpeed into Time.timeScale so Animators/particles slow down for free.")]
        public bool syncEngineTimescale = true;

        [Tooltip("Time.timeScale while the world is held waiting for player orders. 0 freezes it; a little above 0 lets it crawl.")]
        [Range(0f, 0.2f)]
        public float holdTimescale = 0f;

        [Tooltip("Easing into a stop (PlayUntil with ease seconds: a dodge): the slowest the clock gets, as a fraction of playbackSpeed, so it still arrives.")]
        [Range(0.01f, 0.5f)]
        public float easeFloor = 0.08f;

        [Header("Easing between orders")]
        [Tooltip("Real seconds the clock takes to ease up from a stop to playbackSpeed once orders are confirmed, and about as " +
                 "long to ease back down to a stop before the next decision. A stretch too short for both peaks at its midpoint. 0: start and stop dead.")]
        [Min(0f)] public float RampSeconds = 0.35f;

        /// <summary>No ramps while set: the clock starts and stops dead (holding Space to keep focusing or charging plays in
        /// steps a fraction of a second long).</summary>
        [System.NonSerialized] public bool SuppressRamps;

        public BattleTimeline Timeline { get; private set; }
        public float PlaybackClock { get { return playbackClock; } }
        public bool ReachedTarget { get; private set; }
        /// <summary>
        /// Freezes playback where it is (a tutorial popup being read): the clock stops and the engine timescale goes to
        /// holdTimescale; clearing it carries on at playbackSpeed.
        /// </summary>
        public bool Paused
        {
            get { return paused; }
            set
            {
                if (paused == value) return;
                paused = value;
                if (!syncEngineTimescale) return;
                if (paused) Time.timeScale = holdTimescale;
                else if (!ReachedTarget) ApplyTimescale();
            }
        }
        private bool paused;

        public event System.Action<TimelineEvent> OnEventDispatched;
        /// <summary>Playback rewound to the opening state (battle load, replay, scrub). UI should rebuild from Timeline.InitialState.</summary>
        public event System.Action OnPlaybackReset;
        /// <summary>A rebuild from the start (ScrubTo: the replay scrubber, the end of a prediction) has dispatched every event
        /// up to the clock at once. What only lasts a moment (a hit's sparks, a word over a head, a flinch) came from events
        /// long past: listeners clear it here, keeping what still stands (a dome, a wall, a status).</summary>
        public event System.Action OnCaughtUp;

        private Dictionary<string, UnitView> unitRegistry;
        private float playbackClock;
        private float targetSimTime;
        private int nextEventIndex;

        /// <summary>The first event of the timeline not played yet: what is still to come starts here (DownedMoment looks ahead).</summary>
        public int NextEventIndex { get { return nextEventIndex; } }

        /// <summary>A moment's slow motion (DownedMoment: a unit going down): live playback runs at this share of its speed
        /// (1: normal). Not in a replay (its cinematic camera has its own) or under a prediction's own pace.</summary>
        [System.NonSerialized] public float MomentScale = 1f;

        public void Load(BattleTimeline timeline, Dictionary<string, UnitView> registry)
        {
            Timeline = timeline;
            if (IsReplay) { UiDeclutter.Set(false); Paused = false; }   // out of a replay: the UI it hid comes back, and a pause there ends
            IsReplay = false;
            unitRegistry = registry;
            ResetPlayback();
        }

        /// <summary>
        /// Play at playbackSpeed up to the given simulation time, then hold. 'easeSeconds' above 0: over the last that many
        /// sim seconds the clock slows gradually (with the engine's animations) to a stop at the target, instead of stopping
        /// dead (a dodge: time slows to a halt just as the strike lands).
        /// </summary>
        public void PlayUntil(float simTime, float easeSeconds = 0f)
        {
            if (ReachedTarget) rampStartedAt = Time.unscaledTime;   // starting from a hold: it eases up from a stop
            targetSimTime = Mathf.Max(targetSimTime, simTime);
            // A stretch shorter than the ease eases over all of it, from full speed, rather than starting half-slowed.
            this.easeSeconds = Mathf.Max(0f, Mathf.Min(easeSeconds, targetSimTime - playbackClock));
            ReachedTarget = false;
            ApplyTimescale();
        }

        private float easeSeconds;
        private float rampStartedAt = -100f;   // real time the clock last started from a hold (its ease-up)

        /// <summary>How far the clock has eased toward its stop: 0 (full speed, or not easing) to 1 (stopped).</summary>
        public float EaseProgress
        {
            get
            {
                if (easeSeconds <= 0f) return 0f;
                if (ReachedTarget) return 1f;
                return 1f - Mathf.Clamp01((targetSimTime - playbackClock) / easeSeconds);
            }
        }

        /// <summary>
        /// The clock's speed now: playbackSpeed, eased up from a stop over RampSeconds after a hold (smoothly, in real time),
        /// and eased down into the stop at the target (in proportion to what is left: over the sim seconds playbackSpeed covers
        /// in half a ramp, or 'easeSeconds' for a dodge, whichever is longer; at most half the stretch, so a short one peaks
        /// midway). Never below easeFloor of playbackSpeed, so it always arrives.
        /// </summary>
        private float CurrentSpeed()
        {
            if (SpeedOverride != null) return Mathf.Max(0.001f, SpeedOverride());   // a prediction sets its own pace
            float k = 1f;
            float left = targetSimTime - playbackClock;
            bool ramps = RampSeconds > 0f && !SuppressRamps && !IsReplay;
            if (ramps)
            {
                float up = Mathf.Clamp01((Time.unscaledTime - rampStartedAt) / RampSeconds);
                k = Mathf.Min(k, Mathf.Sin(up * Mathf.PI * 0.5f));
                float down = playbackSpeed * RampSeconds * 0.5f;
                k = Mathf.Min(k, Mathf.Clamp01(left / Mathf.Max(1e-4f, down)));
            }
            if (easeSeconds > 0f) k = Mathf.Min(k, Mathf.Clamp01(left / easeSeconds));
            float moment = IsReplay ? 1f : Mathf.Clamp(MomentScale, 0.01f, 1f);
            return (k >= 1f ? playbackSpeed : playbackSpeed * Mathf.Max(easeFloor, k)) * moment;
        }

        /// <summary>
        /// Time creeping on while orders are given (Deliverance's phase two): show the world up to 'simTime' now, with the
        /// engine's animations at 'engineScale' of normal speed, and stay held there.
        /// </summary>
        public void CreepTo(float simTime, float engineScale)
        {
            if (Timeline == null) return;
            targetSimTime = Mathf.Max(targetSimTime, simTime);
            playbackClock = Mathf.Max(playbackClock, targetSimTime);
            DispatchDueEvents();
            ReachedTarget = true;
            if (syncEngineTimescale && !paused)
            {
                Time.timeScale = Mathf.Max(holdTimescale, engineScale);
                Time.fixedDeltaTime = 0.02f * Mathf.Max(0.01f, Time.timeScale);
            }
        }

        /// <summary>Playing the finished battle back (PlayReplay, and scrubbing it), rather than playing it out live between orders.</summary>
        public bool IsReplay { get; private set; }

        /// <summary>Reset the scene to the opening state and play the whole battle back at real-time speed.</summary>
        public void PlayReplay(float speed = 1f)
        {
            playbackSpeed = speed;
            ReplaySpeed = Mathf.Clamp(speed, 0.02f, 4f);
            Paused = false;
            ResetPlayback();
            IsReplay = true;
            UiDeclutter.Set(true);   // a replay is for watching: the UI starts hidden (Alt brings it back)
            PlayUntil(Timeline.Duration);
        }

        /// <summary>Restore normal engine time, e.g. for the results screen after the last stretch has played.</summary>
        public void ReleaseTimescale()
        {
            if (!syncEngineTimescale) return;
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
        }

        /// <summary>The speed the viewer picked for the replay (ReplayControls). A cinematic moment's slow motion is relative
        /// to it (InteractionCamera), so the clock may run slower than this for a while.</summary>
        public float ReplaySpeed { get; private set; } = 1f;

        /// <summary>The viewer picks a replay speed: the clock runs at it from now (a cinematic slows from it).</summary>
        public void SetReplaySpeed(float speed)
        {
            ReplaySpeed = Mathf.Clamp(speed, 0.02f, 4f);
            SetPlaybackSpeed(ReplaySpeed);
        }

        public void SetPlaybackSpeed(float speed)
        {
            playbackSpeed = Mathf.Clamp(speed, 0.02f, 4f);
            if (!ReachedTarget) ApplyTimescale();
        }

        /// <summary>Jump to an arbitrary point (replay scrubber). Rebuilds the visible state by replaying from the start.</summary>
        public void ScrubTo(float simTime)
        {
            float speed = playbackSpeed;
            ResetPlayback();
            playbackSpeed = speed;
            targetSimTime = Mathf.Clamp(simTime, 0f, Timeline.Duration);
            CatchUp(targetSimTime);
            ReachedTarget = true;
            if (unitRegistry != null) foreach (var v in unitRegistry.Values) if (v != null) v.SettleAfterCatchUp();
            if (OnCaughtUp != null) OnCaughtUp();
        }

        /// <summary>A rebuild from the start (ScrubTo) is dispatching events long past: what they set off isn't happening now.</summary>
        public bool CatchingUp { get; private set; }

        /// <summary>Dispatch every event up to 'simTime' at once, the clock standing at each one's own time as it goes out, so
        /// whatever is timed from it (a stun, a corpse, a windup) is as far along as it should be.</summary>
        private void CatchUp(float simTime)
        {
            CatchingUp = true;
            try
            {
                var events = Timeline.Events;
                while (nextEventIndex < events.Count && events[nextEventIndex].SimTime <= simTime + 1e-4f)
                {
                    var evt = events[nextEventIndex++];
                    playbackClock = Mathf.Min(evt.SimTime, simTime);
                    Dispatch(evt);
                }
            }
            finally { CatchingUp = false; playbackClock = simTime; }
        }

        private void ApplyTimescale()
        {
            if (!syncEngineTimescale) return;
            if (paused) { Time.timeScale = holdTimescale; return; }   // frozen for a popup until Paused is cleared
            float speed = CurrentSpeed();   // eased while slowing into a stop, whoever sets the speed meanwhile (a cinematic's slow-mo)
            Time.timeScale = speed;
            Time.fixedDeltaTime = 0.02f * Mathf.Max(0.01f, speed);
        }

        private void ResetPlayback()
        {
            playbackClock = 0f;
            targetSimTime = 0f;
            easeSeconds = 0f;
            nextEventIndex = 0;
            ReachedTarget = true;
            if (Timeline == null || unitRegistry == null) return;
            foreach (var unit in Timeline.InitialState.Units)
            {
                UnitView view;
                if (unitRegistry.TryGetValue(unit.Id, out view)) view.ResetTo(unit);
            }
            if (OnPlaybackReset != null) OnPlaybackReset();
        }

        private void Update()
        {
            if (Timeline == null) return;
            if (paused || ReachedTarget) { DispatchDueEvents(); return; }   // held, but what happens at this instant (a unit placed) still shows

            // Custom clock decides WHAT happens WHEN, independent of Time.timeScale.
            float speed = CurrentSpeed();
            playbackClock = Mathf.Min(playbackClock + Time.unscaledDeltaTime * speed, targetSimTime);
            if (targetSimTime - playbackClock < 1e-3f) playbackClock = targetSimTime;   // easing: close enough is there
            DispatchDueEvents();
            if (playbackClock < targetSimTime) ApplyTimescale();   // the animations ease with the clock

            if (playbackClock >= targetSimTime)
            {
                ReachedTarget = true;
                // The playback clock holds here (scripted movement stays put so it can't run ahead of the simulation),
                // and animators/particles run at holdTimescale (0 = fully frozen) until orders are in.
                if (syncEngineTimescale) Time.timeScale = holdTimescale;
            }
        }

        private void DispatchDueEvents()
        {
            var events = Timeline.Events;
            while (nextEventIndex < events.Count && events[nextEventIndex].SimTime <= playbackClock + 1e-4f)
            {
                Dispatch(events[nextEventIndex]);
                nextEventIndex++;
            }
        }

        // ------------------------------------------------------------------ a branch (a prediction played on the same views)

        private BattleTimeline liveTimeline;
        private float livePresent;

        /// <summary>While set, the clock's speed (the prediction's own pacing: PredictionView).</summary>
        [System.NonSerialized] public System.Func<float> SpeedOverride;

        /// <summary>Is a branch timeline (a prediction) playing in place of the battle's?</summary>
        public bool InBranch { get { return liveTimeline != null; } }

        /// <summary>
        /// Play 'branch' (a fork of this battle: BattleSimulation.Predict) from the present on, up to 'until', on these views.
        /// Its events up to now are this battle's own, so the views carry straight on; EndBranch puts the battle back.
        /// </summary>
        public void BeginBranch(BattleTimeline branch, float until)
        {
            if (Timeline == null || branch == null || InBranch) return;
            liveTimeline = Timeline;
            livePresent = playbackClock;
            Timeline = branch;
            targetSimTime = Mathf.Max(playbackClock, until);
            easeSeconds = 0f;
            ReachedTarget = targetSimTime <= playbackClock;
            ApplyTimescale();
        }

        /// <summary>Back to the battle as it stands: its timeline again, the views rebuilt at the present, held for orders.</summary>
        public void EndBranch()
        {
            if (!InBranch) return;
            Timeline = liveTimeline;
            liveTimeline = null;
            SpeedOverride = null;
            ScrubTo(livePresent);
            if (syncEngineTimescale) Time.timeScale = holdTimescale;
        }

        /// <summary>Every unit view in this battle (null before Load).</summary>
        public IEnumerable<UnitView> Views { get { return unitRegistry != null ? unitRegistry.Values : null; } }

        public UnitView FindView(string unitId)
        {
            UnitView v;
            return (unitId != null && unitRegistry != null && unitRegistry.TryGetValue(unitId, out v)) ? v : null;
        }

        /// <summary>Presentation only: never mutates simulation state. Hook animation, VFX, camera and UI here.</summary>
        private void Dispatch(TimelineEvent evt)
        {
            var actor = FindView(evt.ActorId);
            var target = FindView(evt.TargetId);

            switch (evt.Type)
            {
                case TacticsGame.Core.EventType.MoveStarted:
                    if (actor != null) { var m = (MoveInfo)evt.Payload; actor.BeginMotion(m.Path, m.Speed, evt.SimTime, m.Fly); }
                    break;
                case TacticsGame.Core.EventType.MoveEnded:
                    if (actor != null) actor.EndMotion(((MoveEndedInfo)evt.Payload).Position);
                    break;
                case TacticsGame.Core.EventType.SpeedChanged:
                    if (actor != null) actor.PlaySpeedChanged(((SpeedInfo)evt.Payload).ActionSpeed);
                    break;
                case TacticsGame.Core.EventType.Dash:
                    if (actor != null)
                    {
                        var d = (DashInfo)evt.Payload;
                        // A dash of its own picks its forward / back / side clip from where the unit faces; back and side
                        // ones keep it facing that way.
                        bool ownDash = !d.Forced && !d.Step && !d.Teleport && !d.Fall;
                        bool keepFacing = ownDash && actor.PlayDash(d.From, d.To);
                        if (d.Teleport) actor.EndMotion(d.To);   // gone, and there
                        else if (d.Curve.Seconds > 0f) actor.BeginVault(d.Curve, evt.SimTime, true);
                        else if (d.Fall) actor.BeginFall(d.From, d.To, d.Duration, evt.SimTime);
                        else actor.BeginGlide(d.From, d.To, d.Duration, evt.SimTime, d.Arc, keepFacing);
                        if (!ownDash && !d.Forced && !d.Step) actor.PlayDodge();
                    }
                    break;
                case TacticsGame.Core.EventType.Jump:
                    if (actor != null) { var j = (JumpInfo)evt.Payload; actor.BeginJump(j.From, j.To, j.Duration, evt.SimTime); }
                    break;
                case TacticsGame.Core.EventType.Vault:
                    if (actor != null) actor.BeginVault(((VaultInfo)evt.Payload).Arc, evt.SimTime);
                    break;
                case TacticsGame.Core.EventType.Altitude:
                    if (actor != null)
                    {
                        var h = (AltitudeInfo)evt.Payload;
                        if (h.Landed) actor.EndFlight(); else actor.BeginAltitude(h.Height, h.Seconds, evt.SimTime);
                    }
                    break;
                case TacticsGame.Core.EventType.Lift:
                    if (target != null) { var l = (LiftInfo)evt.Payload; if (l.Curve.Seconds > 0f) target.BeginVault(l.Curve, evt.SimTime, true); else target.BeginLift(l.From, l.To, l.RiseSeconds, evt.SimTime); }
                    break;
                case TacticsGame.Core.EventType.DropStarted:   // a reinforcement coming down from the sky
                    if (target != null) { var d = (DropInfo)evt.Payload; target.BeginLift(d.From, d.To, d.Seconds, evt.SimTime); }
                    break;
                case TacticsGame.Core.EventType.AerialSlam:
                {
                    var s = (AerialSlamInfo)evt.Payload;
                    if (actor != null) actor.BeginAerialSlam(s, true);
                    if (target != null) target.BeginAerialSlam(s, false);
                    break;
                }
                case TacticsGame.Core.EventType.Carry:
                    if (target != null)
                    {
                        var c = (CarryInfo)evt.Payload;
                        if (c.Carrying && actor != null) target.BeginCarry(actor, c.Offset);
                        else target.EndCarry(c.Position);
                    }
                    break;
                case TacticsGame.Core.EventType.ActionStarted:
                    if (actor != null) { var a = (ActionStartedInfo)evt.Payload; actor.PlayWindup(a.ActionId, a.Windup, target); }
                    break;
                case TacticsGame.Core.EventType.ActionResolved:
                    if (actor != null) actor.PlayResolve(((ActionResolvedInfo)evt.Payload).ActionId);
                    break;
                case TacticsGame.Core.EventType.ActionInterrupted:
                    if (actor != null) actor.PlayInterrupted();
                    break;
                case TacticsGame.Core.EventType.ChannelStarted:
                {
                    // It lands as the channel ends: the channel is its windup to look at.
                    var c = (ChannelInfo)evt.Payload;
                    if (actor != null && c.LandsAfter) actor.PlayWindup(c.ActionId, c.Seconds, target);
                    break;
                }
                case TacticsGame.Core.EventType.ChannelEnded:
                {
                    var c = (ChannelInfo)evt.Payload;
                    if (actor != null && c.LandsAfter && c.Broken) actor.PlayInterrupted();
                    break;
                }
                case TacticsGame.Core.EventType.Damage:
                    if (target != null) target.PlayHit(((DamageInfo)evt.Payload).Impact);
                    break;
                case TacticsGame.Core.EventType.Dodge:
                    if (target != null) target.PlayDodge();
                    break;
                case TacticsGame.Core.EventType.Stun:
                    if (target != null) target.PlayStun(((StunInfo)evt.Payload).Duration);
                    break;
                case TacticsGame.Core.EventType.Unravel:
                    if (target != null) target.PlayUnravel();
                    break;
                case TacticsGame.Core.EventType.Death:
                    if (target != null) target.PlayDeath(evt.Payload is DeathInfo && ((DeathInfo)evt.Payload).Team != Team.Player);
                    break;
            }

            // StrainChanged, StatusApplied/Expired, DeployableSpawned/Removed and UnitReady have no unit-view hook:
            // listen on OnEventDispatched for strain bars, status icons, spawning/removing smoke or cover props, etc.
            if (OnEventDispatched != null) OnEventDispatched(evt);
        }
    }
}
