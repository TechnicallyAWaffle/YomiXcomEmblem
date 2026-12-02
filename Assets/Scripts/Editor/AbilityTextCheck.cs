using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Ability descriptions are words: what an ability does. Its numbers belong in its popup's stat cells (AbilityTip.Stat,
/// StatKinds), which read them off the ability and keep up with tuning. This lists every ability asset whose Description
/// has a digit in it, so one can be reworded.
/// </summary>
public static class AbilityTextCheck
{
    [MenuItem("Tools/Combat Test/Check Ability Descriptions")]
    public static void Check()
    {
        var found = AssetDatabase.FindAssets("t:ActionDefinition")
            .Select(g => AssetDatabase.LoadAssetAtPath<ActionDefinition>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(a => a != null && !string.IsNullOrEmpty(a.Description) && a.Description.Any(char.IsDigit))
            .ToList();
        foreach (var a in found) Debug.LogWarning("Ability description with a number in it: " + a.DisplayName + " (" + AssetDatabase.GetAssetPath(a) + "): " + a.Description, a);
        Debug.Log(found.Count == 0 ? "Ability descriptions: none has a number in it." : found.Count + " ability description(s) have numbers in them: see the warnings above (click one to select the asset).");
    }
}
