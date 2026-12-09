using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Darkens the battle itself, all but one unit: a black sheet drawn in the scene after everything in it, and the unit
    /// drawn again over that (its materials swapped for copies in a later render queue, still hidden by what stands in front
    /// of it). It is part of the scene, so the interface, drawn over the camera's picture, stays as bright as ever.
    /// </summary>
    public class SceneDim
    {
        // After every transparent effect, and before UnitHighlighter's shells (Overlay).
        private const int SheetQueue = 3900, OpaqueQueue = 3910, TransparentQueue = 3920;
        /// <summary>Between the sheet and the spared unit: what is drawn here sees the scenery's depth, not the unit's own.</summary>
        public const int SilhouetteQueue = 3905;

        private class Lit { public Renderer Renderer; public Material[] Original, Copies; }

        private readonly List<Lit> lit = new List<Lit>();
        private GameObject sheet;
        private Material material;
        private Mesh mesh;

        /// <summary>Leave this unit bright (null: none) from now on.</summary>
        public void Spare(UnitView view)
        {
            foreach (var l in lit)
            {
                // Only if it still wears the copies: something else may have dressed it meanwhile (the tactical view).
                if (l.Renderer != null && System.Array.IndexOf(l.Copies, l.Renderer.sharedMaterial) >= 0) l.Renderer.sharedMaterials = l.Original;
                foreach (var m in l.Copies) if (m != null) Object.Destroy(m);
            }
            lit.Clear();
            if (view == null) return;
            foreach (var r in view.GetComponentsInChildren<Renderer>())
            {
                if (r.name == "HighlightShell") continue;   // UnitHighlighter's: already over everything
                var l = new Lit { Renderer = r, Original = r.sharedMaterials };
                l.Copies = new Material[l.Original.Length];
                for (int i = 0; i < l.Copies.Length; i++)
                {
                    if (l.Original[i] == null) continue;
                    l.Copies[i] = new Material(l.Original[i]) { hideFlags = HideFlags.HideAndDontSave };
                    l.Copies[i].renderQueue = l.Original[i].renderQueue <= (int)RenderQueue.GeometryLast ? OpaqueQueue : TransparentQueue;
                }
                r.sharedMaterials = l.Copies;
                lit.Add(l);
            }
        }

        /// <summary>How dark the scene is (0: as it was, 1: black), seen through 'cam'.</summary>
        public void Set(Camera cam, float dark)
        {
            if (cam == null || dark <= 0.001f) { if (sheet != null) sheet.SetActive(false); return; }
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
            material.color = new Color(0f, 0f, 0.015f, dark);
        }

        /// <summary>Put everything back and let go of what it made.</summary>
        public void Clear()
        {
            Spare(null);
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
