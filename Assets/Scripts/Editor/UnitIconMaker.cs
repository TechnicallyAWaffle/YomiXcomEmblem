using System.Collections.Generic;
using System.IO;
using System.Linq;
using TacticsGame.Core;
using TacticsGame.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Tools > Combat Test > Make Unit Icons: every unit's icon (UnitDefinition.Icon, for the battle's timeline and unit list) as
/// a flat silhouette of what it looks like in battle (UnitLooks: its model, or its built look), standing as its Idle clip
/// does: its head and shoulders, or all of it if it has none to speak of (a beast, a block, a capsule). They go in Assets/UI/UnitIcons, named after the
/// unit's asset. A unit given another picture by hand keeps it; run it again after changing a model.
/// </summary>
public static class UnitIconMaker
{
    public const string Folder = "Assets/UI/UnitIcons";
    private const string UnitPrefab = "Assets/Prefabs/UnitPrefab.prefab";
    private const int Size = 128, Render = 1024;
    private const float Yaw = 25f;            // turned a little from the front: a silhouette reads better
    private const float HeadShare = 0.42f;    // how much of a tall unit's height its icon shows
    private const float FullestCut = 0.73f;   // a cut more filled than this has no head to tell it by: the whole unit is shown
    private const float Margin = 0.06f;       // clear around it, of the icon's size
    private static readonly Color32 Tone = new Color32(236, 240, 248, 255);

    [MenuItem("Tools/Combat Test/Make Unit Icons")]
    public static void MakeAll()
    {
        Directory.CreateDirectory(Folder);
        int made = 0, kept = 0;
        foreach (var def in AssetDatabase.FindAssets("t:UnitDefinition").Select(g => AssetDatabase.LoadAssetAtPath<UnitDefinition>(AssetDatabase.GUIDToAssetPath(g))).Where(d => d != null))
        {
            string path = Folder + "/" + def.name + ".png";
            if (def.Icon != null && AssetDatabase.GetAssetPath(def.Icon) != path) { kept++; continue; }
            var png = Draw(def);
            if (png == null) { Debug.LogWarning("Make Unit Icons: nothing to draw for " + def.name, def); continue; }
            File.WriteAllBytes(path, png);
            Import(path);
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (def.Icon != icon)
            {
                def.Icon = icon;
                EditorUtility.SetDirty(def);
                AssetDatabase.SaveAssetIfDirty(def);
            }
            made++;
        }
        Debug.Log("Make Unit Icons: " + made + " made, " + kept + " with their own picture left alone.");
    }

    private static void Import(string path)
    {
        AssetDatabase.ImportAsset(path);
        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;   // shown much smaller than it is made
        importer.wrapMode = TextureWrapMode.Clamp;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();
    }

