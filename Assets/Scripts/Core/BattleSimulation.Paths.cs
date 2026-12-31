using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>BattleSimulation: Paths around bodies, free standing spots, and relocating units.</summary>
    public partial class BattleSimulation
    {
        /// <summary>
        /// A walking path from 'from' to 'to' that steps around units standing in the way (the navmesh only knows about
        /// cover). Units already walking are ignored: they will have moved by the time we get there. False if unreachable.
        /// The orders panel previews moves with this too, so the drawn route is the one the unit takes.
        /// </summary>
        public bool PlanPath(Unit unit, Vector3 from, Vector3 to, List<Vector3> path)
        {
            if (unit.IsFlyer) { Flights.PlanPath(unit, from, WalkablePointNear(to, from), path); return true; }   // to above a point that could be stood on
            if (!Paths.TryGetPath(from, to, path) || path.Count < 2) return false;
            path[0] = from;
            RouteAroundBodies(unit, path);
            return true;
        }

        /// <summary>'length' metres along 'unit's way on foot to 'to' (its end, if that is nearer); where there is none, along the
        /// way to as near as it gets.</summary>
        public Vector3 StepToward(Unit unit, Vector3 to, float length)
        {
            var path = new List<Vector3>();
            if (!PlanPath(unit, unit.Position, to, path) && !terrainPaths.TryApproach(unit.Position, to, path)) return unit.Position;
            for (int i = 1; i < path.Count; i++)
            {
                float leg = Flat(path[i - 1], path[i]);
                if (leg >= length) return Terrain.OnGround(Vector3.Lerp(path[i - 1], path[i], length / Mathf.Max(1e-4f, leg)));
                length -= leg;
            }
            return path[path.Count - 1];
        }

        private void RouteAroundBodies(Unit unit, List<Vector3> path)
        {
            var skip = new HashSet<string>();   // blockers we couldn't find a way around
            for (int pass = 0; pass < 16; pass++)
            {
                bool changed = false;
                for (int i = 0; i + 1 < path.Count && !changed; i++)
                {
                    Vector3 a = path[i], b = path[i + 1];
                    foreach (var u in State.Units)
                    {
                        if (!u.IsAlive || u == unit || u.Phase == UnitPhase.Moving || skip.Contains(u.Id) || Holds(unit, u)) continue;
                        float clearance = unit.BodyRadius + u.BodyRadius + 0.1f;
                        Vector3 closest;
                        if (!SegmentPassesWithin(a, b, u.Position, clearance, out closest)) continue;
                        if (TryDetour(unit, path, i, u, clearance, closest)) changed = true;
                        else skip.Add(u.Id);
                        break;
                    }
                }
                if (!changed) return;
            }
        }

        /// <summary>True if the segment a-b passes closer than 'radius' to c (XZ), with both ends outside that circle.</summary>
        private static bool SegmentPassesWithin(Vector3 a, Vector3 b, Vector3 c, float radius, out Vector3 closest)
        {
            Vector3 ab = b - a; ab.y = 0f;
            Vector3 ac = c - a; ac.y = 0f;
            float len2 = ab.sqrMagnitude;
            float t = len2 > 1e-6f ? Mathf.Clamp01(Vector3.Dot(ac, ab) / len2) : 0f;
            closest = a + ab * t;
            Vector3 d = c - closest; d.y = 0f;
            Vector3 da = c - a, db = c - b; da.y = 0f; db.y = 0f;
            return d.sqrMagnitude < radius * radius && da.sqrMagnitude >= radius * radius && db.sqrMagnitude >= radius * radius;
        }

        /// <summary>Inserts the waypoints (two, or one with path[i] already past the first) that skirt 'blocker' after path[i], on
        /// whichever side is walkable and clear.</summary>
        private bool TryDetour(Unit unit, List<Vector3> path, int i, Unit blocker, float clearance, Vector3 closest)
        {
            Vector3 a = path[i], b = path[i + 1];
            Vector3 dir = b - a; dir.y = 0f; dir.Normalize();
            Vector3 n = closest - blocker.Position; n.y = 0f;
            n = n.sqrMagnitude > 1e-4f ? n.normalized : Vector3.Cross(Vector3.up, dir);
            float r = clearance * 1.15f;
            for (int side = 0; side < 2; side++, n = -n)
            {
                Vector3 p1 = Terrain.OnGround(blocker.Position + n * r - dir * r * 0.75f);
                Vector3 p2 = Terrain.OnGround(blocker.Position + n * r + dir * r * 0.75f);
                // Already past the first corner (a chase re-planned beside the blocker): straight on to the second, never back to it.
                bool past = Vector3.Dot(p1 - a, dir) <= 0.05f;
                if (past ? !Walkable(a, p2) : !Walkable(a, p1) || !Walkable(p1, p2)) continue;
                if (!Walkable(p2, b) || (!past && InsideStandingBody(unit, p1, b)) || InsideStandingBody(unit, p2, b)) continue;
                path.Insert(i + 1, p2);
                if (!past) path.Insert(i + 1, p1);
                return true;
            }
            return false;
        }

        /// <summary>Is it a straight walk from 'a' to 'b' for 'unit': nothing in between, nobody standing at 'b', and ('drops' false) no ledge to jump off?</summary>
        internal bool WalksStraight(Unit unit, Vector3 a, Vector3 b, bool drops)
        {
            return Walkable(a, b) && (drops || Terrain.FirstEdge(a, b, Terrain.HeightAt(a)) < 0f) && !InsideStandingBody(unit, b);
        }

        private bool Walkable(Vector3 a, Vector3 b)
        {
            Vector3 gap = terrainPaths.ClampWalk(a, b) - b; gap.y = 0f;   // a wall or a ledge to climb in between stops it
            return gap.sqrMagnitude < 0.01f;
        }

        /// <summary>Is 'p' inside someone standing? 'bound': where the way leads; a body it ends in (a chase's target) isn't one to keep out of.</summary>
        private bool InsideStandingBody(Unit unit, Vector3 p, Vector3? bound = null)
        {
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || u == unit || u.Phase == UnitPhase.Moving || Holds(unit, u)) continue;
                Vector3 d = u.Position - p; d.y = 0f;
                float min = unit.BodyRadius + u.BodyRadius;
                if (d.sqrMagnitude < min * min && !(bound.HasValue && Flat(u.Position, bound.Value) < min)) return true;
            }
            return false;
        }

        /// <summary>
        /// The nearest point to 'desired' where 'unit' can stand without overlapping another unit's body, counting
        /// where walking units are headed as taken. Searches outward in rings, trying the side facing 'from' first, so
        /// melee units crowding one target fan out around it instead of piling onto the same spot. 'walk' checks
        /// candidates with a path (move orders); otherwise with ClampDash (dashes and shoves).
        /// </summary>
        private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }

        public Vector3 FreeSpotNear(Unit unit, Vector3 desired, Vector3 from, bool walk)
        {
            if (IsSpotFree(unit, desired)) return desired;
            Vector3 back = from - desired; back.y = 0f;
            float baseAngle = back.sqrMagnitude > 1e-6f ? Mathf.Atan2(back.z, back.x) : 0f;
            float step = unit.BodyRadius + StandingGap;
            var scratch = walk ? new List<Vector3>() : null;
            for (int ring = 1; ring <= 6; ring++)
            {
                float radius = ring * step;
                int count = 6 * ring;
                for (int k = 0; k < count; k++)
                {
                    // 0, +1, -1, +2, -2 ... steps away from the approach side.
                    int offset = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1);
                    float a = baseAngle + offset * Mathf.PI * 2f / count;
                    var c = new Vector3(desired.x + Mathf.Cos(a) * radius, desired.y, desired.z + Mathf.Sin(a) * radius);
                    if (!IsSpotFree(unit, c)) continue;
                    if (walk)
                    {
                        if (!Paths.TryGetPath(from, c, scratch) || scratch.Count < 2) continue;
                        c = scratch[scratch.Count - 1];
                        if (!IsSpotFree(unit, c)) continue;
                    }
                    else
                    {
                        var clamped = Paths.ClampDash(from, c);
                        float gx = clamped.x - c.x, gz = clamped.z - c.z;
                        if (gx * gx + gz * gz > 0.01f) continue;
                        c = clamped;
                    }
                    return c;
                }
            }
            return desired;   // nowhere free nearby: overlap rather than refuse the order
        }

        /// <summary>
        /// Where 'unit' should walk to fight 'target' from 'distance' away: the free, reachable point on that circle
        /// closest to the unit's own side. Attackers ganging up on one target surround it at striking distance instead
        /// of queueing behind each other (which FreeSpotNear alone would do, pushing them out of reach).
        /// </summary>
        public Vector3 ApproachSpot(Unit unit, Unit target, float distance)
        {
            Vector3 dir = unit.Position - target.Position; dir.y = 0f;
            dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            var scratch = new List<Vector3>();
            for (int k = 0; k < 24; k++)
            {
                int offset = (k + 1) / 2 * (k % 2 == 1 ? 1 : -1);   // 0, +15, -15, +30 ... degrees from straight on
                float a = offset * 15f * Mathf.Deg2Rad, cos = Mathf.Cos(a), sin = Mathf.Sin(a);
                Vector3 c = target.Position + new Vector3(dir.x * cos - dir.z * sin, 0f, dir.x * sin + dir.z * cos) * distance;
                if (!IsSpotFree(unit, c)) continue;
                if (!Paths.TryGetPath(unit.Position, c, scratch) || scratch.Count < 2) continue;
                c = scratch[scratch.Count - 1];
                if (IsSpotFree(unit, c)) return c;
            }
            return target.Position + dir * distance;   // fully surrounded: the move order falls back to FreeSpotNear
        }

        /// <summary>Is 'unit' holding 'other' (Subjugate)? A captive is carried along, so it is never in its captor's way.</summary>
        private static bool Holds(Unit unit, Unit other) { return unit.Grapple != null && unit.Grapple.TargetId == other.Id; }

        internal bool IsSpotFree(Unit unit, Vector3 p)
        {
            foreach (var u in State.Units)
            {
                if (!u.IsAlive || u == unit || Holds(unit, u) || Holds(u, unit)) continue;
                var settling = u.GetState<SettleState>();
                Vector3 spot = IsGliding(u) ? u.GlideTo : settling != null ? settling.To : u.TranscendedFlight != null ? u.TranscendedFlight.To
                    : u.Phase == UnitPhase.Moving && u.Move != null && u.Move.Path.Count > 0 ? u.Move.Path[u.Move.Path.Count - 1] : u.Position;
                float dx = spot.x - p.x, dz = spot.z - p.z, min = unit.BodyRadius + u.BodyRadius + StandingGap;
                if (dx * dx + dz * dz < min * min) return false;
            }
            return true;
        }

        /// <summary>
        /// A walk that stops partway (cancelled, rooted, stunned) or arrives where someone else got stopped can leave the
        /// unit inside another body: slide it to the nearest free spot (SettleState). Shown as a short shuffle, not a dodge or shove.
        /// </summary>
        internal void SettleOutOfBodies(Unit u)
        {
            if (!u.IsAlive || IsGliding(u) || u.GetState<SettleState>() != null || IsSpotFree(u, u.Position)) return;   // a slide already ends somewhere free
            Vector3 from = u.Position, to = FreeSpotNear(u, from, from, false);
            if ((to - from).sqrMagnitude < 1e-6f) return;
            u.AddState(new SettleState { From = from, To = to, At = from, Start = Now });
            Emit(EventType.Dash, u.Id, null, new DashInfo { From = from, To = to, Duration = SettleDuration, Forced = true, Settle = true });
        }

        /// <summary>
        /// A slide (dash, shove, pull, fall) has ended, there or partway. Its landing was free when it set off, but someone may
        /// have come to stand there since: if so, it settles out of their body (SettleOutOfBodies). Only out of one it is
        /// really inside: standing closer than StandingGap is where a step into melee may have meant to end.
        /// </summary>
        internal void SettleArrival(Unit u)
        {
            if (!u.IsAlive || u.IsHeldAloft || u.HeldById != null) return;   // held: it goes where its holder carries it (GrappleSystem.PutDown)
            foreach (var o in State.Units)
            {
                if (!o.IsAlive || o == u || o.IsHeldAloft || o.Phase == UnitPhase.Moving || IsGliding(o) || Holds(u, o) || Holds(o, u)) continue;
                if (Flat(u.Position, o.Position) >= u.BodyRadius + o.BodyRadius - OverlapTolerance) continue;
                SettleOutOfBodies(u);
                return;
            }
        }

        /// <summary>Units settling out of a body slide there, keeping pace with their models. It holds nothing up: walking off, a
        /// dash, or anything else that moves the unit ends it where it is.</summary>
        private void AdvanceSettles()
        {
            foreach (var u in State.Units)
            {
                var s = u.GetState<SettleState>();
                if (s == null) continue;
                if (!u.IsAlive || IsWalking(u) || u.GlideEnd >= 0f || (u.Position - s.At).sqrMagnitude > 1e-6f) { u.RemoveState(s); continue; }
                float k = Mathf.Clamp01((Now - s.Start) / SettleDuration);
                s.At = u.Position = k >= 1f ? s.To : Vector3.Lerp(s.From, s.To, k);
                if (k >= 1f) u.RemoveState(s);
            }
        }

        /// <summary>
        /// Slide a unit (dash, shove, pull) to 'to' over 'duration' (AdvanceGlides moves it; the view plays the same slide).
        /// It can't start anything until it lands. A new relocation mid-slide starts from where it is now, replacing the
        /// old destination (dodging again mid-dodge). Ends a walk in progress.
        /// Elevation: a forced move (shove, pull) that carries the unit off a ledge becomes a fall (StartFall); one that
        /// catches it mid-jump knocks it out of the jump instead; a unit already falling just keeps falling.
        /// One that flies is moved up or down too (FlightSystem.StartSlide); 'height': to there.
        /// </summary>
        /// <summary>Would shoving 'unit' to 'to' knock it back (away from 'source'), and does it resist that (ResistsKnockback)?
        /// A pull toward the source, or a move it makes itself, still goes.</summary>
        private static bool Withstands(Unit unit, Vector3 to, Unit source)
        {
            if (source == null || source == unit || !unit.HasFlag(StatusFlags.ResistsKnockback)) return false;
            Vector3 push = to - unit.Position, away = unit.Position - source.Position;
            push.y = 0f; away.y = 0f;
            return Vector3.Dot(push, away) > 0f;
        }

        /// <summary>
        /// Where a dash that phases through walls and cover (Phantom Strike's, the Duelist's) lands, going from 'from' toward
        /// 'desired': the farthest point along the way, up to 'desired', that is open ground (one a dash could leave from).
        /// Nothing in between matters. Pass the result as SlideUnitTo's phaseFrom too, so the landing is searched from there.
        /// </summary>
        public Vector3 PhaseLanding(Vector3 from, Vector3 desired)
        {
            Vector3 d = desired - from; d.y = 0f;
            float len = d.magnitude;
            if (len < 1e-3f) return from;
            Vector3 dir = d / len;
            for (float t = len; t > 0.25f; t -= 0.25f)
            {
                Vector3 p = from + dir * t;
                Vector3 back = Paths.ClampDash(p, from);   // open ground lets a dash leave it; inside a wall, it stops at once
                float gx = back.x - p.x, gz = back.z - p.z;
                if (gx * gx + gz * gz > 0.01f) return Terrain.OnGround(p);
            }
            return Paths.ClampDash(from, desired);
        }

        /// <summary>Where a shove or pull from 'from' toward 'to' ends: at a wall, the map's edge or the face of a ledge, if one is in the way.</summary>
        public Vector3 ClampShove(Vector3 from, Vector3 to) { return terrainPaths.ClampShove(from, to); }

        private void Relocate(Unit unit, Vector3 to, float duration, bool forced, Unit source = null, Vector3? phaseFrom = null, bool step = false, float arc = 0f, float? height = null)
        {
            if (forced && unit.TranscendedFlight != null && CanDisplace(unit, source)) { BreakJump(unit, source); return; }   // shoved out of its flight
            if (unit.FallLandAt >= 0f || unit.IsHeldAloft) return;   // falling or held up in the air: nothing moves it
            if (forced && !CanDisplace(unit, source)) return;     // Unstoppable: shoves, pulls and knockbacks don't move it
            if (forced && Withstands(unit, to, source)) return;    // Transcended Block: nothing knocks it back
            foreach (var s in unit.States.ToArray()) s.OnShoved(this);   // shoved out of a grip (HeldState)
            if (forced && source != unit) foreach (var s in unit.States.ToArray()) s.OnDisplaced(this);
            if (unit.IsJumping)
            {
                if (forced) { BreakJump(unit, source); return; }
                HaltWalk(unit);
            }
            Vector3 from = unit.Position, wanted = to;
            unit.GlideFollowId = null;   // a new move: any dash it was following a unit with is over
            to = forced ? ClampShove(phaseFrom ?? from, to) : Paths.ClampDash(phaseFrom ?? from, to);   // a slide or shove stops at the map's edge, whoever picked the spot
            to = Terrain.OnGround(step ? to : FreeSpotNear(unit, to, phaseFrom ?? from, false));   // a step (StepIntoMelee) has picked a free spot on its own line
            if (IsWalking(unit)) EndMove(unit, false);   // assumption: being relocated ends a walk in progress (charging or not)
            float drop = from.y - to.y;
            if (forced && drop > TerrainMap.LowLedge && !unit.IsFlyer)
            {
                StartFall(unit, to, drop, duration, source, false);
                return;
            }
            Flights.StartSlide(unit, wanted, forced, source, height);
            unit.GlideFrom = from;
            unit.GlideTo = to;
            unit.GlideStart = Now;
            unit.GlideEnd = Now + Mathf.Max(TickLength, duration);
            Emit(EventType.Dash, unit.Id, null, new DashInfo { From = from, To = to, Duration = duration, Forced = forced, Step = step, Arc = arc });
        }
    }
}
