using System.Collections.Generic;

namespace TacticsGame.Core
{
    /// <summary>
    /// What each status does, in a sentence, for the STATUS EFFECTS section of an ability's popup: its description in the
    /// status catalog (StatusCatalog), the same whichever ability applies it. Edited in Tools > Combat Test > Tuning &amp; Text >
    /// Statuses (or on the catalog asset). No entry, or an empty description: nothing to show.
    /// </summary>
    public static class StatusGlossary
    {
        /// <summary>What 'id' does, as an ability's popup shows it. Null or empty: nothing to show.</summary>
        public static string Describe(string id)
        {
            var e = StatusCatalog.Of(id);
            return e != null && !string.IsNullOrEmpty(e.Description) ? e.Description.Trim() : null;
        }

        /// <summary>
        /// Every status 'def' puts on anyone (its StatusSpec lists, then what its behavior applies in code: StatusesApplied),
        /// once each, with what it does: (id, description). Statuses with nothing to say, or hidden in the catalog, are left out.
        /// </summary>
        public static List<KeyValuePair<string, string>> For(ActionDefinition def)
        {
            var list = new List<KeyValuePair<string, string>>();
            if (def == null) return list;
            var seen = new HashSet<string>();
            System.Action<string> add = id =>
            {
                if (string.IsNullOrEmpty(id) || !seen.Add(id)) return;
                var entry = StatusCatalog.Of(id);
                if (entry != null && entry.Hidden) return;
                string text = Describe(id);
                if (!string.IsNullOrEmpty(text)) list.Add(new KeyValuePair<string, string>(id, text));
            };
            foreach (var specs in SpecLists(def)) if (specs != null) foreach (var s in specs) if (s != null) add(s.Id);
            foreach (var id in ActionBehaviors.Get(def.BehaviorId).StatusesApplied(def)) add(id);
            return list;
        }

        /// <summary>The ability's lists of statuses it puts on units.</summary>
        public static IEnumerable<List<StatusSpec>> SpecLists(ActionDefinition def)
        {
            yield return def.SelfStatuses;
            yield return def.SelfStatusesDuringWindup;
            yield return def.TargetStatusesDuringWindup;
            yield return def.TargetStatusesOnHit;
            yield return def.SelfStatusesOnHit;
            yield return def.AuraStatuses;
            yield return def.RandomStatusesOnHit;
        }
    }
}
