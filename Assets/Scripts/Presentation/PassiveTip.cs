using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>A passive's numbers for its popup, beside its name and text (PassiveDisplay).</summary>
    public static class PassiveTip
    {
        /// <summary>The passive's numbers, as its popup shows them with the details key held; null for one with none to show.</summary>
        public static TipSection StatsOf(string id, UnitDefinition user, BattleRules rules)
        {
            var stats = new TipSection { Title = GameText.Get("tip.section.stats", "STATS") };
            switch (id)
            {
                case Passives.StrainReliefOnDodge: Stat(stats, "strain_relief", rules.DodgeStrainRelief); break;
                case Passives.KarranosSigil:
                    Stat(stats, "damage_bonus", rules.Passives.NemesisDamageBonus);
                    Stat(stats, "status_duration", rules.Passives.NemesisSeconds, AbilityTipView.Title(StatusDisplay.NameOf(StatusIds.Nemesis)));
                    break;
                case StrategistPassives.ConscienceFlows: Stat(stats, "cooldown_change", StrategistPassives.MakinaCooldownRefund - 1f); break;
                case ForsakenRules.EntropyBeast:
                    if (user == null || user.DivergeAction == null) break;
                    var form = new AbilityTip(user.DivergeAction, null);   // the form's numbers are NEUROSIS's own
                    ActionBehaviors.Get(user.DivergeAction.BehaviorId).Describe(form);
                    foreach (var l in form.Lines) stats.Add(l.Label, l.Value, l.Change, l.Headline, l.Kind);
                    break;
            }
            return stats.Cells.Count > 0 ? stats : null;
        }

        private static void Stat(TipSection into, string kind, float value, string subject = null)
        {
            var k = StatKinds.Get(kind);
            into.Add(StatKinds.Label(k, subject), StatKinds.Format(k.Unit, value), TipChange.None, k.Headline, kind);
        }
    }
}
