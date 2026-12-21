using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // HoldGrapple / ReleaseGrapple: a unit holding someone with Subjugate keeps headbutting (until just after the next one)
    // or throws now. Moving is the only other order it takes.
    public enum CommandType { Action, Move, Wait, ContinueCharge, ReleaseCharge, HoldGrapple, ReleaseGrapple, Redirect }   // Redirect: a redirectable channel's next target (Soulseeker; none = stop)

    /// <summary>One order for one unit. Build with the static helpers.</summary>
    public class UnitCommand
    {
        public string UnitId;
        public CommandType Type;
        public ActionDefinition Action;
        public string TargetUnitId;
        public string SecondTargetId;   // an ability used on two units (ActionBehavior.PicksSecondUnit: Supersede): the other one
        public Vector3 TargetPos;
        public List<Vector3> Waypoints;   // Move: walk through these first, then on to TargetPos (UnitCommand.MoveVia)
        public float WaitSeconds = 0.5f;
        public bool WaitForRange;   // out of range when ordered: chase the target until it is in range
        internal bool AfterTranscendedMove;   // it has had a Transcended Move made for it already (TranscendedMoveSystem.At): not again
        public bool Transcend;      // use the ability's Transcended version (ActionDefinition.CanTranscend), or a Transcended Move, for its extra strain
        public bool Aimed;          // ReleaseGrapple: throw toward TargetPos
        public bool NoFocus;        // Wait: a pause, not a Focus (UnitCommand.Idle)
        public bool Stoppable;      // Wait: the player may stop it early on a friendly unit's turn (BattleSimulation.StopWait)
        public bool UntilRested;    // Wait: with strain, Focus until it is gone instead of for WaitSeconds (UnitCommand.Rest)
        public bool FreeAim;        // Action: aimed toward TargetPos with no target; it picks one in a cone as it lands (BattleSimulation.FreeAim.cs)
        public float Facing = float.NaN;   // Action: which way a placed shape runs, in degrees (ActionBehavior.Rotatable: Obstruction's wall); NaN: its own default

        /// <summary>A copy of this order (its waypoints too) that nothing done to this one reaches (BattleSimulation's journal).</summary>
        public UnitCommand Clone()
        {
            var c = (UnitCommand)MemberwiseClone();
            if (Waypoints != null) c.Waypoints = new List<Vector3>(Waypoints);
            return c;
        }

        /// <summary>This order, Transcended (ignored for actions that can't be).</summary>
        public UnitCommand Transcended(bool transcend = true) { Transcend = transcend; return this; }

        public static UnitCommand UseAction(string unitId, ActionDefinition action, string targetUnitId = null)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetUnitId = targetUnitId };
        }
        /// <summary>Like UseAction, but if the target is out of range the unit chases it, melee and ranged alike, until
        /// it is in range (see BattleSimulation.StartChase).</summary>
        public static UnitCommand UseActionWhenInRange(string unitId, ActionDefinition action, string targetUnitId)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetUnitId = targetUnitId, WaitForRange = true };
        }
        /// <summary>A single-target ability aimed toward 'point' instead of at a unit (free aim): it finds its target as it lands.</summary>
        public static UnitCommand UseActionToward(string unitId, ActionDefinition action, Vector3 point)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetPos = point, FreeAim = true };
        }
        public static UnitCommand UseActionAt(string unitId, ActionDefinition action, Vector3 pos)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetPos = pos };
        }
        /// <summary>'unit' uses its guard 'guard' against 'attacker': toward it, if it is one held toward a side (Block).</summary>
        public static UnitCommand Guard(Unit unit, ActionDefinition guard, Unit attacker)
        {
            return ActionBehaviors.Get(guard.BehaviorId).AimsDirection && attacker != null ? UseActionAt(unit.Id, guard, attacker.Position) : UseAction(unit.Id, guard, unit.Id);
        }
        /// <summary>A unit and a point (ActionDefinition.DestinationRange: Wrinkles of Reality sends 'targetUnitId' to 'destination').
        /// Out of range, it is queued like any ranged order.</summary>
        /// <summary>An ability used on two units (Supersede's swap).</summary>
        public static UnitCommand UseActionOnTwo(string unitId, ActionDefinition action, string firstUnitId, string secondUnitId)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetUnitId = firstUnitId, SecondTargetId = secondUnitId, WaitForRange = true };
        }
        public static UnitCommand UseActionOn(string unitId, ActionDefinition action, string targetUnitId, Vector3 destination)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Action, Action = action, TargetUnitId = targetUnitId, TargetPos = destination, WaitForRange = true };
        }
        /// <summary>A redirectable channel (IRedirectable: Soulseeker) goes on to 'targetUnitId'; null ends the channel.</summary>
        public static UnitCommand Redirect(string unitId, string targetUnitId) { return new UnitCommand { UnitId = unitId, Type = CommandType.Redirect, TargetUnitId = targetUnitId }; }
        public static UnitCommand HoldGrapple(string unitId) { return new UnitCommand { UnitId = unitId, Type = CommandType.HoldGrapple }; }
        public static UnitCommand ReleaseGrapple(string unitId) { return new UnitCommand { UnitId = unitId, Type = CommandType.ReleaseGrapple }; }
        /// <summary>Throw now, toward 'toward' (the held unit swings round to that side first) instead of the way the holder faces.</summary>
        public static UnitCommand ReleaseGrapple(string unitId, Vector3 toward) { return new UnitCommand { UnitId = unitId, Type = CommandType.ReleaseGrapple, TargetPos = toward, Aimed = true }; }
        /// <summary>A charging unit keeps charging for 'seconds', then is asked again.</summary>
        public static UnitCommand ContinueCharge(string unitId, float seconds)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.ContinueCharge, WaitSeconds = seconds };
        }
        /// <summary>Release a charging ability at a unit or a point (targeting happens now, not when the charge began).</summary>
        public static UnitCommand ReleaseCharge(string unitId, string targetUnitId, Vector3 pos)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.ReleaseCharge, TargetUnitId = targetUnitId, TargetPos = pos };
        }
        public static UnitCommand MoveTo(string unitId, Vector3 pos)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Move, TargetPos = pos };
        }
        /// <summary>One walk through 'waypoints' in order, then on to 'pos' (back-to-back moves of a plan), without stopping in between.</summary>
        public static UnitCommand MoveVia(string unitId, IList<Vector3> waypoints, Vector3 pos)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Move, TargetPos = pos, Waypoints = waypoints != null && waypoints.Count > 0 ? new List<Vector3>(waypoints) : null };
        }
        /// <summary>Focus: stand still and rest off strain (see BattleSimulation.StartWait).</summary>
        public static UnitCommand Wait(string unitId, float seconds, bool stoppable = false)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Wait, WaitSeconds = seconds, Stoppable = stoppable };
        }
        /// <summary>Focus until the unit's strain is gone, or for 'seconds' if it has none (or can't Focus it off). Stoppable.</summary>
        public static UnitCommand Rest(string unitId, float seconds)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Wait, WaitSeconds = seconds, Stoppable = true, UntilRested = true };
        }
        /// <summary>Hold still for a moment without Focusing (an AI's pause between moves): breaks a run of Focus instead of adding to it.</summary>
        public static UnitCommand Idle(string unitId, float seconds)
        {
            return new UnitCommand { UnitId = unitId, Type = CommandType.Wait, WaitSeconds = seconds, NoFocus = true };
        }
    }

    public enum DecisionKind { Action, DodgeDash, Charge, Redirect }   // Charge: a charging unit must keep charging or release. Redirect: a channel (Soulseeker) needs its next target

    /// <summary>The sim is paused because a player unit needs input.</summary>
    public class DecisionRequest
    {
        public DecisionKind Kind;
        public string UnitId;
        public string AttackerId;   // DodgeDash only (none: a blast of the world's, Temperance's)
        public Vector3? ThreatPoint; // DodgeDash with no attacker: where it came from (it dashes away from there by default)
        public bool Sidestep;        // DodgeDash from a hitscan shot: by default it dashes across the line of fire, not along it
        public string Reason;       // set when a previously submitted command was rejected
        public UnitCommand Failed;  // that command (with Reason): the queued order that could no longer be carried out
    }

    public enum SegmentEnd { DecisionNeeded, BattleOver, TimedOut }

    public class SimSegmentResult
    {
        public SegmentEnd End;
        public float Time;                 // sim time the segment stopped at
        public BattleOutcome Outcome;
        public List<DecisionRequest> Decisions = new List<DecisionRequest>();
    }
}
