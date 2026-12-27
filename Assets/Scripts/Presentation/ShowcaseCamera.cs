using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The camera's shots in live play, laid over the player's view (TacticsCamera.Shot) and handed back to it after:
    /// <list type="bullet">
    /// <item>Any unit starting the windup of an Extra Cinematic ability (ActionDefinition.ExtraCinematic): the clock stops, the
    /// camera goes up close with the windup bar in view and creeps in for Windup Creep Seconds, then goes back.</item>
    /// <item>Reinforcements dropping in (EventType.DropStarted): the clock stops and the camera visits each in turn, holding
    /// on each Drop Hold Seconds, then goes back.</item>
    /// <item>What something else asks it to film (Film: the Martyr), with the clock stopped or running on.</item>
    /// </list>
    /// The clock-stopping shots play one at a time, in the order they came. Not in a replay
    /// (InteractionCamera films those) or under a prediction.
    /// </summary>
    public class ShowcaseCamera : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            Rig = s.CameraRig;
            if (s.Hud != null) BarHeight = s.Hud.BarHeightAboveUnit;
        }
        public PlaybackDirector Director;
        public TacticsCamera Rig;

        [Header("Extra Cinematic windup")]
        [Tooltip("Real seconds the camera takes to get up close.")]
        [Min(0.01f)] public float WindupBlendSeconds = 0.35f;
        [Tooltip("Real seconds it creeps in once there (the clock is stopped all the while).")]
        [Min(0f)] public float WindupCreepSeconds = 1.2f;
        [Tooltip("Real seconds it takes to go back to the player's view (the clock starts again as it does).")]
        [Min(0.01f)] public float WindupReturnSeconds = 0.5f;
        [Tooltip("The camera's distance as it gets there...")]
        public float WindupStartDistance = 4.5f;
        [Tooltip("...and where the creep ends.")]
        public float WindupEndDistance = 3.2f;
        [Tooltip("The shot's pitch (degrees down).")]
        public float WindupPitch = 14f;
        [Tooltip("Degrees off the unit's front the camera stands (0: face on).")]
        public float WindupYawOffset = 30f;

        [Header("Reinforcements")]
        [Tooltip("Real seconds the camera takes to get to each one dropping in.")]
        [Min(0.01f)] public float DropPanSeconds = 0.3f;
        [Tooltip("Real seconds it holds on each.")]
        [Min(0f)] public float DropHoldSeconds = 0.3f;
        [Tooltip("Real seconds it takes to go back to the player's view after the last (the clock starts again as it does).")]
        [Min(0.01f)] public float DropReturnSeconds = 0.5f;
        [Tooltip("The camera's distance from each one.")]
        public float DropDistance = 7f;
        [Tooltip("The shot's pitch (degrees down).")]
        public float DropPitch = 30f;

        [Tooltip("Metres above a unit's feet its windup bar is drawn (taken from BattleHUD when bound).")]
        public float BarHeight = 2.3f;

        // A clock-stopping shot: the units it visits (one stop each), and how long it is at each.
        private class Stop { public string UnitId; public Vector3 Fallback; public float Blend, Hold, FromDistance, ToDistance, Pitch; public bool FaceUnit; }
        private class Sequence { public readonly List<Stop> Stops = new List<Stop>(); public float Return; public bool ClockRuns; }

        private readonly Queue<Sequence> queued = new Queue<Sequence>();
        private Sequence playing;
        private int stopIndex;
        private float stopStartedAt;
        private Sequence dropsThisInstant;   // drops starting together share one tour
        private float dropsAt = -1f;

        private readonly TimelineActions defs = new TimelineActions();
        private PlaybackDirector listening;

        private void OnDisable()
        {
            Listen(null);
            StopAll();
        }

        private void Listen(PlaybackDirector d)
        {
            if (listening == d) return;
            if (listening != null) { listening.OnEventDispatched -= OnEvent; listening.OnPlaybackReset -= Rewound; }
            listening = d;
            if (listening != null) { listening.OnEventDispatched += OnEvent; listening.OnPlaybackReset += Rewound; }
            Rewound();
        }

        private void Rewound()
        {
            StopAll();
            defs.Reset(listening != null ? listening.Timeline : null);
        }

        /// <summary>Every shot over, the clock let go and the player's view back.</summary>
        private void StopAll()
        {
            queued.Clear();
            playing = null;
            dropsThisInstant = null;
            EndAim(0.3f);
            if (listening != null) listening.SetMomentScale(this, 1f);
        }

        /// <summary>Live play going forward: not a replay, a prediction, or the past gone over again to get back from one (CatchingUp).</summary>
        private static bool Live(PlaybackDirector d) { return d != null && d.Timeline != null && !d.IsReplay && !d.InBranch && !d.CatchingUp; }

        private void OnEvent(TimelineEvent e)
        {
            var d = listening;
            if (e.Type == EventType.UnitSpawned) { defs.Add(((SpawnInfo)e.Payload).Unit); return; }   // a summon's abilities
            if (!Live(d) || Rig == null) return;
            switch (e.Type)
            {
                case EventType.ActionStarted:
                {
                    var info = (ActionStartedInfo)e.Payload;
                    ActionDefinition def;
                    if (info.Free || e.ActorId == null || !defs.TryGet(info.ActionId, out def) || !def.ExtraCinematic) break;
                    var s = new Sequence { Return = WindupReturnSeconds };
                    s.Stops.Add(new Stop
                    {
                        UnitId = e.ActorId, Blend = WindupBlendSeconds, Hold = WindupCreepSeconds, Pitch = WindupPitch,
                        FromDistance = WindupStartDistance, ToDistance = WindupEndDistance, FaceUnit = true,
                    });
                    Enqueue(s);
                    break;
                }
                case EventType.DropStarted:
                {
                    if (e.TargetId == null) break;
                    var drop = (DropInfo)e.Payload;
                    if (dropsThisInstant == null || Mathf.Abs(dropsAt - e.SimTime) > 1e-4f || !NotBegun(dropsThisInstant))
                    {
                        dropsThisInstant = new Sequence { Return = DropReturnSeconds };
                        dropsAt = e.SimTime;
                        Enqueue(dropsThisInstant);
                    }
                    dropsThisInstant.Stops.Add(new Stop
                    {
                        UnitId = e.TargetId, Fallback = drop.From, Blend = DropPanSeconds, Hold = DropHoldSeconds, Pitch = DropPitch,
                        FromDistance = DropDistance, ToDistance = DropDistance,
                    });
                    break;
                }
            }
        }

        /// <summary>Film 'unitId' in live play: there in 'blend' real seconds, held for 'hold' from 'distance' away, back in
        /// 'back'. 'stopClock': the battle stands still meanwhile. False (and nothing happens) in a replay or a prediction.</summary>
        public bool Film(string unitId, float blend, float hold, float back, float distance, bool stopClock)
        {
            if (!Live(listening) || Rig == null || unitId == null) return false;
            var s = new Sequence { Return = back, ClockRuns = !stopClock };
            s.Stops.Add(new Stop { UnitId = unitId, Blend = blend, Hold = Mathf.Max(0f, hold), Pitch = stopClock ? WindupPitch : DropPitch, FromDistance = distance, ToDistance = distance * 0.85f, FaceUnit = stopClock });
            Enqueue(s);
            return true;
        }

        /// <summary>Is 's' still waiting its turn (more drops can join it)?</summary>
        private bool NotBegun(Sequence s) { return queued.Contains(s); }

        private void Enqueue(Sequence s)
        {
            queued.Enqueue(s);
            if (!s.ClockRuns) listening.SetMomentScale(this, 0f);   // the clock stops at once, before anything else plays out
        }

        private void Update()
        {
            var d = Director;
            if (d != listening) Listen(d);
            if (!Live(d) || Rig == null)
            {
                if (playing != null || queued.Count > 0 || aiming) StopAll();
                return;
            }
            PlaySequence(d);
        }

        // ------------------------------------------------------------------ the clock-stopping shots

        /// <summary>Runs the shot under way (or the next one queued), if any.</summary>
        private void PlaySequence(PlaybackDirector d)
        {
            if (playing == null)
            {
                if (queued.Count == 0) return;
                playing = queued.Dequeue();
                if (playing.Stops.Count == 0) { playing = null; return; }
                stopIndex = 0;
                stopStartedAt = Time.unscaledTime;
                PanFromHere(playing.Stops[0].Blend);   // from the shot before it, if it is still on
            }
            var stop = playing.Stops[stopIndex];
            float t = Time.unscaledTime - stopStartedAt;
            float distance = Mathf.Lerp(stop.FromDistance, stop.ToDistance, Mathf.SmoothStep(0f, 1f, t / Mathf.Max(0.01f, stop.Blend + stop.Hold)));
            Aim(StopPose(d, stop, distance), stop.Blend);
            if (t < stop.Blend + stop.Hold) return;
            NextStop();
            if (playing == null && queued.Count == 0) d.SetMomentScale(this, 1f);   // back, and time again
        }

        private void NextStop()
        {
            stopIndex++;
            stopStartedAt = Time.unscaledTime;
            if (stopIndex < playing.Stops.Count) { PanFromHere(playing.Stops[stopIndex].Blend); return; }
            if (queued.Count == 0) EndAim(playing.Return);
            if (playing == dropsThisInstant) dropsThisInstant = null;
            playing = null;   // a next one queued pans over from here when it starts
        }

        private TacticsCamera.Pose StopPose(PlaybackDirector d, Stop stop, float distance)
        {
            var view = d.FindView(stop.UnitId);
            Vector3 at = view != null ? view.transform.position : stop.Fallback;
            float yaw = Rig.ShownYaw;
            if (stop.FaceUnit && view != null)
            {
                Vector3 facing = view.transform.forward; facing.y = 0f;
                if (facing.sqrMagnitude > 1e-4f) yaw = Quaternion.LookRotation(-facing).eulerAngles.y + WindupYawOffset;   // looking back at its front
            }
            // Aimed between its body and its windup bar, so the bar stays in the shot.
            return new TacticsCamera.Pose { Focus = at + Vector3.up * (BarHeight * 0.6f), Distance = distance, Yaw = yaw, Pitch = stop.Pitch };
        }

        // ------------------------------------------------------------------ aiming the shot

        private bool aiming;                    // a shot of ours is on the camera
        private TacticsCamera.Pose aimed;       // where it was last put
        private TacticsCamera.Pose panFrom;     // a pan from one shot's pose to the next (aimed then)
        private float panStartedAt = -1f, panSeconds;

        /// <summary>Put the shot at 'pose' (panning there from the last one, while a pan is on).</summary>
        private void Aim(TacticsCamera.Pose pose, float blend)
        {
            if (panStartedAt >= 0f)
            {
                float k = (Time.unscaledTime - panStartedAt) / panSeconds;
                if (k >= 1f) panStartedAt = -1f;
                else pose = Blend(panFrom, pose, Mathf.SmoothStep(0f, 1f, k));
            }
            aimed = pose;
            aiming = true;
            Rig.Shot(this, pose, blend, true);
        }

        /// <summary>The next shot pans over from where this one is (rather than cutting to it), over 'seconds'. From the
        /// player's view there is nothing to do: the camera blends in by itself.</summary>
        private void PanFromHere(float seconds)
        {
            if (!aiming || Rig == null || !Rig.ShotHeld(this)) return;
            panFrom = aimed;
            panStartedAt = Time.unscaledTime;
            panSeconds = Mathf.Max(0.01f, seconds);
        }

        private void EndAim(float seconds)
        {
            aiming = false;
            panStartedAt = -1f;
            if (Rig != null) Rig.EndShot(this, seconds);
        }

        private static TacticsCamera.Pose Blend(TacticsCamera.Pose a, TacticsCamera.Pose b, float k)
        {
            return new TacticsCamera.Pose
            {
                Focus = Vector3.Lerp(a.Focus, b.Focus, k), Distance = Mathf.Lerp(a.Distance, b.Distance, k),
                Yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, k), Pitch = Mathf.LerpAngle(a.Pitch, b.Pitch, k),
            };
        }
    }
}
