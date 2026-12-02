using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Etchings as assets (EtchingDefinition, one per file under Assets/Etchings). Saves the ones made in code
/// (ProgressionConfig.DefaultEtchings) as assets.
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
