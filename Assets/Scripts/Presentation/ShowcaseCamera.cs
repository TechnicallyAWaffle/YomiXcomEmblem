using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The camera's shots in live play, laid over the player's view (TacticsCamera.Shot) and handed back to it after:
    /// <list type="bullet">
    /// <item>A player unit's walk stopped for danger (EventType.DangerReaction): from the moment it saw the danger, time slows
    /// (Reaction Slow Speed) and the camera drops low behind the unit, framing it and what it reacted to (the attacker, or the
    /// area marked on the ground when the attacker can't see it). The shot holds while its orders are given and glides back
    /// once the battle plays on (or the player moves the camera).</item>
    /// <item>Any unit starting the windup of an Extra Cinematic ability (ActionDefinition.ExtraCinematic): the clock stops, the
    /// camera goes up close with the windup bar in view and creeps in for Windup Creep Seconds, then goes back.</item>
    /// <item>Reinforcements dropping in (EventType.DropStarted): the clock stops and the camera visits each in turn, holding
    /// on each Drop Hold Seconds, then goes back.</item>
    /// </list>
    /// The clock-stopping shots play one at a time, in the order they came, before any reaction window runs on. Not in a
    /// replay (InteractionCamera films those) or under a prediction.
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
        [Tooltip("Static geometry that blocks an attacker's sight of its target (as BattleController.EnvironmentMask).")]
        public LayerMask EnvironmentMask = 1;

        [Header("Reaction (a walk stopped for danger)")]
        [Tooltip("The clock's speed through the reaction window, as a share of normal (0..1).")]
        [Range(0.02f, 1f)] public float ReactionSlowSpeed = 0.25f;
        [Tooltip("Real seconds the slow-down takes to set in.")]
        [Min(0.01f)] public float ReactionEaseSeconds = 0.25f;
        [Tooltip("Real seconds the camera takes to get to the shot, and to go back.")]
        [Min(0.01f)] public float ReactionBlendSeconds = 0.45f;
        [Tooltip("The shot's pitch (degrees down): low, over the shoulder.")]
        public float ReactionPitch = 22f;
        [Tooltip("Degrees the camera stands off the line from the unit to the danger, so neither hides the other.")]
        public float ReactionShoulderYaw = 28f;
        [Tooltip("The camera's distance: at least this much...")]
        [Min(1f)] public float ReactionMinDistance = 7f;
        [Tooltip("...plus this many metres for each metre between the unit and the danger...")]
        [Min(0f)] public float ReactionDistancePerMetre = 0.9f;
        [Tooltip("...and no more than this.")]
        [Min(1f)] public float ReactionMaxDistance = 26f;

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
        private class Sequence { public readonly List<Stop> Stops = new List<Stop>(); public float Return; }

        private readonly Queue<Sequence> queued = new Queue<Sequence>();
        private Sequence playing;
        private int stopIndex;
        private float stopStartedAt;
        private Sequence dropsThisInstant;   // drops starting together share one tour
        private float dropsAt = -1f;

        private class Reaction { public string UnitId, SourceId; public float NoticedAt, StopsAt; public Vector3 Point; public bool Area; }
        private readonly List<Reaction> pendingReactions = new List<Reaction>();
        private Reaction reacting;
        private float reactionStartedAt;

        private readonly TimelineActions defs = new TimelineActions();
        private BattleTimeline scanned;   // the timeline looked ahead in for reactions, and how far
        private int scanFrom;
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
            scanned = null;
            defs.Reset(listening != null ? listening.Timeline : null);
        }

        /// <summary>Every shot over, the clock let go and the player's view back.</summary>
        private void StopAll()
        {
            queued.Clear();
            playing = null;
            reacting = null;
            pendingReactions.Clear();
            dropsThisInstant = null;
            EndAim(0.3f);
            if (listening != null) listening.SetMomentScale(this, 1f);
        }

        private static bool Live(PlaybackDirector d) { return d != null && d.Timeline != null && !d.IsReplay && !d.InBranch; }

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

        /// <summary>Is 's' still waiting its turn (more drops can join it)?</summary>
        private bool NotBegun(Sequence s) { return queued.Contains(s); }

        private void Enqueue(Sequence s)
        {
            queued.Enqueue(s);
            listening.SetMomentScale(this, 0f);   // the clock stops at once, before anything else plays out
        }

        private void Update()
        {
            var d = Director;
            if (d != listening) Listen(d);
            if (!Live(d) || Rig == null)
            {
                if (playing != null || reacting != null || queued.Count > 0 || aiming) StopAll();
                return;
            }
            LookAhead(d);
            if (PlaySequence(d)) return;   // a clock-stopping shot comes first: the reaction window waits for it
            PlayReaction(d);
        }

        // ------------------------------------------------------------------ the clock-stopping shots

        /// <summary>Runs the shot under way (or the next one queued). False when none is.</summary>
        private bool PlaySequence(PlaybackDirector d)
        {
            if (playing == null)
            {
                if (queued.Count == 0) return false;
                playing = queued.Dequeue();
                if (playing.Stops.Count == 0) { playing = null; return true; }
                stopIndex = 0;
                stopStartedAt = Time.unscaledTime;
                PanFromHere(playing.Stops[0].Blend);   // from a reaction shot under way, if any
            }
            var stop = playing.Stops[stopIndex];
            float t = Time.unscaledTime - stopStartedAt;
            float distance = Mathf.Lerp(stop.FromDistance, stop.ToDistance, Mathf.SmoothStep(0f, 1f, t / Mathf.Max(0.01f, stop.Blend + stop.Hold)));
            Aim(StopPose(d, stop, distance), stop.Blend, true);
            if (t < stop.Blend + stop.Hold) return true;
            NextStop();
            if (playing == null && queued.Count == 0) d.SetMomentScale(this, reacting != null ? ReactionScale() : 1f);   // back, and time again
            return true;
        }

        private void NextStop()
        {
            stopIndex++;
            stopStartedAt = Time.unscaledTime;
            if (stopIndex < playing.Stops.Count) { PanFromHere(playing.Stops[stopIndex].Blend); return; }
            if (queued.Count == 0)
            {
                if (reacting != null) PanFromHere(ReactionBlendSeconds);   // back to the reaction it stopped
                else EndAim(playing.Return);
            }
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

        // ------------------------------------------------------------------ the reaction shot

        /// <summary>Reactions in the timeline not seen yet: each is filmed from the moment its unit saw the danger.</summary>
        private void LookAhead(PlaybackDirector d)
        {
            if (scanned != d.Timeline) { scanned = d.Timeline; scanFrom = d.NextEventIndex; pendingReactions.Clear(); }
            scanFrom = Mathf.Max(scanFrom, d.NextEventIndex);
            var events = d.Timeline.Events;
            for (; scanFrom < events.Count; scanFrom++)   // the battle is simulated only as far as the next orders: all of it is near
            {
                var e = events[scanFrom];
                if (e.Type != EventType.DangerReaction || e.ActorId == null) continue;
                var info = (DangerReactionInfo)e.Payload;
                pendingReactions.Add(new Reaction { UnitId = e.ActorId, SourceId = e.TargetId, NoticedAt = info.NoticedAt, StopsAt = e.SimTime, Point = info.Point, Area = info.Area });
            }
        }

        private void PlayReaction(PlaybackDirector d)
        {
            if (reacting == null)
            {
                for (int i = 0; i < pendingReactions.Count; i++)
                {
                    var r = pendingReactions[i];
                    if (d.PlaybackClock < r.NoticedAt - 1e-4f) continue;
                    pendingReactions.RemoveAt(i--);
                    if (d.PlaybackClock > r.StopsAt + 1e-3f) continue;   // over already (played past)
                    reacting = r;
                    reactionStartedAt = Time.unscaledTime;
                    PanFromHere(ReactionBlendSeconds);
                    break;
                }
                if (reacting == null) return;
            }
            // Over once the battle plays on past the stop (its orders were given), or the player took the camera.
            bool begun = Time.unscaledTime - reactionStartedAt > 0.05f;
            if (d.PlaybackClock > reacting.StopsAt + 1e-3f || (begun && !Rig.ShotHeld(this)))
            {
                reacting = null;
                EndAim(ReactionBlendSeconds);
                d.SetMomentScale(this, 1f);
                return;
            }
            d.SetMomentScale(this, ReactionScale());
            TacticsCamera.Pose pose;
            if (ReactionPose(d, reacting, out pose)) Aim(pose, ReactionBlendSeconds, false);
        }

        private float ReactionScale()
        {
            float k = Mathf.Clamp01((Time.unscaledTime - reactionStartedAt) / ReactionEaseSeconds);
            return Mathf.Lerp(1f, ReactionSlowSpeed, Mathf.SmoothStep(0f, 1f, k));
        }

        /// <summary>Low behind the unit, looking at what it reacted to: the attacker, or where the danger comes down (an area
        /// whose caster can't see the unit, or no attacker to show).</summary>
        private bool ReactionPose(PlaybackDirector d, Reaction r, out TacticsCamera.Pose pose)
        {
            pose = default(TacticsCamera.Pose);
            var unit = d.FindView(r.UnitId);
            if (unit == null) return false;
            Vector3 me = unit.transform.position;
            var source = r.SourceId != null && r.SourceId != r.UnitId ? d.FindView(r.SourceId) : null;
            Vector3 other = r.Point;
            if (source != null && (!r.Area || Sees(source.transform.position, me))) other = source.transform.position;
            Vector3 flat = other - me; flat.y = 0f;
            float apart = flat.magnitude;
            float yaw = apart > 0.1f ? Quaternion.LookRotation(flat).eulerAngles.y + ReactionShoulderYaw : Rig.ShownYaw;
            pose = new TacticsCamera.Pose
            {
                Focus = Vector3.Lerp(me, other, 0.5f) + Vector3.up,
                Distance = Mathf.Clamp(ReactionMinDistance + apart * ReactionDistancePerMetre, ReactionMinDistance, ReactionMaxDistance),
                Yaw = yaw,
                Pitch = ReactionPitch,
            };
            return true;
        }

        /// <summary>Is there a clear line from 'from' to 'to' (at about chest height), past the battle's static geometry?</summary>
        private bool Sees(Vector3 from, Vector3 to)
        {
            Vector3 up = Vector3.up * 1.4f;
            return !Physics.Linecast(from + up, to + up, EnvironmentMask, QueryTriggerInteraction.Ignore);
        }

        // ------------------------------------------------------------------ aiming the shot

        private bool aiming;                    // a shot of ours is on the camera
        private TacticsCamera.Pose aimed;       // where it was last put
        private TacticsCamera.Pose panFrom;     // a pan from one shot's pose to the next (aimed then)
        private float panStartedAt = -1f, panSeconds;

        /// <summary>Put the shot at 'pose' (panning there from the last one, while a pan is on).</summary>
        private void Aim(TacticsCamera.Pose pose, float blend, bool locked)
        {
            if (panStartedAt >= 0f)
            {
                float k = (Time.unscaledTime - panStartedAt) / panSeconds;
                if (k >= 1f) panStartedAt = -1f;
                else pose = Blend(panFrom, pose, Mathf.SmoothStep(0f, 1f, k));
            }
            aimed = pose;
            aiming = true;
            Rig.Shot(this, pose, blend, locked);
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
