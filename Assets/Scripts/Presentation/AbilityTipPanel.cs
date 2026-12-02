using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What one popup shows: a title (with an optional tag after it, e.g. the Forsaken's form), its words, its stat sections
    /// (AbilityTipView), and, for a plain button (Move, Wait...), a line of stats and a warning instead.
    /// </summary>
    public class TipContent
    {
        public string Title, Tag, Body, Stats, Warning;
        public List<TipSection> Sections;

        /// <summary>An ability's popup: its name, Description and numbers ('who': that unit's, upgrades in; 'tag': after the name).</summary>
        public static TipContent For(ActionDefinition def, Unit who = null, BattleSimulation sim = null, string tag = null)
        {
            return new TipContent
            {
                Title = def.DisplayName, Tag = tag,
                Body = string.IsNullOrEmpty(def.Description) ? null : def.Description,
                Sections = AbilityTipView.Build(def, who, sim),
            };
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
