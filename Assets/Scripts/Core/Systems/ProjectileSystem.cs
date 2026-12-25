using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Whom a projectile steers toward once its homing starts.</summary>
    public enum ProjectileHoming
    {
        None,          // flies straight
        Target,        // the unit it was fired at (straight on if that one is gone)
        ClosestEnemy,  // whichever enemy of its owner is nearest to it, picked afresh each tick (the Matriarch's barbs)
    }

    /// <summary>How a projectile flies: its speed and how it gains it, how hard it turns, how big it is and how long it lasts.
    /// Behaviors build one from their Params (ProjectileBehavior.SpecFor), so each ability tunes its own.</summary>
    public class ProjectileSpec
    {
        public float Speed = 8f;           // m/s as it leaves
        public float Accel = 0f;           // m/s gained every second
        public float MaxSpeed = 40f;
        public ProjectileHoming Homing = ProjectileHoming.None;
        public float HomingDelay = 0f;     // seconds flying as launched before it starts to steer
        public float TurnRate = 180f;      // degrees a second it can turn once steering
        public float TurnGrowth = 0f;      // degrees a second added to that every second it steers (it locks on harder)
        public float HitRadius = 0.3f;     // metres: touching a body this close hits it
        public float Lifetime = 4f;        // seconds before it falls apart unspent
        public bool PassesThrough;         // walls, cover and the ground don't stop it, nor shield its target (Sparks)
        public bool Unerring;              // no dodge is rolled against it, and its hit always connects (Sparks)
        public bool OnlyTarget;            // it touches only the unit it homes on, passing through the rest; if that one falls it
                                           // homes on the nearest enemy instead (Sparks)
    }

    /// <summary>
    /// One projectile's flight as the view needs it: sampled points with their times (filled in by the simulation as it
    /// flies, so a projectile still in flight when playback reaches it is drawn up to the playback clock), how it ended
    /// (EndsAt, HitId), and what fired it. The payload of ProjectileLaunched and ProjectileEnded (the same object).
    /// </summary>
    public class ProjectilePath
    {
        public int Id;
        public string OwnerId, ActionId, HitId;
        public readonly List<float> Times = new List<float>();
        public readonly List<Vector3> Points = new List<Vector3>();
        public float EndsAt = -1f;
        // How it flies (its ProjectileSpec), for the view's estimates: the tactical view's time to impact and predicted course.
        public float Accel, MaxSpeed, Radius, Lifetime;
        public ProjectileHoming Homing;
        public float HomingDelay, TurnRate, TurnGrowth;
        public string TargetId;

        /// <summary>
        /// The course it will fly from 'time' on, as the simulation would fly it (Steer, speed gain, any surface ending it), added to 'into' every 'step' seconds: toward 'aimAt' if it homes (where its target is now, as
        /// if it stays there), straight on if it doesn't (aimAt ignored). It ends where it would reach aimAt, meet a surface
        /// ('stopped': between two points of it), or fall apart (Lifetime). 'into' starts with where it is now.
        /// </summary>
        public void Predict(float time, Vector3? aimAt, System.Func<Vector3, Vector3, bool> stopped, List<Vector3> into, float step = 0.05f, int maxPoints = 400)
        {
            Vector3 p, dir;
            if (!PositionAt(time, out p, out dir) || Times.Count == 0) return;
            float age = time - Times[0], speed = Mathf.Max(0.1f, SpeedAt(time));
            into.Add(p);
            bool homes = Homing != ProjectileHoming.None && aimAt.HasValue;
            for (int n = 0; n < maxPoints && age < Lifetime; n++)
            {
                if (homes && age >= HomingDelay)
                {
                    Vector3 want = aimAt.Value - p;
                    if (want.sqrMagnitude > 1e-6f) dir = Turn(dir, want.normalized, (TurnRate + TurnGrowth * (age - HomingDelay)) * Mathf.Deg2Rad * step);
                }
                speed = Mathf.Min(Mathf.Max(MaxSpeed, speed), speed + Accel * step);
                Vector3 next = p + dir * (speed * step);
                age += step;
                if (homes && Vector3.Distance(next, aimAt.Value) <= Radius + 0.4f) { into.Add(next); return; }   // it gets there
                if (stopped != null && stopped(p, next)) { into.Add(next); return; }   // into the ground or a wall
                p = next;
                into.Add(p);
            }
        }

        /// <summary>'dir' turned toward 'want' (both unit length) by at most 'maxTurn' radians (spherical interpolation): how a
        /// homing projectile steers (BattleSimulation.Steer, Predict).</summary>
        public static Vector3 Turn(Vector3 dir, Vector3 want, float maxTurn)
        {
            float dot = Mathf.Clamp(Vector3.Dot(dir, want), -1f, 1f);
            float angle = Mathf.Acos(dot);
            if (angle <= maxTurn || angle < 1e-4f) return want;
            float sin = Mathf.Sin(angle);
            if (sin < 1e-4f) { want = (want + Vector3.up * 0.01f).normalized; sin = 1e-3f; }   // dead behind: tip it to pick a way round
            return (dir * (Mathf.Sin(angle - maxTurn) / sin) + want * (Mathf.Sin(maxTurn) / sin)).normalized;
        }

        /// <summary>Where it is at 'time' (its last point once it has ended; false before it was fired or after it ended).</summary>
        public bool PositionAt(float time, out Vector3 p, out Vector3 dir)
        {
            p = Vector3.zero; dir = Vector3.forward;
            int n = Times.Count;
            if (n == 0 || time < Times[0] || (EndsAt >= 0f && time > EndsAt)) return false;
            if (n == 1 || time >= Times[n - 1]) { p = Points[n - 1]; dir = n > 1 ? Points[n - 1] - Points[n - 2] : Vector3.forward; Norm(ref dir); return true; }
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (Times[mid] <= time) lo = mid; else hi = mid; }
            float k = (time - Times[lo]) / Mathf.Max(1e-5f, Times[hi] - Times[lo]);
            p = Vector3.Lerp(Points[lo], Points[hi], k);
            dir = Points[hi] - Points[lo];
            Norm(ref dir);
            return true;
        }

        /// <summary>Its speed (m/s) around 'time', from the samples either side (0 with fewer than two).</summary>
        public float SpeedAt(float time)
        {
            int n = Times.Count;
            if (n < 2) return 0f;
            int hi = 1;
            while (hi < n - 1 && Times[hi] < time) hi++;
            float dt = Times[hi] - Times[hi - 1];
            return dt > 1e-5f ? Vector3.Distance(Points[hi], Points[hi - 1]) / dt : 0f;
        }

        /// <summary>Seconds to cover 'distance' from 'speed', gaining Accel a second up to MaxSpeed (straight on, no turning).</summary>
        public float SecondsToCover(float distance, float speed)
        {
            if (distance <= 0f) return 0f;
            speed = Mathf.Max(0.1f, speed);
            if (Accel <= 1e-4f || speed >= MaxSpeed) return distance / speed;
            float tMax = (MaxSpeed - speed) / Accel, dMax = speed * tMax + 0.5f * Accel * tMax * tMax;
            if (distance <= dMax) return (-speed + Mathf.Sqrt(speed * speed + 2f * Accel * distance)) / Accel;
            return tMax + (distance - dMax) / MaxSpeed;
        }

        private static void Norm(ref Vector3 d) { float m = d.magnitude; d = m > 1e-5f ? d / m : Vector3.forward; }
    }

    /// <summary>A projectile in flight (ProjectileSystem). Enemies' evasion reads them (BattleSimulation.Evasion).</summary>
    internal sealed class Projectile
    {
        public Unit Owner;
        public ActionDefinition Definition;
        public ProjectileSpec Spec;
        public string TargetId, Tag;
        public Vector3 Position, Direction;
        public float Speed, Born;
        public ProjectilePath Path;
        public Vector3? Muzzle;   // until it first moves: the middle of whoever fired it, at that height (a wall in between stops it there)
        public HashSet<string> Dodged = new HashSet<string>();   // who has rolled their dodge against it (DodgeLead before it touches them)
    }

    /// <summary>A lobbed shell (ProjectileSystem.Lob): along a curve from From over Control to To, landing Seconds after it was fired.</summary>
    internal sealed class Shell
    {
        public Unit Owner;
        public ActionDefinition Definition;
        public Vector3 From, Control, To;
        public float Born, Seconds;
        public ProjectilePath Path;
        public System.Action<BattleSimulation, Vector3> OnLand;

        /// <summary>Where it is at 't' (0..1 of its flight): a quadratic Bezier curve.</summary>
        public Vector3 At(float t)
        {
            float u = 1f - t;
            return From * (u * u) + Control * (2f * u * t) + To * (t * t);
        }
    }

    /// <summary>
    /// Projectiles and emitters, owned by the battle (BattleSimulation.Projectiles), for any ability (enemy or squad) that fires
    /// things that fly. A projectile (Launch) is a point moving through the world each tick: it speeds up (Accel, up to MaxSpeed),
    /// steers (Homing, after HomingDelay, turning faster the longer it steers), and lands its ability's hit, through the
    /// full hit pipeline (dodge, block, shields, stun), on the first enemy of its owner whose body it touches. Striking any
    /// surface (the ground, terrain, walls and cover: Stopped) or running out of Lifetime spends it, homing or not.
    /// Its flight is recorded in a ProjectilePath for the view.
    /// An emitter (StartEmitter) calls back every few seconds for a while, for its owner, as long as the owner lives: a
    /// volley spread over time (Needlestorm), or a stream that goes on while the owner does other things (Carapace).
    /// </summary>
    public sealed class ProjectileSystem
    {
        private class Emitter
        {
            public Unit Owner;
            public ActionDefinition Definition;
            public float Every, NextAt, EndsAt;
            public int Left;   // shots left (-1: until EndsAt)
            public System.Action<BattleSimulation, Unit, ActionDefinition> Fire;
        }

        private const float TickLength = BattleSimulation.TickLength;
        private readonly BattleSimulation sim;
        private readonly List<Projectile> projectiles = new List<Projectile>();
        private readonly List<Emitter> emitters = new List<Emitter>();
        private readonly List<Shell> shells = new List<Shell>();
        private int projectileCounter;

        /// <summary>Projectile flights are recorded every this many ticks (and where they end).</summary>
        public const int SampleTicks = 2;

        internal ProjectileSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>The projectiles in flight now.</summary>
        internal IReadOnlyList<Projectile> Flying { get { return projectiles; } }

        /// <summary>Fire a projectile for 'owner' from 'from' along 'direction'. Its hit is 'def' (damage, impact, stun,
        /// statuses), tagged 'tag'. targetId: the unit it homes on with ProjectileHoming.Target.</summary>
        public void Launch(Unit owner, ActionDefinition def, Vector3 from, Vector3 direction, ProjectileSpec spec, string targetId = null, string tag = null)
        {
            if (owner == null || def == null || spec == null) return;
            if (direction.sqrMagnitude < 1e-8f) direction = Vector3.forward;
            float now = sim.Now;
            var p = new Projectile
            {
                Owner = owner, Definition = def, Spec = spec, TargetId = targetId, Tag = tag,
                Position = from, Direction = direction.normalized, Speed = Mathf.Max(0.1f, spec.Speed), Born = now,
                Path = new ProjectilePath
                {
                    Id = ++projectileCounter, OwnerId = owner.Id, ActionId = def.Id, TargetId = targetId,
                    Accel = spec.Accel, MaxSpeed = Mathf.Max(spec.Speed, spec.MaxSpeed), Radius = spec.HitRadius, Lifetime = spec.Lifetime, Homing = spec.Homing,
                    HomingDelay = spec.HomingDelay, TurnRate = spec.TurnRate, TurnGrowth = spec.TurnGrowth,
                },
            };
            p.Muzzle = new Vector3(owner.Position.x, from.y, owner.Position.z);
            p.Path.Times.Add(now); p.Path.Points.Add(from);
            projectiles.Add(p);
            sim.Emit(EventType.ProjectileLaunched, owner.Id, targetId, p.Path);
        }

        /// <summary>
        /// Lob a shell for 'owner' from 'from' to land on 'to' exactly 'seconds' from now (it goes as fast as it must), along a
        /// curve whose top is 'peak' metres above the ground halfway (Spatial Ordinance). Nothing stops it on the way and it
        /// hits no one in flight: once it lands 'onLand' runs, with where. 'radius': how big the view draws it. Its flight is
        /// recorded like a projectile's (ProjectileLaunched, ProjectileEnded), so the view draws it the same way.
        /// </summary>
        public void Lob(Unit owner, ActionDefinition def, Vector3 from, Vector3 to, float seconds, float peak, float radius, System.Action<BattleSimulation, Vector3> onLand)
        {
            if (owner == null || def == null) return;
            seconds = Mathf.Max(TickLength, seconds);
            Vector3 mid = (from + to) * 0.5f;
            float ground = sim.Terrain != null ? sim.Terrain.HeightAt(TerrainMap.Level(mid, mid.y)) : Mathf.Min(from.y, to.y);
            // A quadratic curve is halfway up its control point's height at its middle: put the control point twice as high.
            var control = new Vector3(mid.x, 2f * (ground + peak) - mid.y, mid.z);
            float now = sim.Now;
            var s = new Shell
            {
                Owner = owner, Definition = def, From = from, Control = control, To = to, Born = now, Seconds = seconds, OnLand = onLand,
                Path = new ProjectilePath
                {
                    Id = ++projectileCounter, OwnerId = owner.Id, ActionId = def.Id, Radius = radius, Lifetime = seconds,
                    MaxSpeed = Vector3.Distance(from, to) / seconds, Homing = ProjectileHoming.None,
                },
            };
            s.Path.Times.Add(now); s.Path.Points.Add(from);
            shells.Add(s);
            sim.Emit(EventType.ProjectileLaunched, owner.Id, null, s.Path);
        }

        /// <summary>Call 'fire' for 'owner' every 'every' seconds, starting now: 'shots' times (above 0), or until 'seconds'
        /// have passed. It stops early if the owner falls.</summary>
        public void StartEmitter(Unit owner, ActionDefinition def, float every, int shots, float seconds, System.Action<BattleSimulation, Unit, ActionDefinition> fire)
        {
            if (owner == null || fire == null) return;
            float now = sim.Now;
            emitters.Add(new Emitter
            {
                Owner = owner, Definition = def, Every = shots > 0 && every <= 0f ? 0f : Mathf.Max(TickLength, every), NextAt = now,   // a burst: all of them at once (Vipers)
                Left = shots > 0 ? shots : -1, EndsAt = shots > 0 ? float.MaxValue : now + seconds, Fire = fire,
            });
        }

        /// <summary>Every projectile and shell in flight falls apart where it is, and nothing fires any more.</summary>
        internal void Clear()
        {
            emitters.Clear();
            for (int i = projectiles.Count - 1; i >= 0; i--) End(i, null);
            foreach (var s in shells) { s.Path.EndsAt = sim.Now; sim.Emit(EventType.ProjectileEnded, s.Owner.Id, null, s.Path); }
            shells.Clear();
        }

        /// <summary>
        /// A projectile for show: it flies along 'arc' and gets to its end when the arc's time is up, touching nothing (an
        /// execution's: whoever fires it lands the blow). Drawn like any other.
        /// </summary>
        internal void Show(Unit owner, ActionDefinition def, LeapArc arc, string targetId)
        {
            float now = sim.Now;
            var path = new ProjectilePath
            {
                Id = ++projectileCounter, OwnerId = owner.Id, ActionId = def.Id, TargetId = targetId, HitId = targetId, Radius = def.ProjectileRadius, Lifetime = arc.Seconds,
                MaxSpeed = Vector3.Distance(arc.From, arc.To) / Mathf.Max(TickLength, arc.Seconds), Homing = def.ProjectileHoming, EndsAt = now + arc.Seconds,
            };
            const int points = 12;
            for (int i = 0; i <= points; i++) { path.Times.Add(now + arc.Seconds * i / points); path.Points.Add(arc.At((float)i / points)); }
            sim.Emit(EventType.ProjectileLaunched, owner.Id, targetId, path);
        }

        /// <summary>Is 'owner' still firing from an emitter of 'def' (a Carapace stream, a volley not yet all out)?</summary>
        public bool IsEmitting(Unit owner, ActionDefinition def)
        {
            foreach (var e in emitters) if (e.Owner == owner && (def == null || e.Definition == def)) return true;
            return false;
        }

        /// <summary>Every tick, after everyone has moved: emitters fire, then what flies meets the bodies where they are now.</summary>
        internal void Tick()
        {
            TickEmitters();
            TickProjectiles();
            TickShells();
        }

        private void TickShells()
        {
            float now = sim.Now;
            for (int i = shells.Count - 1; i >= 0; i--)
            {
                var s = shells[i];
                float t = Mathf.Clamp01((now - s.Born) / s.Seconds);
                if (t >= 1f - 1e-4f)
                {
                    shells.RemoveAt(i);
                    s.Path.Times.Add(now); s.Path.Points.Add(s.To);
                    s.Path.EndsAt = now;
                    sim.Emit(EventType.ProjectileEnded, s.Owner.Id, null, s.Path);
                    if (s.OnLand != null) s.OnLand(sim, s.To);
                    continue;
                }
                if (sim.IsStep(SampleTicks)) { s.Path.Times.Add(now); s.Path.Points.Add(s.At(t)); }
            }
        }

        private void TickEmitters()
        {
            for (int i = emitters.Count - 1; i >= 0; i--)
            {
                var e = emitters[i];
                if (!e.Owner.IsAlive) { emitters.RemoveAt(i); continue; }
                while (sim.Now + 1e-4f >= e.NextAt && sim.Now <= e.EndsAt + 1e-4f && e.Left != 0)
                {
                    e.Fire(sim, e.Owner, e.Definition);
                    e.NextAt += e.Every;
                    if (e.Left > 0) e.Left--;
                }
                if (e.Left == 0 || sim.Now > e.EndsAt + 1e-4f) emitters.RemoveAt(i);
            }
        }

        private void TickProjectiles()
        {
            float now = sim.Now;
            for (int i = projectiles.Count - 1; i >= 0; i--)
            {
                var p = projectiles[i];
                float age = now - p.Born;
                if (age >= p.Spec.Lifetime) { End(i, null); continue; }
                bool walled = !p.Spec.PassesThrough && p.Muzzle.HasValue && Stopped(sim, p.Muzzle.Value, p.Position);   // fired with a wall right in front
                p.Muzzle = null;
                if (walled) { End(i, null); continue; }
                Steer(p, age);
                p.Speed = Mathf.Min(Mathf.Max(p.Spec.MaxSpeed, p.Spec.Speed), p.Speed + p.Spec.Accel * TickLength);
                Vector3 from = p.Position, to = from + p.Direction * (p.Speed * TickLength);
                // Sweep the tick's travel in short steps so a fast one can't skip over a body.
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(from, to) / 0.25f));
                Unit hit = null;
                bool stopped = false;
                for (int s = 1; s <= steps && hit == null; s++)
                {
                    Vector3 q = Vector3.Lerp(from, to, s / (float)steps);
                    if (!p.Spec.PassesThrough && Stopped(sim, p.Position, q)) { stopped = true; break; }   // it ends short of the surface
                    p.Position = q;
                    hit = Touching(p, q);
                }
                if (hit != null)
                {
                    sim.StrikeNow(new AttackEffect
                    {
                        Source = p.Owner, TargetId = hit.Id, Definition = p.Definition, IgnoreRange = true, IgnoreCover = true, Tag = p.Tag,
                        Unerring = p.Spec.Unerring,
                    }, true);
                    End(i, hit.Id);
                    continue;
                }
                if (stopped) { End(i, null); continue; }
                if (!p.Spec.Unerring) RollDodgesAhead(p);
                if (sim.IsStep(SampleTicks)) { p.Path.Times.Add(now); p.Path.Points.Add(p.Position); }
            }
        }

        /// <summary>Whoever it will touch within DodgeLead, flying on as it is, rolls a dodge against it (once each).</summary>
        private void RollDodgesAhead(Projectile p)
        {
            float ahead = p.Speed * sim.Rules.DodgeLead;
            int steps = Mathf.Max(1, Mathf.CeilToInt(ahead / 0.25f));
            Vector3 last = p.Position;
            for (int s = 1; s <= steps; s++)
            {
                Vector3 q = p.Position + p.Direction * (ahead * s / steps);
                if (Stopped(sim, last, q)) return;
                last = q;
                var u = Touching(p, q);
                if (u == null || p.Dodged.Contains(u.Id)) continue;
                p.Dodged.Add(u.Id);
                sim.RollDodgeAgainst(p.Owner, u, p.Definition);
                return;   // it ends on the first body it touches
            }
        }

        /// <summary>Does a projectile flying from 'from' to 'to' run into a surface: the ground, raised terrain, a wall or cover?
        /// (Cover it starts inside of lets it out.) The view's predicted courses use it too.</summary>
        public static bool Stopped(BattleSimulation sim, Vector3 from, Vector3 to)
        {
            return IsInsideGround(sim.Terrain, to) || sim.CoverBlocks(from, to, true);
        }

        /// <summary>Is a point under the terrain there (the ground, a raised block's side): where a projectile ends. The view's
        /// predicted courses use it too.</summary>
        public static bool IsInsideGround(TerrainMap terrain, Vector3 q) { return terrain != null && q.y < terrain.HeightAt(TerrainMap.Level(q, q.y)) - 0.02f; }

        /// <summary>Turn toward what it homes on, by at most its turn rate this tick (plain spherical interpolation).</summary>
        private void Steer(Projectile p, float age)
        {
            var spec = p.Spec;
            if (spec.Homing == ProjectileHoming.None || age < spec.HomingDelay) return;
            Unit target = spec.Homing == ProjectileHoming.Target ? sim.GetUnit(p.TargetId) : null;
            if (target == null || !target.IsAlive) target = spec.Homing == ProjectileHoming.ClosestEnemy || spec.OnlyTarget ? ClosestEnemyTo(p.Owner, p.Position) : null;
            if (spec.OnlyTarget && target != null) p.TargetId = target.Id;   // the one it may touch
            if (target == null) return;
            Vector3 want = target.Position + Vector3.up * (target.BodyHeight * 0.55f) - p.Position;
            float m = want.magnitude;
            if (m < 1e-4f) return;
            want /= m;
            p.Direction = ProjectilePath.Turn(p.Direction, want, (spec.TurnRate + spec.TurnGrowth * (age - spec.HomingDelay)) * Mathf.Deg2Rad * TickLength);
        }

        /// <summary>The enemy of 'owner' nearest to 'point' that a projectile can reach (targetable, in the world).</summary>
        public Unit ClosestEnemyTo(Unit owner, Vector3 point)
        {
            Unit best = null;
            float bestD = float.MaxValue;
            foreach (var u in sim.EnemiesOf(owner))
            {
                if (!Reachable(u)) continue;
                float d = (u.Position + Vector3.up * (u.BodyHeight * 0.5f) - point).sqrMagnitude;
                if (d < bestD) { bestD = d; best = u; }
            }
            return best;
        }

        private bool Reachable(Unit u) { return !sim.IsVoided(u) && !u.HasStatus(StatusIds.Melded); }

        /// <summary>The enemy whose body 'q' touches (a vertical capsule from its feet to its height), or null. Not through a wall.</summary>
        private Unit Touching(Projectile p, Vector3 q)
        {
            foreach (var u in sim.EnemiesOf(p.Owner))
            {
                if (!Reachable(u) || (p.Spec.OnlyTarget && u.Id != p.TargetId)) continue;
                float dx = q.x - u.Position.x, dz = q.z - u.Position.z;
                float feet = u.Position.y, top = u.Position.y + u.BodyHeight;
                float dy = q.y < feet ? feet - q.y : q.y > top ? q.y - top : 0f;
                float r = p.Spec.HitRadius + u.BodyRadius;
                if (dx * dx + dz * dz + dy * dy > r * r) continue;
                if (p.Spec.PassesThrough || !sim.CoverBlocks(q, new Vector3(u.Position.x, Mathf.Clamp(q.y, feet + 0.05f, top), u.Position.z), true)) return u;
            }
            return null;
        }

        private void End(int index, string hitId)
        {
            var p = projectiles[index];
            projectiles.RemoveAt(index);
            float now = sim.Now;
            p.Path.Times.Add(now); p.Path.Points.Add(p.Position);
            p.Path.EndsAt = now;
            p.Path.HitId = hitId;
            sim.Emit(EventType.ProjectileEnded, p.Owner.Id, hitId, p.Path);
        }
    }
}
