using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The Fractal's look (Fleuroe's Dynamis' Makina, definition asset "Fractal"): a Sierpinski tetrahedron floating over
    /// the ground, turning slowly, with a smaller glowing one inside turning the other way. Each is one mesh built once and
    /// shared (FractalDepth levels: 4^depth tetrahedra, 256 triangles at depth 3), so it costs a couple of draw calls and
    /// no per-frame work beyond the turning (MakinaSpin).
    /// </summary>
    public static partial class MakinaLooks
    {
        private const string FractalName = "Fractal";
        /// <summary>Levels of subdivision: 4^FractalDepth tetrahedra in its mesh.</summary>
        private const int FractalDepth = 3;
        private static readonly Color FractalBody = new Color(0.22f, 0.3f, 0.3f), FractalGlyph = new Color(0.65f, 1f, 0.85f);
        private static Mesh fractal;

        private static void BuildFractal(UnitView view, Transform root, int layer, System.Func<Color, bool, Material> material)
        {
            var outer = FractalPart("Fractal", root, new Vector3(0f, 0.3f, 0f), 1.9f, material(FractalBody, false), layer);
            var spin = outer.AddComponent<MakinaSpin>();
            spin.View = view; spin.RestSpeed = 18f;
            var inner = FractalPart("FractalCore", outer.transform, Vector3.zero, 0.45f, material(FractalGlyph, true), layer);
            inner.transform.localRotation = Quaternion.Euler(180f, 0f, 0f);   // upside down inside the outer one
            var counter = inner.AddComponent<MakinaSpin>();
            counter.View = view; counter.RestSpeed = -54f;
        }

        private static GameObject FractalPart(string name, Transform parent, Vector3 pos, float size, Material mat, int layer)
        {
            var go = new GameObject(name);
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = Vector3.one * size;
            go.AddComponent<MeshFilter>().sharedMesh = FractalMesh();
            go.AddComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        /// <summary>A Sierpinski tetrahedron of FractalDepth levels, about 1 across, centred on the origin. Flat-shaded.</summary>
        private static Mesh FractalMesh()
        {
            if (fractal != null) return fractal;
            float h = Mathf.Sqrt(2f / 3f);   // a regular tetrahedron with edge 1
            float r = 1f / Mathf.Sqrt(3f);
            var a = new Vector3(0f, h * 0.75f, 0f);
            var b = new Vector3(r, -h * 0.25f, 0f);
            var c = new Vector3(-r * 0.5f, -h * 0.25f, 0.5f);
            var d = new Vector3(-r * 0.5f, -h * 0.25f, -0.5f);
            var v = new List<Vector3>(); var t = new List<int>();
            Subdivide(a, b, c, d, FractalDepth, v, t);
            fractal = new Mesh { name = "SierpinskiTetrahedron" };
            fractal.SetVertices(v); fractal.SetTriangles(t, 0);
            fractal.RecalculateNormals(); fractal.RecalculateBounds();
            return fractal;
        }

        private static void Subdivide(Vector3 a, Vector3 b, Vector3 c, Vector3 d, int depth, List<Vector3> v, List<int> t)
        {
            if (depth <= 0) { Tetrahedron(a, b, c, d, v, t); return; }
            Vector3 ab = (a + b) * 0.5f, ac = (a + c) * 0.5f, ad = (a + d) * 0.5f, bc = (b + c) * 0.5f, bd = (b + d) * 0.5f, cd = (c + d) * 0.5f;
            Subdivide(a, ab, ac, ad, depth - 1, v, t);
            Subdivide(ab, b, bc, bd, depth - 1, v, t);
            Subdivide(ac, bc, c, cd, depth - 1, v, t);
            Subdivide(ad, bd, cd, d, depth - 1, v, t);
        }

        /// <summary>Four faces, each wound to face away from the tetrahedron's centre.</summary>
        private static void Tetrahedron(Vector3 a, Vector3 b, Vector3 c, Vector3 d, List<Vector3> v, List<int> t)
        {
            Vector3 centre = (a + b + c + d) * 0.25f;
            Face(a, b, c, centre, v, t); Face(a, c, d, centre, v, t); Face(a, d, b, centre, v, t); Face(b, d, c, centre, v, t);
        }

        private static void Face(Vector3 p, Vector3 q, Vector3 s, Vector3 centre, List<Vector3> v, List<int> t)
        {
            // Unity's face normal is Cross(q - p, s - p) (front faces wind clockwise as seen): flip when it points inward.
            if (Vector3.Dot(Vector3.Cross(q - p, s - p), (p + q + s) / 3f - centre) < 0f) { var tmp = q; q = s; s = tmp; }
            int i = v.Count;
            v.Add(p); v.Add(q); v.Add(s);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
        }
    }
}
