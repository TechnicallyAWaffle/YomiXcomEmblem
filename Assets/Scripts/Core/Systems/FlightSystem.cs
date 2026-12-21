using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>How a flying unit is going up or down (FlightSystem).</summary>
    public class FlightState : ControlState
    {
        public float Speed;           // up (+) or down (-), m/s
        public float FellFrom = -1f;  // how high it was when it lost control; -1: it is in control
        public float Shown;           // the height the views have been told
        public bool Shoved;           // the shove or pull it is in takes it from ShoveFrom up or down to ShoveTo
        public float ShoveFrom, ShoveTo;
    }

    /// <summary>An ability made the unit fly, or stop (FlightSystem.TakeOff, Land), whatever its definition says.</summary>
    public class FlightModeState : ControlState
    {
        public bool Flies;
        public float Height;
    }

    /// <summary>A flying unit goes up or down to Height over the next Seconds (EventType.Altitude). Landed: it doesn't fly any more.</summary>
    public struct AltitudeInfo { public float Height, Seconds; public bool Landed; }

    /// <summary>
    /// Units that fly (Unit.IsFlyer), owned by the battle (BattleSimulation.Flights). They go straight where they are going, up or down
    /// to the height they keep there and over whatever solid is in between (PlanPath), at their move speed whichever way that is. Being in the air is how they stand: they dodge, can be shoved about
    /// and aren't knocked down by damage. Stunned, they drop faster and faster until they hit the ground or come to.
    /// </summary>
    public sealed class FlightSystem
    {
        private const int ShowTicks = 2;
        private readonly BattleSimulation sim;

        internal FlightSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>The height 'u' flies at over 'p'. Keeping clear of the ground counts for more than its highest height.</summary>
        public float HeightOver(Unit u, Vector3 p)
        {
            float ground = sim.Terrain.SolidTop(p, u.BodyRadius);   // the highest thing there, cover included
            var mode = u.GetState<FlightModeState>();
            float height = u.Stat(StatId.FlightHeight, mode != null ? mode.Height : u.Definition.FlightHeight);
            return Mathf.Max(ground + u.Definition.MinGroundClearance, Mathf.Min(ground + height, u.Definition.MaxFlightHeight));
        }

        /// <summary>'u' flies from now on, 'height' up. It climbs there by itself.</summary>
        public void TakeOff(Unit u, float height)
        {
            if (u == null || !u.IsAlive || u.Definition == null) return;
            sim.ClearHover(u);
            if (!u.IsFlyer && u.Phase == UnitPhase.Moving) sim.HaltWalk(u);   // its way was one on foot
            var mode = u.GetState<FlightModeState>() ?? u.AddState(new FlightModeState());
            mode.Flies = true;
            mode.Height = height;
        }

        /// <summary>'u' doesn't fly any more. It is on its way down or about to move: whoever calls sees to where it lands.</summary>
        public void Land(Unit u)
        {
            if (u == null || !u.IsFlyer) return;
            if (u.Phase == UnitPhase.Moving) sim.HaltWalk(u);
            var mode = u.GetState<FlightModeState>() ?? u.AddState(new FlightModeState());
            mode.Flies = false;
            u.RemoveState<FlightState>();
            sim.Emit(EventType.Altitude, u.Id, null, new AltitudeInfo { Height = sim.Terrain.HeightAt(u.Position), Landed = true });
        }

        /// <summary>Where 'u' is when put at 'p': standing there, or (one that flies) in the air above it.</summary>
        public Vector3 Place(Unit u, Vector3 p) { return u.IsFlyer ? TerrainMap.Level(p, HeightOver(u, p)) : sim.Terrain.OnGround(p); }

        /// <summary>Where a pull of 'distance' metres brings 'u': straight through the air toward the spot beside 'to', on its level.</summary>
        public static Vector3 PullEnd(Unit u, Unit to, float distance)
        {
            Vector3 away = u.Position - to.Position; away.y = 0f;
            float stop = to.BodyRadius + u.BodyRadius + 0.5f;
            Vector3 beside = away.magnitude > stop ? to.Position + away.normalized * stop : TerrainMap.Level(u.Position, to.Position.y);   // over its head: straight down
            return Vector3.MoveTowards(u.Position, beside, distance);
        }

        /// <summary>Where a push of 'distance' metres straight away from 'from' sends 'u'.</summary>
        public static Vector3 PushEnd(Unit u, Vector3 from, float distance)
        {
            Vector3 away = u.Position - from;
            return u.Position + (away.sqrMagnitude > 1e-6f ? away.normalized : Vector3.forward) * distance;
        }

        /// <summary>
        /// The height a shove or pull by 'source' that takes 'u' to over 'to' leaves it at. Pulled in, it comes to the source's
        /// level as it closes the gap; pushed out, it goes on along the line between them.
        /// </summary>
        private static float ShovedHeight(Unit u, Vector3 to, Unit source)
        {
            if (source == null || source == u) return u.Position.y;
            float up = u.Position.y - source.Position.y;
            float before = BattleSimulation.FlatDistance(u.Position, source.Position), after = BattleSimulation.FlatDistance(to, source.Position);
            if (after > before) return u.Position.y + (after - before) * up / Mathf.Max(0.01f, Vector3.Distance(u.Position, source.Position));
            float gap = before - (u.BodyRadius + source.BodyRadius + 0.5f);
            return u.Position.y - up * Mathf.Clamp01((before - after) / Mathf.Max(0.01f, gap));
        }

        /// <summary>'u' starts a slide to over 'to' (BattleSimulation.Relocate). Forced, it takes it up or down too: to 'height', if whoever moves it says.</summary>
        internal void StartSlide(Unit u, Vector3 to, bool forced, Unit source, float? height)
        {
            if (!u.IsFlyer) return;
            var f = StateOf(u);
            f.ShoveFrom = u.Position.y;
            f.ShoveTo = height ?? ShovedHeight(u, to, source);
            f.Shoved = forced && Mathf.Abs(f.ShoveTo - f.ShoveFrom) > 0.05f;
        }

        /// <summary>How high 'u' is, 'k' (0..1) of the way through its slide.</summary>
        internal float SlideHeight(Unit u, float k)
        {
            var f = StateOf(u);
            if (!f.Shoved) return u.Position.y;
            float y = Mathf.Lerp(f.ShoveFrom, f.ShoveTo, k);
            if (f.FellFrom >= 0f) f.FellFrom += y - u.Position.y;   // a drop it was in counts only what it fell
            return y;
        }

        /// <summary>'u' was put somewhere else: whatever rise or drop it was in is over.</summary>
        internal void Settle(Unit u) { u.RemoveState<FlightState>(); }

        private static FlightState StateOf(Unit u) { return u.GetState<FlightState>() ?? u.AddState(new FlightState { Shown = u.Position.y }); }

        /// <summary>The way through the air from 'from' to over 'to', at the height it keeps there (PlanOver), MinGroundClearance above anything solid.</summary>
        public void PlanPath(Unit u, Vector3 from, Vector3 to, List<Vector3> path)
        {
            PlanOver(from, TerrainMap.Level(to, HeightOver(u, to)), u.BodyRadius, u.Definition.MinGroundClearance, path);
        }

        /// <summary>
        /// The way through the air from 'from' to 'end' for a body of 'radius': a straight line, bent only over what is solid in
        /// between (like a string pulled tight over it), 'clearance' above it.
        /// </summary>
        public void PlanOver(Vector3 from, Vector3 end, float radius, float clearance, List<Vector3> path)
        {
            path.Clear();
            path.Add(from);
            Vector3 d = end - from; d.y = 0f;
            float length = d.magnitude;
            if (length > 1e-3f)
            {
                d /= length;
                var side = new Vector3(d.z, 0f, -d.x) * radius;
                float under = sim.Terrain.SolidAt(from.x, from.z);
                float low = Mathf.Clamp(from.y - under, 0f, clearance);   // down near the ground (it was stunned) it rises on its way, not first
                var way = new List<Vector2>();   // (how far along, how high it must be there)
                int steps = Mathf.CeilToInt(length / TerrainMap.SolidStep), lanes = Mathf.Max(1, Mathf.CeilToInt(radius / TerrainMap.SolidStep));
                float first = from.y, last = end.y;
                for (int i = 0; i <= steps; i++)
                {
                    float along = length * i / steps, top = 0f;
                    Vector3 p = from + d * along;
                    for (int k = -lanes; k <= lanes; k++) top = Mathf.Max(top, sim.Terrain.SolidAt(p.x + side.x * k / lanes, p.z + side.z * k / lanes));
                    float height = top + (top > under + TerrainMap.LowLedge ? clearance : low);
                    // Its body is there a radius before its middle is, and until a radius after.
                    if (along <= radius) first = Mathf.Max(first, height); else way.Add(new Vector2(along - radius, height));
                    if (along >= length - radius) last = Mathf.Max(last, height); else way.Add(new Vector2(along + radius, height));
                }
                way.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                way.Add(new Vector2(length, last));
                var line = new List<Vector2> { new Vector2(0f, first) };
                foreach (var p in way)
                {
                    while (line.Count > 1 && Below(line[line.Count - 2], line[line.Count - 1], p)) line.RemoveAt(line.Count - 1);
                    line.Add(p);
                }
                if (first > from.y + 0.01f) path.Add(TerrainMap.Level(from, first));   // right up against something: up first
                for (int i = 1; i < line.Count; i++) path.Add(TerrainMap.Level(from + d * line[i].x, line[i].y));
                if (last <= end.y + 0.01f) { path[path.Count - 1] = end; return; }
            }
            path.Add(end);
        }

        /// <summary>Is 'b' on or under the line from 'a' to 'c'?</summary>
        private static bool Below(Vector2 a, Vector2 b, Vector2 c) { return (b.y - a.y) * (c.x - a.x) <= (c.y - a.y) * (b.x - a.x) + 1e-5f; }

        /// <summary>How long a way through the air is, up and down included.</summary>
        public static float Length(IList<Vector3> path)
        {
            float length = 0f;
            for (int i = 1; i < path.Count; i++) length += Vector3.Distance(path[i - 1], path[i]);
            return length;
        }

        /// <summary>The point 'distance' metres along 'path', up and down included (its end, past that).</summary>
        public static Vector3 Along(IList<Vector3> path, float distance)
        {
            for (int i = 1; i < path.Count; i++)
            {
                float leg = Vector3.Distance(path[i - 1], path[i]);
                if (distance < leg) return Vector3.Lerp(path[i - 1], path[i], Mathf.Max(0f, distance) / leg);
                distance -= leg;
            }
            return path[path.Count - 1];
        }

        /// <summary>One tick along its way (BattleSimulation.AdvanceMovement).</summary>
        internal void Step(Unit u)
        {
            float left = sim.WalkStepLength(u);
            while (left > 1e-5f && u.Move.NextIndex < u.Move.Path.Count)
            {
                Vector3 next = u.Move.Path[u.Move.NextIndex];
                float far = Vector3.Distance(u.Position, next);
                u.Position = far <= left ? next : Vector3.MoveTowards(u.Position, next, left);
                if (far <= left) u.Move.NextIndex++;
                left -= far;
            }
        }

        internal void Tick()
        {
            foreach (var u in sim.State.Units)
            {
                if (!u.IsFlyer || !u.IsAlive) continue;
                if (u.IsLifted || u.FallLandAt >= 0f || u.HeldById != null || (sim.IsVoided(u) && u.Phase == UnitPhase.Stunned)) continue;   // something else has it
                var f = StateOf(u);
                if (f.Shoved && !sim.IsGliding(u)) f.Shoved = false;
                float dt = BattleSimulation.TickLength, ground = sim.Terrain.SolidAt(u.Position.x, u.Position.z), y = u.Position.y;
                if (f.Shoved) { }   // the shove has it (SlideHeight)
                else if (u.Phase == UnitPhase.Stunned)
                {
                    if (f.FellFrom < 0f) { f.FellFrom = y; f.Speed = 0f; }
                    f.Speed -= sim.Rules.FallGravity * dt;
                    y += f.Speed * dt;
                    if (y <= ground)
                    {
                        float drop = f.FellFrom - ground;
                        y = ground; f.Speed = 0f; f.FellFrom = ground;
                        u.Position = TerrainMap.Level(u.Position, y);
                        if (drop > TerrainMap.LowLedge) sim.HitGround(u, drop, sim.GetUnit(u.LastAttackerId));
                    }
                }
                else if (BattleSimulation.IsWalking(u) && u.Move.NextIndex < u.Move.Path.Count) { f.FellFrom = -1f; f.Speed = 0f; }   // its way takes it up and down (Step)
                else
                {
                    f.FellFrom = -1f;
                    float want = HeightOver(u, u.Position), climb = Mathf.Max(0.1f, sim.WalkSpeedOf(u));
                    // Coming out of a drop it has that to work off first.
                    f.Speed = Mathf.MoveTowards(f.Speed, want > y ? climb : -climb, (sim.Rules.FallGravity + climb) * dt);
                    float step = f.Speed * dt;
                    if (Mathf.Abs(want - y) <= Mathf.Abs(step) && (want - y) * step >= 0f) { y = want; f.Speed = 0f; }
                    else y = Mathf.Max(ground, y + step);
                }
                u.Position = TerrainMap.Level(u.Position, y);
                if (Mathf.Abs(y - f.Shown) < 0.01f || !sim.IsStep(ShowTicks)) continue;
                f.Shown = y;
                sim.Emit(EventType.Altitude, u.Id, null, new AltitudeInfo { Height = y, Seconds = ShowTicks * dt });
            }
        }
    }
}
