using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Etchings as assets (EtchingDefinition, one per file under Assets/Etchings). Saves the ones made in code
/// (ProgressionConfig.DefaultEtchings) as assets, and turns a Progression asset's old inline list
/// (ProgressionConfig.LegacyEtchings) into assets once, every value carried over, after which that list is empty.
/// </summary>
public static class EtchingAssets
{
    public const string Folder = "Assets/Etchings";

    /// <summary>The asset for 'etching' (by Id): the one already saved, else 'etching' itself saved as a new one.</summary>
    public static EtchingDefinition Persist(EtchingDefinition etching)
    {
        if (etching == null) return null;
        if (AssetDatabase.Contains(etching)) return etching;
        var existing = Find(etching.Id);
        if (existing != null) return existing;
        EnsureFolder();
        etching.name = FileNameFor(etching);
        AssetDatabase.CreateAsset(etching, AssetDatabase.GenerateUniqueAssetPath(Folder + "/" + etching.name + ".asset"));
        return etching;
    }

    /// <summary>The Etching asset with this Id, wherever it is in the project, or null.</summary>
    public static EtchingDefinition Find(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var guid in AssetDatabase.FindAssets("t:EtchingDefinition"))
        {
            var e = AssetDatabase.LoadAssetAtPath<EtchingDefinition>(AssetDatabase.GUIDToAssetPath(guid));
            if (e != null && e.Id == id) return e;
        }
        return null;
    }

    /// <summary>
    /// The config's old inline Etchings become assets (an asset with the same Id already there takes the inline values),
    /// in the same order, on the end of its Etchings list; the inline list is emptied. True if there was anything to move.
    /// </summary>
    public static bool MigrateLegacy(ProgressionConfig p)
    {
        if (p == null || p.LegacyEtchings == null || p.LegacyEtchings.Count == 0) return false;
        if (p.Etchings == null) p.Etchings = new List<EtchingDefinition>();
        foreach (var old in p.LegacyEtchings)
        {
            if (old == null) continue;
            var asset = Find(old.Id);
            bool created = asset == null;
            if (created) asset = EtchingDefinition.Make(null);
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(old), asset);
            if (created) asset = Persist(asset);
            else EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            if (!p.Etchings.Contains(asset)) p.Etchings.Add(asset);
        }
        Debug.Log("Etchings: moved " + p.LegacyEtchings.Count + " inline Etchings of " + p.name + " to assets under " + Folder + ".");
        p.LegacyEtchings.Clear();
        EditorUtility.SetDirty(p);
        AssetDatabase.SaveAssetIfDirty(p);
        return true;
    }

    /// <summary>After each script reload: any Progression asset still holding inline Etchings is migrated.</summary>
    [InitializeOnLoadMethod]
    private static void MigrateOnLoad()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            foreach (var guid in AssetDatabase.FindAssets("t:ProgressionConfig"))
                MigrateLegacy(AssetDatabase.LoadAssetAtPath<ProgressionConfig>(AssetDatabase.GUIDToAssetPath(guid)));
        };
    }

    /// <summary>A file name from its Name ("The Mind's Reach Grows" -> TheMindsReachGrows), else its Id.</summary>
    private static string FileNameFor(EtchingDefinition e)
    {
        var sb = new StringBuilder();
        bool up = true;
        foreach (char c in string.IsNullOrEmpty(e.Name) ? e.Id : e.Name)
        {
            if (char.IsLetterOrDigit(c)) { sb.Append(up ? char.ToUpperInvariant(c) : c); up = false; }
            else if (c != '\'') up = true;
        }
        return sb.Length > 0 ? sb.ToString() : "Etching";
    }

    private static void EnsureFolder()
    {
        if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", "Etchings");
    }
}
