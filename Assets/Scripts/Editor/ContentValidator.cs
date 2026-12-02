using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Tools > Combat Test > Validate Content: checks every id the content assets name against what the code defines, so a
/// typo shows up here instead of as an ability that quietly plays as a basic attack. Read-only: it changes no asset.
///   Errors (the content can't work as written): unknown behavior ids, AI styles, passives, Etching traits; behaviors an
///   Etching removes; status ids (applied, required, or a unit's starting statuses) missing from the status catalog;
///   duplicate unit, Etching or catalog ids (saves name them by id).
///   Warnings (worth a look): forbidden ability ids no ability has; Etching ids a unit excludes that no Etching has;
///   statuses abilities apply that have no description and aren't hidden.
/// Each message is clickable in the Console (it selects the asset).
/// </summary>
public static class ContentValidator
{
    public struct Problem
    {
        public bool IsError;
        public string Message;
        public Object Asset;
    }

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

    /// <summary>Every problem found, errors first. Also callable from batch mode or tests.</summary>
    public static List<Problem> Run()
    {
        var problems = new List<Problem>();
        var actions = Load<ActionDefinition>();
        var units = Load<UnitDefinition>();
        var etchings = Load<EtchingDefinition>();

        var actionIds = new HashSet<string>(actions.Select(a => a.Id).Where(id => !string.IsNullOrEmpty(id)));
        var etchingIds = new HashSet<string>(etchings.Select(e => e.Id).Where(id => !string.IsNullOrEmpty(id)));
        var catalog = AssetDatabase.LoadAssetAtPath<StatusCatalog>("Assets/Resources/" + StatusCatalog.ResourceName + ".asset");
        if (catalog == null) problems.Add(new Problem { IsError = true, Message = "No status catalog at Assets/Resources/" + StatusCatalog.ResourceName + ".asset: every status looks plain and has no description." });
        System.Func<string, bool> inCatalog = id => string.IsNullOrEmpty(id) || id.EndsWith("_chain") || (catalog != null && catalog.Find(id) != null);

        System.Action<Object, string> error = (o, m) => problems.Add(new Problem { IsError = true, Message = Describe(o) + ": " + m, Asset = o });
        System.Action<Object, string> warn = (o, m) => problems.Add(new Problem { IsError = false, Message = Describe(o) + ": " + m, Asset = o });

        foreach (var a in actions)
        {
            if (!ActionBehaviors.Has(a.BehaviorId)) error(a, "BehaviorId '" + a.BehaviorId + "' is not a registered behavior (it would play as basic_attack).");
            if (!string.IsNullOrEmpty(a.SummonAIStyle) && !UnitAIs.Has(a.SummonAIStyle)) error(a, "SummonAIStyle '" + a.SummonAIStyle + "' is not an AI style.");
            foreach (var s in a.RequiredStatuses()) if (!inCatalog(s)) error(a, "RequiredStatus '" + s + "' is not in the status catalog.");
            foreach (var spec in Specs(a))
            {
                if (!inCatalog(spec.Id)) error(a, "it applies status '" + spec.Id + "', which is not in the status catalog (add it in Tuning & Text > Statuses).");
                else if (catalog != null && !string.IsNullOrEmpty(spec.Id) && !spec.Id.EndsWith("_chain"))
                {
                    var entry = catalog.Find(spec.Id);
                    if (!entry.Hidden && string.IsNullOrEmpty(entry.Description)) warn(a, "it applies status '" + spec.Id + "', which has no description in the status catalog.");
                }
                if (spec.ForbidsActions != null)
                    foreach (var f in spec.ForbidsActions) if (!string.IsNullOrEmpty(f) && !actionIds.Contains(f)) warn(a, "status '" + spec.Id + "' forbids '" + f + "', which no ability has as its Id.");
            }
        }

        foreach (var u in units)
        {
            if (u.Passives != null)
                foreach (var p in u.Passives) if (!ContentIds.Passives.Contains(p)) error(u, "passive '" + p + "' is not a known passive (Core/ContentIds.cs).");
            if (!string.IsNullOrEmpty(u.AIProfile) && !UnitAIs.Has(u.AIProfile)) error(u, "AIProfile '" + u.AIProfile + "' is not an AI style.");
            if (u.StartingStatuses != null)
                foreach (var s in u.StartingStatuses) if (s != null && !inCatalog(s.Id)) error(u, "starting status '" + s.Id + "' is not in the status catalog.");
            if (u.ExcludedEtchings != null)
                foreach (var x in u.ExcludedEtchings) if (!etchingIds.Contains(x)) warn(u, "ExcludedEtchings names '" + x + "', which no Etching has as its Id.");
        }

        foreach (var e in etchings)
        {
            if (!string.IsNullOrEmpty(e.Trait) && !ContentIds.Traits.Contains(e.Trait)) error(e, "Trait '" + e.Trait + "' is not a known Etching trait (Core/ContentIds.cs).");
            if (e.RemovesBehaviors != null)
                foreach (var b in e.RemovesBehaviors) if (!ActionBehaviors.Has(b)) error(e, "RemovesBehaviors names '" + b + "', which is not a registered behavior.");
        }

        foreach (var g in units.GroupBy(ContentCatalog.IdOf).Where(g => g.Count() > 1))
            foreach (var u in g) error(u, "unit id '" + g.Key + "' is shared with " + string.Join(", ", g.Where(x => x != u).Select(Describe)) + " (saves name classes by id).");
        foreach (var g in etchings.GroupBy(e => e.Id).Where(g => g.Count() > 1))
            foreach (var e in g) error(e, "Etching id '" + g.Key + "' is shared with " + string.Join(", ", g.Where(x => x != e).Select(Describe)) + " (saves name Etchings by id).");

        if (catalog != null)
            foreach (var g in catalog.Statuses.Where(e => e != null).GroupBy(e => e.Id).Where(g => g.Count() > 1))
                error(catalog, "status id '" + g.Key + "' is listed " + g.Count() + " times.");

        return problems.OrderByDescending(p => p.IsError).ToList();
    }

    private static List<T> Load<T>() where T : Object
    {
        return AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(x => x != null).Distinct().ToList();
    }

    private static string Describe(Object o) { return o == null ? "(none)" : o.name + " (" + AssetDatabase.GetAssetPath(o) + ")"; }

    private static IEnumerable<StatusSpec> Specs(ActionDefinition a)
    {
        foreach (var list in new[] { a.SelfStatuses, a.TargetStatusesOnHit, a.SelfStatusesOnHit, a.TargetStatusesDuringWindup, a.SelfStatusesDuringWindup, a.AuraStatuses, a.RandomStatusesOnHit })
            if (list != null) foreach (var s in list) if (s != null) yield return s;
    }
}
