using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The content checks behind Tools > Combat Test > Validate Content and the EditMode content tests: every id the
    /// content assets name, checked against what the code defines, so a typo shows up as a problem instead of as an
    /// ability that quietly plays as a basic attack. Read-only: it changes no asset. The caller loads the assets.
    ///   Errors (the content can't work as written): unknown behavior ids, AI styles, passives, Etching traits; behaviors an
    ///   Etching removes; status ids (applied, required, or a unit's starting statuses) missing from the status catalog;
    ///   duplicate unit, Etching or catalog ids (saves name them by id); a class the campaign or squad names that the
    ///   content catalog lacks; a class with no start in the Progression config, or a start for a class the campaign
    ///   doesn't offer.
    ///   Warnings (worth a look): forbidden ability ids no ability has; Etching ids a unit excludes that no Etching has;
    ///   statuses abilities apply that have no description and aren't hidden; a word in text two statuses both claim
    ///   (StatusKeywords).
    /// </summary>
    public static class ContentChecks
    {
        public struct Problem
        {
            public bool IsError;
            public string Message;
            public Object Asset;

            public override string ToString() { return (IsError ? "error: " : "warning: ") + Message; }
        }

        /// <summary>Every problem in these assets, errors first. 'describe' names an asset in a message (its path, in the Editor).</summary>
        public static List<Problem> Run(IList<ActionDefinition> actions, IList<UnitDefinition> units, IList<EtchingDefinition> etchings,
                                        StatusCatalog catalog, System.Func<Object, string> describe = null)
        {
            if (describe == null) describe = o => o == null ? "(none)" : o.name;
            var problems = new List<Problem>();
            var actionIds = new HashSet<string>(actions.Select(a => a.Id).Where(id => !string.IsNullOrEmpty(id)));
            var etchingIds = new HashSet<string>(etchings.Select(e => e.Id).Where(id => !string.IsNullOrEmpty(id)));
            if (catalog == null) problems.Add(new Problem { IsError = true, Message = "No status catalog (Resources/" + StatusCatalog.ResourceName + "): every status looks plain and has no description." });
            System.Func<string, bool> inCatalog = id => string.IsNullOrEmpty(id) || id.EndsWith("_chain") || (catalog != null && catalog.Find(id) != null && !catalog.IsTerm(id));

            System.Action<Object, string> error = (o, m) => problems.Add(new Problem { IsError = true, Message = describe(o) + ": " + m, Asset = o });
            System.Action<Object, string> warn = (o, m) => problems.Add(new Problem { IsError = false, Message = describe(o) + ": " + m, Asset = o });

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
                // Its part in an execution (ExecutionSystem): all three abilities or none, and each made for it.
                if (!u.CanExecute && u.ExecutionActions().Any()) error(u, "has only some of its execution abilities (Starter, Followup, Finisher): it takes no part in executions.");
                foreach (var x in u.ExecutionActions())
                    for (var v = x; v != null; v = v.DivergedVersion) if (!(ActionBehaviors.Get(v.BehaviorId) is ExecutionBehavior)) error(u, "execution ability '" + v.Id + "' has behavior '" + v.BehaviorId + "', which is not an execution's (exec_...).");
                if (u.Passives != null)
                    foreach (var p in u.Passives) if (!ContentIds.Passives.Contains(p)) error(u, "passive '" + p + "' is not a known passive (Core/ContentIds.cs).");
                if (!string.IsNullOrEmpty(u.AIProfile) && !UnitAIs.Has(u.AIProfile)) error(u, "AIProfile '" + u.AIProfile + "' is not an AI style.");
                if (u.StyleWeights != null && u.AIProfile != UnitAIs.Auto && (u.StyleWeights.Style ?? "") != (u.AIProfile ?? ""))
                    error(u, "StyleWeights '" + u.StyleWeights.name + "' are for the AI style '" + u.StyleWeights.Style + "', not its AIProfile '" + u.AIProfile + "': they would be ignored.");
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
                if ((e.Description ?? "").Any(char.IsDigit)) warn(e, "its Description has a number in it: numbers belong in its popup's stats (EtchingNumbers), read off its fields.");
                var untold = EtchingNumbers.Of(e).Unread();
                if (untold.Count > 0) warn(e, "its popup never shows these Params: " + string.Join(", ", untold) + " (add their lines to Core/EtchingNumbers.cs).");
            }

            foreach (var g in units.GroupBy(ContentCatalog.IdOf).Where(g => g.Count() > 1))
                foreach (var u in g) error(u, "unit id '" + g.Key + "' is shared with " + string.Join(", ", g.Where(x => x != u).Select(describe)) + " (saves name classes by id).");
            foreach (var g in etchings.GroupBy(e => e.Id).Where(g => g.Count() > 1))
                foreach (var e in g) error(e, "Etching id '" + g.Key + "' is shared with " + string.Join(", ", g.Where(x => x != e).Select(describe)) + " (saves name Etchings by id).");

            if (catalog != null)
                foreach (var g in catalog.Named.Where(e => e != null).GroupBy(e => e.Id).Where(g => g.Count() > 1))
                    error(catalog, "status id '" + g.Key + "' is listed " + g.Count() + " times.");
            if (catalog != null)
                foreach (var c in StatusKeywords.Conflicts(catalog))
                    warn(catalog, "two statuses are named by the same word in text, " + c + " (the first has it: change the other's Name In Text or Keywords).");

            return problems.OrderByDescending(p => p.IsError).ToList();
        }

        /// <summary>
        /// Do a campaign's class lists agree? Every class it offers and every squad member resolves in the content catalog
        /// (saves name classes by id); each offered class has a start in the Progression config, and each start is for an
        /// offered class, with default abilities its class has. 'owner' is the campaign asset, for the messages.
        /// </summary>
        public static List<Problem> Classes(Object owner, IList<UnitDefinition> classes, IList<UnitDefinition> squad,
                                            ContentCatalog content, ProgressionConfig progression, System.Func<Object, string> describe = null)
        {
            if (describe == null) describe = o => o == null ? "(none)" : o.name;
            var problems = new List<Problem>();
            System.Action<Object, string> error = (o, m) => problems.Add(new Problem { IsError = true, Message = describe(o) + ": " + m, Asset = o });
            if (content == null) { error(owner, "no content catalog (Resources/" + ContentCatalog.ResourceName + "): saved classes can't be found."); return problems; }

            System.Action<UnitDefinition, string> inCatalog = (u, role) =>
            {
                if (u == null) error(owner, "an empty " + role + " slot.");
                else if (content.Unit(ContentCatalog.IdOf(u)) != u) error(owner, role + " " + describe(u) + " is not in the content catalog (add it to Resources/" + ContentCatalog.ResourceName + ").");
            };
            if (classes != null) foreach (var c in classes) inCatalog(c, "class");
            if (squad != null) foreach (var s in squad) inCatalog(s, "squad member");

            if (progression == null) return problems;
            if (classes != null)
                foreach (var c in classes) if (c != null && progression.StartFor(c) == null) error(progression, "no class start for " + describe(c) + ", which the campaign offers.");
            foreach (var cs in progression.Classes)
            {
                if (cs == null || cs.Class == null) { error(progression, "a class start with no class."); continue; }
                if (classes != null && !classes.Contains(cs.Class)) error(progression, "a class start for " + describe(cs.Class) + ", which the campaign doesn't offer.");
                foreach (var a in cs.DefaultAbilities)
                    if (a != null && !cs.Class.Actions.Contains(a)) error(progression, describe(cs.Class) + "'s start gives " + describe(a) + ", which the class doesn't have.");
            }
            return problems;
        }

        private static IEnumerable<StatusSpec> Specs(ActionDefinition a)
        {
            foreach (var list in new[] { a.SelfStatuses, a.TargetStatusesOnHit, a.SelfStatusesOnHit, a.TargetStatusesDuringWindup, a.SelfStatusesDuringWindup, a.AuraStatuses, a.RandomStatusesOnHit })
                if (list != null) foreach (var s in list) if (s != null) yield return s;
        }
    }
}
