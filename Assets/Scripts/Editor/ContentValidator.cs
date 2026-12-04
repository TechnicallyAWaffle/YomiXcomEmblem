using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;

/// <summary>
/// Tools > Combat Test > Validate Content: loads every content asset and runs the content checks on them
/// (Core/ContentChecks.cs lists what they catch; the EditMode content tests run the same checks). Read-only: it changes
/// no asset. Each message is clickable in the Console (it selects the asset).
/// </summary>
public static class ContentValidator
{
    [MenuItem("Tools/Combat Test/Validate Content")]
    public static void ValidateFromMenu()
    {
        var problems = Run();
        foreach (var p in problems)
        {
            if (p.IsError) Debug.LogError(p.Message, p.Asset);
            else Debug.LogWarning(p.Message, p.Asset);
        }
        int errors = problems.Count(p => p.IsError);
        Debug.Log(problems.Count == 0 ? "Validate Content: no problems found."
            : "Validate Content: " + errors + " error(s), " + (problems.Count - errors) + " warning(s): see above (click one to select its asset).");
    }

    /// <summary>Every problem found, errors first: the assets' ids, then each campaign's class lists.</summary>
    public static List<ContentChecks.Problem> Run()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<StatusCatalog>("Assets/Resources/" + StatusCatalog.ResourceName + ".asset");
        var problems = ContentChecks.Run(Load<ActionDefinition>(), Load<UnitDefinition>(), Load<EtchingDefinition>(), catalog, Describe);
        var content = Resources.Load<ContentCatalog>(ContentCatalog.ResourceName);
        foreach (var c in Load<CampaignDefinition>())
            problems.AddRange(ContentChecks.Classes(c, c.Classes, c.Squad, content, c.Progression, Describe));
        return problems.OrderByDescending(p => p.IsError).ToList();
    }

    /// <summary>Every asset of type T in the project.</summary>
    public static List<T> Load<T>() where T : Object
    {
        return AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(x => x != null).Distinct().ToList();
    }

    public static string Describe(Object o) { return o == null ? "(none)" : o.name + " (" + AssetDatabase.GetAssetPath(o) + ")"; }
}
