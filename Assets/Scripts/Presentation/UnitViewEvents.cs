using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What a timeline event does to the unit views it names: a walk, a dash, a windup, a hit, a death... One mapping, shared
    /// by the battle's own playback (PlaybackDirector) and a plan's ghost (PlanGhost), which plays one unit's events from a
    /// fork on a copy of its view. Presentation only: it never changes the battle.
    /// </summary>
    public static class UnitViewEvents
    {
        /// <param name="actor">The view of the event's actor (null: none to move).</param>
        /// <param name="target">The view of its target, which the event may move or hurt (null: none).</param>
        /// <param name="aim">The view a windup turns to face (only read, never changed): the target's own, as a rule.</param>
        public static void Play(TimelineEvent evt, UnitView actor, UnitView target, UnitView aim)
        {
            switch (evt.Type)
            {
                case TacticsGame.Core.EventType.MoveStarted:
                    if (actor != null) { var m = (MoveInfo)evt.Payload; actor.BeginMotion(m, evt.SimTime); }
                    break;
                case TacticsGame.Core.EventType.MoveEnded:
                case TacticsGame.Core.EventType.Landed:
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
                        // Shoved while it casts, it still faces its aim.
                        bool keepFacing = ownDash ? actor.PlayDash(d.From, d.To) : d.Forced && actor.Aiming;
                        if (d.Teleport) actor.EndMotion(d.To);   // gone, and there
                        else if (d.Curve.Seconds > 0f) actor.BeginLeap(d.Curve, evt.SimTime, true);
                        else if (d.Fall) actor.BeginFall(d.From, d.To, d.Duration, evt.SimTime);
                        else actor.BeginGlide(d.From, d.To, d.Duration, evt.SimTime, d.Arc, keepFacing);
                        if (!ownDash && !d.Forced && !d.Step) actor.PlayDodge();
                    }
                    break;
                case TacticsGame.Core.EventType.Jump:
                    if (actor != null) { var j = (JumpInfo)evt.Payload; actor.BeginJump(j.From, j.To, j.Duration, evt.SimTime); }
                    break;
                case TacticsGame.Core.EventType.TranscendedFlight:
                    if (actor != null) actor.BeginMotion((MoveInfo)evt.Payload, evt.SimTime);
                    break;
                case TacticsGame.Core.EventType.Altitude:
                    if (actor != null)
                    {
                        var h = (AltitudeInfo)evt.Payload;
                        if (h.Landed) actor.EndFlight(); else actor.BeginAltitude(h.Height, h.Seconds, evt.SimTime);
                    }
                    break;
                case TacticsGame.Core.EventType.Lift:
                    if (target != null) { var l = (LiftInfo)evt.Payload; if (l.Curve.Seconds > 0f) target.BeginLeap(l.Curve, evt.SimTime, true); else target.BeginLift(l.From, l.To, l.RiseSeconds, evt.SimTime); }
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
                    if (actor != null) { var a = (ActionStartedInfo)evt.Payload; actor.PlayWindup(a.ActionId, a.Windup, aim); actor.BeginAim(aim, a.TargetPos, evt.SimTime, a.Windup, a.Free); }
                    break;
                case TacticsGame.Core.EventType.ActionResolved:
                    if (actor != null) { var r = (ActionResolvedInfo)evt.Payload; actor.PlayResolve(r.ActionId); actor.EndAim(r.Free); }
                    break;
                case TacticsGame.Core.EventType.ActionInterrupted:
                    if (actor != null) { actor.PlayInterrupted(); actor.EndAim(false); }
                    break;
                case TacticsGame.Core.EventType.ExecutionHold:
                    if (target != null) { if ((bool)evt.Payload) target.PlayStun(float.MaxValue); else target.EndStun(); }
                    break;
                case TacticsGame.Core.EventType.ExecutionReady:
                    if (actor != null && target != null) actor.FaceToward(target.transform.position);
                    break;
                case TacticsGame.Core.EventType.ExecutionPose:
                    if (actor != null) { var p = (ExecutionPoseInfo)evt.Payload; actor.EndAim(false); actor.PlayWindup(p.PoseId, p.Seconds, target); }
                    break;
                case TacticsGame.Core.EventType.ExecutionStrike:
                {
                    var s = (ExecutionStrikeInfo)evt.Payload;   // the hit itself is a Damage event
                    if (actor != null) actor.PlayResolve(s.PoseId);
                    break;
                }
                case TacticsGame.Core.EventType.ChannelStarted:
                {
                    // It lands as the channel ends: the channel is its windup to look at.
                    var c = (ChannelInfo)evt.Payload;
                    if (actor != null && c.LandsAfter) actor.PlayWindup(c.ActionId, c.Seconds, aim, true);
                    else if (actor != null) actor.SetChannel(c.ActionId, evt.SimTime);   // its first hit has just landed
                    if (actor != null) actor.KeepAim(aim, evt.SimTime, c.Seconds);
                    break;
                }
                case TacticsGame.Core.EventType.ChannelEnded:
                {
                    var c = (ChannelInfo)evt.Payload;
                    if (actor != null) actor.SetChannel(null, evt.SimTime);
                    if (actor == null) break;
                    actor.EndAim(false);
                    if (!c.LandsAfter) actor.EndChannel(c.ActionId, c.Broken);
                    else if (c.Broken) actor.PlayInterrupted();
                    break;
                }
                case TacticsGame.Core.EventType.ChargeStarted:
                    if (actor != null) { var c = (ChargeInfo)evt.Payload; actor.PlayCharge(c.ActionId, c.MaxSeconds); }
                    break;
                case TacticsGame.Core.EventType.Miss:
                    if (actor != null) actor.PlayChannelHit(((MissInfo)evt.Payload).ActionId, evt.SimTime, target);
                    break;
                case TacticsGame.Core.EventType.Damage:
                    if (actor != null) actor.PlayChannelHit(((DamageInfo)evt.Payload).ActionId, evt.SimTime, target);
                    // Health it pays for an ability of its own is no blow: no flinch over the clip that ability has just begun.
                    if (target != null && !(actor == target && target.HasOwnWindup(((DamageInfo)evt.Payload).ActionId))) target.PlayHit(((DamageInfo)evt.Payload).Impact);
                    break;
                case TacticsGame.Core.EventType.Dodge:
                    if (actor != null) actor.PlayChannelHit(null, evt.SimTime, target);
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
        }
    }
}
