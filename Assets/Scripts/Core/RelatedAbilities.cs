using System.Collections.Generic;

namespace TacticsGame.Core
{
    /// <summary>
    /// The other abilities an ability leads to, for the popups that show beside its own: the ones it casts (Lead: Follow;
    /// Berserk: Blind Rampage), the ones it opens (Opening Theorem: Conjecture), and the ones of the Makina it builds. Each
    /// once, in the order they come, with what those lead to in turn (Destiny Closes In: Fate Encumbers Its Prey, then
    /// Witness To The End). Read off the definition; what only a behavior's code casts is ActionBehavior.AlsoCasts.
    /// </summary>
    public static class RelatedAbilities
    {
        /// <summary>One related ability: OfSummon when it belongs to the unit the ability builds, not to its user (whose
        /// upgrades then don't change it).</summary>
        public struct Entry
        {
            public ActionDefinition Def;
            public bool OfSummon;
        }

        /// <param name="user">Whose ability it is (its basic attack and the abilities cast for it); null: unknown.</param>
        /// <param name="who">The unit using it, for what its Etchings linked (Related Concepts); null: none.</param>
        public static List<Entry> Of(ActionDefinition def, UnitDefinition user = null, Unit who = null)
        {
            var found = new List<Entry>();
            if (def == null) return found;
            Follow(def, def, user, false, found);
            GrantedFollowup g;
            if (who != null && who.GrantedFollowups != null && who.GrantedFollowups.TryGetValue(def.Id, out g) && !string.IsNullOrEmpty(g.PartnerId))
                Add(who.Actions.Find(a => a != null && a.Id == g.PartnerId), def, false, found);
            return found;
        }

        /// <summary>The abilities a passive casts for its unit (Entropy Beast: NEUROSIS, REGRESSION, SHATTERED MIND).</summary>
        public static List<Entry> OfPassive(string passive, UnitDefinition user)
        {
            var found = new List<Entry>();
            if (user == null) return found;
            if (passive == ForsakenRules.EntropyBeast)
            {
                Add(user.DivergeAction, null, false, found);
                Add(user.RegressAction, null, false, found);
                Add(user.InsanityAction, null, false, found);
            }
            if (passive == Passives.Ascension) Add(user.LowHealthAction, null, false, found);
            return found;
        }

        private static void Follow(ActionDefinition def, ActionDefinition root, UnitDefinition user, bool ofSummon, List<Entry> found)
        {
            var next = new List<ActionDefinition> { def.LinkedAction };
            next.AddRange(ActionBehaviors.Get(def.BehaviorId).AlsoCasts(def, user));
            if (def.FollowUps != null) next.AddRange(def.FollowUps);
            if (def.LinkedAbilities != null) next.AddRange(def.LinkedAbilities);
            foreach (var a in next) if (Add(a, root, ofSummon, found)) Follow(a, root, user, ofSummon, found);
            // A Makina's: the player orders them (a summon that plays itself, a Wraith, has nothing to choose).
            if (def.SummonUnit == null || !def.SummonUnit.Makina) return;
            foreach (var a in def.SummonUnit.Actions)
            {
                int at = found.FindIndex(f => f.Def == a);
                if (at >= 0) found[at] = new Entry { Def = a, OfSummon = true };   // the one it casts as it arrives
                else Add(a, root, true, found);
            }
        }

        private static bool Add(ActionDefinition a, ActionDefinition root, bool ofSummon, List<Entry> found)
        {
            if (a == null || a == root || found.Exists(f => f.Def == a)) return false;
            found.Add(new Entry { Def = a, OfSummon = ofSummon });
            return true;
        }
    }
}
