using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    public enum EventType
    {
        ActionStarted,      // windup begins
        ActionResolved,     // windup finished, effects applied, recovery begins
        ActionInterrupted,
        MoveStarted,
        MoveEnded,
        Damage,
        Miss,
        Dodge,
        Dash,
        Stun,
        Unravel,
        StatusApplied,
        StatusExpired,
        Heal,
        UnitReady,
        Death,
        BattleEnd,
        StrainChanged,
        SpeedChanged,       // haste/slow changed this unit's action or move speed
        DeployableSpawned,
        DeployableRemoved,
        TrapPlaced,
        TrapTriggered,      // actor = trap owner, target = victim, payload = trap id
        TrapRemoved,        // expired unsprung; payload = trap id
        QueuedActionChanged,   // an out-of-range order was set (target = its target) or cleared (target null); payload QueuedActionInfo
        ChargeStarted,         // a charge ability began charging; payload ChargeInfo
        Jump,                  // a walking unit jumps across a height change; payload JumpInfo (the walk resumes with a MoveStarted on landing)
        Fall,                  // target was shoved off a ledge or knocked out of a jump (actor = who did it, may be null); payload FallInfo.
                               // A Fall-flagged Dash plays the fall itself; the landing's fall damage is a Damage event with ActionId "fall"
        StatusTimer,           // a timed status on target started, refreshed or was extended (actor = who applied it); payload StatusTimerInfo
        Carry,                 // actor started (or stopped) carrying target (Subjugate); payload CarryInfo
        Lift,                  // target is raised into the air and held there (Amblivate; actor = who did it); payload LiftInfo. A Fall drops it
        StatusStacks,          // a status on actor (= target) changed stack count (Flowing Death's chain); payload StatusStacksInfo
        AuraStarted,           // a dome went up around actor (Sanctity, Chronosphere); payload AuraInfo. It moves with actor
        AuraEnded,             // that dome came down; payload the AuraInfo.Id
        ChannelStarted,        // actor began channeling (target = its target, if any); payload ChannelInfo
        ChannelEnded,          // actor's channel ran out (its recovery follows) or broke (Broken); payload ChannelInfo
        HitRedirected,         // a hit aimed at target went to actor instead (Sanctity's dome); payload RedirectInfo
        GuardRaised,           // actor holds a shield toward one side, or moves the one it holds there (Block); payload GuardInfo. It is down with its status
        GuardBroke,            // a Heavy impact by target broke the shield actor held
        AerialSlam,            // actor carries target up into the air and slams it down (Heretic's Ascent); payload AerialSlamInfo
        AerialSlamEnded,       // that slam is over: landed (payload false), or knocked out of the air (true) and both fall
        UnitSpawned,           // target joined the battle mid-way (a summon; actor = its summoner); payload SpawnInfo
        BlastPending,          // a delayed explosion was placed (actor = its owner); payload BlastInfo. It goes off at BlastInfo.At
        BlastDetonated,        // that explosion went off; payload BlastInfo (its hits are Damage events)
        AbilityFx,             // a look an ability asks for that no other event carries (a rift, an unmaking shot); payload FxInfo
        DropStarted,           // target (a reinforcement) drops in from the sky; payload DropInfo. A Dash with Fall if it is knocked out of it
        Weakpoints,            // actor's weakpoints changed; payload WeakpointsInfo (all it has now, and what a hit just broke)
        ProjectileLaunched,    // actor fired a projectile (ProjectileSystem); payload its ProjectilePath, which fills in as it flies
        ProjectileEnded,       // that projectile hit target (none: it struck the ground or ran out); payload the same ProjectilePath
        ShieldChanged,         // actor's shields changed (gained, soaked damage, ran out); payload float: all the shield it has now
        WallRaised,            // actor raised a wall (Obstruction); payload WallInfo
        WallEnded,             // that wall is gone; payload WallInfo (Id)
        FormChanged,           // actor (the Forsaken) changed form; payload bool: true = Diverged now
        TeamChanged,           // actor is on another side now (INSANITY: Team.Rogue, then back); payload Team
        TemperanceTimer,       // Temperance's arrival time was set or changed (actor = an Omen hastening it, or none); payload TemperanceInfo
        TemperanceArrived,     // Temperance is over the map; payload TemperanceInfo
        TemperanceExecution,   // Temperance's beam started winding up on target (it dies at ExecutionInfo.At); payload ExecutionInfo
        AimLocked,             // actor's hitscan shot stopped tracking target: it fires at the payload point (Vector3)
        SkyBeam,               // a beam of light from the sky on target (Fifth Notion: BROKEN ASCENSION), Temperance's look; payload ExecutionInfo (when it lands)
        StormChanged,          // actor's storm (UnitDefinition.StormRadius) came up or was blown away; payload StormInfo
        MaximaChanged,         // actor's maximum health or strain changed mid-battle (BROKEN ASCENSION); payload MaximaInfo
        TranscendedFlight,     // actor set off through the air on a Transcended Move (target = the unit it goes for, if any); payload MoveInfo
        Landed,                // actor came down from one, where it was going (MoveEndedInfo)
        Altitude,              // actor, which flies, goes up or down; payload AltitudeInfo
        BlastMoved,            // a delayed explosion that follows a unit is at BlastInfo.Center now; payload BlastInfo
        BlastCancelled,        // a delayed explosion was taken away before it went off; payload BlastInfo
        TerritoryChanged,      // actor guards the ground around target, or no longer does; payload TerritoryInfo
        ExecutionMark,         // target, the last enemy, is executed below this share of its max health; payload float (0: the mark is gone)
        ExecutionStarted,      // the squad starts executing target (actor = who set it off): it is helpless from here on
        ExecutionHold,         // target is stunned for as long as it lasts (payload true), or let go for a moment (false)
        ExecutionTurn,         // actor's part in it starts; payload ExecutionTurnInfo
        ExecutionPose,         // actor draws back for a blow at target; payload ExecutionPoseInfo. No windup is shown
        ExecutionReady,        // actor waits in position for its part, facing target
        ExecutionStrike,       // that blow lands on target (no damage of its own); payload ExecutionStrikeInfo
        ExecutionEnded,        // it is over, a moment after the kill
        SchemasChanged,        // the Schemas actor holds, the next one used first; payload string[] (SchemaDefinition.Id)
    }

    /// <summary>
    /// One already-resolved thing that happened. SimTime is simulation time
    /// in seconds, NOT wall-clock time; the PlaybackDirector maps it to real time.
    /// </summary>
    public struct TimelineEvent
    {
        public float SimTime;
        public int Sequence;     // causal order tiebreaker, assigned by BattleTimeline.AddEvent
        public string ActorId;
        public string TargetId;
        public EventType Type;
        public object Payload;

        public TimelineEvent(float simTime, string actorId, string targetId, EventType type, object payload = null)
        {
            SimTime = simTime; Sequence = 0; ActorId = actorId; TargetId = targetId; Type = type; Payload = payload;
        }
    }

    /// <summary>
    /// Append-only record of the whole battle. The simulation appends to it in
    /// chronological order segment by segment; the same data drives slow-motion
    /// playback and the real-time replay. Never mutated during playback.
    /// </summary>
    public class BattleTimeline
    {
        public BattleState InitialState;
        public List<TimelineEvent> Events = new List<TimelineEvent>();
        private int nextSequence;

        public void AddEvent(TimelineEvent evt)
        {
            evt.Sequence = nextSequence++;
            Events.Add(evt);
        }

        /// <summary>Only needed if events were added out of order (e.g. in tests).</summary>
        public void SortByTime()
        {
            Events = Events.OrderBy(e => e.SimTime).ThenBy(e => e.Sequence).ToList();
        }

        /// <summary>A timeline that has everything so far and goes its own way from here (BattleSimulation.Fork).</summary>
        public BattleTimeline Branch()
        {
            return new BattleTimeline { InitialState = InitialState, Events = new List<TimelineEvent>(Events), nextSequence = nextSequence };
        }

        /// <summary>What an event tells of may still be going on (a projectile in flight: its path is written as it flies). In a
        /// branch it is the branch's own: 'own' gives that, or what it was given if there is none.</summary>
        internal void Follow(System.Func<object, object> own)
        {
            for (int i = 0; i < Events.Count; i++)
            {
                var e = Events[i];
                if (e.Payload == null || e.Payload is System.ValueType || e.Payload is string) continue;
                object mine = own(e.Payload);
                if (ReferenceEquals(mine, e.Payload)) continue;
                e.Payload = mine;
                Events[i] = e;
            }
        }

        public float Duration { get { return Events.Count == 0 ? 0f : Events[Events.Count - 1].SimTime; } }
    }

    // ---- Event payloads ----
    // Free: a reaction alongside the unit's own action. Range, Radius: the ability's as this unit has them now (Etchings,
    // passives, statuses in), for the view's telegraphs: never the definition's own numbers. 0 for waits.
    public struct ActionStartedInfo { public string ActionId; public float Windup; public float Recovery; public Vector3 TargetPos; public bool Free; public bool Transcended; public float Range, Radius; public bool Heavy; }   // Heavy: a status makes its hits Heavy (DENSITY), so it shows as a Heavy windup whatever the ability's own
    public struct ActionResolvedInfo { public string ActionId; public float Recovery; public bool Free; }   // Free: a reaction alongside whatever the unit is doing
    public struct InterruptInfo { public string Reason; }
    /// <summary>A walk sent to the views. Fly: through the air at the path's heights (not on the ground). Ramp: how its speed
    /// builds up (it was RampElapsed seconds into that when this was sent): DistanceAt gives where along Path it is.</summary>
    public struct MoveInfo
    {
        public List<Vector3> Path; public float Speed; public bool Fly;
        public WalkRamp Ramp; public float RampElapsed;

        /// <summary>Metres along Path 'sinceSent' seconds after this was sent.</summary>
        public float DistanceAt(float sinceSent) { return Ramp.Covered(Speed, RampElapsed, RampElapsed + Mathf.Max(0f, sinceSent)); }

        /// <summary>Still standing where it was 'sinceSent' seconds after this was sent (WalkRamp.Stands)?</summary>
        public bool StandsAt(float sinceSent) { return Ramp.Stands && RampElapsed + sinceSent < Ramp.Seconds; }

        /// <summary>Seconds after this was sent to cover 'length' metres of Path (jumps not counted).</summary>
        public float SecondsFor(float length) { return Ramp.SecondsToCover(Speed, RampElapsed, length); }
    }

    /// <summary>
    /// A walk's speed builds up: it starts at StartShare of the unit's move speed and rises in a straight line to all of it
    /// over Seconds (BattleRules.MoveRampStartShare, MoveRampSeconds). Walks ordered one after another go on with it. The sim
    /// walks by it tick by tick and the views play walks back by it, so both agree.
    /// </summary>
    public struct WalkRamp
    {
        public float StartShare, Seconds;
        /// <summary>The share of the unit's move speed it builds up to over Seconds (a Transcended Move's windup stays under full
        /// speed). 0: all of it.</summary>
        public float PeakShare;
        /// <summary>How many times that fast it goes once built up (a Transcended Move). 0 or 1: no faster.</summary>
        public float Boost;
        /// <summary>It stands where it is until then, rather than setting off slowly (a Transcended Move that flies).</summary>
        public bool Stands;

        /// <summary>Its speed once built up, for a unit whose move speed is 'speed'.</summary>
        public float Top(float speed) { return Boost > 0f ? speed * Boost : speed; }

        private float Peak { get { return PeakShare > 0f ? Mathf.Clamp01(PeakShare) : 1f; } }
        private float Start { get { return Mathf.Clamp(StartShare, 0f, Peak); } }

        /// <summary>Metres walked at 'speed' from the walk's start to 't' seconds into it.</summary>
        public float Distance(float speed, float t)
        {
            if (t <= 0f) return 0f;
            float share = Start, peak = Peak;
            if (Seconds <= 0f) return Top(speed) * t;
            if (Stands) return Top(speed) * Mathf.Max(0f, t - Seconds);
            if (t >= Seconds) return speed * Seconds * (peak + share) * 0.5f + Top(speed) * (t - Seconds);
            return speed * (share * t + (peak - share) * t * t / (2f * Seconds));
        }

        /// <summary>Metres walked between 'from' and 'to' seconds into the walk.</summary>
        public float Covered(float speed, float from, float to) { return Distance(speed, to) - Distance(speed, from); }

        /// <summary>Seconds to walk 'length' metres at 'speed', starting 'elapsed' seconds into the walk.</summary>
        public float SecondsToCover(float speed, float elapsed, float length)
        {
            speed = Mathf.Max(0.01f, speed);
            if (length <= 0f) return 0f;
            float share = Start, peak = Peak;
            elapsed = Mathf.Max(0f, elapsed);
            if (Seconds <= 0f || elapsed >= Seconds) return length / Top(speed);   // at full speed throughout
            if (Stands) return Seconds - elapsed + length / Top(speed);
            float target = Distance(speed, elapsed) + length;
            float rampEnd = Distance(speed, Seconds);
            if (target >= rampEnd) return Seconds - elapsed + (target - rampEnd) / Top(speed);
            if (share >= peak) return length / (speed * peak);   // steady until then
            // Still ramping when it gets there: solve speed * (share t + (peak - share) t^2 / 2T) = target for t.
            float a = speed * (peak - share) / (2f * Seconds), b = speed * share;
            float t = (-b + Mathf.Sqrt(b * b + 4f * a * target)) / (2f * a);
            return Mathf.Max(0f, t - elapsed);
        }
    }
    public struct DamageInfo
    {
        public string ActionId; public float Amount; public float BlockedAmount; public float ShieldedAmount;   // what Block stopped; what a shield soaked up
        public ImpactType Impact; public float RemainingHealth; public bool CausedUnravel;
        public bool Critical;   // a critical strike (Eye For Weakness)
        public int WeakpointsBroken;   // weakpoints the hit broke (each made it land harder)
        public float AsStrain;   // damage that took no health and came as this much strain instead (Strange Axis); Amount is what health lost
    }
    // Reason: "cover" (would have hit in the open), "miss", "out_of_range", "hidden". HitCover: the shot struck the cover that
    // saved the target, at CoverPoint (a point where a sight line to the target first meets that cover).
    public struct MissInfo { public string Reason; public string ActionId; public bool HitCover; public Vector3 CoverPoint; }
    // A timed status (re)started or was extended: it now runs out at ExpiresAt, Duration seconds after this event.
    public struct StatusTimerInfo { public string Id; public float ExpiresAt; public float Duration; }
    // Forced: shoved or pulled, not a dodge. Settle: a small shuffle out of another unit's body. Fall: drops to lower ground on
    // the way. Teleport: gone from From, there at To. Step: closing in on its target while a melee ability winds up (not a dodge).
    public struct DashInfo { public Vector3 From; public Vector3 To; public float Duration; public bool Forced; public bool Settle; public bool Fall; public bool Teleport; public bool Blink; public bool Step; public float Arc; public LeapArc Curve; }   // Arc: a bound through the air, peaking this high halfway (Opening Theorem). Curve: flown along this (Crash Down)
    // Carrying: the target is held at Offset (metres in front of the carrier, along its facing) until a Carry with Carrying false,
    // which leaves it at Position.
    public struct CarryInfo { public bool Carrying; public float Offset; public Vector3 Position; }
    public struct StatusStacksInfo { public string Id; public int Stacks; }
    // Blink (with Teleport): the unit teleported itself (Polystep), rather than being sent.
    public struct LiftInfo { public Vector3 From; public Vector3 To; public float RiseSeconds; public float DropAt; public bool Hover; public LeapArc Curve; }   // Curve: rising along this, not straight (Crash Down). Hover: a leap up to act from the air (Skyward Demise), not a stunned lift
    public struct JumpInfo { public Vector3 From; public Vector3 To; public float Duration; }   // the arc's height: TerrainMap.JumpY
    public struct FallInfo { public float Height; public float Duration; public bool FromJump; }   // Duration: until it lands (the stun lasts a little longer)
    public struct StunInfo { public float Duration; }
    public struct MoveEndedInfo { public Vector3 Position; }
    public struct DeathInfo { public Team Team; }   // the side the fallen unit was on (an enemy's body crumbles away: UnitView)
    public struct StrainInfo { public float Amount; public float Total; }
    /// <summary>A unit's speeds changed. What that moved, for the view to follow (-1: nothing of that kind under way): the
    /// windup's new end, when it is free to act again (a windup's or recovery's end), and when a charge is now full.</summary>
    public struct SpeedInfo { public float ActionSpeed; public float MoveSpeed; public float WindupEndsAt; public float ReadyAt; public float ChargeFullAt; }
    public struct DeployableInfo { public string Id; public Vector3 Position; public float Radius; public float Height; public float ExpiresAt; }
    public struct ChargeInfo { public string ActionId; public float MaxSeconds; }
    public struct QueuedActionInfo { public string ActionId; }   // what it uses once the target is in range
    public struct TrapInfo { public string Id; public Vector3 Position; public float Radius; public float ArmsAt; public Team OwnerTeam; }
    // Anchored: the dome stays at Center (a zone) instead of moving with actor.
    public struct AuraInfo { public string Id; public string ActionId; public float Radius; public float Height; public float EndsAt; public bool Anchored; public Vector3 Center; }
    // Unit: the newcomer as it arrives (for its view); Definition: what it is (its model).
    public struct SpawnInfo { public Unit Unit; public UnitDefinition Definition; }
    public struct BlastInfo { public string Id; public string ActionId; public Vector3 Center; public float Radius; public float At; }
    /// <summary>Temperance (TemperanceSystem): when it comes (or came), and the execution threshold from then on:
    /// ThresholdStart of max health at ArrivesAt, ThresholdPerSecond more each second after, up to all of it.</summary>
    public struct TemperanceInfo { public float StartedAt; public float ArrivesAt; public float WarningSeconds; public float ThresholdStart; public float ThresholdPerSecond; }
    public struct ExecutionInfo { public float At; }
    /// <summary>A unit's part in an execution (ExecutionSystem). Starter: its blow set it off. Finisher: it kills.</summary>
    public enum ExecutionRole { Starter, Followup, Finisher }
    public struct ExecutionTurnInfo { public ExecutionRole Role; public string ActionId; }
    // PoseId: the ability whose poses it borrows (its own, with none of the class's named).
    public struct ExecutionPoseInfo { public string ActionId; public string PoseId; public float Seconds; }
    // From: where the blow comes from. Silent: a projectile or a blast the views draw anyway lands it, so no swing or shot of its own.
    public struct ExecutionStrikeInfo { public string ActionId; public string PoseId; public ImpactType Impact; public Vector3 From; public bool Silent; }
    // A storm around a unit (Mnemonic Storm): Radius wide, up (Active) or blown away until it reforms.
    public struct StormInfo { public float Radius; public bool Active; }
    // Radius at the start of the battle, Growth more each second; Active false: it guards nothing any more.
    public struct TerritoryInfo { public float Radius; public float Growth; public bool Active; }
    public struct MaximaInfo { public float MaxHealth; public float MaxStrain; }
    // A wall from From to To (its ends), Height tall and Thickness thick, up until EndsAt (Obstruction).
    public struct WallInfo { public string Id; public string ActionId; public Vector3 From; public Vector3 To; public float Height; public float Thickness; public float EndsAt; }
    /// <summary>A shield (GuardSystem) toward Yaw (degrees), Arc wide, moved there from FromYaw over TurnSeconds; up while the unit has the status StatusId.</summary>
    public struct GuardInfo { public string StatusId; public float FromYaw, Yaw, TurnSeconds, Arc, EndsAt; }
    // Kind: which look ("rift", "unmade"...); From: where it starts, for one drawn between two points.
    public struct FxInfo { public string Kind; public string ActionId; public Vector3 Center; public Vector3 From; public float Radius; }
    // From: up in the sky; To: where it lands, Seconds later.
    public struct DropInfo { public Vector3 From; public Vector3 To; public float Seconds; }
    // Seconds: how long the channel runs at most (ChannelStarted). Recovery: what follows it (0 when Broken). Reason: why it broke.
    public struct ChannelInfo { public string ActionId; public float Seconds; public float Recovery; public bool Broken; public string Reason; public bool LandsAfter; public bool Heavy; }   // LandsAfter: the ability lands as it ends (ActionDefinition.LandsAfterChannel). Heavy: as ActionStartedInfo's
    public struct RedirectInfo { public string ActionId; public string AttackerId; }

    /// <summary>
    /// Heretic's Ascent's flight, all of it known when it starts: the carrier rises Height metres over Rise seconds, hangs
    /// there for Hold, and comes down over Slam back where it took off; the one it carries swings from in front of it, up
    /// over its head and down behind it to Landing, like a suplex. AerialSlamPath gives both positions at any time, so the
    /// simulation and the view follow the same curve.
    /// </summary>
    public struct AerialSlamInfo
    {
        public Vector3 CarrierStart, HeldStart, Landing, Facing;   // Facing: flat, from the carrier toward the one it grabbed
        public float Height, Radius, PivotHeight, HeldHalfHeight;  // Radius: how far the held body's centre swings around the pivot
        public float Start, Rise, Hold, Slam;
    }

    public static class AerialSlamPath
    {
        public const float HangBob = 0.15f;   // the carrier floats this much higher mid-hang

        public static float End(AerialSlamInfo p) { return p.Start + p.Rise + p.Hold + p.Slam; }

        /// <summary>Still going up or hanging there (the slam down hasn't started).</summary>
        public static bool BeforeSlam(AerialSlamInfo p, float t) { return t < p.Start + p.Rise + p.Hold; }

        /// <summary>The carrier's feet at time t: an easing-out leap, a hang, then an accelerating drop back to the ground.</summary>
        public static Vector3 Carrier(AerialSlamInfo p, float t)
        {
            float s = t - p.Start, h;
            if (s < p.Rise) h = p.Height * Mathf.Sin(Mathf.Clamp01(s / Mathf.Max(1e-4f, p.Rise)) * Mathf.PI * 0.5f);
            else if (s < p.Rise + p.Hold) h = p.Height + HangBob * Mathf.Sin((s - p.Rise) / Mathf.Max(1e-4f, p.Hold) * Mathf.PI);
            else { float k = Mathf.Clamp01((s - p.Rise - p.Hold) / Mathf.Max(1e-4f, p.Slam)); h = p.Height * (1f - k * k); }
            return p.CarrierStart + Vector3.up * h;
        }

        /// <summary>How far the held body has swung over (radians): 0 in front, pi/2 overhead, pi behind (upside down).</summary>
        public static float Swing(AerialSlamInfo p, float t)
        {
            float s = t - p.Start;
            if (s < p.Rise) { float k = Mathf.Clamp01(s / Mathf.Max(1e-4f, p.Rise)); return Mathf.PI * 0.3f * k * k * (3f - 2f * k); }
            if (s < p.Rise + p.Hold) { float k = Mathf.Clamp01((s - p.Rise) / Mathf.Max(1e-4f, p.Hold)); return Mathf.PI * (0.3f + 0.2f * k * k * (3f - 2f * k)); }
            float j = Mathf.Clamp01((s - p.Rise - p.Hold) / Mathf.Max(1e-4f, p.Slam));
            return Mathf.PI * (0.5f + 0.5f * j * j);
        }

        /// <summary>The centre of the held body at time t: on a circle around the carrier's chest, blended from where it was
        /// grabbed at the start and onto Landing at the end, so both ends join up with where it really stands.</summary>
        public static Vector3 HeldCenter(AerialSlamInfo p, float t)
        {
            float a = Swing(p, t);
            Vector3 pivot = Carrier(p, t) + Vector3.up * p.PivotHeight;
            Vector3 c = pivot + (p.Facing * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a)) * p.Radius;
            float s = t - p.Start;
            // Where the circle starts and ends (feet on the ground in front, upside down behind) versus the real spots.
            Vector3 startOff = p.HeldStart + Vector3.up * p.HeldHalfHeight - (p.CarrierStart + Vector3.up * p.PivotHeight + p.Facing * p.Radius);
            Vector3 endOff = p.Landing + Vector3.up * p.HeldHalfHeight - (p.CarrierStart + Vector3.up * p.PivotHeight - p.Facing * p.Radius);
            float rise = Mathf.Clamp01(s / Mathf.Max(1e-4f, p.Rise));
            float slam = Mathf.Clamp01((s - p.Rise - p.Hold) / Mathf.Max(1e-4f, p.Slam));
            return c + startOff * (1f - rise * rise * (3f - 2f * rise)) + endOff * (slam * slam);
        }

        /// <summary>The held unit's feet as the simulation tracks them (upright under its centre).</summary>
        public static Vector3 HeldFeet(AerialSlamInfo p, float t) { return HeldCenter(p, t) - Vector3.up * p.HeldHalfHeight; }
    }
}
