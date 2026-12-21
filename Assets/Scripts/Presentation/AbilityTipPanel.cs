using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What one popup shows: a title (with an optional tag after it, e.g. the Forsaken's form), its words, its stat sections
    /// (AbilityTipView), and, for a plain button (Move, Wait...), a line of stats and a warning instead. Statuses: the
    /// ones to pop up beside it (StatusTipStack): those its words name, then those the ability applies.
    /// </summary>
    public class TipContent
    {
        public string Title, Tag, Body, Stats, Warning;
        public List<TipSection> Sections;
        public List<string> Statuses;
        public bool More;   // it was made short: the held key opens it up (AbilityDetails)

        /// <summary>An ability's popup: its name, Description and numbers ('who': that unit's as it stands, upgrades and statuses in;
        /// 'tag': after the name; an always-on ability says it is one). Not 'details': its name and words alone.</summary>
        public static TipContent For(ActionDefinition def, Unit who = null, BattleSimulation sim = null, string tag = null, bool details = true)
        {
            var c = new TipContent
            {
                Title = def.DisplayName, Tag = tag ?? (def.InnatePassive ? PassiveTag : null),
                Body = string.IsNullOrEmpty(def.Description) ? null : StatusRichText.Format(def.Description),
                Sections = details ? AbilityTipView.Build(def, who, sim) : null,
                More = !details,
            };
            if (!details) { c.Statuses = StatusRichText.PopupIds(new[] { c.Body }); return c; }
            var texts = new List<string> { c.Body };
            foreach (var s in c.Sections) { texts.Add(s.Text); texts.AddRange(s.Notes); }
            c.Statuses = StatusRichText.PopupIds(texts, StatusGlossary.For(def).Select(g => g.Key).Concat(StatusRichText.TermsIn(c.Sections.SelectMany(s => s.Cells).Select(x => x.Label))));
            return c;
        }

        public static string PassiveTag { get { return GameText.Get("tip.passive", "Passive"); } }

        /// <summary>
        /// Every popup that comes up for an ability (AbilityTipGroup): its own (with a Diverged form, both), then one for each
        /// ability it casts or opens (RelatedAbilities). 'user': whose ability it is where there is no unit ('who') yet.
        /// Not 'details': its own alone, without their numbers.
        /// </summary>
        public static List<TipContent> Group(ActionDefinition def, bool details, Unit who = null, BattleSimulation sim = null, UnitDefinition user = null)
        {
            if (user == null && who != null) user = who.Definition;
            var forms = new List<ActionDefinition> { def };
            var group = new List<TipContent>();
            if (sim != null || def.DivergedVersion == null) group.Add(For(def, who, sim, null, details));   // in battle it is in one form
            else
            {
                forms.Add(def.DivergedVersion);
                group.Add(For(def, who, null, GameText.Get("campaign.form.composed", "Composed"), details));
                group.Add(For(def.DivergedVersion, who, null, GameText.Get("campaign.form.diverged", "Diverged"), details));
            }
            if (!details) return group;
            var seen = new HashSet<ActionDefinition>(forms);
            foreach (var form in forms)
                foreach (var r in RelatedAbilities.Of(form, user, who)) if (seen.Add(r.Def)) group.Add(For(r.Def, r.OfSummon ? null : who, sim));
            return group;
        }

        /// <summary>A passive's popups: its name, marked (Passive), and what it does; then, with 'details', the abilities it casts.</summary>
        public static List<TipContent> Passive(string id, bool details, UnitDefinition user)
        {
            string text = PassiveDisplay.DescriptionOf(id);
            var group = new List<TipContent>
            {
                new TipContent { Title = PassiveDisplay.NameOf(id), Tag = PassiveTag, Body = StatusRichText.Format(text), Statuses = StatusRichText.PopupIds(new[] { text }) },
            };
            var casts = RelatedAbilities.OfPassive(id, user);
            if (details) foreach (var r in casts) group.Add(For(r.Def));
            else group[0].More = casts.Count > 0;
            return group;
        }
    }

    /// <summary>
    /// The ability popup's sizes, shared by every place it shows (AbilityTipElement: the orders UI, the campaign screens):
    /// the width it starts at and the widest it widens to while it is taller than the room it has.
    /// </summary>
    public static class AbilityTipPanel
    {
        public const float Width = 420f, MaxWidth = 900f;
    }
}
