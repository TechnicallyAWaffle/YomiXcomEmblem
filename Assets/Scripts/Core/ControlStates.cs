using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// What keeps a unit off the ground, or brings it back down (Unit.Air). One at a time: what holds it up counts first
    /// (a flyer that is lifted is Suspended). Every kind but Grounded and Flying comes down by itself.
    /// </summary>
    public enum AirState
    {
        Grounded,    // standing, walking, dashing or shoved along the ground
        Flying,      // a unit that flies (Unit.IsFlyer): it moves about up there, and stays. Stunned, it may lie on the ground (BattleSimulation.IsFlyingAboveGround)
        Hovering,    // up there by an ability of its own: it can act, not move (HoverState)
        Suspended,   // held up there by someone else (LiftState: Amblivate), or in place for an execution
        Slammed,     // in an aerial slam, carrying or carried (AerialSlamState, SlamCarriedState)
        Leaping,     // on a Transcended Move through the air (TranscendedFlightState)
        Dropping,    // coming in from the sky as a reinforcement (DropState)
        Falling,     // on its way down out of control (Unit.FallLandAt)
        Jumping,     // over a step in its walk (Unit.JumpEnd)
    }

    /// <summary>
    /// A special state a unit is in beyond its phase: holding someone, being held, lifted or hovering, in an aerial slam,
    /// channeling, in a Mesmerize counter. Kept on Unit.States. The simulation asks every state what it means for the unit
    /// (in the air? can it be teleported?) and tells every state what happens to it (a hit, a death, a shove), so a new
    /// kind of state declares its rules here instead of adding a check to each of those places.
    /// Each state's own running (its tick) stays with the mechanic in BattleSimulation.
    /// </summary>
    public abstract class ControlState
    {
        /// <summary>The unit it is on (set by Unit.AddState).</summary>
        public Unit Unit;

        /// <summary>How it holds the unit up in the air (Grounded: it doesn't). While it does, nothing shoves the unit, melee can't
        /// reach it, and it can't walk or use moving abilities (Unit.IsHeldAloft).</summary>
        public virtual AirState Air { get { return AirState.Grounded; } }
        /// <summary>A dodge doesn't dash it away (it dodges where it stands).</summary>
        public virtual bool BlocksDodgeDash { get { return false; } }
        /// <summary>A Mesmerize counter can't take it over.</summary>
        public virtual bool BlocksMesmerCounter { get { return false; } }
        /// <summary>It can't be teleported (Wrinkles of Reality).</summary>
        public virtual bool BlocksTeleport { get { return false; } }

        /// <summary>It can't die (it holds at 1 health) and nothing interrupts, stuns or moves it: as the statuses of those names, but
        /// not a status, so nothing shows it (a squad performing an execution: StagedState).</summary>
        public virtual bool Protected { get { return false; } }
        /// <summary>It has no Dodge and no Block (the one being executed).</summary>
        public virtual bool Defenseless { get { return false; } }

        /// <summary>A hit landed on the unit (it is alive), before the hit's statuses, pushes and interrupts.</summary>
        public virtual void OnStruck(BattleSimulation sim, HitContext hit) { }
        /// <summary>A hit landed, at the point where it breaks what the unit is doing (with charges and windups).</summary>
        public virtual void OnDamaged(BattleSimulation sim, HitContext hit) { }
        /// <summary>The unit died: let go of whatever this involves. States still needed afterwards stay (a slam's partner falls next tick).</summary>
        public virtual void OnDeath(BattleSimulation sim) { }
        /// <summary>The unit is being shoved, pulled or knocked somewhere (BattleSimulation.Relocate).</summary>
        public virtual void OnShoved(BattleSimulation sim) { }
        /// <summary>Something else moved the unit: a shove, pull or knockback that took (BattleSimulation.Relocate), or a teleport
        /// (BattleSimulation.TeleportUnit).</summary>
        public virtual void OnDisplaced(BattleSimulation sim) { }

        /// <summary>One of the unit's numbers for an ability (Unit.ActionStat), last of all: what this state makes of it.</summary>
        public virtual float AdjustActionStat(ActionDefinition def, ActionStat stat, float value) { return value; }
    }

    /// <summary>Subjugate in progress, on the grappler (see GrappleSystem.Tick).</summary>
    public class GrappleState : ControlState
    {
        public string TargetId;
        public ActionDefinition Definition;   // Subjugate: its LinkedAction is the headbutt
        public float NextHeadbuttAt;
        public float EndsAt;                  // the grab's stun runs out: the throw starts
        public Vector3 Facing;                // the held unit is carried this way from the grappler
        public bool Throwing;                 // the throw is winding up
        public bool AwaitingThrow;            // a player's grab ran out: it is asked which way to throw (any order throws)

        public override void OnDeath(BattleSimulation sim) { sim.Grapples.PutDown(Unit); }
    }

    /// <summary>Chained to an anchor unit (You.; see BattleSimulation.TickTethers): pulled past Length for SnapDelay, it is yanked back.</summary>
    public class TetherState : ControlState
    {
        public string AnchorId;
        public ActionDefinition Definition;   // the anchor's ability: the hit a snap lands
        public float Length, SnapDelay, EndsAt, YankTo;
        public int SnapsLeft;
        public float OverSince = -1f;         // when it last went past its length (-1: within it)

        public override void OnDeath(BattleSimulation sim) { sim.Tethers.End(Unit); }
    }

    /// <summary>Shuffling out of another unit's body, From -> To (BattleSimulation.SettleOutOfBodies). At: where that last put it.</summary>
    public class SettleState : ControlState
    {
        public Vector3 From, To, At;
        public float Start;
    }

    /// <summary>Focusing until its strain is gone (UnitCommand.Rest): its Wait's end follows its strain (BattleSimulation.TickFocus).</summary>
    public class RestState : ControlState
    {
        public float By;   // it gives up by then (something keeps adding strain)
    }

    /// <summary>Held by a grappler (Subjugate).</summary>
    public class HeldState : ControlState
    {
        public string HolderId;
        public bool Locked;   // an ally held by Grasp and Impel: it can't act until it is thrown or let go (it isn't stunned)

        public override bool BlocksDodgeDash { get { return Locked; } }   // it dodges where it stands: a dash would break the grip

        public override void OnDeath(BattleSimulation sim) { sim.Grapples.ReleaseHeld(Unit); }
        public override void OnShoved(BattleSimulation sim) { sim.Grapples.ReleaseHeld(Unit); }   // shoved out of the grip
    }

    /// <summary>Lifted (Amblivate): raised From -> To over [Start, RiseEnd), held there, dropped at DropAt (a fall). See BattleSimulation.TickLifts.</summary>
    public class LiftState : ControlState
    {
        public Vector3 From, To;
        public float Start, RiseEnd, DropAt;
        public float FallDamage = 1f;   // scales what the fall afterwards does to it
        public LeapArc Curve;           // the way it rises; without one (no Seconds), straight
        public string SourceId;

        public override AirState Air { get { return AirState.Suspended; } }
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// Hovering (Incineration): a lift the unit made itself; it can act, but not move. The ability it starts up there ends the
    /// hover once it lands (EndsAfterAction). Damage knocks it down.
    /// </summary>
    public class HoverState : LiftState
    {
        public bool EndsAfterAction;
        public float DescendSeconds;   // the glide down when it ends; 0 = BattleRules.HoverDescendSeconds
        public bool OutlastsActions;   // an ability started up there doesn't end it: only its time does (Split The Minds)

        public override AirState Air { get { return AirState.Hovering; } }

        // Damage knocks it down, unless the unit is Unstoppable (it can't be knocked out of the air).
        public override void OnStruck(BattleSimulation sim, HitContext hit) { if (hit.Dealt > 0f && !Unit.IsUnstoppable) sim.EndHover(Unit, true, hit.Source); }
    }

    /// <summary>
    /// Flying for a while (Skyward Demise, Destiny Closes In: FlightSystem.TakeOffFor): a flying unit in every way, which moves
    /// about at its height, until EndsAt, or, with EndsAfterAction, until the ability it started up there is over. Statuses
    /// come off as it goes back down.
    /// </summary>
    public class TemporaryFlightState : ControlState
    {
        public float EndsAt;
        public bool EndsAfterAction;
        public List<string> Statuses;
        public float DescendSeconds;   // the glide down; 0 = BattleRules.HoverDescendSeconds
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// The unit's ability fires again by itself as it comes ready (BattleSimulation.RepeatAction; ActionBehavior.Repeats says for
    /// how long), ahead of its orders. A stun ends that (BanishBehavior).
    /// </summary>
    public class RepeatState : ControlState
    {
        public UnitCommand Order;
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>A channeled ability running (UnitPhase.Channeling; see BattleSimulation.StartChannel).</summary>
    public class ChannelState : ControlState
    {
        public ActionInstance Action;   // what was channeled (its target, behavior)
        public float EndsAt;            // runs out here, then the recovery

        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksMesmerCounter { get { return true; } }
        // Any damage breaks it, unless the unit is Unstoppable, the hit was negated, or the channel shrugs off damage.
        public override void OnDamaged(BattleSimulation sim, HitContext hit)
        {
            // A hit its shields soaked whole (no more than the shield it had) doesn't break it.
            if (Unit.Phase == UnitPhase.Channeling && !hit.Negated && !hit.Soaked && !Unit.IsUnstoppable && !Action.Definition.ChannelIgnoresDamage) sim.EndChannel(Unit, "channel broken", !hit.WillStun);
        }
        public override void OnDeath(BattleSimulation sim) { sim.EndChannel(Unit, "death", false); }
    }

    /// <summary>Heretic's Ascent in progress, on the one carrying (see BattleSimulation.StartAerialSlam).</summary>
    public class AerialSlamState : ControlState
    {
        public string HeldId;
        public ActionDefinition Definition;
        public AerialSlamInfo Path;     // the scripted flight both follow (AerialSlamPath)

        public override AirState Air { get { return AirState.Slammed; } }
        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksMesmerCounter { get { return true; } }
        public override bool BlocksTeleport { get { return true; } }
        // Damage before the slam starts knocks both out of the air.
        public override void OnDamaged(BattleSimulation sim, HitContext hit)
        {
            if (!hit.Negated && !hit.Soaked && AerialSlamPath.BeforeSlam(Path, sim.Now)) sim.BreakAerialSlam(Unit, hit.Source);
        }
    }

    /// <summary>Carried up in someone's aerial slam.</summary>
    public class SlamCarriedState : ControlState
    {
        public string CarrierId;

        public override AirState Air { get { return AirState.Slammed; } }
        public override bool BlocksDodgeDash { get { return true; } }
        public override bool BlocksMesmerCounter { get { return true; } }
        public override bool BlocksTeleport { get { return true; } }
    }

    /// <summary>Mesmerize's counter in progress: rapid strikes left at TargetId (each is a decision; anything else ends it).</summary>
    public class MesmerState : ControlState
    {
        public string TargetId;
        public int StrikesLeft;
        public ActionDefinition Strike;

        public override bool BlocksDodgeDash { get { return StrikesLeft > 0; } }   // Mesmerize blinked it to the attacker instead
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }   // killed mid-counter (a flurry's strike can do it)
    }

    /// <summary>
    /// An AI-played unit's walk just ended: when its speed started building up (ActiveMove.RampFrom) and which way it was
    /// heading. A walk the AI orders straight after, the same way, goes on building up from there rather than starting again
    /// (BattleSimulation.FollowOnRamp).
    /// </summary>
    public class WalkMomentumState : ControlState
    {
        public float EndedAt, RampFrom;
        public Vector3 Heading;   // flat, normalized
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }
}
