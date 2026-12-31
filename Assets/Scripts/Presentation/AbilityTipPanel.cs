using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What one popup shows: a title (with an optional tag after it, e.g. the Forsaken's form), its words, its stat sections
    /// (AbilityTipView), and, for a plain button (Move, Wait...), a line of stats and a warning instead. Statuses: the
    /// ones to pop up beside it (StatusTipStack) with the details key held: those its words name, then those the ability applies.
    /// </summary>
    public class TipContent
    {
        public string Title, Tag, Body, Stats, Warning;
        public List<TipSection> Sections;
        public List<string> Statuses;
        public bool More;   // it was made short: the held key opens it up (AbilityDetails)
        public ImpactType? Impact;    // how hard it hits: the title's look (null: it hits nothing)
        public List<TipCell> Timing;  // its windup, recovery and cooldown, beside the title (Kind: which)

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
            c.Impact = AbilityTipView.ImpactOf(def, who, sim);
            if (!def.InnatePassive) c.Timing = AbilityTipView.Timing(def, who, sim);
            if (!details) return c;
            if (c.Timing != null) foreach (var s in c.Sections) s.Cells.RemoveAll(x => c.Timing.Exists(t => t.Kind == x.Kind));   // said beside the title already
            c.Statuses = StatusRichText.PopupIds(new[] { c.Body, def.Details }, StatusGlossary.For(def).Select(g => g.Key));
            return c;
        }

        /// <summary>A Schema's popup: its name and words, then, with 'details', what it gives an ability.</summary>
        public static TipContent For(SchemaDefinition s, bool details)
        {
            var c = new TipContent { Title = s.DisplayName, Body = StatusRichText.Format(s.Description), More = !details };
            if (!details) return c;
            c.Sections = AbilityTipView.Build(s);
            c.Statuses = StatusRichText.PopupIds(new[] { c.Body }, s.TargetStatusesOnHit.Select(x => x.Id));
            return c;
        }

        public static string PassiveTag { get { return GameText.Get("tip.passive", "Passive"); } }

        /// <summary>
        /// Which of the Forsaken's forms 'def' can be used in, as a tag after its name (FormLock); null for a class without them.
        /// Out of battle only: in one, it has just the abilities of the form it is in.
        /// </summary>
        private static string FormTag(ActionDefinition def, UnitDefinition user)
        {
            string composed = GameText.Get("campaign.form.composed", "Composed"), diverged = GameText.Get("campaign.form.diverged", "Diverged");
            if (def.Form == FormLock.Composed || def.DivergedVersion != null) return composed;
            if (def.Form == FormLock.Diverged) return diverged;
            bool forms = user != null && (HasForm(user.BasicAttack) || user.Actions.Exists(HasForm));
            return !forms ? null : user.Actions.Exists(a => a != null && a.DivergedVersion == def) ? diverged : composed + " / " + diverged;
        }

        private static bool HasForm(ActionDefinition a) { return a != null && (a.Form != FormLock.Any || a.DivergedVersion != null); }

        /// <summary>
        /// Every popup that comes up for an ability (AbilityTipGroup): its own (with a Diverged form, both), then one for each
        /// ability it casts or opens (RelatedAbilities) and each Schema it gives. 'user': whose ability it is where there is no unit ('who') yet.
        /// Not 'details': its own alone, without their numbers.
        /// </summary>
        public static List<TipContent> Group(ActionDefinition def, bool details, Unit who = null, BattleSimulation sim = null, UnitDefinition user = null)
        {
            if (user == null && who != null) user = who.Definition;
            var forms = new List<ActionDefinition> { def };
            var group = new List<TipContent>();
            if (sim != null || def.DivergedVersion == null) group.Add(For(def, who, sim, sim != null || def.InnatePassive ? null : FormTag(def, user), details));   // in battle it is in one form
            else
            {
                forms.Add(def.DivergedVersion);
                group.Add(For(def, who, null, GameText.Get("campaign.form.composed", "Composed"), details));
                group.Add(For(def.DivergedVersion, who, null, GameText.Get("campaign.form.diverged", "Diverged"), details));
            }
            if (!details) return group;
            foreach (var form in forms) if (form.Schemas != null) foreach (var s in form.Schemas) if (s != null) group.Add(For(s, true));
            var seen = new HashSet<ActionDefinition>(forms);
            foreach (var form in forms)
                foreach (var r in RelatedAbilities.Of(form, user, who)) if (seen.Add(r.Def)) group.Add(For(r.Def, r.OfSummon ? null : who, sim, sim != null || r.OfSummon || r.Def.InnatePassive ? null : FormTag(r.Def, user)));
            return group;
        }

        /// <summary>A passive's popups: its name, marked (Passive), and what it does; then, with 'details', its numbers ('sim': that
        /// battle's rules), the statuses it names and the abilities it casts.</summary>
        public static List<TipContent> Passive(string id, bool details, UnitDefinition user, BattleSimulation sim = null)
        {
            string text = PassiveDisplay.DescriptionOf(id);
            var statuses = StatusRichText.PopupIds(new[] { text });
            var stats = PassiveTip.StatsOf(id, user, sim != null ? sim.Rules : BattleTuning.Shipped());
            var group = new List<TipContent>
            {
                new TipContent
                {
                    Title = PassiveDisplay.NameOf(id), Tag = PassiveTag, Body = StatusRichText.Format(text), Statuses = details ? statuses : null,
                    Sections = details && stats != null ? new List<TipSection> { stats } : null,
                },
            };
            var casts = RelatedAbilities.OfPassive(id, user);
            if (details) foreach (var r in casts) group.Add(For(r.Def));
            else group[0].More = casts.Count > 0 || statuses.Count > 0 || stats != null;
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
