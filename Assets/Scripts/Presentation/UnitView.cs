using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Scene representation of a unit. Put this on the unit prefab you place in the Hierarchy.
    /// It never runs combat logic; it only knows how to present events for the Id it was given.
    /// Movement is computed from the playback clock (not accumulated per frame), so it stays
    /// correct while paused, scrubbed, or replayed at a different speed.
    ///
    /// Until there are animation clips, the Model child gets simple procedural poses, also driven by the playback
    /// clock: it leans back and squashes as a windup charges (trembling near the end), lunges forward when the action
    /// lands, flinches when hit (harder for Heavy), wobbles when interrupted and slumps while stunned. They switch off
    /// once the unit has an Animator with a controller.
    /// </summary>
    public class UnitView : MonoBehaviour
    {
        [Tooltip("Assigned at battle setup; matches Core.Unit.Id.")]
        public string UnitId;
        public Animator Animator;
        public Transform VfxAnchor;
        [Tooltip("The visual body the placeholder poses move. Found by name (\"Model\") if left empty.")]
        public Transform Model;
        [HideInInspector] public PlaybackDirector Director;
        /// <summary>The battle's effects (their windups drive a Makina's look), set with Director.</summary>
        [System.NonSerialized] public CombatVfx Vfx;

        /// <summary>The clock this view plays on, if not the battle's (Director.PlaybackClock): a plan's ghost (PlanGhost) runs on its own.</summary>
        [System.NonSerialized] public System.Func<float> ClockOverride;
        private float Clock { get { return ClockOverride != null ? ClockOverride() : Director.PlaybackClock; } }

        // Scripted motion along a path, a pure function of playback time.
        private List<Vector3> motionPath;
        private bool motionFlies;   // the walk is a flight: it keeps the path's heights
        private MoveInfo motionWalk;   // the walk under way: its speed and how that builds up (MoveInfo.DistanceAt)
        private float motionStart;
        private float motionLength;
        // Timed two-point motions (dash/shove, jump, fall) run over motionSeconds instead of at a speed.
        private enum TimedKind { None, Glide, Jump, Fall, Lift, Slam, Leap }
        private TimedKind timedKind;
        private float motionArc;   // a glide that bounds through the air: its peak height
        // Aerial slam (Heretic's Ascent) in progress: the shared flight, and whether this unit carries or is carried.
        private AerialSlamInfo slamPath;
        private bool slamCarrier;
        private float motionSeconds;
        private LeapArc leapArc;
        // A flying unit's height (EventType.Altitude): it goes from 'altitudeFrom' to 'altitudeTo' from altitudeStart on, whatever it does over the ground.
        private bool flies;
        private float altitudeFrom, altitudeTo, altitudeStart, altitudeSeconds;
        private Quaternion initialRotation;

        // Placeholder poses: start times on the playback clock (-1 = not playing).
        private const float LungeSeconds = 0.25f, FlinchSeconds = 0.2f, WobbleSeconds = 0.35f;
        private Vector3 modelPos, modelScale;
        private Quaternion modelRot;
        private float windupStart = -1f, windupEnd = -1f, lungeStart = -1f, flinchStart = -1f, wobbleStart = -1f, stunnedUntil = -1f;
        private float flinchStrength = 1f;
        // Carried by another unit (Subjugate): held in front of it until EndCarry.
        private UnitView carrier;
        private float carryOffset;
        private const float CarryHeight = 0.45f;
        private bool lungeOnResolve, dead;
        /// <summary>Its death has played (PlayDeath); false again once playback rewinds.</summary>
        public bool IsDead { get { return dead; } }
        // Lunge shapes for strikes in a run, in order: lean and reach scales, and a sideways roll (degrees). The first is the plain one.
        private static readonly Vector3[] Lunges = { new Vector3(1f, 1f, 0f), new Vector3(0.75f, 0.8f, 12f), new Vector3(1.15f, 1.1f, -10f), new Vector3(0.6f, 1.2f, 7f), new Vector3(1f, 0.7f, -14f) };
        private const float LungeRunSeconds = 1.2f;
        private int lungeVariant;
        // The same ability used again within RunSeconds of landing (A Thousand Cuts' follow-ups): every other use plays its
        // second set of clips ("<id>.Windup2" / ".Strike2"), if the model has them.
        private const float RunSeconds = 2.5f;
        private string runAction;
        private float runAt = -1f;
        private bool secondOfRun;
        // The ability it is channeling, whose later hits (Ruin, A Million Cuts) each replay its strike, and when the last landed.
        private string channelAction;
        private float channelHitAt;
        // A channel's strike clip runs on past it by less than ChannelTailSeconds, its last ChannelReturnSeconds back to rest.
        private const float ChannelTailSeconds = 1f, ChannelReturnSeconds = 0.5f;
        private const float ChannelHitGap = 0.04f;   // events closer than this are one hit's
        // The ability it is charging, if that has a windup clip of its own: held until released, but for walking.
        private string chargeAction;
        private float chargeStart, chargeSeconds;
        private bool chargeWalking;

        /// <summary>What an ability is being used on: a unit, faced wherever it goes until LocksAt, then a point.</summary>
        private struct CastAim
        {
            public UnitView At;
            public Vector3 Point;
            public float LocksAt;
            public bool Held;   // it is being used now, so its user keeps facing it
        }
        // Its own ability's, and that of a reaction alongside it (a shot from Take Aim), which goes first.
        private CastAim castAim, reactionAim;
        private const float AimLockSeconds = 0.1f;   // an attack commits to its direction this long before it lands (BattleRules.DodgeLead)

        private void Awake()
        {
            initialRotation = transform.rotation;
            initialScale = transform.localScale;
            if (Model == null) Model = transform.Find("Model");
            if (Model != null) { modelPos = Model.localPosition; modelRot = Model.localRotation; modelScale = Model.localScale; }
        }

        /// <summary>Resize the Model (UnitLooks' body proportions); the placeholder poses squash and stretch from this size.</summary>
        public void SetBodyScale(Vector3 scale)
        {
            if (Model == null) return;
            modelScale = scale;
            Model.localScale = scale;
        }

        public void ResetTo(Unit unit)
        {
            motionPath = null;
            settling = false;
            timedKind = TimedKind.None;
            carrier = null;
            flies = unit.IsFlyer;
            altitudeFrom = altitudeTo = unit.Position.y;
            transform.position = unit.Position;
            transform.rotation = initialRotation;
            windupStart = windupEnd = lungeStart = flinchStart = wobbleStart = stunnedUntil = -1f;
            dead = false;
            ownClipUntil = -1f;
            runAction = null;
            secondOfRun = false;
            channelAction = null;
            chargeAction = null;
            castAim = reactionAim = default(CastAim);
            Uncrumble();
            Unmirror();
            MakinaLooks.Restore(this);
            ApplyPose(0f, 0f, 0f, 0f);
            if (Animator != null) { Animator.Rebind(); Animator.Update(0f); }
        }

        /// <summary>Walk the path as the sim does (m/s over the ground, its speed building up: MoveInfo.DistanceAt), feet on the
        /// terrain; a flight (MoveInfo.Fly) goes through the air at the path's heights.</summary>
        public void BeginMotion(MoveInfo walk, float startSimTime)
        {
            Unslam();
            var path = walk.Path;
            motionFlies = walk.Fly;
            motionPath = path;
            motionWalk = walk;
            motionStart = startSimTime;
            motionLength = 0f;
            timedKind = TimedKind.None;
            for (int i = 1; i < path.Count; i++) motionLength += LegLength(path[i - 1], path[i]);
        }

        /// <summary>A dash, shove or pull from 'from' to 'to' over 'seconds', feet on the terrain (a dash off a ledge steps down).</summary>
        /// arc: a bound through the air, this high at its peak (Opening Theorem).
        /// keepFacing: it stays turned the way it was (a dash back or to the side, PlayDash), rather than facing where it goes.
        public void BeginGlide(Vector3 from, Vector3 to, float seconds, float startSimTime, float arc = 0f, bool keepFacing = false)
        {
            BeginTimed(TimedKind.Glide, from, to, seconds, startSimTime);
            motionArc = arc;
            glideKeepsFacing = keepFacing;
        }
        private bool glideKeepsFacing;

        /// <summary>A jump across a height change, along the sim's arc (TerrainMap.JumpY).</summary>
        public void BeginJump(Vector3 from, Vector3 to, float seconds, float startSimTime) { BeginTimed(TimedKind.Jump, from, to, seconds, startSimTime); }

        /// <summary>Knocked off a ledge or out of a jump: carried toward 'to' while dropping faster and faster onto it.</summary>
        public void BeginFall(Vector3 from, Vector3 to, float seconds, float startSimTime) { BeginTimed(TimedKind.Fall, from, to, seconds, startSimTime); }

        /// <summary>Raised straight up from 'from' to 'to' over 'seconds' (Amblivate), then held there until the next motion (its fall).</summary>
        public void BeginLift(Vector3 from, Vector3 to, float seconds, float startSimTime) { BeginTimed(TimedKind.Lift, from, to, seconds, startSimTime); }

        /// <summary>Leaping along a curve (Crash Down, a hover's rise). keepFacing: it doesn't turn to where it goes.</summary>
        public void BeginLeap(LeapArc arc, float startSimTime, bool keepFacing = false)
        {
            glideKeepsFacing = keepFacing;
            BeginTimed(TimedKind.Leap, arc.From, arc.To, arc.Seconds, startSimTime);
            leapArc = arc;
        }

        /// <summary>It doesn't fly any more: its moves take it up and down again.</summary>
        public void EndFlight() { flies = false; }

        /// <summary>It flies, and goes up or down to 'height' over 'seconds'.</summary>
        public void BeginAltitude(float height, float seconds, float startSimTime)
        {
            flies = true;
            // Straight on from the last one, if that was just now (several can come in one long frame), else from where it is.
            float since = startSimTime - altitudeStart;
            altitudeFrom = since >= 0f && since <= altitudeSeconds + 0.02f ? Mathf.Lerp(altitudeFrom, altitudeTo, since / Mathf.Max(0.01f, altitudeSeconds)) : transform.position.y;
            altitudeTo = height;
            altitudeStart = startSimTime;
            altitudeSeconds = Mathf.Max(0.01f, seconds);
            if (timedKind == TimedKind.Fall || timedKind == TimedKind.Lift) { timedKind = TimedKind.None; motionPath = null; }   // up from where that left it
        }

        /// <summary>Held up in front of 'by' (Subjugate), 'offset' metres along its facing, until EndCarry.</summary>
        public void BeginCarry(UnitView by, float offset)
        {
            carrier = by;
            carryOffset = offset;
            motionPath = null;
        }

        /// <summary>Put down where the simulation left it.</summary>
        public void EndCarry(Vector3 position)
        {
            carrier = null;
            settling = false;
            transform.position = position;
        }

        /// <summary>
        /// Heretic's Ascent: follow the slam's flight (AerialSlamPath, the same curve the simulation uses). The carrier leaps up,
        /// hangs and drops back, arching back as it slams; the one carried swings over its head, turning over, to land behind it.
        /// </summary>
        public void BeginAerialSlam(AerialSlamInfo path, bool isCarrier)
        {
            Unslam();
            carrier = null;
            slamPath = path;
            slamCarrier = isCarrier;
            motionPath = new List<Vector3> { path.CarrierStart, path.Landing };
            timedKind = TimedKind.Slam;
            motionStart = path.Start;
            motionSeconds = Mathf.Max(0.01f, AerialSlamPath.End(path) - path.Start);
        }

        private void UpdateSlam()
        {
            float t = Mathf.Min(Clock, AerialSlamPath.End(slamPath));
            Vector3 f = slamPath.Facing;
            Vector3 back = Vector3.Cross(f, Vector3.up);   // turning about this tips a body's top toward the carrier's back
            if (slamCarrier)
            {
                transform.position = AerialSlamPath.Carrier(slamPath, t);
                float s = t - slamPath.Start - slamPath.Rise - slamPath.Hold;
                float arch = s > 0f ? Mathf.Sin(Mathf.Clamp01(s / Mathf.Max(1e-4f, slamPath.Slam)) * Mathf.PI) * 30f : 0f;   // upright again as it lands
                transform.rotation = Quaternion.AngleAxis(arch, back) * Quaternion.LookRotation(f);
                return;
            }
            var tilt = Quaternion.AngleAxis(AerialSlamPath.Swing(slamPath, t) * Mathf.Rad2Deg, back);
            transform.rotation = tilt * Quaternion.LookRotation(-f);   // facing its captor, turning over with the swing
            transform.position = AerialSlamPath.HeldCenter(slamPath, t) - tilt * Vector3.up * slamPath.HeldHalfHeight;
        }

        /// <summary>Leaving a slam's motion: stand upright again, facing as it did.</summary>
        private void Unslam()
        {
            if (timedKind != TimedKind.Slam) return;
            timedKind = TimedKind.None;
            transform.rotation = Quaternion.LookRotation(slamCarrier ? slamPath.Facing : -slamPath.Facing);
        }

        private void BeginTimed(TimedKind kind, Vector3 from, Vector3 to, float seconds, float startSimTime)
        {
            Unslam();
            motionArc = 0f;
            motionPath = new List<Vector3> { from, to };
            timedKind = kind;
            motionStart = startSimTime;
            motionSeconds = Mathf.Max(0.01f, seconds);
        }

        /// <summary>Stop scripted movement where the simulation says the unit ended up (a cancelled walk stops mid-path).</summary>
        public void EndMotion(Vector3 finalPosition)
        {
            Unslam();
            float y = transform.position.y, rise = Mathf.Abs(finalPosition.y - y);
            bool midStep = motionPath != null && timedKind == TimedKind.None && !flies && rise > 0.01f && rise <= TerrainMap.StepHeight && FlatDistance(transform.position, finalPosition) < StepAhead;
            transform.position = midStep ? TerrainMap.Level(finalPosition, y) : finalPosition;
            altitudeFrom = altitudeTo = finalPosition.y;
            motionPath = null;
            settling = midStep;
        }

        private TerrainMap Terrain
        {
            get { return Director != null && Director.Timeline != null && Director.Timeline.InitialState != null ? Director.Timeline.InitialState.Terrain : null; }
        }

        /// <summary>How far a leg of its way counts as: over the ground, but a flying unit's speed is along its way, up and down too (FlightSystem.Step).</summary>
        private float LegLength(Vector3 a, Vector3 b) { return flies || motionFlies ? Vector3.Distance(a, b) : FlatDistance(a, b); }
        private static float FlatDistance(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

        private void Update()
        {
            if (carrier == null) UpdateMotion();
            if (flies && !dead && carrier == null && Director != null && timedKind != TimedKind.Fall && timedKind != TimedKind.Lift && timedKind != TimedKind.Slam
                && !(motionPath != null && motionFlies && timedKind == TimedKind.None))   // its way has its own heights
            {
                float k = Mathf.Clamp01((Clock - altitudeStart) / Mathf.Max(0.01f, altitudeSeconds));
                transform.position = TerrainMap.Level(transform.position, Mathf.Lerp(altitudeFrom, altitudeTo, k));
            }
            UpdatePose();
            UpdateAnimator();
            UpdateCrumble();
        }

        // ---- Animator (a real model: UnitDefinition.Model, set up by UnitLooks; its controller made by UnitModelImport)

        private RuntimeAnimatorController paramsFor;
        private readonly HashSet<string> animatorParams = new HashSet<string>();
        private readonly Dictionary<string, float> clipSeconds = new Dictionary<string, float>();
        // An ability's own Channel, Dash or Strike clip has just begun: until then, the dash events of its own movement (Axe's
        // blink and fall, Phantom Strike's dash) don't put the plain dash clips over it.
        private float ownClipUntil = -1f;
        private const float OwnClipSeconds = 0.08f, OwnDashSeconds = 0.25f;
        private bool OwnClipBegun { get { return Director != null && Clock < ownClipUntil; } }
        // A dash to the left plays the side dash mirrored (the model flipped left for right) until this time.
        private float mirrorUntil = -1f;
        private bool mirrored;

        /// <summary>Does the Animator's controller have this parameter? (A controller without it is left alone, no warnings.)</summary>
        private bool HasParam(string name)
        {
            if (Animator == null || Animator.runtimeAnimatorController == null) return false;
            if (paramsFor != Animator.runtimeAnimatorController)
            {
                paramsFor = Animator.runtimeAnimatorController;
                animatorParams.Clear();
                foreach (var p in Animator.parameters) animatorParams.Add(p.name);
                clipSeconds.Clear();
                foreach (var c in paramsFor.animationClips) if (c != null) clipSeconds[c.name] = c.length;
            }
            return animatorParams.Contains(name);
        }

        /// <summary>The Animator state of an ability's own clip ("slash.Windup" plays as state "slash Windup"; see UnitModelImport).</summary>
        private static string AbilityState(string actionId, string phase) { return actionId + " " + phase; }

        /// <summary>'phase', or its second version when it is that one's turn in a run and the ability has one.</summary>
        private string TurnOf(string actionId, string phase)
        {
            return secondOfRun && actionId == runAction && HasState(AbilityState(actionId, phase + "2")) ? phase + "2" : phase;
        }

        /// <summary>Does the controller have a state of this name (an ability's own clip)?</summary>
        private bool HasState(string state)
        {
            if (Animator == null || Animator.runtimeAnimatorController == null || string.IsNullOrEmpty(state)) return false;
            return Animator.HasState(0, Animator.StringToHash(Animator.GetLayerName(0) + "." + state));
        }

        /// <summary>Does its model have a windup clip of this ability's own?</summary>
        public bool HasOwnWindup(string actionId) { return HasState(AbilityState(actionId, "Windup")); }

        private float ClipSeconds(string clip)
        {
            HasParam("");   // fills the cache for this controller
            float s;
            return clipSeconds.TryGetValue(clip, out s) ? s : -1f;
        }

        private void Play(string state) { Animator.CrossFadeInFixedTime(state, 0.05f, 0); }

        /// <summary>Play an ability's own clip for a moment it may move in, holding off that movement's dash clip (which may
        /// have been asked for just before it, too) for 'seconds'.</summary>
        private void PlayOwn(string state, float seconds)
        {
            Play(state);
            if (HasParam("Dodge")) Animator.ResetTrigger("Dodge");
            if (Director != null) ownClipUntil = Clock + seconds;
        }

        private void Mirror(bool on)
        {
            if (Animator == null || mirrored == on) return;
            var t = Animator.transform;
            var s = t.localScale; s.x = -s.x; t.localScale = s;
            mirrored = on;
        }
        private void Unmirror() { Mirror(false); mirrorUntil = -1f; }

        /// <summary>The states that last as long as something in the battle does: walking (a walk, not a dash or a shove)
        /// and stunned.</summary>
        private void UpdateAnimator()
        {
            if (mirrored && Director != null && (Clock >= mirrorUntil || Clock < mirrorUntil - 1f)) Unmirror();
            if (Animator == null || Director == null || dead) return;
            bool walking = motionPath != null && timedKind == TimedKind.None && carrier == null
                           && !motionWalk.StandsAt(Clock - motionStart) && motionWalk.DistanceAt(Clock - motionStart) < motionLength;
            if (HasParam("Moving")) Animator.SetBool("Moving", walking);
            if (chargeAction != null && walking != chargeWalking)
            {
                // Walking on while it charges: it runs, then takes the charge's pose up again where that has got to.
                chargeWalking = walking;
                if (walking && HasState("Run")) Play("Run");
                else
                {
                    float share = Mathf.Clamp01((Clock - chargeStart) / Mathf.Max(0.01f, chargeSeconds));
                    Animator.CrossFadeInFixedTime(AbilityState(chargeAction, "Windup"), 0.1f, 0, share * ClipSeconds(chargeAction + ".Windup"));
                }
            }
            if (HasParam("Stunned")) Animator.SetBool("Stunned", Clock < stunnedUntil);
        }

        // A carried unit follows its carrier after the carrier has moved this frame.
        private void LateUpdate()
        {
            if (carrier == null) { HoldAim(); return; }   // once everyone has moved
            Vector3 f = carrier.transform.forward; f.y = 0f;
            f = f.sqrMagnitude > 1e-6f ? f.normalized : Vector3.forward;
            transform.position = carrier.transform.position + f * carryOffset + Vector3.up * CarryHeight;
            transform.rotation = Quaternion.LookRotation(-f);   // facing its captor
        }

        private const float StepSpeed = 10f, StepAhead = 0.4f;
        private float stepClock, stepSeconds;
        private bool settling;   // stopped halfway up or down a step: on to altitudeTo, whether or not the battle is held for orders

        /// <summary>Its height on the way to 'ground': up or down a step (TerrainMap.StepHeight) quickly, not at once.</summary>
        private float Stepped(float ground)
        {
            float y = transform.position.y;
            return stepSeconds < 0f || Mathf.Abs(ground - y) > TerrainMap.StepHeight + 0.05f ? ground : Mathf.MoveTowards(y, ground, StepSpeed * stepSeconds);
        }

        private void UpdateMotion()
        {
            if (Director != null) { stepSeconds = Clock - stepClock; stepClock = Clock; }
            if (motionPath != null || carrier != null) settling = false;
            if (settling)
            {
                transform.position = TerrainMap.Level(transform.position, Mathf.MoveTowards(transform.position.y, altitudeTo, StepSpeed * Time.unscaledDeltaTime));
                settling = transform.position.y != altitudeTo;
            }
            if (motionPath == null || Director == null) return;
            var terrain = Terrain;
            if (timedKind == TimedKind.Slam) { UpdateSlam(); return; }
            if (timedKind != TimedKind.None)
            {
                Vector3 from = motionPath[0], to = motionPath[1];
                float k = Mathf.Clamp01((Clock - motionStart) / motionSeconds);
                if (timedKind == TimedKind.Leap)
                {
                    transform.position = leapArc.At(k);
                    Vector3 way = to - from; way.y = 0f;
                    if (way.sqrMagnitude > 1e-4f && !glideKeepsFacing) transform.rotation = Quaternion.LookRotation(way);
                    return;
                }
                Vector3 p = Vector3.Lerp(from, to, k);
                float ground = terrain != null ? terrain.HeightAt(TerrainMap.Level(p, transform.position.y)) : p.y;   // the floor it is on
                if (timedKind == TimedKind.Lift) { float e = k * k * (3f - 2f * k); p = Vector3.Lerp(from, to, e); transform.position = p; return; }
                if (timedKind == TimedKind.Jump) p.y = TerrainMap.JumpY(from, to, k);
                else if (timedKind == TimedKind.Fall) p.y = Mathf.Max(ground, from.y + (to.y - from.y) * k * k);
                else if (terrain != null) p.y = Stepped(ground);
                if (timedKind == TimedKind.Glide && motionArc > 0f) p.y += motionArc * 4f * k * (1f - k);
                transform.position = p;
                // Shoves and falls keep the unit facing whoever hit it; dashes and jumps face where they go.
                Vector3 dir = to - from; dir.y = 0f;
                if (timedKind != TimedKind.Fall && !(timedKind == TimedKind.Glide && glideKeepsFacing) && dir.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(dir);
                return;
            }

            Vector3 at, facing;
            float floor = WalkAt(Clock, transform.position.y, out at, out facing);
            if (terrain != null && !motionFlies) at.y = Stepped(floor);   // the sim jumps the high edges (a Jump event takes over there)
            transform.position = at;
            if (facing.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(facing);
        }

        /// <summary>Where along its way its walk has it at 'clock' ('at', at the way's own height) and which way it goes. Returns the
        /// floor its feet are on or going up to, for one standing at height 'y': they go up as its body gets to a ledge.</summary>
        private float WalkAt(float clock, float y, out Vector3 at, out Vector3 facing)
        {
            var terrain = Terrain;
            float traveled = Mathf.Clamp(motionWalk.DistanceAt(clock - motionStart), 0f, motionLength);
            at = motionPath[motionPath.Count - 1]; facing = Vector3.zero;
            for (int i = 1; i < motionPath.Count; i++)
            {
                float seg = LegLength(motionPath[i - 1], motionPath[i]);
                if (traveled > seg && i < motionPath.Count - 1) { traveled -= seg; continue; }
                float t = seg > 1e-5f ? Mathf.Clamp01(traveled / seg) : 1f;
                facing = motionPath[i] - motionPath[i - 1];
                facing.y = 0f;
                at = Vector3.Lerp(motionPath[i - 1], motionPath[i], t);
                if (terrain == null || motionFlies) break;
                Vector3 ahead = at + Vector3.ClampMagnitude(facing * (1f - t), StepAhead);
                return Mathf.Max(terrain.HeightAt(TerrainMap.Level(at, y)), terrain.HeightAt(TerrainMap.Level(ahead, y)));
            }
            return at.y;
        }

        private bool ProceduralPoses { get { return Model != null && (Animator == null || Animator.runtimeAnimatorController == null); } }

        /// <summary>Sums whichever placeholder poses are playing into a lean (degrees, + = forward), squash, forward
        /// offset and roll for the Model, pivoting at the feet.</summary>
        private void UpdatePose()
        {
            if (!ProceduralPoses || Director == null || dead) return;
            float t = Clock;
            float lean = 0f, squash = 0f, forward = 0f, roll = 0f, tremble = 0f;

            if (windupStart >= 0f && t < windupEnd)
            {
                float p = Mathf.Clamp01((t - windupStart) / Mathf.Max(0.01f, windupEnd - windupStart));
                float e = p * p * (3f - 2f * p);
                lean -= 14f * e;           // coil back
                squash += 0.1f * e;        // and down
                tremble = p * p * p * 2.5f;   // shaking just before it goes
            }
            if (lungeStart >= 0f && t - lungeStart < LungeSeconds)
            {
                float s = Mathf.Sin(Mathf.PI * (t - lungeStart) / LungeSeconds);
                var v = Lunges[lungeVariant % Lunges.Length];
                lean += 20f * v.x * s;
                forward += 0.35f * v.y * s;
                roll += v.z * s;
            }
            if (flinchStart >= 0f && t - flinchStart < FlinchSeconds)
            {
                float s = Mathf.Sin(Mathf.PI * (t - flinchStart) / FlinchSeconds);
                lean -= 12f * flinchStrength * s;
                forward -= 0.12f * flinchStrength * s;
            }
            if (wobbleStart >= 0f && t - wobbleStart < WobbleSeconds)
            {
                float k = (t - wobbleStart) / WobbleSeconds;
                roll += 10f * (1f - k) * Mathf.Sin(k * Mathf.PI * 4f);
            }
            if (t < stunnedUntil)
            {
                lean += 10f;      // slumped forward
                squash += 0.06f;
                roll += 4f * Mathf.Sin(t * 3f);
            }
            if (tremble > 0f) roll += tremble * Mathf.Sin(t * 70f);
            ApplyPose(lean, squash, forward, roll);
        }

        private void ApplyPose(float lean, float squash, float forward, float roll)
        {
            if (Model == null || !ProceduralPoses) return;
            Quaternion r = Quaternion.Euler(lean, 0f, roll);
            Model.localPosition = r * modelPos + new Vector3(0f, 0f, forward);
            Model.localRotation = r * modelRot;
            Model.localScale = new Vector3(modelScale.x * (1f + squash * 0.5f), modelScale.y * (1f - squash), modelScale.z * (1f + squash * 0.5f));
        }

        public void FaceToward(Vector3 point)
        {
            Vector3 look = point - transform.position; look.y = 0f;
            if (look.sqrMagnitude > 1e-6f) transform.rotation = Quaternion.LookRotation(look);
        }

        /// <summary>It begins using an ability on 'at', or toward 'point' (zero: neither, a wait), landing 'seconds' after 'start':
        /// it faces that way until EndAim. reaction: one alongside whatever it is doing.</summary>
        public void BeginAim(UnitView at, Vector3 point, float start, float seconds, bool reaction)
        {
            if (at != null && at.carrier == this) at = null;   // throwing the one it holds: toward the point
            bool onItself = at == this;
            var aim = new CastAim { At = at, Point = at != null ? at.transform.position : point, LocksAt = start + seconds - AimLockSeconds };
            aim.Held = !onItself && (at != null || point != Vector3.zero);
            if (reaction) reactionAim = aim; else castAim = aim;
            if (aim.Held) glideKeepsFacing = true;   // the step or shove it is still in turns it no more
            HoldAim();
        }

        /// <summary>It goes on facing what it just used an ability on, for a channel of 'seconds' from 'start'.</summary>
        public void KeepAim(UnitView at, float start, float seconds)
        {
            if (at != null && at != this) castAim.At = at;
            castAim.Held = castAim.At != this && (castAim.At != null || castAim.Point != Vector3.zero);
            castAim.LocksAt = start + seconds - AimLockSeconds;
        }

        /// <summary>That ability has landed, or was cut short: it stays as it is turned until something else turns it.</summary>
        public void EndAim(bool reaction) { if (reaction) reactionAim.Held = false; else castAim.Held = false; }

        /// <summary>Is it held to facing what it uses an ability on?</summary>
        public bool Aiming { get { return reactionAim.Held || castAim.Held; } }

        private void HoldAim()
        {
            if (!Aiming || dead || carrier != null) return;
            if (reactionAim.Held) FaceAim(ref reactionAim); else FaceAim(ref castAim);
        }

        private void FaceAim(ref CastAim aim)
        {
            if (aim.At != null)
            {
                aim.Point = aim.At.transform.position;
                if (Director != null && Clock >= aim.LocksAt) aim.At = null;
            }
            if (motionPath != null)
            {
                if (timedKind == TimedKind.Slam) return;
                if (timedKind == TimedKind.Glide && !glideKeepsFacing && Clock < motionStart + motionSeconds) return;   // a dash of its own faces where it goes
                glideKeepsFacing = true;   // over, it doesn't turn it back
            }
            if (FlatDistance(aim.Point, transform.position) > MinAimDistance) FaceToward(aim.Point);
        }
        private const float MinAimDistance = 0.2f;   // on the very spot it aimed at (a teleport there), it stays as it is

        // ---- Presentation hooks: fill in with your animation controller / VFX ----
        /// channel: the channel an ability lands at the end of, shown as its windup: its Channel clip, else its Windup again.
        public void PlayWindup(string actionId, float windupSeconds, UnitView target, bool channel = false)
        {
            if (!channel && FromChannel(actionId)) { if (target != null) FaceToward(target.transform.position); return; }
            chargeAction = null;
            if (!channel) secondOfRun = Director != null && actionId == runAction && Clock >= runAt && Clock - runAt < RunSeconds && !secondOfRun;
            string phase = channel && HasState(AbilityState(actionId, "Channel")) ? "Channel" : TurnOf(actionId, "Windup");
            if (target != null) FaceToward(target.transform.position);
            // Waits, holds and instant actions (Block) have no windup to show and no lunge to make.
            lungeOnResolve = windupSeconds > 0f;
            if (lungeOnResolve && Director != null) { windupStart = Clock; windupEnd = windupStart + windupSeconds; }
            // A model's windup clip (the ability's own, else the shared one) is stretched to the windup's length. Block (no
            // windup) moves nothing: its shield alone shows it.
            if (windupSeconds > 0f)
            {
                string own = AbilityState(actionId, phase);
                bool hasOwn = HasState(own);
                float clip = ClipSeconds(hasOwn ? actionId + "." + phase : "Windup");
                if (HasParam("WindupSpeed")) Animator.SetFloat("WindupSpeed", clip > 0f ? clip / windupSeconds : 1f);
                if (hasOwn && channel) PlayOwn(own, OwnClipSeconds);
                else if (hasOwn) Play(own);
                else Trigger("Windup");
            }
            else
            {
                // An instant ability with a windup clip of its own (a Transcended Parry) plays it at its own speed.
                string own = AbilityState(actionId, phase);
                if (HasState(own))
                {
                    if (HasParam("WindupSpeed")) Animator.SetFloat("WindupSpeed", 1f);
                    Play(own);
                }
            }
        }

        /// <summary>A charge begins, full in 'seconds': its ability's own windup clip over that time, then held. (Without one
        /// it stands as it was.)</summary>
        public void PlayCharge(string actionId, float seconds)
        {
            if (Director == null || seconds <= 0f || !HasState(AbilityState(actionId, "Windup"))) return;
            PlayWindup(actionId, seconds, null);
            chargeAction = actionId;
            chargeStart = Clock;
            chargeSeconds = seconds;
            chargeWalking = false;
        }

        /// <summary>It channels 'actionId' from 'at' on (null: no longer).</summary>
        public void SetChannel(string actionId, float at) { channelAction = actionId; channelHitAt = at; }

        /// <summary>A channel that had already landed is over. Broken: the strike clip that shows it is dropped where it is.
        /// Ended with more of the clip to go than its way back to rest (a Soulseeker stopped early, a shot from Take Aim at the
        /// last moment): it goes on from there. A hit, stun or death that broke it plays its own clip, so only a strike still
        /// playing gives way.</summary>
        public void EndChannel(string actionId, bool broken)
        {
            if (Animator == null || Animator.IsInTransition(0) || !HasState("Idle")) return;
            var state = Animator.GetCurrentAnimatorStateInfo(0);
            if (!state.IsName(AbilityState(actionId, "Strike")) && !state.IsName(AbilityState(actionId, "Strike2"))) return;
            if (broken) Play("Idle");
            else if ((1f - state.normalizedTime) * state.length > ChannelTailSeconds)
                Animator.CrossFadeInFixedTime(state.fullPathHash, 0.1f, 0, state.length - ChannelReturnSeconds);
        }

        /// <summary>Another ability used from inside a channel that has a second strike (a shot taken from Take Aim) shows as that
        /// strike, which goes back to the channel's own pose.</summary>
        private bool FromChannel(string actionId)
        {
            return channelAction != null && actionId != channelAction && HasState(AbilityState(channelAction, "Strike2"));
        }

        /// <summary>
        /// One of its hits landed or missed at 'at' ('actionId' null: not said which ability's). One that its channel dealt
        /// after the first plays the strike again, the two sets of clips turn about; only for an ability that has both.
        /// </summary>
        public void PlayChannelHit(string actionId, float at, UnitView target)
        {
            if (channelAction == null || (actionId != null && actionId != channelAction) || at - channelHitAt < ChannelHitGap) return;
            if (!HasState(AbilityState(channelAction, "Strike2"))) return;
            channelHitAt = at;
            runAction = channelAction;
            runAt = Clock;
            secondOfRun = !secondOfRun;
            // One aimed at a point holds that way; any other turns to each unit it hits.
            if (target != null && target != this && !(castAim.Held && castAim.At == null))
            {
                if (castAim.Held) castAim.At = target;
                FaceToward(target.transform.position);
            }
            PlayOwn(AbilityState(channelAction, TurnOf(channelAction, "Strike")), OwnClipSeconds);
        }

        public void PlayResolve(string actionId)
        {
            if (FromChannel(actionId)) { channelHitAt = Clock; PlayOwn(AbilityState(channelAction, "Strike2"), OwnClipSeconds); return; }
            chargeAction = null;
            // The ability's own clips: its dash (Phantom Strike's, straight into its strike), else its strike. Without them
            // the shared Strike, for what wound up.
            string dash = AbilityState(actionId, "Dash"), strike = AbilityState(actionId, TurnOf(actionId, "Strike"));
            if (Director != null) { runAction = actionId; runAt = Clock; }
            if (HasState(dash))
            {
                PlayOwn(dash, OwnDashSeconds);
                lungeOnResolve = false;
            }
            else if (HasState(strike))
            {
                PlayOwn(strike, OwnClipSeconds);
                lungeOnResolve = false;
            }
            windupStart = -1f;
            if (lungeOnResolve && Director != null)
            {
                // Lunges in quick succession (a run of rapid strikes) each lean a different way.
                float now = Clock;
                lungeVariant = lungeStart >= 0f && now - lungeStart < LungeRunSeconds && now >= lungeStart ? lungeVariant + 1 : 0;
                lungeStart = now;
            }
            if (lungeOnResolve) Trigger("Resolve");   // only what wound up strikes (not a Block, a wait or an instant)
            lungeOnResolve = false;
        }

        /// <summary>Haste/slow: drive an Animator float (e.g. a speed multiplier on windup/recovery states).</summary>
        public void PlaySpeedChanged(float actionSpeed) { if (Animator != null) Animator.SetFloat("ActionSpeed", actionSpeed); }
        public void PlayInterrupted()
        {
            chargeAction = null;
            windupStart = -1f;
            lungeOnResolve = false;
            if (Director != null) wobbleStart = Clock;
            Trigger("Interrupted");
        }
        public void PlayHit(ImpactType impact)
        {
            flinchStrength = impact == ImpactType.Heavy ? 1.7f : 1f;
            if (Director != null) flinchStart = Clock;
            Trigger(impact == ImpactType.Heavy ? "HitHeavy" : "HitLight");
        }
        /// <summary>A dodge where it stands (a dash to somewhere comes as PlayDash): a quick sway to the side.</summary>
        public void PlayDodge()
        {
            if (OwnClipBegun) return;
            if (HasParam("DashDir")) Animator.SetInteger("DashDir", 2);
            Trigger("Dodge");
        }

        /// <summary>
        /// A dash of its own from 'from' to 'to' (the Dash, a dodge's, an ability's that has no dash clip of its own): the
        /// forward, back or side dash by where it goes against where the unit faces now (a dash to the left is the side
        /// dash mirrored). True: it keeps facing that way during the glide (back and side dashes); false: it turns to face
        /// where it goes (forward ones).
        /// </summary>
        public bool PlayDash(Vector3 from, Vector3 to)
        {
            if (OwnClipBegun) return false;   // the ability's own clip is playing
            Vector3 dir = to - from; dir.y = 0f;
            if (dir.sqrMagnitude < 1e-6f) { PlayDodge(); return true; }
            Vector3 fwd = transform.forward; fwd.y = 0f;
            float angle = Vector3.SignedAngle(fwd, dir, Vector3.up);   // + = to the right
            int kind = Mathf.Abs(angle) <= 50f ? 0 : Mathf.Abs(angle) >= 130f ? 1 : angle > 0f ? 2 : 3;
            if (HasParam("DashDir")) Animator.SetInteger("DashDir", kind);
            Trigger("Dodge");
            if (kind == 3 && Animator != null && Director != null)
            {
                Mirror(true);
                mirrorUntil = Clock + BattleSimulation.DashDuration + 0.1f;
            }
            return kind != 0;
        }
        public void PlayStun(float seconds)
        {
            if (Director != null) stunnedUntil = Clock + seconds;
            Trigger("Stun");
        }
        /// <summary>Let go of a stun before its time.</summary>
        public void EndStun() { stunnedUntil = -1f; }
        public void PlayUnravel() { Trigger("Unravel"); }
        /// <summary>Down. crumble: its body crumbles to dust CorpseSeconds later (an enemy's: UpdateCrumble).</summary>
        public void PlayDeath(bool crumble = false)
        {
            crumbles = crumble && Director != null;
            if (Director != null) diedAt = Clock;
            if (carrier == null) UpdateMotion();   // it falls where its move had taken it by now (no frame has shown that in a catch-up)
            motionPath = null;
            carrier = null;
            ApplyPose(0f, 0f, 0f, 0f);
            dead = true;
            if (MakinaLooks.Shatter(this, Director == null || !Director.CatchingUp)) return;   // a Makina leaves no body: it bursts apart
            if (Animator == null)
            {
                // Placeholder until there is a death clip: tip the unit over so it reads as down.
                transform.rotation = transform.rotation * Quaternion.Euler(-90f, 0f, 0f);
                transform.position += Vector3.up * 0.5f;
            }
            if (HasParam("Dead")) Animator.SetBool("Dead", true);   // nothing plays over the death after this
            Trigger("Death");
        }

        // ---- An enemy's corpse crumbling to dust (CombatVfx throws the dust), on the playback clock so it rewinds and scrubs.

        /// <summary>Seconds a fallen enemy's body lies there before it crumbles, and how long the crumbling takes.</summary>
        public const float CorpseSeconds = 3f, CrumbleSeconds = 1.2f;
        private bool crumbles;
        private float diedAt, crumbled;
        private Vector3 initialScale, crumbleFrom;
        private readonly List<Renderer> crumbleRenderers = new List<Renderer>();

        private void UpdateCrumble()
        {
            if (!dead || !crumbles || Director == null) return;
            SetCrumble(Mathf.Clamp01((Clock - diedAt - CorpseSeconds) / CrumbleSeconds));
        }

        /// <summary>0: the body as it fell; 1: gone. In between it slumps into the ground and thins out.</summary>
        private void SetCrumble(float k)
        {
            if (Mathf.Approximately(k, crumbled)) return;
            if (crumbled <= 0f)
            {
                crumbleFrom = transform.position;
                // Only what is showing as it starts is crumbled away (and brought back): a model's hidden capsule stays hidden.
                crumbleRenderers.Clear();
                foreach (var r in GetComponentsInChildren<Renderer>(true))
                    if (!(r is ParticleSystemRenderer) && !r.forceRenderingOff && r.gameObject.name != "HighlightShell" && r.gameObject.name != "TacticalEdges") crumbleRenderers.Add(r);
            }
            crumbled = k;
            float e = k * k;
            transform.position = crumbleFrom + Vector3.down * (0.5f * e);
            transform.localScale = new Vector3(initialScale.x * (1f + 0.15f * k), initialScale.y * (1f - 0.7f * e), initialScale.z * (1f + 0.15f * k));
            bool gone = k >= 1f;
            foreach (var r in crumbleRenderers) if (r != null) r.forceRenderingOff = gone;
        }

        private void Uncrumble()
        {
            if (crumbled > 0f)
            {
                crumbled = 0f;
                foreach (var r in crumbleRenderers) if (r != null) r.forceRenderingOff = false;
                crumbleRenderers.Clear();
            }
            crumbles = false;
            transform.localScale = initialScale;
        }

        private void Trigger(string name) { if (Animator != null && (Animator.runtimeAnimatorController == null || HasParam(name))) Animator.SetTrigger(name); }

        /// <summary>
        /// After a rebuild from the start (PlaybackDirector.ScrubTo): the moment-long reactions its replayed events set off (a
        /// lunge, a flinch, a wobble, the model's hit / dodge / attack triggers) are dropped, so they don't all play now. A
        /// windup, a stun or a death it is still in stays: the model is put straight into it, as far along as it is (time may
        /// be frozen, so nothing would play it there).
        /// </summary>
        public void SettleAfterCatchUp()
        {
            lungeStart = flinchStart = wobbleStart = -1f;
            SnapToMotion();
            UpdateCrumble();
            if (Animator == null || Animator.runtimeAnimatorController == null) return;
            foreach (var p in Animator.parameters)
                if (p.type == AnimatorControllerParameterType.Trigger) Animator.ResetTrigger(p.name);
            if (Director == null) return;
            if (dead) PoseAt("Death", (Clock - diedAt) / Mathf.Max(0.01f, ClipSeconds("Death")));
            else if (Clock < stunnedUntil) { if (HasParam("Stunned")) Animator.SetBool("Stunned", true); PoseAt("Stun", 0f); }
        }

        private const float StepReplaySeconds = 0.2f, StepReplayTick = 0.01f;   // longer than going up the highest step takes (StepHeight at StepSpeed)

        /// <summary>Where its walk or dash has it now, at once: on the floor its way is on there (not the one it stood on when
        /// that began), and as far up or down a step as it would be had it been watched getting there.</summary>
        private void SnapToMotion()
        {
            if (motionPath == null || Director == null || carrier != null || dead) return;
            stepClock = Clock + 1f;   // as after a jump back in time: Stepped takes the ground as it is
            if (timedKind == TimedKind.None && !motionFlies)
            {
                Vector3 at, facing;
                float clock = Mathf.Max(motionStart, Clock - StepReplaySeconds);
                WalkAt(clock, transform.position.y, out at, out facing);
                float y = WalkAt(clock, at.y, out at, out facing);
                if (Terrain != null) y = Terrain.HeightAt(TerrainMap.Level(at, y));   // from the floor under it, not the step ahead
                for (; clock < Clock; clock += StepReplayTick)
                {
                    float floor = WalkAt(Mathf.Min(Clock, clock + StepReplayTick), y, out at, out facing);
                    y = Mathf.Abs(floor - y) > TerrainMap.StepHeight + 0.05f ? floor : Mathf.MoveTowards(y, floor, StepSpeed * StepReplayTick);
                }
                transform.position = TerrainMap.Level(transform.position, y);
                stepClock = Clock;   // no time passes: Stepped keeps it there
            }
            UpdateMotion();
        }

        /// <summary>Show the model in 'state' at once, 'progress' (0 to 1) of the way through it.</summary>
        private void PoseAt(string state, float progress)
        {
            if (!HasState(state)) return;
            Animator.Play(state, 0, Mathf.Clamp01(progress));
            Animator.Update(0f);
        }
    }
}