    /// <summary>The unit's icon as a PNG, or null if it has nothing to see.</summary>
    private static byte[] Draw(UnitDefinition def)
    {
        var scene = EditorSceneManager.NewPreviewScene();
        var white = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { hideFlags = HideFlags.HideAndDontSave };
        var target = new RenderTexture(Render, Render, 24, RenderTextureFormat.ARGB32);
        var shot = new Texture2D(Render, Render, TextureFormat.RGBA32, false);
        try
        {
            var unit = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(UnitPrefab), scene);
            unit.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 180f - Yaw, 0f));
            var view = unit.GetComponent<UnitView>();
            if (view.Model == null) view.Model = unit.transform.Find("Model");
            UnitLooks.Apply(view, def);
            Stand(unit, def);

            var shapes = unit.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !r.forceRenderingOff && (r is MeshRenderer || r is SkinnedMeshRenderer)).ToList();
            foreach (var r in unit.GetComponentsInChildren<Renderer>()) r.enabled = shapes.Contains(r);
            if (shapes.Count == 0) return null;
            var bounds = shapes[0].bounds;
            foreach (var r in shapes)
            {
                bounds.Encapsulate(r.bounds);
                r.sharedMaterials = Enumerable.Repeat(white, r.sharedMaterials.Length).ToArray();
            }

            var camera = new GameObject("Icon Camera").AddComponent<Camera>();
            EditorSceneManager.MoveGameObjectToScene(camera.gameObject, scene);
            camera.scene = scene;
            camera.cameraType = CameraType.Preview;
            camera.orthographic = true;
            camera.orthographicSize = Mathf.Max(bounds.extents.y, bounds.extents.x, bounds.extents.z) * 1.05f;
            camera.transform.position = bounds.center - Vector3.forward * (bounds.extents.magnitude + 5f);
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = bounds.extents.magnitude * 2f + 10f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.targetTexture = target;
            camera.Render();
            RenderTexture.active = target;
            shot.ReadPixels(new Rect(0, 0, Render, Render), 0, 0);
            return Icon(shot.GetPixels32());
        }
        finally
        {
            RenderTexture.active = null;
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(target);
            Object.DestroyImmediate(shot);
            Object.DestroyImmediate(white);
        }
    }

    /// <summary>Pose its model as its Idle clip starts.</summary>
    private static void Stand(GameObject unit, UnitDefinition def)
    {
        if (def.ModelAnimations == null) return;
        var idle = def.ModelAnimations.animationClips.FirstOrDefault(c => c != null && c.name.EndsWith("Idle"));
        var animator = unit.GetComponentInChildren<Animator>();
        if (idle != null && animator != null) idle.SampleAnimation(animator.gameObject, 0f);
    }

    private static bool Lit(Color32[] shot, int x, int y) { return x >= 0 && y >= 0 && x < Render && y < Render && shot[y * Render + x].r > 127; }

    /// <summary>The middle of what is between the heights 'from' and 'to'.</summary>
    private static float CenterX(Color32[] shot, int left, int right, float from, float to)
    {
        double sum = 0, count = 0;
        for (int y = (int)from; y <= to; y++)
            for (int x = left; x <= right; x++)
                if (Lit(shot, x, y)) { sum += x; count++; }
        return count > 0 ? (float)(sum / count) : (left + right) / 2f;
    }

    /// <summary>The share of a square of the picture that is filled.</summary>
    private static float Filled(Color32[] shot, float x0, float y0, float side)
    {
        int lit = 0, all = 0;
        for (int y = (int)y0; y < y0 + side; y++)
            for (int x = (int)x0; x < x0 + side; x++) { all++; if (Lit(shot, x, y)) lit++; }
        return all > 0 ? lit / (float)all : 0f;
    }

    /// <summary>The part of the white-on-black picture that makes the icon, scaled to its size, in its tone on clear.</summary>
    private static byte[] Icon(Color32[] shot)
    {
        int left = Render, right = -1, bottom = Render, top = -1;
        for (int y = 0; y < Render; y++)
            for (int x = 0; x < Render; x++)
                if (Lit(shot, x, y)) { left = Mathf.Min(left, x); right = Mathf.Max(right, x); bottom = Mathf.Min(bottom, y); top = Mathf.Max(top, y); }
        if (right < 0) return null;
        float width = right - left + 1, height = top - bottom + 1;
        float side = Mathf.Max(width, height), midX = (left + right) / 2f, midY = (bottom + top) / 2f;
        if (height > width * 1.15f)
        {
            // Head and shoulders: the top of it, centred on what is up there.
            float headSide = height * HeadShare, headX = CenterX(shot, left, right, top - headSide * 0.55f, top);
            if (Filled(shot, headX - headSide / 2f, top - headSide, headSide) <= FullestCut) { side = headSide; midX = headX; }
        }
        bool cut = side < height;   // the cut runs off the icon's foot: no margin under it
        float span = side * (1f + Margin * 2f), x0 = midX - span / 2f, y0 = cut ? top + side * Margin - span : midY - span / 2f;

        var icon = new Color32[Size * Size];
        const int samples = 4;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                int hit = 0;
                for (int sy = 0; sy < samples; sy++)
                    for (int sx = 0; sx < samples; sx++)
                    {
                        int px = Mathf.FloorToInt(x0 + (x + (sx + 0.5f) / samples) / Size * span), py = Mathf.FloorToInt(y0 + (y + (sy + 0.5f) / samples) / Size * span);
                        if (Lit(shot, px, py)) hit++;
                    }
                icon[y * Size + x] = new Color32(Tone.r, Tone.g, Tone.b, (byte)(255 * hit / (samples * samples)));
            }
        var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, false);
        tex.SetPixels32(icon);
        var png = tex.EncodeToPNG();
        Object.DestroyImmediate(tex);
        return png;
    }
}
