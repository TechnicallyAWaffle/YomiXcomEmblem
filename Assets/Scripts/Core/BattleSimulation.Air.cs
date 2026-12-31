using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Lifts (Amblivate), hovers (Skyward Demise) and teleports.</summary>
    public partial class BattleSimulation
    {
        // ------------------------------------------------------------------ lifts (Amblivate) and teleports (Wrinkles of Reality)


        /// <summary>
        /// Raise a stunned unit 'height' metres straight up and hold it there until its stun runs out, then drop it: a fall
        /// (StartFall) from that height, with the fall damage that goes with it, credited to 'source'. Nothing moves it while
        /// it hangs there, and melee can't reach it.
        /// </summary>
        /// <param name="riseSeconds">How long it takes to rise (0: LiftRiseSeconds). Stitch raises its target over the meld.</param>
        public void LiftUnit(Unit target, float height, Unit source, float riseSeconds = 0f)
        {
            if (height > 0f) LiftUnitTo(target, target.Position + Vector3.up * height, source, riseSeconds > 0f ? riseSeconds : Rules.LiftRiseSeconds);
        }

        /// <summary>LiftUnit to any point in the air, over 'rise' seconds. 'fallDamage' scales what the drop afterwards does to it.
        /// False: it couldn't be lifted.</summary>
        public bool LiftUnitTo(Unit target, Vector3 to, Unit source, float rise, float fallDamage = 1f)
        {
            if (!target.IsAlive || target.Phase != UnitPhase.Stunned || target.IsLifted || target.FallLandAt >= 0f || !CanDisplace(target, source)) return false;
            if (target.HeldById != null) Grapples.ReleaseHeld(target);
            if (target.Grapple != null) Grapples.End(target);
            target.GlideEnd = -1f;
            var lift = target.AddState(new LiftState
            {
                From = target.Position, To = to, Start = Now, RiseEnd = Now + rise, FallDamage = fallDamage,
                SourceId = source != null ? source.Id : null,
            });
            lift.DropAt = Mathf.Max(lift.RiseEnd, target.PhaseEndsAt);
            target.PhaseEndsAt = lift.DropAt;   // never free to act in mid-air
            Emit(EventType.Lift, source != null ? source.Id : null, target.Id,
                new LiftInfo { From = lift.From, To = lift.To, RiseSeconds = rise, DropAt = lift.DropAt });
            return true;
        }

        private void TickLifts()
        {
            foreach (var u in State.Units)
            {
                var lift = u.Lift;   // lifts and hovers (an aerial slam moves itself: TickAerialSlams)
                if (lift == null || !u.IsAlive) continue;
                if (lift is TranscendedFlightState) { TranscendedMoves.Fly((TranscendedFlightState)lift); continue; }
                float k = Mathf.Clamp01((Now - lift.Start) / Mathf.Max(1e-4f, lift.RiseEnd - lift.Start));
                u.Position = lift.Curve.Seconds > 0f ? lift.Curve.At(k) : Vector3.Lerp(lift.From, lift.To, k * k * (3f - 2f * k));
                if (Now + 1e-4f < lift.DropAt) continue;
                if (lift is DropState) { Reinforcements.EndDrop(u, (DropState)lift); continue; }
                if (lift is HoverState) { EndHover(u, false, null); continue; }
                u.RemoveState(lift);
                Vector3 landing = Terrain.OnGround(u.Position);
                StartFall(u, landing, u.Position.y - landing.y, 0f, GetUnit(lift.SourceId), false, 1f, lift.FallDamage);
            }
        }


        /// <summary>
        /// Leap 'unit' up to 'to' (in the air) and hover there until 'until' (Skyward Demise). Unlike a lift it is free to act
        /// up there, but not to move: walking, dashing and other moves are refused (see TryStartCommand). It glides back down
        /// when the time is up, or once an ability it starts in the air has landed or been interrupted, and 'statuses' come off
        /// it then. Damage knocks it down instead: a fall (StartFall) with its stun and fall damage (HoverState.OnStruck).
        /// </summary>
        /// riseSeconds / descendSeconds (0 = HoverRiseSeconds / HoverDescendSeconds): how long it takes up and back down (a
        /// flight timed to an ability's windup and recovery). outlastsActions: an ability started up there doesn't bring it
        /// down, only 'until' does; flies: it can move about up there (StartFlight). Both: the Monarch's Ascension.
        /// curved: up in an arc that levels out at 'to', instead of straight.
        /// False if the unit couldn't take off (already in the air, falling, dead).
        public bool HoverUnit(Unit unit, Vector3 to, float until, List<string> statuses, float riseSeconds = 0f, float descendSeconds = 0f, bool outlastsActions = false, bool flies = false, bool curved = false)
        {
            if (!unit.IsAlive || unit.IsLifted || unit.FallLandAt >= 0f) return false;
            if (unit.HeldById != null) Grapples.ReleaseHeld(unit);
            if (unit.Phase == UnitPhase.Moving) EndMove(unit, false);
            unit.GlideEnd = -1f;
            float rise = riseSeconds > 0f ? riseSeconds : Rules.HoverRiseSeconds;
            var hover = unit.AddState(new HoverState { From = unit.Position, To = to, Start = Now, RiseEnd = Now + rise, SourceId = unit.Id, Statuses = statuses, DescendSeconds = descendSeconds, OutlastsActions = outlastsActions, Flies = flies });
            if (curved) hover.Curve = LeapArc.Rise(unit.Position, to, rise);
            hover.DropAt = Mathf.Max(hover.RiseEnd, until);
            Emit(EventType.Lift, unit.Id, unit.Id,
                new LiftInfo { From = hover.From, To = hover.To, RiseSeconds = rise, DropAt = hover.DropAt, Hover = true, Curve = hover.Curve });
            return true;
        }

        /// <summary>A hover ends: its statuses come off, and the unit glides down (or, knocked down by damage, falls).</summary>
        internal void EndHover(Unit u, bool knockedDown, Unit source)
        {
            if (u.TemporaryFlight != null) { Flights.EndTemporary(u); return; }
            if (!u.Hovering) return;
            float descend = u.Hover.DescendSeconds;
            ClearHover(u);
            if (!u.IsAlive) return;
            if (!knockedDown) { GlideDown(u, descend); return; }
            Vector3 ground = Terrain.OnGround(u.Position);
            Vector3 landing = Terrain.OnGround(FreeSpotNear(u, ground, ground, false));   // not on top of whoever is below
            StartFall(u, landing, u.Position.y - landing.y, 0f, source, false);
        }

        /// <summary>'u', in the air, glides down to a free spot below it over 'descend' seconds (0: Rules.HoverDescendSeconds).</summary>
        internal void GlideDown(Unit u, float descend)
        {
            if (descend <= 0f) descend = Rules.HoverDescendSeconds;
            Vector3 ground = Terrain.OnGround(u.Position);
            Vector3 landing = Terrain.OnGround(FreeSpotNear(u, ground, ground, false));
            u.GlideFrom = u.Position;
            u.GlideTo = landing;
            u.GlideStart = Now;
            u.GlideEnd = Now + descend;
            Emit(EventType.Dash, u.Id, null, new DashInfo { From = u.Position, To = landing, Duration = descend, Fall = true });
        }

        /// <summary>The hover's statuses come off and its lift ends (no landing: callers move the unit themselves). A flight
        /// under way stops where it is.</summary>
        internal void ClearHover(Unit u)
        {
            var hover = u.Hover;
            if (hover == null) return;
            if (u.Move != null && u.Move.Flying) EndMove(u, false);
            u.RemoveState(hover);
            if (hover.Statuses != null) foreach (var id in hover.Statuses) RemoveStatus(u, id);
        }

        /// <summary>
        /// A hovering unit that Flies sets off for 'to': straight there through the air at its height (no path, no walls: it
        /// is above them), at its walking speed. It is Moving meanwhile, like a walk (FlyStep moves it).
        /// </summary>
        private void StartFlight(Unit unit, Vector3 to, float rampFrom = -1f)
        {
            var hover = unit.Hover;
            Vector3 end = new Vector3(to.x, hover.To.y, to.z);
            unit.Phase = UnitPhase.Moving;
            float speed = WalkSpeedOf(unit);
            unit.Move = new ActiveMove { Path = new List<Vector3> { unit.Position, end }, NextIndex = 1, Speed = speed, Flying = true, Ramp = MoveRamp, RampFrom = rampFrom >= 0f ? rampFrom : Now };
            Emit(EventType.MoveStarted, unit.Id, null, WalkInfo(unit, new List<Vector3>(unit.Move.Path)));
        }

        /// <summary>One tick of a flight: the hover itself is carried across (its rise, if still going, goes on as it moves).</summary>
        private void FlyStep(Unit u)
        {
            if (u.IsFlyer) { Flights.Step(u); return; }
            var hover = u.Hover;
            if (hover == null) { EndMove(u, false); return; }
            Vector3 next = u.Move.Path[u.Move.Path.Count - 1];
            Vector3 d = next - hover.To; d.y = 0f;
            float step = WalkStepLength(u);
            if (d.magnitude <= step) { u.Move.NextIndex = u.Move.Path.Count; }
            else d = d.normalized * step;
            hover.From += d;
            hover.To += d;
            u.Position += d;
        }

        /// <summary>
        /// The walkable point nearest 'p' (the navmesh's, where there is one): where a teleport can land. A point too far off
        /// the map for the navmesh to place it (past its edge) is brought back in along the line from 'from' (a spot on the
        /// map, such as where the unit stands), stopping at the edge; without 'from' it is left as it is.
        /// </summary>
        public Vector3 WalkablePointNear(Vector3 p, Vector3? from = null)
        {
            var path = new List<Vector3>();
            if (Paths.TryGetPath(p, p, path) && path.Count > 0) return path[path.Count - 1];
            return from.HasValue ? Paths.ClampDash(from.Value, p) : Terrain.OnGround(p);
        }

        /// <summary>
        /// Swap where 'a' and 'b' are, at once (Supersede). One that flies is swapped height and all: it arrives on the ground and
        /// climbs back up, and whoever took its place in the air falls (unless it flies too). Neither moves if either can't be moved by 'source' (Unstoppable,
        /// voided, melded, falling).
        /// </summary>
        public bool SwapUnits(Unit a, Unit b, Unit source)
        {
            if (a == null || b == null || a == b || !a.IsAlive || !b.IsAlive) return false;
            foreach (var u in new[] { a, b })
                if (u.FallLandAt >= 0f || u.AnyState(s => s.BlocksTeleport) || !CanDisplace(u, source)) return false;
            Vector3 pa = a.IsFlyer ? a.Position : Terrain.OnGround(a.Position), pb = b.IsFlyer ? b.Position : Terrain.OnGround(b.Position);
            foreach (var u in new[] { a, b })
            {
                if (u.HeldById != null) Grapples.ReleaseHeld(u);
                ClearHover(u);
                u.RemoveState<LiftState>();
                u.GlideEnd = -1f;
                if (u.IsJumping) u.JumpEnd = -1f;
                if (u.Phase == UnitPhase.Moving) EndMove(u, false);
            }
            a.Position = pb; b.Position = pa;
            Emit(EventType.Dash, a.Id, null, new DashInfo { From = pa, To = pb, Duration = 0f, Forced = source != a, Teleport = true, Blink = source == a });
            Emit(EventType.Dash, b.Id, null, new DashInfo { From = pb, To = pa, Duration = 0f, Forced = source != b, Teleport = true, Blink = source == b });
            foreach (var u in new[] { a, b })
            {
                if (u.IsFlyer) { Flights.Settle(u); continue; }
                Vector3 landing = Terrain.OnGround(u.Position);
                float drop = u.Position.y - landing.y;
                if (drop > TerrainMap.LowLedge) StartFall(u, landing, drop, 0f, source, false);
                else u.Position = landing;
            }
            return true;
        }

        /// <summary>
        /// Move a unit to 'to' at once (Wrinkles of Reality): no path, no walls, no fall. Whatever it was doing in motion stops
        /// (a walk, a dash, a jump, a lift; a grip on it breaks); an action it was winding up carries on from the new spot.
        /// One that flies and is sent there by another arrives on the ground and climbs back up; 'aloft' (taken along) or
        /// going there itself, it arrives in the air.
        /// </summary>
        public void TeleportUnit(Unit unit, Vector3 to, Unit source, bool aloft = false)
        {
            if (unit == null || !unit.IsAlive || unit.FallLandAt >= 0f || unit.AnyState(s => s.BlocksTeleport) || !CanDisplace(unit, source)) return;
            if (unit.HeldById != null) Grapples.ReleaseHeld(unit);
            ClearHover(unit);
            unit.RemoveState<LiftState>();
            unit.GlideEnd = -1f;
            if (unit.IsJumping) { unit.JumpEnd = -1f; unit.Position = Terrain.OnGround(unit.Position); }
            Vector3 from = unit.Position;
            to = Terrain.OnGround(WalkablePointNear(to, from));   // never off the map, whoever picked the spot
            to = Terrain.OnGround(FreeSpotNear(unit, to, to, false));   // crowded: the nearest free spot around the destination
            if (unit.Phase == UnitPhase.Moving) EndMove(unit, false);
            unit.Position = to = aloft || source == unit ? Flights.Place(unit, to) : to;
            if (unit.IsFlyer) Flights.Settle(unit);
            if (source != unit) foreach (var s in unit.States.ToArray()) s.OnDisplaced(this);
            Emit(EventType.Dash, unit.Id, null, new DashInfo { From = from, To = to, Duration = 0f, Forced = source != unit, Teleport = true, Blink = source == unit });
        }
    }
}
