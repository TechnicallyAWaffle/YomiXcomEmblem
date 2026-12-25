using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A unit on a Transcended Move (a walk or a flight whose MoveInfo.Ramp has a Boost): once it is wound up it leaves
    /// translucent silhouettes of itself as it goes, which fade quickly (a dash leaves the same), and the view around it bulges like through a fisheye
    /// lens (Resources/VFX/RealityLens), growing over the windup. Its way comes from the timeline's moves, so it stops with
    /// them: an arrival, a stun, a fall.
    /// </summary>
    public partial class CombatVfx
    {
        [Header("Transcended Move (CombatVfx.Transcend)")]
        [Tooltip("Metres between the silhouettes a rushing unit leaves, how long each lasts, and how solid it starts.")]
        public float SilhouetteSpacing = 0.9f;
        public float SilhouetteSeconds = 0.4f;
        [Range(0f, 1f)] public float SilhouetteAlpha = 0.4f;
        [Tooltip("The fisheye around it: its radius in metres, and how far its middle bulges.")]
        public float LensRadius = 2f;
        [Range(0f, 1f)] public float LensStrength = 0.4f;

        // A dash under way: where it left its last silhouette, and until when it goes on.
        private class Echo { public Vector3 LeftAt; public float From, Until; public bool Leaving; }
        private readonly Dictionary<string, Echo> echoes = new Dictionary<string, Echo>();
        // Every walk or flight under way (the tactical view's footsteps: CombatVfx.Tactical).
        private readonly Dictionary<string, KeyValuePair<MoveInfo, float>> walks = new Dictionary<string, KeyValuePair<MoveInfo, float>>();

        /// <summary>'unitId' dashes: it leaves silhouettes of itself all the way.</summary>
        private void BeginEchoes(string unitId, DashInfo dash, float simTime)
        {
            echoes[unitId] = new Echo { LeftAt = dash.From, From = simTime, Until = simTime + dash.Duration };
        }

        private class Rush { public MoveInfo Move; public float At, Lens; public Vector3 LeftAt; public bool Leaving; }
        private readonly Dictionary<string, Rush> rushes = new Dictionary<string, Rush>();

        private class Silhouette
        {
            public readonly List<Mesh> Baked = new List<Mesh>();   // the posed meshes made for it (back to the pool when it is gone)
            public readonly List<KeyValuePair<Mesh, Matrix4x4>> Parts = new List<KeyValuePair<Mesh, Matrix4x4>>();
            public float Age;
        }
        private readonly List<Silhouette> silhouettes = new List<Silhouette>();
        private readonly Stack<Mesh> bakedPool = new Stack<Mesh>();
        private const int MaxSilhouettes = 40;
        private Material silhouetteMaterial, lensMaterial;
        private Mesh lensMesh;
        private MaterialPropertyBlock rushBlock;

        /// <summary>'unitId' set off, or its move was sent again (its speed changed). An ordinary walk ends the last rush.</summary>
        private void BeginRush(string unitId, MoveInfo move, float simTime)
        {
            if (unitId == null) return;
            if (move.Path != null && move.Path.Count > 1) walks[unitId] = new KeyValuePair<MoveInfo, float>(move, simTime);
            if (move.Ramp.Boost <= 1f || move.Path == null || move.Path.Count < 2) { rushes.Remove(unitId); return; }
            Rush rush;
            if (!rushes.TryGetValue(unitId, out rush))
            {
                rushes[unitId] = rush = new Rush();
                var view = Director.FindView(unitId);
                if (view != null)
                {
                    rings.Add(new RingFx { Center = view.transform.position, From = 1.8f, To = 0.3f, Width = 0.1f, Life = 0.35f, Color = TranscendColor, Segments = 8 });
                    Burst(sparks, Chest(view), 14, TranscendColor, 3f, 0.1f, 0.4f, Vector3.up);
                }
            }
            rush.Move = move; rush.At = simTime;
        }

        private void EndRush(string unitId) { if (unitId == null) return; rushes.Remove(unitId); walks.Remove(unitId); }

        private void ClearRushes()
        {
            rushes.Clear(); echoes.Clear(); walks.Clear();
            foreach (var s in silhouettes) Drop(s);
            silhouettes.Clear();
        }

        /// <summary>After the scene was rebuilt (a prediction ended), or while the tactical view hides them: the dashes that are over
        /// leave nothing any more, and one under way goes on from where its unit is.</summary>
        private void SettleEchoes()
        {
            foreach (var s in silhouettes) Drop(s);
            silhouettes.Clear();
            foreach (var id in echoes.Keys.ToArray())
            {
                var view = Director.FindView(id);
                if (view == null || Clock >= echoes[id].Until - 1e-4f) { echoes.Remove(id); continue; }
                echoes[id].LeftAt = view.transform.position;
                echoes[id].Leaving = true;
            }
        }

        private void Drop(Silhouette s) { foreach (var m in s.Baked) bakedPool.Push(m); }

        private void DrawRushes(float dt)
        {
            if (rushes.Count == 0 && silhouettes.Count == 0 && echoes.Count == 0) return;
            if (silhouetteMaterial == null && !MakeRushMaterials()) return;
            float now = Clock;
            foreach (var pair in rushes)
            {
                var rush = pair.Value;
                var view = Director.FindView(pair.Key);
                if (view == null || view.IsDead || now < rush.At) continue;
                float elapsed = now - rush.At + rush.Move.RampElapsed, windup = rush.Move.Ramp.Seconds;
                bool ready = elapsed >= windup;
                float build = windup > 0f ? Mathf.Clamp01(elapsed / windup) : 1f;
                rush.Lens = Mathf.MoveTowards(rush.Lens, ready ? 1f : 0.45f * build * build, dt * 6f);
                DrawLens(view, rush.Lens);
                Vector3 at = view.transform.position;
                if (!ready || (rush.Leaving && Vector3.Distance(at, rush.LeftAt) < SilhouetteSpacing)) continue;
                rush.Leaving = true; rush.LeftAt = at;
                Leave(view);
            }
            foreach (var id in echoes.Keys.ToArray())
            {
                var echo = echoes[id];
                var view = Director.FindView(id);
                if (view == null || view.IsDead) { echoes.Remove(id); continue; }
                if (now < echo.From) continue;
                // A dash covers several spacings a frame: one for each, along the way it came.
                Vector3 at = view.transform.position;
                if (!echo.Leaving) { echo.Leaving = true; Leave(view, echo.LeftAt - at); }
                for (float gone = Vector3.Distance(at, echo.LeftAt); gone >= SilhouetteSpacing; gone -= SilhouetteSpacing)
                {
                    echo.LeftAt = Vector3.MoveTowards(echo.LeftAt, at, SilhouetteSpacing);
                    Leave(view, echo.LeftAt - at);
                }
                if (now >= echo.Until) echoes.Remove(id);
            }
            for (int i = silhouettes.Count - 1; i >= 0; i--)
            {
                var s = silhouettes[i];
                s.Age += dt;
                float left = 1f - s.Age / Mathf.Max(0.01f, SilhouetteSeconds);
                if (left <= 0f) { Drop(s); silhouettes.RemoveAt(i); continue; }
                rushBlock.Clear();
                rushBlock.SetColor("_GhostColor", WithAlpha(TranscendColor, SilhouetteAlpha * left * left));
                var how = new RenderParams(silhouetteMaterial) { matProps = rushBlock, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                foreach (var part in s.Parts)
                    for (int sub = 0; sub < part.Key.subMeshCount; sub++) Graphics.RenderMesh(how, part.Key, sub, part.Value);
            }
        }

        /// <summary>A silhouette of 'view' as it is posed right now, 'offset' from where it is.</summary>
        private void Leave(UnitView view, Vector3 offset = default(Vector3))
        {
            var moved = Matrix4x4.Translate(offset);
            if (silhouettes.Count >= MaxSilhouettes) { Drop(silhouettes[0]); silhouettes.RemoveAt(0); }
            var s = new Silhouette();
            foreach (var r in Renderers(view))
            {
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy) continue;
                var skin = r as SkinnedMeshRenderer;
                if (skin != null)
                {
                    if (skin.sharedMesh == null) continue;
                    var mesh = bakedPool.Count > 0 ? bakedPool.Pop() : new Mesh { name = "Silhouette", hideFlags = HideFlags.HideAndDontSave };
                    skin.BakeMesh(mesh, true);
                    s.Baked.Add(mesh);
                    s.Parts.Add(new KeyValuePair<Mesh, Matrix4x4>(mesh, moved * skin.transform.localToWorldMatrix));
                    continue;
                }
                var filter = r is MeshRenderer ? r.GetComponent<MeshFilter>() : null;
                if (filter != null && filter.sharedMesh != null && r.gameObject.name != "TacticalEdges")
                    s.Parts.Add(new KeyValuePair<Mesh, Matrix4x4>(filter.sharedMesh, moved * r.transform.localToWorldMatrix));
            }
            silhouettes.Add(s);
        }

        private void DrawLens(UnitView view, float strength)
        {
            var cam = Cam;
            if (lensMaterial == null || cam == null || strength <= 0.01f) return;
            var pipeline = UniversalRenderPipeline.asset;
            if (pipeline == null || !pipeline.supportsCameraOpaqueTexture) return;   // no picture to bend (the Mobile settings)
            Vector3 chest = Chest(view), to = cam.transform.position - chest;
            float ahead = Mathf.Min(LensRadius * 0.5f, to.magnitude * 0.5f);   // in front of its body, behind whatever hides it
            rushBlock.Clear();
            rushBlock.SetFloat("_Strength", LensStrength * strength);
            rushBlock.SetColor("_Tint", WithAlpha(TranscendColor, 0.18f * strength));
            var how = new RenderParams(lensMaterial) { matProps = rushBlock, layer = gameObject.layer, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
            float size = LensRadius * 2f * Mathf.Lerp(0.7f, 1f, strength);
            Graphics.RenderMesh(how, lensMesh, 0, Matrix4x4.TRS(chest + to.normalized * ahead, cam.transform.rotation, Vector3.one * size));
        }

        private bool MakeRushMaterials()
        {
            var ghost = Resources.Load<Shader>("Tactical/TacticalGhost");
            if (ghost == null) return false;
            silhouetteMaterial = new Material(ghost) { name = "Transcended silhouette", hideFlags = HideFlags.HideAndDontSave };
            silhouetteMaterial.SetFloat("_Rim", 0.35f);
            var lens = Resources.Load<Shader>("VFX/RealityLens");
            if (lens != null) lensMaterial = new Material(lens) { name = "Reality lens", hideFlags = HideFlags.HideAndDontSave };
            lensMesh = new Mesh { name = "Lens", hideFlags = HideFlags.HideAndDontSave };
            lensMesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f) };
            lensMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            lensMesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            rushBlock = new MaterialPropertyBlock();
            return true;
        }

        private void DestroyRushes()
        {
            ClearRushes();
            while (bakedPool.Count > 0) Destroy(bakedPool.Pop());
            foreach (var o in new Object[] { silhouetteMaterial, lensMaterial, lensMesh }) if (o != null) Destroy(o);
        }
    }
}
