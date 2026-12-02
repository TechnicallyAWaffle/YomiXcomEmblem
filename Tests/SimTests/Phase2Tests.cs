using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static AbilityTip Tip(ActionDefinition def, Unit who = null)
    {
        var tip = new AbilityTip(def, who);
        ActionBehaviors.Get(def.BehaviorId).Describe(tip);
        return tip;
    }

    static string Lines(AbilityTip tip) { return string.Join("; ", tip.Effect.Select(c => c.Key + " " + c.Value)); }
    static bool Has(AbilityTip tip, string label) { return tip.Effect.Any(c => c.Key == label); }

    static void Phase2Tests()
    {
        Console.WriteLine("\nPhase 2: looks as data, behaviors describe themselves");

        var all = new List<ActionDefinition>();
        foreach (var u in new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, enemies.Sniper, enemies.Assassin, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Brutebeast })
        {
            all.AddRange(u.Actions);
            all.Add(u.BasicAttack);
            foreach (var a in u.Actions) if (a.LinkedAction != null) all.Add(a.LinkedAction);
        }
        all = all.Where(a => a != null).Distinct().ToList();

        // --- Every ability that had a hand-made look in CombatVfx now carries it as data.
        {
            foreach (var a in all) if (a.Id == "rifle_shot") SquadAssets.ApplyVisuals(a);   // Build Scene does this for the rifle it makes (the harness makes its own)
            var auto = all.Where(a => a.Visuals == null || !a.Visuals.IsSet).Select(a => a.Id).ToList();
            var snipe = all.First(a => a.Id == "tracking_shot");
            Check(auto.Count == 0 && snipe.Visuals.Kind == VfxKind.Tracer && snipe.Visuals.Pierce && Math.Abs(snipe.Visuals.Width - 0.13f) < 1e-5f,
                "Visuals: all " + all.Count + " abilities have a look as data" + (auto.Count > 0 ? " (missing: " + string.Join(", ", auto) + ")" : ""));
            var custom = all.First(a => a.Id == "slash");
            custom.Visuals = new ActionVisuals(VfxKind.Beam, Color.green, 0.5f);
            SquadAssets.ApplyVisuals(custom);
            Check(custom.Visuals.Kind == VfxKind.Beam && custom.Visuals.Color == Color.green, "Visuals: a look already set is never overwritten");
            custom.Visuals = new ActionVisuals(VfxKind.Slash, new Color(0.95f, 0.95f, 1f), 0.1f);
        }

        // --- Behaviors word their own popup lines.
        {
            ActionDefinition Def(string id) { return all.First(a => a.Id == id); }
            var subjugate = Tip(Def("subjugate"));
            var arrival = Tip(Def("behemoths_arrival"));
            var skyward = Tip(Def("skyward_demise"));
            var ascent = Tip(Def("heretics_ascent"));
            var stutter = Tip(Def("stutter"));
            var amblivate = Tip(Def("amblivate"));
            var hook = Tip(Def("chain_hook"));
            var trap = Tip(Def("trap"));
            Check(Has(subjugate, "Headbutt Damage") && Has(subjugate, "Throw Damage") && Has(subjugate, "Hold Duration") && !Has(subjugate, "Accuracy"), "Describe: Subjugate: " + Lines(subjugate));
            Check(Has(arrival, "Damage") && Has(arrival, "Lift Height") && !Has(arrival, "Knockback"), "Describe: Behemoth's Arrival: " + Lines(arrival));
            Check(Has(skyward, "Height") && !Has(skyward, "Knockback"), "Describe: Skyward Demise: " + Lines(skyward));
            Check(Has(ascent, "Slam Height") && Has(ascent, "Impact") && !Has(ascent, "Knockback"), "Describe: Heretic's Ascent: " + Lines(ascent));
            Check(!Has(stutter, "Accuracy") && !Has(stutter, "Damage"), "Describe: Stutter has no hit lines: " + Lines(stutter));
            Check(Has(amblivate, "Lift Height") && Has(hook, "Pull") && trap.TargetStatusesTitle == "SPRUNG BY", "Describe: Amblivate lifts, Chain Hook pulls, Trap's statuses are 'sprung by'");
        }

        // --- The popup's numbers are the ordered unit's.
        {
            var slash = squad.Melee.BasicAttack;
            var up = Upgrade("edge"); up.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Damage, ModOp.Add, 5f));
            var u = Unit.FromDefinition(squad.Melee, "f", Team.Player, Vector3.zero, null, up);
            var tip = Tip(slash, u);
            string dmg = tip.Effect.First(c => c.Key == "Damage").Value;
            Check(dmg.StartsWith((slash.Damage + 5f).ToString("0")), "Describe: a Slash with growth reads " + dmg);
        }

        // --- Steady Strikes' Transcend bonus comes from its behavior, not a name check in the UI.
        {
            var steady = squad.Melee.Actions.First(a => a.Id == "steady_strikes");
            var b = ActionBehaviors.Get(steady.BehaviorId);
            Check(b.PreviewAccuracyBonus(steady, true) > 0f && b.PreviewAccuracyBonus(steady, false) == 0f && !ActionBehaviors.Get("stutter").RollsToHit(squad.Paradigm.Actions.First(a => a.Id == "stutter")),
                "Behaviors: Steady Strikes previews its Transcend accuracy; Stutter doesn't roll to hit");
        }
    }
}
