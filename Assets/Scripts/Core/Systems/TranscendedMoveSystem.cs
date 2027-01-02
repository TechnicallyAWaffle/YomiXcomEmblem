using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>The way a Transcended Move goes: a jagged line along the ground or, Air, through the air.</summary>
    public class TranscendedRoute
    {
        public readonly List<Vector3> Path = new List<Vector3>();
        /// <summary>The way without its deviations, from corner to corner: what previews draw.</summary>
        public readonly List<Vector3> Plain = new List<Vector3>();
        /// <summary>It goes through the air: it winds up standing on the ground, and only then takes off.</summary>
        public bool Air;
        public Vector3 End { get { return Path[Path.Count - 1]; } }
    }

    /// <summary>
    /// On a Transcended Move (TranscendedMoveSystem), from the order until it arrives or is stopped. Until ReadyAt it is winding
    /// up: it moves already, gathering speed (or Stands: it is going to fly), and a Heavy impact breaks it off. Next: the
    /// attack it goes for, started as soon as its target is in reach, else once it is there.
    /// </summary>
    public class TranscendedMoveState : ControlState
    {
        public float ReadyAt;
        public bool Ready;        // wound up (BattleHooks.TranscendedMoveReady has run)
        public bool Stands;       // on the ground, winding up to take off (TranscendedMoveSystem.TakeOff)
        public ActiveMove Walk;   // the walk it is, on the ground; null: a flight (TranscendedFlightState)
        public UnitCommand Next;
    }

    /// <summary>Up in the air on a Transcended Move: it can't be given orders there, and anything that knocks it out of the air drops
    /// it where it is. From, To, Start and DropAt (when it lands) are LiftState's.</summary>
    public class TranscendedFlightState : LiftState
    {
        public MoveInfo Way;
        public override AirState Air { get { return AirState.Leaping; } }
    }

    /// <summary>It got where a Transcended Move took it with its attack still to come: that is its next order.</summary>
    public class ArrivedState : ControlState
    {
        public UnitCommand Next;
        public override void OnDeath(BattleSimulation sim) { Unit.RemoveState(this); }
    }

    /// <summary>
    /// Transcended Moves, owned by the battle (BattleSimulation.TranscendedMoves): what every unit that walks can turn a Move into for
    /// strain (a Move order with UnitCommand.Transcend). It gathers speed over a windup, then goes several times as fast, in a
    /// jagged line; to raised ground it can't walk to, or only the long way round, it flies there straight, standing until it has wound up. It is also what
    /// gets a melee attack to a target that can't be reached on foot.
    /// </summary>
    public sealed class TranscendedMoveSystem
    {
        /// <summary>The status that shows it (StatusCatalog).</summary>
        public const string Status = "transcended_walk";

        private readonly BattleSimulation sim;
        private TranscendedMoveRules Rules { get { return sim.Rules.TranscendedMoves; } }

        internal TranscendedMoveSystem(BattleSimulation sim) { this.sim = sim; }

        // ------------------------------------------------------------------ who can

        /// <summary>Has 'u' a Transcended Move at all? Every unit that walks (not one that flies, nor a Makina).</summary>
        public static bool Has(Unit u)
        {
            return u != null && !u.IsMakina && !u.CannotMove && !u.IsFlyer && (u.Definition == null || !u.Definition.CannotTranscendMove);
        }

        /// <summary>What one costs 'u' in strain: the rules', what its Etchings add (Void Move), at its strain cost multiplier.</summary>
        public float StrainCostOf(Unit u)
        {
            float cost = sim.Hooks.TranscendedMoveCost.Run(sim, new TranscendedMoveCosting { Unit = u, Strain = Rules.Strain }).Strain;
            return Mathf.Max(0f, cost) * u.StrainCostMult();
        }

        /// <summary>Can 'u' start one now (not from the air, held in place, or without the strain)?</summary>
        public bool CanUse(Unit u, out string reason)
        {
            reason = null;
            if (!Has(u) || !u.IsAlive) reason = "it can't Transcend its Move";
            else if (u.IsRooted) reason = "immobilized";
            else if (u.IsHeldAloft) reason = "in the air";
            else if (u.Phase == UnitPhase.Charging || u.Grapple != null) reason = "it can't Transcend its Move";
            else if (!Affords(u)) reason = "too much strain";
            return reason == null;
        }

        private bool Affords(Unit u)
        {
            float cost = StrainCostOf(u);
            if (cost <= 0f || u.Strain + cost <= u.MaxStrain + 1e-4f) return true;
            var limit = sim.Hooks.StrainLimit.Run(sim, new StrainLimit { Unit = u, Cost = cost });   // rules may let it go past (Suffer Beyond)
            return limit.Overflows || limit.PastMaxAllowed;
        }

        // ------------------------------------------------------------------ the way

        /// <summary>How long one that goes along 'route' winds up: longer the further it goes (in whole ticks).</summary>
        public float WindupFor(TranscendedRoute route)
        {
            float seconds = Rules.WindupSeconds + Rules.WindupPerMetre * LengthOf(route);
            return Mathf.Ceil(seconds / BattleSimulation.TickLength - 0.01f) * BattleSimulation.TickLength;
        }

        /// <summary>Metres it goes (on the ground, as they are walked: on the level).</summary>
        private static float LengthOf(TranscendedRoute route) { return LengthOf(route.Path, route.Air); }

        private static float LengthOf(List<Vector3> path, bool air)
        {
            if (air) return FlightSystem.Length(path);
            float length = 0f;
            for (int i = 1; i < path.Count; i++) length += BattleSimulation.FlatDistance(path[i - 1], path[i]);
            return length;
        }

        /// <summary>Is 'route' longer than one can be (TranscendedMoveRules.MaxDistance)? Its deviations don't count.</summary>
        private bool TooLong(TranscendedRoute route) { return Rules.MaxDistance > 0f && LengthOf(route.Plain, route.Air) > Rules.MaxDistance + 0.01f; }

        /// <summary>How its speed goes along 'route': up to WindupSpeedShare of the unit's move speed over the windup, then
        /// SpeedMultiplier times its move speed. One that flies stands until then.</summary>
        private WalkRamp RampFor(TranscendedRoute route)
        {
            return new WalkRamp { StartShare = sim.Rules.MoveRampStartShare, PeakShare = Rules.WindupSpeedShare, Seconds = WindupFor(route), Boost = Rules.SpeedMultiplier, Stands = route.Air };
        }

        /// <summary>Seconds 'u' takes from the order until it is there.</summary>
        public float SecondsFor(Unit u, TranscendedRoute route)
        {
            float seconds = RampFor(route).SecondsToCover(u.EffectiveMoveSpeed(), 0f, LengthOf(route));
            return route.Air ? seconds : seconds + sim.Terrain.JumpSecondsAlong(route.Path);
        }

        /// <summary>
        /// The way 'u' would go from 'from' to the walkable point nearest 'aim', through 'waypoints' if any; if that is too far
        /// (TranscendedMoveRules.MaxDistance), as far along it as it gets. Null: there is none ('reason'). 'jagged' false: without
        /// its deviations (its length, near enough, for less work).
        /// </summary>
        public TranscendedRoute Plan(Unit u, Vector3 from, Vector3 aim, out string reason, IList<Vector3> waypoints = null, bool jagged = true)
        {
            var route = Way(u, from, aim, out reason, waypoints, false);
            if (route == null) return null;
            if (!TooLong(route)) return jagged ? Finish(u, route.Plain, route.Air, true) : route;
            for (float along = Rules.MaxDistance; along > 0.5f; along -= 0.5f)
            {
                var via = new List<Vector3>();   // the waypoints it still gets to
                if (waypoints != null)
                    foreach (var w in waypoints)
                    {
                        string why;
                        var there = Way(u, from, w, out why, via, false);
                        if (there == null || LengthOf(there.Plain, there.Air) > along) break;
                        via.Add(w);
                    }
                var shorter = Way(u, from, FlightSystem.Along(route.Plain, along), out reason, via, false);
                if (shorter != null && !TooLong(shorter)) return jagged ? Finish(u, shorter.Plain, shorter.Air, true) : shorter;
            }
            reason = TooFar;
            return null;
        }

        private const string TooFar = "too far";

        /// <summary>Plan, however long it is.</summary>
        private TranscendedRoute Way(Unit u, Vector3 from, Vector3 aim, out string reason, IList<Vector3> waypoints = null, bool jagged = true)
        {
            reason = "something in the way";
            var legs = new List<TranscendedRoute>();
            Vector3 at = from;
            bool air = false;
            if (waypoints != null)
                foreach (var w in waypoints)
                {
                    var leg = Leg(u, at, Standing(at, w));
                    if (leg == null) return null;
                    legs.Add(leg); air |= leg.Air; at = leg.End;
                }
            Vector3 to = Standing(at, aim);
            var last = Leg(u, at, sim.Terrain.OnGround(sim.FreeSpotNear(u, to, to, false)));
            if (last == null) return null;
            legs.Add(last); air |= last.Air;

            reason = null;
            var way = new List<Vector3> { from };
            foreach (var leg in legs)
            {
                if (air && !leg.Air) Trace(leg.Path, way);   // a stretch along the ground of a way that is flown
                else for (int i = 1; i < leg.Path.Count; i++) way.Add(leg.Path[i]);
            }
            return Finish(u, way, air, jagged);
        }

        /// <summary>The way 'u' would go at 'target' now: to beside (or under) it; past it up there, if it hangs in the air. Null: there
        /// is none ('why'), or it is too long.</summary>
        public TranscendedRoute PlanAt(Unit u, Unit target, out string why, bool jagged = true)
        {
            var route = WayAt(u, target, jagged);
            why = route == null ? "something in the way" : TooLong(route) ? TooFar : null;
            return why == null ? route : null;
        }

        private TranscendedRoute WayAt(Unit u, Unit target, bool jagged)
        {
            string why;
            Vector3 beside = Beside(u, target);
            if (!sim.IsFlyingAboveGround(target)) return Way(u, u.Position, beside, out why, null, jagged);
            Vector3 to = sim.Terrain.OnGround(sim.FreeSpotNear(u, Standing(u.Position, beside), beside, false));
            var up = Flown(u, u.Position, target.Position);
            if (up == null || !OpenAir(u, target.Position, to)) return null;
            up.Path.Add(to);
            return Finish(u, up.Path, true, jagged);
        }

        private TranscendedRoute Finish(Unit u, List<Vector3> way, bool air, bool jagged)
        {
            var route = new TranscendedRoute { Air = air };
            route.Plain.AddRange(way);
            if (jagged) Jag(u, way, air, route.Path); else route.Path.AddRange(way);
            return route;
        }

        /// <summary>The spot nearest 'aim' that can be stood on.</summary>
        private Vector3 Standing(Vector3 from, Vector3 aim) { return sim.Terrain.OnGround(sim.WalkablePointNear(aim, from)); }

        private Vector3 Beside(Unit u, Unit at)
        {
            Vector3 under = sim.IsFlyingAboveGround(at) ? sim.Terrain.OnGround(at.Position) : sim.LandingPoint(at);
            Vector3 back = u.Position - under; back.y = 0f;
            if (back.sqrMagnitude < 1e-4f) return under;
            Vector3 spot = sim.Terrain.OnGround(under + back.normalized * (u.BodyRadius + at.BodyRadius + BattleSimulation.StandingGap + 0.05f));
            return Mathf.Abs(spot.y - under.y) <= TerrainMap.LowLedge ? spot : under;   // not short of the ledge it stands on
        }

        /// <summary>
        /// One leg, straight: on foot, or through the air to where there is no walking, or to higher or lower ground that walking
        /// only gets to by a real detour (TranscendedMoveRules.DetourRatio, DetourMin). Null: neither.
        /// </summary>
        private TranscendedRoute Leg(Unit u, Vector3 from, Vector3 to)
        {
            var walk = new TranscendedRoute();
            bool walks = sim.PlanPath(u, from, to, walk.Path);
            if (walks)
            {
                if (Mathf.Abs(to.y - from.y) <= TerrainMap.StepHeight) return walk;
                float length = FlightSystem.Length(walk.Path), straight = Vector3.Distance(from, to);
                if (length <= straight * Rules.DetourRatio || length - straight <= Rules.DetourMin) return walk;
            }
            return Flown(u, from, to) ?? (walks ? walk : null);
        }

        /// <summary>The straightest way through the air: a straight line, or one pulled tight over what is solid in between. Null: blocked.</summary>
        private TranscendedRoute Flown(Unit u, Vector3 from, Vector3 to)
        {
            var route = new TranscendedRoute { Air = true };
            route.Path.Add(from); route.Path.Add(to);
            if (OpenAir(u, from, to)) return route;
            sim.Flights.PlanOver(from, to, u.BodyRadius, Rules.AirClearance, route.Path);
            for (int i = 1; i < route.Path.Count; i++) if (!OpenAir(u, route.Path[i - 1], route.Path[i])) return null;
            return route;
        }

        /// <summary>Does nothing but open air lie between 'a' and 'b' (no ground, wall or cover)?</summary>
        private bool OpenAir(Unit u, Vector3 a, Vector3 b)
        {
            Vector3 up = Vector3.up * u.BodyHeight * 0.5f;
            if (sim.CoverBlocks(a + up, b + up)) return false;
            int steps = Mathf.Max(1, Mathf.CeilToInt(BattleSimulation.FlatDistance(a, b) / TerrainMap.SolidStep));
            for (int i = 1; i < steps; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / steps);
                if (p.y < sim.Terrain.HeightAt(p) - 0.05f) return false;
            }
            return true;
        }

        /// <summary>'path', walked, as points close enough together to fly along the ground by.</summary>
        private void Trace(List<Vector3> path, List<Vector3> way)
        {
            const float step = 0.5f;
            var draped = sim.Terrain.Drape(path);
            for (int i = 1; i < draped.Count; i++)
            {
                int steps = Mathf.Max(1, Mathf.CeilToInt(BattleSimulation.FlatDistance(draped[i - 1], draped[i]) / step));
                for (int k = 1; k < steps; k++) way.Add(sim.Terrain.OnGround(Vector3.Lerp(draped[i - 1], draped[i], (float)k / steps)));
                way.Add(draped[i]);
            }
        }

        // ------------------------------------------------------------------ its deviations

        /// <summary>
        /// 'way' into 'path', broken up into a jagged line: every few metres (JagStepMin to JagStepMax) it strays to one side (in
        /// the air, up or down too), wherever that leaves a clear way there and on to the next corner. On the ground every point is
        /// walkable, with no ledge in between that the way itself didn't cross. The same way always breaks up the same, and it
        /// takes nothing from the battle's random numbers: previews show what will happen.
        /// </summary>
        private void Jag(Unit u, List<Vector3> way, bool air, List<Vector3> path)
        {
            path.Add(way[0]);
            uint roll = Seed(u, way[0], way[way.Count - 1]);
            float side = Next(ref roll) < 0.5f ? -1f : 1f;
            for (int i = 1; i < way.Count; i++)
            {
                Vector3 a = way[i - 1], b = way[i], d = b - a;
                float length = d.magnitude;
                Vector3 across = new Vector3(d.z, 0f, -d.x);
                if (length > 1e-3f && across.sqrMagnitude > 1e-6f)
                {
                    d /= length;
                    across = across.normalized;
                    bool drops = !air && sim.Terrain.FirstEdge(a, b, a.y) >= 0f;   // it jumps down on this stretch anyway
                    for (float s = Step(ref roll); s < length - Rules.JagStepMin * 0.5f; s += Step(ref roll))
                    {
                        float off = Mathf.Lerp(Rules.JagMin, Rules.JagMax, Next(ref roll)), rise = air ? (Next(ref roll) * 2f - 1f) * Rules.JagRise : 0f;
                        if (Next(ref roll) < 0.85f) side = -side;   // mostly from one side to the other
                        Vector3 on = a + d * s, from = path[path.Count - 1];
                        for (int k = 0; k < 4; k++)   // that side, the other, then both half as far
                        {
                            float far = off * (k < 2 ? 1f : 0.5f) * (k % 2 == 0 ? side : -side);
                            Vector3 p = on + across * far + Vector3.up * (k < 2 ? rise : rise * 0.5f);
                            if (!air) p = sim.Terrain.OnGround(p);
                            bool clear = air ? p.y >= sim.Terrain.HeightAt(p) && OpenAir(u, from, p) && OpenAir(u, p, b)
                                             : sim.WalksStraight(u, from, p, drops) && sim.WalksStraight(u, p, b, drops);
                            if (!clear) continue;
                            path.Add(p);
                            break;
                        }
                    }
                }
                path.Add(b);
            }
        }

        private float Step(ref uint roll) { return Mathf.Max(0.2f, Mathf.Lerp(Rules.JagStepMin, Rules.JagStepMax, Next(ref roll))); }

        private static uint Seed(Unit u, Vector3 from, Vector3 to)
        {
            uint h = 2166136261u;
            foreach (char c in u.Id) { h ^= c; h *= 16777619u; }
            foreach (float f in new[] { from.x, from.z, to.x, to.z }) { h ^= (uint)Mathf.RoundToInt(f * 4f); h *= 16777619u; }
            return h;
        }

        /// <summary>The next number of 'state', in [0, 1).</summary>
        private static float Next(ref uint state)
        {
            state += 0x9e3779b9u;
            uint h = state;
            h ^= h >> 16; h *= 0x85ebca6bu; h ^= h >> 13; h *= 0xc2b2ae35u; h ^= h >> 16;
            return (h & 0xFFFFFF) / 16777216f;
        }

        // ------------------------------------------------------------------ on its way

        /// <summary>'u', standing ready, sets off along 'route' and pays for it. 'next': the attack it goes for.</summary>
        internal void Start(Unit u, TranscendedRoute route, UnitCommand next = null)
        {
            End(u);
            u.RemoveState<ArrivedState>();
            float cost = StrainCostOf(u);
            if (cost > 0f)
            {
                sim.Hooks.StrainSpending.Run(sim, new StrainSpend { Unit = u, Cost = cost });
                sim.AddStrain(u, cost);
                sim.Triggers.Fire(new TriggerContext { Type = TriggerType.StrainSpent, Sim = sim, Subject = u, Amount = cost });
            }
            var ramp = RampFor(route);
            var move = u.AddState(new TranscendedMoveState { ReadyAt = sim.Now + ramp.Seconds, Next = next, Stands = route.Air });
            sim.ApplyStatus(u, new StatusEffect { Id = Status, SourceId = u.Id, ExpiresAt = float.MaxValue }, u);
            sim.Hooks.WalkStarting.Run(sim, u);   // a new walk (before it starts, so a burst of speed from it counts: Avidous March)
            move.Walk = sim.StartMove(u, new List<Vector3>(route.Path), ramp);   // one that is to fly stands: a walk that covers no ground, so on the ground in every way
        }

        /// <summary>
        /// The way of a Transcended Move with no windup and no price to 'to', on the ground or in the air, from 'from', at most 'maxSeconds' long
        /// (faster, if it must be): what brings a unit into position in an execution. The caller moves it along. Null: there is no way.
        /// </summary>
        internal MoveInfo? Rush(Unit u, Vector3 from, Vector3 to, float maxSeconds)
        {
            string why;
            bool aloft = Mathf.Max(to.y - sim.Terrain.HeightAt(to), from.y - sim.Terrain.HeightAt(from)) > TerrainMap.LowLedge;
            var route = aloft ? null : Way(u, from, to, out why);
            if (route == null)
            {
                var up = Flown(u, from, to);
                if (up == null) return null;
                route = Finish(u, up.Path, true, true);
            }
            var path = new List<Vector3> { route.Path[0] };
            if (route.Air) path.AddRange(route.Path.GetRange(1, route.Path.Count - 1)); else Trace(route.Path, path);
            var move = new MoveInfo { Path = path, Speed = u.EffectiveMoveSpeed(), Fly = true, Ramp = new WalkRamp { StartShare = 1f, Boost = Mathf.Max(1.01f, Rules.SpeedMultiplier) } };
            float seconds = move.SecondsFor(FlightSystem.Length(path));
            if (seconds > maxSeconds) move.Speed *= seconds / Mathf.Max(BattleSimulation.TickLength, maxSeconds);
            return move;
        }

        /// <summary>Into the air along 'path', wound up ('ramp' is over).</summary>
        private void Launch(Unit u, TranscendedMoveState move, List<Vector3> path, WalkRamp ramp)
        {
            u.GlideEnd = -1f;
            var info = new MoveInfo { Path = new List<Vector3>(path), Speed = u.EffectiveMoveSpeed(), Fly = true, Ramp = ramp, RampElapsed = ramp.Seconds };
            float lands = sim.Now + info.SecondsFor(FlightSystem.Length(path));
            u.AddState(new TranscendedFlightState { From = u.Position, To = path[path.Count - 1], Start = sim.Now, RiseEnd = lands, DropAt = lands, SourceId = u.Id, Way = info });
            sim.Emit(EventType.TranscendedFlight, u.Id, move.Next != null ? move.Next.TargetUnitId : null, info);
        }

        /// <summary>
        /// 'u' has wound up standing: off to where it was going, or at its target, wherever that is by now (along the ground, if it
        /// can be walked to). False: it can't get there any more, and stops.
        /// </summary>
        private bool TakeOff(Unit u, TranscendedMoveState m)
        {
            var route = u.IsRooted ? null : WayOff(u, m);
            if (route == null)
            {
                End(u);
                sim.EndMove(u);
                return false;
            }
            var ramp = u.Move.Ramp;
            m.Stands = false;
            if (!route.Air) { m.Walk = sim.StartMove(u, new List<Vector3>(route.Path), ramp, sim.Now - ramp.Seconds); return true; }
            m.Walk = null;
            u.Move = null;
            u.Phase = UnitPhase.Ready;   // as in any flight
            Launch(u, m, route.Path, ramp);
            return true;
        }

        /// <summary>The way 'u' takes off by: at the target of the attack it goes for, if any, or else the way it was given (planned
        /// again from where it stands, if it was moved meanwhile). Null: there is none any more.</summary>
        private TranscendedRoute WayOff(Unit u, TranscendedMoveState m)
        {
            string why;
            if (m.Next != null)
            {
                var target = sim.GetUnit(m.Next.TargetUnitId);
                return target != null && target.IsAlive ? PlanAt(u, target, out why) : null;
            }
            var given = new TranscendedRoute { Air = true };
            given.Path.AddRange(m.Walk.Path);
            return (given.Path[0] - u.Position).sqrMagnitude < 1e-4f ? given : Plan(u, u.Position, given.End, out why);
        }

        /// <summary>One tick of a flight (BattleSimulation.TickLifts).</summary>
        internal void Fly(TranscendedFlightState f)
        {
            var u = f.Unit;
            u.Position = FlightSystem.Along(f.Way.Path, f.Way.DistanceAt(sim.Now - f.Start));
            if (u.IsRooted && Break(u, null)) return;
            if (sim.Now + 1e-4f < f.DropAt) return;
            u.RemoveState(f);
            u.Position = f.To;
            sim.KeepMomentum(u, sim.MoveRamp.Seconds);   // it lands at speed: a walk from here goes on at it
            sim.Emit(EventType.Landed, u.Id, null, new MoveEndedInfo { Position = f.To });
            sim.SettleOutOfBodies(u);
            Arrive(u);
            if (u.Phase != UnitPhase.Ready) return;   // striking already, or recovering from it
            sim.Emit(EventType.UnitReady, u.Id, null);
            sim.Triggers.Fire(new TriggerContext { Type = TriggerType.UnitReady, Sim = sim, Subject = u });
        }

        /// <summary>Every tick, once everyone has moved: windups that are over, attacks whose target is in reach, and moves that have ended.</summary>
        internal void Tick()
        {
            foreach (var u in sim.State.Units.ToArray())
            {
                var m = u.GetState<TranscendedMoveState>();
                if (m == null) continue;
                if (!u.IsAlive) { End(u); continue; }
                if (!UnderWay(u, m)) { if (u.Phase == UnitPhase.Ready) Arrive(u); else End(u); continue; }
                if (!m.Ready && sim.Now + 1e-4f >= m.ReadyAt)
                {
                    if (m.Stands && !TakeOff(u, m)) continue;
                    m.Ready = true;
                    sim.Hooks.TranscendedMoveReady.Run(sim, u);
                }
                if (m.Walk != null && m.Next != null && !u.IsJumping) Strike(u, m);   // in the air, as it would be asked for orders (Holds)
            }
        }

        private static bool UnderWay(Unit u, TranscendedMoveState m) { return m.Walk != null ? u.Move == m.Walk && u.Phase == UnitPhase.Moving : u.TranscendedFlight != null; }

        /// <summary>It is where it was going: the attack it went for, if still to come, is what it does next.</summary>
        private void Arrive(Unit u)
        {
            var m = u.GetState<TranscendedMoveState>();
            if (m == null) return;
            var next = m.Next;
            m.Next = null;
            End(u);
            if (next != null) u.AddState(new ArrivedState { Next = next });
        }

        /// <summary>'u''s Transcended Move is over, wherever that leaves it: what came with it comes off.</summary>
        internal void End(Unit u)
        {
            var m = u.GetState<TranscendedMoveState>();
            if (m == null) return;
            u.RemoveState(m);
            sim.RemoveStatus(u, Status);
            sim.Hooks.TranscendedMoveEnded.Run(sim, u);
            if (m.Next != null) Forget(u);
        }

        /// <summary>A Heavy impact during the windup breaks it off. (On the ground: in the air any hit knocks it down.)</summary>
        internal void BreakWindup(Unit u)
        {
            var m = u.GetState<TranscendedMoveState>();
            if (m == null || m.Ready || m.Walk == null || !UnderWay(u, m)) return;
            sim.Emit(EventType.ActionInterrupted, u.Id, null, new InterruptInfo { Reason = "heavy impact" });
            End(u);
            sim.EndMove(u);
        }

        /// <summary>Knocked out of the air: it falls straight down from where it is.</summary>
        internal bool Break(Unit u, Unit source)
        {
            var f = u.TranscendedFlight;
            if (f == null) return false;
            u.RemoveState(f);
            End(u);
            Vector3 ground = sim.Terrain.OnGround(sim.WalkablePointNear(sim.Terrain.OnGround(u.Position)));
            Vector3 landing = sim.Terrain.OnGround(sim.FreeSpotNear(u, ground, ground, false));
            sim.StartFall(u, landing, u.Position.y - landing.y, 0f, source, true);
            return true;
        }

        // ------------------------------------------------------------------ orders around it

        /// <summary>The attack 'u' had waiting for the end of its move is off, or under way.</summary>
        private void Forget(Unit u) { sim.Emit(EventType.QueuedActionChanged, u.Id, null, new QueuedActionInfo()); }

        /// <summary>The attack it goes for starts now, if its target is in reach (from the air too: it flies on as it winds up).</summary>
        private void Strike(Unit u, TranscendedMoveState m)
        {
            var cmd = m.Next;
            string reason;
            var target = sim.GetUnit(cmd.TargetUnitId);
            if (target == null || !target.IsAlive) { m.Next = null; Forget(u); return; }
            var behavior = ActionBehaviors.Get(cmd.Action.BehaviorId);
            if ((m.Walk == null && behavior.MovesUser) || !sim.CanUse(u, cmd.Action, target, out reason) || !behavior.CanStart(sim, u, cmd, out reason)) return;
            m.Next = null;
            Forget(u);
            if (m.Walk != null) { End(u); sim.HaltWalk(u); }
            sim.StartAction(u, cmd, behavior);
        }

        /// <summary>
        /// 'u' is ready for an order. In the air it gets none: only the attack it went for starts there, once its target is in
        /// reach. Once it is there, 'next' is that attack if it still waits.
        /// </summary>
        internal bool Holds(Unit u, out UnitCommand next)
        {
            next = null;
            if (u.TranscendedFlight != null)
            {
                var m = u.GetState<TranscendedMoveState>();
                if (m != null && m.Next != null) Strike(u, m);
                return true;
            }
            var arrived = u.GetState<ArrivedState>();
            if (arrived == null) return false;
            u.RemoveState(arrived);
            next = arrived.Next;
            Forget(u);
            return false;
        }

        /// <summary>Could 'u' go at 'target' now, and how?</summary>
        public bool CanReach(Unit u, Unit target, out TranscendedRoute route, out string reason)
        {
            route = null;
            if (!CanUse(u, out reason)) return false;
            route = PlanAt(u, target, out reason);
            return route != null;
        }

        /// <summary>
        /// Go at 'target' to land 'then' (a melee ability) on it: it can't be reached on foot. The strike starts as soon as the
        /// target is in reach, in the air too. False: 'u' can't, or there is no way to the target.
        /// </summary>
        internal bool At(Unit u, Unit target, UnitCommand then, out string reason)
        {
            reason = "no path";
            TranscendedRoute route;
            if (then.AfterTranscendedMove || !CanReach(u, target, out route, out reason)) return false;
            sim.ClearChase(u);
            sim.HaltWalk(u);
            then = then.Clone();
            then.AfterTranscendedMove = true;
            Start(u, route, then);
            sim.Emit(EventType.QueuedActionChanged, u.Id, target.Id, new QueuedActionInfo { ActionId = then.Action.Id });
            return true;
        }

        // ------------------------------------------------------------------ the AI's sense of when

        /// <summary>Has an AI-played unit the strain for one it doesn't have to make?</summary>
        public bool CanSpare(Unit u)
        {
            string why;
            return CanUse(u, out why) && u.Strain + StrainCostOf(u) <= Rules.AiMaxStrain * u.MaxStrain;
        }

        /// <summary>The foe 'u' would be going at by moving to 'to': the one nearest to there, if that is nearer to it. Null: it isn't.</summary>
        private Unit ClosingOn(Unit u, Vector3 to)
        {
            Unit near = null;
            foreach (var e in sim.EnemiesOf(u)) if (near == null || BattleSimulation.FlatDistance(e.Position, to) < BattleSimulation.FlatDistance(near.Position, to)) near = e;
            return near != null && BattleSimulation.FlatDistance(near.Position, to) < BattleSimulation.FlatDistance(near.Position, u.Position) ? near : null;
        }

        /// <summary>Are enough others of 'u's side (TranscendedMoveRules.AiPack) going at 'prey' for it to rush it too? (No prey: it isn't attacking.)</summary>
        private bool HasPack(Unit u, Unit prey)
        {
            if (prey == null) return true;
            int others = 0;
            foreach (var o in sim.State.Units) if (o != u && o.IsAlive && o.Team == u.Team && GoesAt(o, prey)) others++;
            return others >= Rules.AiPack;
        }

        /// <summary>Is 'u' after 'prey' now: chasing it, or using an ability on it (recovering from one included)?</summary>
        private static bool GoesAt(Unit u, Unit prey)
        {
            if (u.Chase != null) return u.Chase.TargetUnitId == prey.Id;
            var m = u.GetState<TranscendedMoveState>();
            if (m != null && m.Next != null) return m.Next.TargetUnitId == prey.Id;
            return (u.Phase == UnitPhase.Windup || u.Phase == UnitPhase.Recovery || u.Phase == UnitPhase.Channeling) && u.LastActionTargetId == prey.Id;
        }

        /// <summary>
        /// The AI's order 'cmd' for 'u': would it do better to Transcend its way there? To a place that can't be walked to, or one it
        /// gets to well sooner that way, with strain to spare. An enemy that could walk at its prey only does along with others
        /// (HasPack). True: it is on its way.
        /// </summary>
        internal bool Takes(Unit u, UnitCommand cmd)
        {
            if ((u.Phase != UnitPhase.Ready && u.Phase != UnitPhase.Moving) || u.GetState<TranscendedMoveState>() != null) return false;
            Vector3 to;
            Unit target = null;
            if (cmd.Type == CommandType.Move && !cmd.Transcend) to = cmd.TargetPos;
            else if (cmd.Type == CommandType.Action && cmd.WaitForRange && !cmd.AfterTranscendedMove && cmd.Action != null && !cmd.Action.IsRanged && (target = sim.GetUnit(cmd.TargetUnitId)) != null) to = target.Position;
            else return false;
            string reason;
            if (target != null && (target.TranscendedFlight != null || sim.CanUse(u, cmd.Action, target, out reason))) return false;
            Vector3 d = to - u.Position; d.y = 0f;
            if (d.magnitude > Rules.AiMaxDistance || !CanSpare(u)) return false;

            var path = new List<Vector3>();
            float walk = sim.PlanPath(u, u.Position, to, path) ? sim.MoveSeconds(u, path) : float.MaxValue;
            if (walk == float.MaxValue ? target != null : d.magnitude < Rules.AiMinDistance) return false;   // the chase goes at it that way by itself
            if (walk < float.MaxValue && u.Team != Team.Player && !HasPack(u, target ?? ClosingOn(u, to))) return false;
            var route = target != null ? PlanAt(u, target, out reason, false) : Way(u, u.Position, to, out reason, null, false);
            if (route == null || TooLong(route) || walk - SecondsFor(u, route) < Rules.AiSecondsSaved) return false;
            return target != null ? At(u, target, cmd, out reason) : sim.TryStartCommand(u, UnitCommand.MoveTo(u.Id, to).Transcended(), out reason);
        }
    }
}
