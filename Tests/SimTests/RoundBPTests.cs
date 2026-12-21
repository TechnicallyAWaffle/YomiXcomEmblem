using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBPTests()
    {
        Console.WriteLine("\nRound BP: ability popups as standard stats (StatKinds), no numbers in descriptions");

        // --- Every ability of every squad class and enemy describes itself as typed numbers only: no worded lines.
        var units = new List<UnitDefinition> { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Strategist, squad.Duelist, squad.Forsaken,
                                               enemies.Sniper, enemies.Assassin, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Brutebeast, enemies.Wraith,
                                               enemies.Monarch, enemies.Zola, enemies.Primavaeran, enemies.Exemplar, enemies.Howler, enemies.Matriarch, enemies.Omen };
        var defs = new List<ActionDefinition>();
        foreach (var u in units)
        {
            if (u == null) continue;
            foreach (var a in u.Actions.Concat(new[] { u.BasicAttack }))
            {
                if (a == null || defs.Contains(a)) continue;
                defs.Add(a);
                if (a.DivergedVersion != null && !defs.Contains(a.DivergedVersion)) defs.Add(a.DivergedVersion);
                if (a.LinkedAction != null && !defs.Contains(a.LinkedAction)) defs.Add(a.LinkedAction);
            }
        }
        var worded = new List<string>(); var unknown = new List<string>(); int lines = 0;
        foreach (var d in defs)
        {
            var tip = new AbilityTip(d, null);
            ActionBehavior.DescribeNumbers(tip, ActionBehaviors.Get(d.BehaviorId));
            foreach (var l in tip.Lines)
            {
                lines++;
                if (l.Kind == "custom") worded.Add(d.Id + ": " + l.Label);
                else if (StatKinds.Get(l.Kind).Unit == StatUnit.Text && l.Kind != "impact" && l.Kind != "target") unknown.Add(d.Id + ": " + l.Kind);
            }
        }
        Check(worded.Count == 0 && unknown.Count == 0 && lines > 100, "Popups: " + defs.Count + " abilities, " + lines + " numbers, all of a standard kind" + (worded.Count > 0 ? " (worded: " + string.Join("; ", worded.Take(6)) + ")" : "") + (unknown.Count > 0 ? " (unknown: " + string.Join("; ", unknown.Take(6)) + ")" : ""));

        // --- One label per kind, written per its unit.
        {
            Check(StatKinds.Format(StatUnit.Seconds, 1.5f) == "1.5s" && StatKinds.Format(StatUnit.Metres, 4f) == "4m" && StatKinds.Format(StatUnit.Percent, 0.25f) == "25%"
                  && StatKinds.Format(StatUnit.Signed, 15f) == "+15" && StatKinds.Format(StatUnit.Multiplier, 3f) == "x3" && StatKinds.Format(StatUnit.PerSecond, -20f) == "-20/s",
                "Formats: 1.5s, 4m, 25%, +15, x3, -20/s");
            Check(StatKinds.Label(StatKinds.Get("status_duration"), "Rooted") == "Rooted Duration" && StatKinds.Label(StatKinds.Get("summons"), "Wraith") == "Wraith Summoned",
                "Labels with a subject: Rooted Duration, Wraith Summoned");
        }

        // --- Upgraded numbers are marked; numbers the upgrade didn't touch aren't.
        {
            var slash = squad.Melee.Actions.First(a => a.Id == "slash" || a.BehaviorId == "basic_attack" || a.Damage > 0f);
            var g = new UnitGrowth(); g.ActionModifiers.Add(new ActionModifier(slash.Id, ActionStat.Damage, ModOp.Add, 5f));
            var who = Unit.FromDefinition(squad.Melee, "m", Team.Player, Vector3.zero, null, g);
            var tip = new AbilityTip(slash, who);
            ActionBehavior.DescribeNumbers(tip, ActionBehaviors.Get(slash.BehaviorId));
            var dmg = tip.Lines.FirstOrDefault(l => l.Kind == "damage");
            var others = tip.Lines.Where(l => l.Kind != "damage" && l.Kind != "impact");
            Check(dmg != null && dmg.Modified && Math.Abs(dmg.Number - (slash.Damage + 5f)) < 0.01f && others.All(l => !l.Modified),
                "Modified: " + slash.DisplayName + "'s Damage " + (dmg != null ? dmg.Value : "-") + " is marked upgraded, nothing else");
        }

        // --- Live: numbers are the unit's as it stands, and a status's changes are told from an upgrade's, better from worse.
        {
            var hit = squad.Melee.Actions.First(a => a.Damage > 0f && a.Windup > 0f && a.Recovery > 0f);
            Func<Unit, string, TipStat> line = (u, kind) =>
            {
                var t = new AbilityTip(hit, u);
                ActionBehavior.DescribeNumbers(t, ActionBehaviors.Get(hit.BehaviorId));
                return t.Lines.First(l => l.Kind == kind);
            };
            var g = new UnitGrowth(); g.ActionModifiers.Add(new ActionModifier(hit.Id, ActionStat.Damage, ModOp.Add, 5f));
            var who = Unit.FromDefinition(squad.Melee, "m", Team.Player, Vector3.zero, null, g);
            float windup = new AbilityTip(hit, who).V(ActionStat.Windup);
            who.Statuses.Add(new StatusSpec { Id = "buff", Duration = 5f }.Mult(StatId.DamageDealt, 1.5f).Mult(StatId.ActionSpeed, 2f).Create(0f, "m"));
            var tip = new AbilityTip(hit, who);
            Check(line(who, "damage").Change == TipChange.Better && Math.Abs(line(who, "damage").Number - (hit.Damage + 5f) * 1.5f) < 0.01f
                  && Math.Abs(tip.V(ActionStat.Windup) - windup / 2f) < 0.01f && tip.ChangeOf(ActionStat.Windup) == TipChange.Better,
                "Live: FORCE and HASTE show in Damage (" + line(who, "damage").Value + ") and Windup, as better");
            who.Statuses.Clear();
            who.Statuses.Add(new StatusSpec { Id = "curse", Duration = 5f }.Mult(StatId.DamageDealt, 0.5f).Mult(StatId.ActionSpeed, 0.5f).Create(0f, "x"));
            tip = new AbilityTip(hit, who);
            Check(line(who, "damage").Change == TipChange.Worse && tip.ChangeOf(ActionStat.Windup) == TipChange.Worse, "Live: less damage and a longer windup show as worse");
            who.Statuses.Clear();
            Check(line(who, "damage").Change == TipChange.Upgraded, "Live: with the status gone, only the upgrade shows");
        }

        // --- Overrides: a TipOverride renames or hides a line by its standard label.
        {
            var d = CloneDef(squad.Paradigm.Actions.First(a => a.Id == "trammels"));
            d.TipOverrides = new List<ActionDefinition.TipOverride> { new ActionDefinition.TipOverride { Label = "Strain Dealt", Hide = true }, new ActionDefinition.TipOverride { Label = "Damage", NewLabel = "Crush" } };
            var tip = new AbilityTip(d, null);
            ActionBehavior.DescribeNumbers(tip, ActionBehaviors.Get(d.BehaviorId));
            Check(tip.Lines.Any(l => l.Label == "Crush") && !tip.Lines.Any(l => l.Label == "Strain Dealt" || l.Label == "Damage"), "Overrides: Trammels' Damage shows as Crush, its Strain Dealt hidden");
            string label = "Damage", value = "+30%";
            var own = new List<ActionDefinition.TipOverride> { new ActionDefinition.TipOverride { Label = "damage", NewLabel = "Force", Text = "{value} more" } };
            Check(ActionDefinition.TipOverride.Apply(own, ref label, ref value) && label == "Force" && value == "+30% more", "Overrides: a line's label and text can both change, the value kept in the text");
        }

        // --- Descriptions are words: none of the squad's or enemies' ability descriptions has a number in it.
        {
            var withNumbers = defs.Where(d => !string.IsNullOrEmpty(d.Description) && d.Description.Any(char.IsDigit)).Select(d => d.Id + ": " + d.Description).ToList();
            Check(withNumbers.Count == 0, "Descriptions: no numbers (" + withNumbers.Count + (withNumbers.Count > 0 ? ": " + string.Join(" | ", withNumbers.Take(4)) : "") + ")");
        }
    }
}
