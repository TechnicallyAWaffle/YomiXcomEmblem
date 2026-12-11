using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Walls raised on the field for a while (Obstruction), owned by the battle (BattleSimulation.Walls): a row of
    /// sight-blocking occluders, and a strip that puts the raising ability's TargetStatusesOnHit on enemies passing through.
    /// </summary>
    public sealed class WallSystem
    {
        private class Wall
        {
            public string Id; public Unit Source; public ActionDefinition Definition;
            public Vector3 A, B; public float Thickness, EndsAt;
            public readonly HashSet<string> Inside = new HashSet<string>();
        }

        private readonly BattleSimulation sim;
        private readonly List<Wall> walls = new List<Wall>();
        private int counter;

        internal WallSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>
        /// Raise a wall centred on 'center', running along 'dir', for 'seconds': a row of sight-blocking occluders 'height' tall,
        /// and a strip 'thickness' wide that puts 'def's TargetStatusesOnHit on the owner's enemies passing through it.
        /// </summary>
        public void Raise(Unit source, ActionDefinition def, Vector3 center, Vector3 dir, float length, float height, float thickness, float seconds)
        {
            var terrain = sim.Terrain;
            center = terrain.OnGround(center);
            dir.y = 0f; dir = dir.sqrMagnitude > 1e-6f ? dir.normalized : Vector3.forward;
            var w = new Wall { Id = "wall_" + (++counter), Source = source, Definition = def, A = center - dir * (length / 2f), B = center + dir * (length / 2f), Thickness = thickness, EndsAt = sim.Now + seconds };
            walls.Add(w);
            float radius = Mathf.Max(0.2f, thickness / 2f);
            int posts = Mathf.Max(2, Mathf.CeilToInt(length / (radius * 1.5f)) + 1);
            for (int i = 0; i < posts; i++)
            {
                Vector3 p = Vector3.Lerp(w.A, w.B, i / (float)(posts - 1));
                sim.State.Occluders.Add(new Occluder { Id = w.Id + "_" + i, OwnerId = source != null ? source.Id : null, Position = terrain.OnGround(p), Radius = radius, Height = height, ExpiresAt = w.EndsAt });
            }
            sim.Emit(EventType.WallRaised, source != null ? source.Id : null, null, new WallInfo { Id = w.Id, ActionId = def != null ? def.Id : null, From = w.A, To = w.B, Height = height, Thickness = thickness, EndsAt = w.EndsAt });
        }

        /// <summary>
        /// Put a piece of cover on the field from outside the battle (a scripted battle's: the tutorial), for the rest of it:
        /// a wall of nobody's, 'length' long along 'dir', 'height' tall, that blocks sight and shots like any other (it is
        /// partial cover when lower than a unit). Its WallRaised has no ability (WallInfo.ActionId null): views draw it solid.
        /// </summary>
        public void PlaceCover(Vector3 center, Vector3 dir, float length, float height, float thickness)
        {
            sim.Recording(BattleCall.Cover(center, dir, length, height, thickness));
            try
            {
                if (sim.Outcome != BattleOutcome.InProgress || length <= 0f || height <= 0f) return;
                Raise(null, null, center, dir, length, height, Mathf.Max(0.1f, thickness), float.MaxValue);
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>Every tick, after movement: walls running out, and enemies inside them (Obstruction's CRIPPLE as they enter, kept up while they stay).</summary>
        internal void Tick()
        {
            float now = sim.Now;
            for (int i = walls.Count - 1; i >= 0; i--)
            {
                var w = walls[i];
                if (now + 1e-4f >= w.EndsAt)
                {
                    walls.RemoveAt(i);
                    sim.Emit(EventType.WallEnded, w.Source != null ? w.Source.Id : null, null, new WallInfo { Id = w.Id, From = w.A, To = w.B, EndsAt = w.EndsAt });
                    continue;
                }
                if (w.Definition == null || w.Definition.TargetStatusesOnHit == null || w.Source == null) continue;
                foreach (var u in sim.State.Units)
                {
                    if (!u.IsAlive || u.Team == w.Source.Team) continue;
                    bool inside = DistanceToSegmentFlat(u.Position, w.A, w.B) <= u.BodyRadius + w.Thickness / 2f;
                    if (!inside) { w.Inside.Remove(u.Id); continue; }
                    bool entering = w.Inside.Add(u.Id);
                    foreach (var spec in w.Definition.TargetStatusesOnHit)
                    {
                        if (spec == null || !spec.AppliesToUnit(w.Source, u)) continue;
                        if (!entering && u.HasStatus(spec.Id)) continue;   // inside still: only kept up, not re-announced every tick
                        sim.ApplyStatus(u, spec.Create(now, w.Source.Id, null, w.Source.DurationScale(w.Definition)), w.Source);
                    }
                }
            }
        }

        private static float DistanceToSegmentFlat(Vector3 p, Vector3 a, Vector3 b)
        {
            float abx = b.x - a.x, abz = b.z - a.z, apx = p.x - a.x, apz = p.z - a.z;
            float len = abx * abx + abz * abz;
            float t = len > 1e-6f ? Mathf.Clamp01((apx * abx + apz * abz) / len) : 0f;
            float dx = apx - abx * t, dz = apz - abz * t;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }
    }
}
