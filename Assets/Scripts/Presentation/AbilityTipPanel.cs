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

        /// <summary>An ability's popup: its name, Description and numbers ('who': that unit's as it stands, upgrades and statuses in; 'tag': after the name).</summary>
        public static TipContent For(ActionDefinition def, Unit who = null, BattleSimulation sim = null, string tag = null)
        {
            var c = new TipContent
            {
                Title = def.DisplayName, Tag = tag,
                Body = string.IsNullOrEmpty(def.Description) ? null : StatusRichText.Format(def.Description),
                Sections = AbilityTipView.Build(def, who, sim),
            };
            var texts = new List<string> { c.Body };
            foreach (var s in c.Sections) { texts.Add(s.Text); texts.AddRange(s.Notes); }
            c.Statuses = StatusRichText.PopupIds(texts, StatusGlossary.For(def).Select(g => g.Key));
            return c;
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
