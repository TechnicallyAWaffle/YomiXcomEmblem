using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Darkens the battle itself, all but a few units: a black sheet drawn in the scene after everything in it, and those
    /// units drawn again over that (their materials swapped for copies in a later render queue, still hidden by what stands in
    /// front of them). It is part of the scene, so the interface, drawn over the camera's picture, stays as bright as ever.
    /// FocusedView darkens with it; Planning Mode fades the battle with a grey sheet (Set with a colour).
    /// </summary>
    public class SceneDim
    {
        // After every transparent effect, and before UnitHighlighter's shells (Overlay).
        private const int SheetQueue = 3900, OpaqueQueue = 3910, TransparentQueue = 3920;
        /// <summary>Between the sheet and the spared unit: what is drawn here sees the scenery's depth, not the unit's own.</summary>
        public const int SilhouetteQueue = 3905;
        /// <summary>After the spared units: what is drawn here stays clear of the sheet (Planning Mode's markers: WorldMarkers.Queue).</summary>
        public const int OverQueue = 3930;

        // Each material a spared unit wears has one copy in the later queue, made the first time it is needed and kept until
        // Clear: whatever still holds a copy (another look that saved the unit's materials meanwhile, a renderer two spared
        // units share) keeps a working material, never a destroyed one (Unity's pink error texture).
        private readonly Dictionary<Material, Material> copyOf = new Dictionary<Material, Material>();
        private readonly Dictionary<Material, Material> originalOf = new Dictionary<Material, Material>();
        private readonly HashSet<Renderer> lit = new HashSet<Renderer>();
        private GameObject sheet;
        private Material material;
        private Mesh mesh;

        /// <summary>Leave these units bright (null or empty: none) from now on.</summary>
        public void Spare(IEnumerable<UnitView> views)
        {
            // Back to the originals, slot by slot: only what is one of the copies (something else may have dressed it
            // meanwhile, the tactical view, and that is left as it is).
            foreach (var r in lit) if (r != null) Swap(r, originalOf);
            lit.Clear();
            if (views == null) return;
            foreach (var view in views)
            {
                if (view == null) continue;
                foreach (var r in view.GetComponentsInChildren<Renderer>())
                {
                    if (r.name == "HighlightShell" || !lit.Add(r)) continue;   // UnitHighlighter's: already over everything
                    var mats = r.sharedMaterials;
                    for (int i = 0; i < mats.Length; i++) if (mats[i] != null && !originalOf.ContainsKey(mats[i])) CopyOf(mats[i]);
                    Swap(r, copyOf);
                }
            }
        }

        private Material CopyOf(Material original)
        {
            Material copy;
            if (copyOf.TryGetValue(original, out copy) && copy != null) return copy;
            copy = new Material(original) { hideFlags = HideFlags.HideAndDontSave, name = original.name + " (spared)" };
            copy.renderQueue = original.renderQueue <= (int)RenderQueue.GeometryLast ? OpaqueQueue : TransparentQueue;
            copyOf[original] = copy;
            originalOf[copy] = original;
            return copy;
        }

        /// <summary>Each of 'r''s materials that 'map' has another for, swapped for it.</summary>
        private static void Swap(Renderer r, Dictionary<Material, Material> map)
        {
            var mats = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < mats.Length; i++)
            {
                Material other;
                if (mats[i] != null && map.TryGetValue(mats[i], out other) && other != null) { mats[i] = other; changed = true; }
            }
            if (changed) r.sharedMaterials = mats;
        }

        /// <summary>How dark the scene is (0: as it was, 1: black), seen through 'cam'.</summary>
        public void Set(Camera cam, float dark) { Set(cam, new Color(0f, 0f, 0.015f, dark)); }

        /// <summary>The sheet over the scene, seen through 'cam': 'sheet''s colour, as opaque as its alpha (0: none). A grey one
        /// fades the scene's colours toward it.</summary>
        public void Set(Camera cam, Color sheetColor)
        {
            if (cam == null || sheetColor.a <= 0.001f) { if (sheet != null) sheet.SetActive(false); return; }
            if (sheet == null && !Build()) return;
            sheet.SetActive(true);
            var t = sheet.transform;
            if (t.parent != cam.transform)
            {
                t.SetParent(cam.transform, false);
                // Just past the near plane, far wider than any view of it.
                float near = cam.nearClipPlane * 2f;
                t.localPosition = Vector3.forward * near;
                t.localRotation = Quaternion.identity;
                t.localScale = Vector3.one * near * 20f;
            }
            material.color = sheetColor;
        }

        /// <summary>Put everything back and let go of what it made.</summary>
        public void Clear()
        {
            Spare(null);
            foreach (var m in originalOf.Keys) if (m != null) Object.Destroy(m);
            copyOf.Clear();
            originalOf.Clear();
            if (sheet != null) Object.Destroy(sheet);
            if (material != null) Object.Destroy(material);
            if (mesh != null) Object.Destroy(mesh);
            sheet = null; material = null; mesh = null;
        }

        private bool Build()
        {
            var shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return false;
            material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave, renderQueue = SheetQueue };
            material.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            material.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetInt("_ZWrite", 0);
            material.SetInt("_ZTest", (int)CompareFunction.Always);
            mesh = new Mesh
            {
                hideFlags = HideFlags.HideAndDontSave,
                vertices = new[] { new Vector3(-0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f), new Vector3(0.5f, -0.5f) },
                colors = new[] { Color.white, Color.white, Color.white, Color.white },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateBounds();
            sheet = new GameObject("SceneDim");
            sheet.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = sheet.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return true;
        }
    }
}
