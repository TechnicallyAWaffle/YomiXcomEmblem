using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Tools > Combat Test > Validate Content: checks every id the content assets name against what the code defines, so a
/// typo shows up here instead of as an ability that quietly plays as a basic attack. Read-only: it changes no asset.
///   Errors (the content can't work as written): unknown behavior ids, AI styles, passives, Etching traits; behaviors an
///   Etching removes; duplicate unit or Etching ids (saves name them by id).
///   Warnings (worth a look): required or forbidden ability ids and status ids that nothing defines; Etching ids a unit
///   excludes that no Etching has.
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
        var aiProfiles = Load<AIProfileDefinition>();

        var actionIds = new HashSet<string>(actions.Select(a => a.Id).Where(id => !string.IsNullOrEmpty(id)));
        var etchingIds = new HashSet<string>(etchings.Select(e => e.Id).Where(id => !string.IsNullOrEmpty(id)));
        var statusIds = KnownStatusIds(actions, units);

        System.Action<Object, string> error = (o, m) => problems.Add(new Problem { IsError = true, Message = Describe(o) + ": " + m, Asset = o });
        System.Action<Object, string> warn = (o, m) => problems.Add(new Problem { IsError = false, Message = Describe(o) + ": " + m, Asset = o });

        foreach (var a in actions)
        {
            if (!ActionBehaviors.Has(a.BehaviorId)) error(a, "BehaviorId '" + a.BehaviorId + "' is not a registered behavior (it would play as basic_attack).");
            if (!string.IsNullOrEmpty(a.SummonAIStyle) && !UnitAIs.Has(a.SummonAIStyle)) error(a, "SummonAIStyle '" + a.SummonAIStyle + "' is not an AI style.");
            foreach (var s in a.RequiredStatuses()) if (!statusIds.Contains(s)) warn(a, "RequiredStatus '" + s + "' is a status nothing defines.");
            foreach (var spec in Specs(a))
                if (spec.ForbidsActions != null)
                    foreach (var f in spec.ForbidsActions) if (!string.IsNullOrEmpty(f) && !actionIds.Contains(f)) warn(a, "status '" + spec.Id + "' forbids '" + f + "', which no ability has as its Id.");
        }

        foreach (var u in units)
        {
            if (u.Passives != null)
                foreach (var p in u.Passives) if (!ContentIds.Passives.Contains(p)) error(u, "passive '" + p + "' is not a known passive (Core/ContentIds.cs).");
            if (!string.IsNullOrEmpty(u.AIProfile) && !UnitAIs.Has(u.AIProfile)) error(u, "AIProfile '" + u.AIProfile + "' is not an AI style.");
            if (u.ExcludedEtchings != null)
                foreach (var x in u.ExcludedEtchings) if (!etchingIds.Contains(x)) warn(u, "ExcludedEtchings names '" + x + "', which no Etching has as its Id.");
        }

        foreach (var ai in aiProfiles)
            if (!string.IsNullOrEmpty(ai.Style) && !UnitAIs.Has(ai.Style)) error(ai, "Style '" + ai.Style + "' is not an AI style.");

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

    /// <summary>
    /// Status ids something defines: every StatusIds constant, every Core constant named like a status (…Status), and every
    /// status an asset applies. A status made only in code under another name shows up as a warning, not an error.
    /// </summary>
    private static HashSet<string> KnownStatusIds(List<ActionDefinition> actions, List<UnitDefinition> units)
    {
        var ids = new HashSet<string>();
        foreach (var t in typeof(StatusIds).Assembly.GetTypes())
            foreach (var f in t.GetFields(BindingFlags.Public | BindingFlags.Static))
                if (f.IsLiteral && f.FieldType == typeof(string) && (t == typeof(StatusIds) || f.Name.EndsWith("Status")))
                    ids.Add((string)f.GetRawConstantValue());
        foreach (var a in actions) foreach (var s in Specs(a)) if (!string.IsNullOrEmpty(s.Id)) ids.Add(s.Id);
        foreach (var u in units) if (u.StartingStatuses != null) foreach (var s in u.StartingStatuses) if (s != null && !string.IsNullOrEmpty(s.Id)) ids.Add(s.Id);
        return ids;
    }
}
