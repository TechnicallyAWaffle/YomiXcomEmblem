using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Guards, as barriers of see-through facets (Resources/VFX/Barrier). A shield held toward one side (GuardRaised: Block,
    /// Savior's): a small faceted panel hovering in front of the unit on that side, going with the unit but not turning
    /// with it; raised again it swings over, and a Heavy impact shatters it. A Transcended Block: an irregular, jagged prism
    /// closed around the unit. Both are up as long as their status.
    /// </summary>
    public partial class CombatVfx
    {
        [Header("Guards (CombatVfx.Guard)")]
        public Color ShieldColor = new Color(0.15f, 0.5f, 1f, 0.5f);
        public Color PrismColor = new Color(0.62f, 0.4f, 1f, 0.22f);
        [Tooltip("How far in front of the unit's middle a shield hovers (metres).")]
        public float ShieldDistance = 0.95f;
        [Tooltip("How solid the shield shown while Block is aimed is, against a raised one.")]
        [Range(0f, 1f)] public float ShieldPreview = 0.75f;

        private const float BarrierRise = 0.1f, BarrierShatter = 0.35f;

        private class ShieldFx { public GuardInfo Info; public float Since, At, BrokenAt = -1f, StruckAt = -1f; }
        private readonly Dictionary<string, ShieldFx> shields = new Dictionary<string, ShieldFx>();
        private class PrismFx { public Mesh Mesh; public float At, StruckAt = -1f, EndedAt = -1f; }
        private readonly Dictionary<string, PrismFx> prisms = new Dictionary<string, PrismFx>();
        private readonly List<string> goneGuards = new List<string>();

        private Material barrierMaterial;
        private Mesh shieldMesh;
        private MaterialPropertyBlock barrierBlock;

        // ------------------------------------------------------------------ from the timeline

        private void RaiseShield(string unitId, GuardInfo info, float simTime)
        {
            ShieldFx s;
            if (!shields.TryGetValue(unitId, out s) || s.BrokenAt >= 0f) shields[unitId] = s = new ShieldFx { Since = simTime };
            s.Info = info; s.At = simTime;
        }

        private void BreakShield(string unitId, float simTime)
        {
            ShieldFx s;
            var view = Director.FindView(unitId);
            if (!shields.TryGetValue(unitId, out s) || view == null) return;
            s.BrokenAt = simTime;
            Vector3 at = ShieldAt(view, YawAt(s, simTime));
            Color bright = WithAlpha(ShieldColor, 1f);
            Burst(sparks, at, 20, bright, 5f, 0.12f, 0.4f);
            if (Inked) VfxKit.Burst(shards, at, 14, bright, 7f, 0.2f, 0.45f);
        }

        /// <summary>A Transcended Block went up around it: a prism of its own.</summary>
        private void RaisePrism(string unitId, float simTime)
        {
            var view = Director.FindView(unitId);
            if (view == null) return;
            PrismFx old;
            if (prisms.TryGetValue(unitId, out old)) Destroy(old.Mesh);
            ShieldFx held;
            if (shields.TryGetValue(unitId, out held) && held.Info.StatusId == StatusIds.Blocking) shields.Remove(unitId);   // in place of the Block it held
            prisms[unitId] = new PrismFx { Mesh = PrismMesh(HeightOf(view), Mathf.RoundToInt(simTime * 1000f) + unitId.Length * 7919), At = simTime };
        }

        /// <summary>A hit was met by the guard 'unitId' has up: it lights up.</summary>
        private void StrikeGuard(string unitId, float simTime)
        {
            ShieldFx s; PrismFx p;
            if (shields.TryGetValue(unitId, out s)) s.StruckAt = simTime;
            if (prisms.TryGetValue(unitId, out p)) p.StruckAt = simTime;
        }

        // ------------------------------------------------------------------ each frame

        /// <summary>For this frame: the shield 'view' would hold standing at 'feet', toward 'toward' (while Block is aimed).</summary>
        public void ShowShield(UnitView view, Vector3 feet, Vector3 toward)
        {
            if (view == null || (barrierMaterial == null && !MakeBarriers())) return;
            float yaw = Quaternion.LookRotation(toward).eulerAngles.y;
            DrawBarrier(shieldMesh, ShieldPose(view, feet, yaw, 1f), ShieldColor, ShieldPreview, 0f, 0f);
        }

        private static float YawAt(ShieldFx s, float now)
        {
            return Mathf.LerpAngle(s.Info.FromYaw, s.Info.Yaw, s.Info.TurnSeconds > 0f ? (now - s.At) / s.Info.TurnSeconds : 1f);
        }

        private Vector3 ShieldAt(UnitView view, float yaw) { return ShieldAt(view, view.transform.position, yaw); }

        private Vector3 ShieldAt(UnitView view, Vector3 feet, float yaw)
        {
            return feet + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * ShieldDistance + Vector3.up * (HeightOf(view) * 0.65f);
        }

        /// <summary>Where a shield 'view' holds hovers, how it is turned and how large it is ('grown' 0..1).</summary>
        private Matrix4x4 ShieldPose(UnitView view, Vector3 feet, float yaw, float grown)
        {
            Vector3 at = ShieldAt(view, feet, yaw) + Vector3.up * (0.03f * Mathf.Sin(Clock * 4f));
            return Matrix4x4.TRS(at, Quaternion.Euler(0f, yaw, 0f), Vector3.one * (HeightOf(view) / 1.8f * Mathf.Lerp(0.5f, 1f, grown)));
        }

        /// <summary>Is a shield drawn in front of it now (Block's, or Savior's GUARDED)?</summary>
        private bool HoldsShield(string unitId)
        {
            ShieldFx s;
            return shields.TryGetValue(unitId, out s) && s.BrokenAt < 0f && Clock < s.Info.EndsAt;
        }

        private bool Holds(string unitId, string statusId)
        {
            HashSet<string> set;
            return unitId != null && statuses.TryGetValue(unitId, out set) && set.Contains(statusId);
        }

        private void DrawGuards()
        {
            if (shields.Count == 0 && prisms.Count == 0) return;
            if (barrierMaterial == null && !MakeBarriers()) return;
            float now = Clock;
            goneGuards.Clear();
            foreach (var pair in shields)
            {
                var s = pair.Value;
                var view = Director.FindView(pair.Key);
                bool broken = s.BrokenAt >= 0f;
                if (view == null || (broken ? now > s.BrokenAt + BarrierShatter : !Holds(pair.Key, s.Info.StatusId))) { goneGuards.Add(pair.Key); continue; }
                float yaw = YawAt(s, broken ? s.BrokenAt : now), rise = Mathf.Clamp01((now - s.Since) / BarrierRise);
                float left = broken ? 1f - (now - s.BrokenAt) / BarrierShatter : Mathf.Clamp01((s.Info.EndsAt - now) / 0.12f);
                DrawBarrier(shieldMesh, ShieldPose(view, view.transform.position, yaw, rise), ShieldColor, rise * left, broken ? (1f - left) * 1.2f : 0f, Lit(s.StruckAt, now));
            }
            foreach (var id in goneGuards) shields.Remove(id);
            goneGuards.Clear();
            foreach (var pair in prisms)
            {
                var p = pair.Value;
                var view = Director.FindView(pair.Key);
                if (p.EndedAt < 0f && !Holds(pair.Key, StatusIds.Blocking)) p.EndedAt = now;
                float rise = Mathf.Clamp01((now - p.At) / BarrierRise), left = p.EndedAt >= 0f ? 1f - (now - p.EndedAt) / BarrierShatter : 1f;
                if (view == null || left <= 0f) { goneGuards.Add(pair.Key); continue; }
                float wide = Mathf.Lerp(1.5f, 1f, rise);   // it closes in around the unit
                DrawBarrier(p.Mesh, Matrix4x4.TRS(view.transform.position, Quaternion.identity, new Vector3(wide, Mathf.Max(0.05f, rise), wide)),
                            PrismColor, rise * left, (1f - left) * 0.5f, Lit(p.StruckAt, now));
            }
            foreach (var id in goneGuards) { Destroy(prisms[id].Mesh); prisms.Remove(id); }
        }

        private static float Lit(float at, float now) { return at < 0f ? 0f : Mathf.Clamp01(1f - (now - at) / 0.2f); }

        private void DrawBarrier(Mesh mesh, Matrix4x4 where, Color color, float alpha, float shatter, float flash)
        {
            if (alpha <= 0f) return;
            barrierBlock.Clear();
            barrierBlock.SetColor("_Color", WithAlpha(color, color.a * alpha));
            barrierBlock.SetFloat("_Shatter", shatter);
            barrierBlock.SetFloat("_Flash", flash * alpha);
            var how = new RenderParams(barrierMaterial) { matProps = barrierBlock, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            Graphics.RenderMesh(how, mesh, 0, where);
        }

        private bool MakeBarriers()
        {
            var shader = Resources.Load<Shader>("VFX/Barrier");
            if (shader == null) return false;
            barrierMaterial = new Material(shader) { name = "Barrier", hideFlags = HideFlags.HideAndDontSave };
            barrierBlock = new MaterialPropertyBlock();
            shieldMesh = ShieldMesh();
            return true;
        }

        // ------------------------------------------------------------------ their meshes

        /// <summary>A small shield facing +z, bowed around the unit behind it: broad on top, narrowing to a point below.</summary>
        private static Mesh ShieldMesh()
        {
            float[] heights = { 0.62f, 0.4f, -0.1f, -0.7f }, widths = { 0.4f, 0.56f, 0.5f, 0.04f };
            const int cols = 4;
            System.Func<int, int, Vector3> at = (row, col) =>
            {
                float x = Mathf.Lerp(-1f, 1f, col / (float)cols) * widths[row];
                float peak = row == 0 ? 0.12f * (1f - Mathf.Abs(col / (cols * 0.5f) - 1f)) : 0f;
                return new Vector3(x, heights[row] + peak, -0.55f * x * x - (row == 1 ? 0f : 0.06f));
            };
            var corners = new List<Vector3>();
            for (int r = 0; r + 1 < heights.Length; r++)
                for (int c = 0; c < cols; c++) Quad(corners, at(r, c), at(r, c + 1), at(r + 1, c + 1), at(r + 1, c), (r + c) % 2 == 0);
            return Faceted(corners, 7, new Vector3(0f, 0f, -1f));
        }

        /// <summary>An irregular, jagged prism around a body 'height' tall: rings of corners pushed in and out at random, wider at
        /// its shoulders than at its feet and head, closing to a point over it.</summary>
        private static Mesh PrismMesh(float height, int seed)
        {
            var rng = new System.Random(seed);
            System.Func<float, float, float> roll = (a, b) => a + (b - a) * (float)rng.NextDouble();
            const int sides = 7;
            float[] heights = { 0f, 0.38f, 0.74f, 1.04f }, radii = { 0.58f, 0.66f, 0.74f, 0.4f };
            var ring = new Vector3[heights.Length, sides];
            float turn = roll(0f, 360f);
            for (int r = 0; r < heights.Length; r++)
                for (int i = 0; i < sides; i++)
                {
                    float angle = (turn + (i + roll(-0.33f, 0.33f)) * 360f / sides) * Mathf.Deg2Rad, reach = radii[r] * roll(0.78f, 1.5f);
                    float y = r == 0 ? 0.03f : height * (heights[r] + roll(-0.14f, 0.14f));
                    ring[r, i] = new Vector3(Mathf.Sin(angle) * reach, y, Mathf.Cos(angle) * reach);
                }
            var corners = new List<Vector3>();
            Vector3 top = new Vector3(roll(-0.15f, 0.15f), height * roll(1.22f, 1.36f), roll(-0.15f, 0.15f));
            for (int i = 0; i < sides; i++)
            {
                int j = (i + 1) % sides;
                for (int r = 0; r + 1 < heights.Length; r++) Quad(corners, ring[r + 1, i], ring[r + 1, j], ring[r, j], ring[r, i], rng.Next(2) == 0);
                corners.Add(top); corners.Add(ring[heights.Length - 1, j]); corners.Add(ring[heights.Length - 1, i]);
            }
            return Faceted(corners, seed, new Vector3(0f, height * 0.5f, 0f));
        }

        private static void Quad(List<Vector3> corners, Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool flip)
        {
            corners.AddRange(flip ? new[] { a, b, c, a, c, d } : new[] { a, b, d, b, c, d });
        }

        /// <summary>A mesh of separate flat triangles (three corners each), coloured for their edges and numbered (Barrier.shader),
        /// facing away from 'inside'.</summary>
        private static Mesh Faceted(List<Vector3> corners, int seed, Vector3 inside)
        {
            var rng = new System.Random(seed);
            var normals = new List<Vector3>(corners.Count);
            var colors = new List<Color>(corners.Count);
            var order = new int[corners.Count];
            for (int i = 0; i < corners.Count; i += 3)
            {
                Vector3 n = Vector3.Cross(corners[i + 1] - corners[i], corners[i + 2] - corners[i]).normalized;
                if (Vector3.Dot(n, (corners[i] + corners[i + 1] + corners[i + 2]) / 3f - inside) < 0f) n = -n;
                float own = (float)rng.NextDouble();
                for (int k = 0; k < 3; k++)
                {
                    normals.Add(n);
                    colors.Add(new Color(k == 0 ? 1f : 0f, k == 1 ? 1f : 0f, k == 2 ? 1f : 0f, own));
                    order[i + k] = i + k;
                }
            }
            var mesh = new Mesh { name = "Barrier", hideFlags = HideFlags.HideAndDontSave };
            mesh.SetVertices(corners);
            mesh.SetNormals(normals);
            mesh.SetColors(colors);
            mesh.triangles = order;
            mesh.RecalculateBounds();
            return mesh;
        }

        private void ClearGuards()
        {
            shields.Clear();
            foreach (var p in prisms.Values) Destroy(p.Mesh);
            prisms.Clear();
        }

        private void DestroyGuards()
        {
            ClearGuards();
            if (barrierMaterial != null) Destroy(barrierMaterial);
            if (shieldMesh != null) Destroy(shieldMesh);
        }
    }
}
