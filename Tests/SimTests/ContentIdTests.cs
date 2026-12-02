using System;
using System.Collections.Generic;
using System.Linq;
using TacticsGame.Core;

/// <summary>
/// Content ids (ArchitectureAudit.md S3): unknown behavior and AI ids are reported once and fall back as before, and every
/// id the in-memory squad and enemies use is a known one (the asset-side check is Tools > Combat Test > Validate Content).
/// ONLY=ids runs this round alone.
/// </summary>
static partial class Program
{
    static void ContentIdTests()
    {
        Console.WriteLine("\nContent ids: unknown ids reported once, every id the squad and enemies use is known");

        // --- Unknown ids: reported once each, and the old fallbacks still hold.
        {
            var errors = new List<string>();
            var old = CoreLog.Error;
            CoreLog.Error = errors.Add;
            try
            {
                var b1 = ActionBehaviors.Get("no_such_behavior_xyz");
                var b2 = ActionBehaviors.Get("no_such_behavior_xyz");
                Check(b1 == ActionBehaviors.Get("basic_attack") && b2 == b1, "an unknown behavior id plays as basic_attack");
                Check(ActionBehaviors.Get(null) == b1 && ActionBehaviors.Get("") == b1, "null or empty behavior id: basic_attack, silently");
                Check(UnitAIs.Get("no_such_style_xyz") == null && UnitAIs.Get("no_such_style_xyz") == null, "an unknown AI style gives no AI (the basic one plays)");
                Check(errors.Count == 2 && errors[0].Contains("no_such_behavior_xyz") && errors[1].Contains("no_such_style_xyz"),
                      "each unknown id is reported exactly once (" + errors.Count + ": " + string.Join(" | ", errors) + ")");
            }
            finally { CoreLog.Error = old; }
        }

        // --- Every id the code-made content uses is registered.
        {
            var defs = new List<UnitDefinition>();
            foreach (var f in typeof(SquadAssets.Squad).GetFields()) defs.Add((UnitDefinition)f.GetValue(squad));
            foreach (var f in typeof(SquadAssets.Enemies).GetFields()) defs.Add((UnitDefinition)f.GetValue(enemies));
            defs = defs.Where(d => d != null).ToList();
            var actions = new HashSet<ActionDefinition>();
            void Take(ActionDefinition a) { if (a != null && actions.Add(a)) { Take(a.LinkedAction); Take(a.DivergedVersion); foreach (var x in a.FollowUps ?? new List<ActionDefinition>()) Take(x); foreach (var x in a.LinkedAbilities ?? new List<ActionDefinition>()) Take(x); if (a.SummonUnit != null && !defs.Contains(a.SummonUnit)) defs.Add(a.SummonUnit); } }
            for (int i = 0; i < defs.Count; i++)
            {
                var d = defs[i];
                Take(d.BasicAttack); Take(d.Universal); Take(d.Dash);
                foreach (var a in d.Actions) Take(a);
                Take(d.DivergeAction); Take(d.RegressAction); Take(d.InsanityAction); Take(d.ProximityAction); Take(d.LastStandAction);
            }
            var badBehaviors = actions.Where(a => !ActionBehaviors.Has(a.BehaviorId)).Select(a => a.Id + ":" + a.BehaviorId).ToList();
            var badSummonAI = actions.Where(a => !string.IsNullOrEmpty(a.SummonAIStyle) && !UnitAIs.Has(a.SummonAIStyle)).Select(a => a.Id + ":" + a.SummonAIStyle).ToList();
            var badPassives = defs.SelectMany(d => (d.Passives ?? new List<string>()).Where(p => !ContentIds.Passives.Contains(p)).Select(p => d.DisplayName + ":" + p)).ToList();
            var badAI = defs.Where(d => !string.IsNullOrEmpty(d.AIProfile) && !UnitAIs.Has(d.AIProfile)).Select(d => d.DisplayName + ":" + d.AIProfile).ToList();
            var badAIAsset = defs.Where(d => d.AI != null && !string.IsNullOrEmpty(d.AI.Style) && !UnitAIs.Has(d.AI.Style)).Select(d => d.DisplayName + ":" + d.AI.Style).ToList();
            Check(actions.Count > 100, "the squad and enemies have " + actions.Count + " abilities to check");
            Check(badBehaviors.Count == 0, "every ability's BehaviorId is registered" + (badBehaviors.Count > 0 ? ": " + string.Join(", ", badBehaviors) : ""));
            Check(badSummonAI.Count == 0, "every SummonAIStyle is a style" + (badSummonAI.Count > 0 ? ": " + string.Join(", ", badSummonAI) : ""));
            Check(badPassives.Count == 0, "every passive id is in ContentIds.Passives" + (badPassives.Count > 0 ? ": " + string.Join(", ", badPassives) : ""));
            Check(badAI.Count == 0 && badAIAsset.Count == 0, "every AIProfile and AI asset style is a style" + (badAI.Count + badAIAsset.Count > 0 ? ": " + string.Join(", ", badAI.Concat(badAIAsset)) : ""));
        }
    }
}
