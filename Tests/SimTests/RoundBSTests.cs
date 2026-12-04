using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>One answer to a decision, the same way whichever sim asks: an ability at a random enemy (or a Wait), a random
    /// dodge direction, an automatic redirect, a release of a charge.</summary>
    static void Answer(BattleSimulation sim, DecisionRequest d, System.Random pick, List<Action<BattleSimulation>> log)
    {
        var u = sim.GetUnit(d.UnitId);
        if (d.Kind == DecisionKind.DodgeDash) { int dir = pick.Next(8); string id = u.Id; sim.SubmitDodgeDash(id, dir); log.Add(s => s.SubmitDodgeDash(id, dir)); return; }
        UnitCommand cmd;
        if (d.Kind == DecisionKind.Redirect) cmd = sim.AutoRedirect(u);
        else if (d.Kind == DecisionKind.Charge) { var foe = sim.NearestEnemy(u); cmd = UnitCommand.ReleaseCharge(u.Id, foe != null ? foe.Id : null, foe != null ? foe.Position : u.Position); }
        else
        {
            var foes = sim.EnemiesOf(u).ToList();
            var usable = u.Actions.Where(a => a != null && a.Targeting == TargetType.Enemy).ToList();
            cmd = UnitCommand.Wait(u.Id, 0.4f);
            if (foes.Count > 0 && usable.Count > 0 && pick.NextDouble() < 0.8)
            {
                var a = usable[pick.Next(usable.Count)]; var t = foes[pick.Next(foes.Count)];
                string why;
                cmd = sim.CanUse(u, a, t, out why) ? UnitCommand.UseAction(u.Id, a, t.Id) : UnitCommand.UseActionWhenInRange(u.Id, a, t.Id);
            }
        }
        var copy = cmd.Clone();
        sim.SubmitCommand(cmd);
        log.Add(s => s.SubmitCommand(copy.Clone()));
    }

    static string StateOf(BattleSimulation sim)
    {
        return sim.Now.ToString("0.000") + " ev " + sim.Timeline.Events.Count + " | " + string.Join(" ", sim.State.Units.OrderBy(u => u.Id).Select(u =>
            u.Id + ":" + u.Position.x.ToString("0.000") + "," + u.Position.z.ToString("0.000") + " h" + u.Health.ToString("0.00") + " s" + u.Strain.ToString("0.00") + " " + u.Phase));
    }

    static void RoundBSTests()
    {
        Console.WriteLine("\nRound BS: forking a battle (the journal replayed on a fresh sim) gives the same battle");
        int same = 0, stillSame = 0, battles = 6; string firstDiff = null;
        for (int seed = 1; seed <= battles; seed++)
        {
            var sim = AISim(seed, U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11), U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f),
                                  U(squad.Tank, "P_tk", Team.Player, 2, -8), U(squad.Duelist, "P_du", Team.Player, 6, -8.5f),
                                  U(enemies.Caster, "E_c", Team.Enemy, -5, 10), U(enemies.Brutebeast, "E_b", Team.Enemy, 2, 8),
                                  U(enemies.Assassin, "E_a", Team.Enemy, 5, 10), U(enemies.Sniper, "E_s", Team.Enemy, 0, 14));
            sim.Temperance.Start(40f);
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 6f);
            var pick = new System.Random(seed * 31);
            var log = new List<Action<BattleSimulation>>();
            int guard = 0;
            while (sim.Now < 12f && sim.Outcome == BattleOutcome.InProgress && guard++ < 400)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            // Fork now: the same battle? (its own decisions still to be answered: the same answers go to both)
            var fork = sim.Fork();
            string a = StateOf(sim), b = StateOf(fork);
            if (a == b) same++; else if (firstDiff == null) firstDiff = "seed " + seed + "\n    live " + a + "\n    fork " + b;
            // On together: the same answers to both, decision for decision.
            var pick2 = new System.Random(seed * 77);
            for (int i = 0; i < 25 && sim.Outcome == BattleOutcome.InProgress; i++)
            {
                var s1 = sim.RunUntilDecision(30f); var s2 = fork.RunUntilDecision(30f);
                if (s1.End != SegmentEnd.DecisionNeeded) continue;
                var answers = new List<Action<BattleSimulation>>();
                foreach (var d in s1.Decisions) Answer(sim, d, pick2, answers);
                foreach (var ans in answers) ans(fork);
            }
            string a2 = StateOf(sim), b2 = StateOf(fork);
            if (a2 == b2) stillSame++; else if (firstDiff == null) firstDiff = "seed " + seed + " (after going on)\n    live " + a2 + "\n    fork " + b2;
        }
        // --- Predict: an order played out in a fork, others idle, no dodges; this battle untouched.
        {
            var sim = AISim(9, U(squad.Melee, "P_mf", Team.Player, 0, 0), U(squad.Tank, "P_tk", Team.Player, 4, 0),
                               U(enemies.Caster, "E_c", Team.Enemy, 0, 1.8f), U(enemies.Brutebeast, "E_b", Team.Enemy, 8, 12));
            foreach (var u in sim.State.Units) u.BaseDodge = 0.9f;   // dodgy: a prediction must ignore it
            SimSegmentResult seg = null;
            for (int i = 0; i < 20; i++) { seg = sim.RunUntilDecision(30f); if (seg.End == SegmentEnd.DecisionNeeded && seg.Decisions.Exists(d => d.UnitId == "P_mf" && d.Kind == DecisionKind.Action)) break; foreach (var d in seg.Decisions) sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.2f)); }
            string before = StateOf(sim); int journal = sim.JournalLength;
            var mf = sim.GetUnit("P_mf");
            var slash = mf.Actions.First(a => a.Id == mf.BasicAttackId);
            var p = sim.Predict(UnitCommand.UseAction("P_mf", slash, "E_c"), seg.Decisions, 3f);
            bool untouched = StateOf(sim) == before && sim.JournalLength == journal;
            bool hit = p != null && p.ImpactAt > p.StartsAt && p.Involved.Contains("E_c") && p.Involved.Contains("P_mf");
            bool noDodges = p != null && !p.Branch.Timeline.Events.Skip(p.FirstEvent).Any(e => e.Type == EventType.Dodge);
            bool tail = p != null && p.EndsAt >= p.ImpactAt + 2.9f;
            Check(untouched && hit && noDodges && tail, "Predict: the slash lands at " + (p != null ? (p.ImpactAt - p.StartsAt).ToString("0.00") : "-") + "s in the fork (no dodges, 90% dodge ignored), involving " + (p != null ? string.Join(", ", p.Involved) : "") + ", run to " + (p != null ? (p.EndsAt - p.ImpactAt).ToString("0.0") : "-") + "s past it; this battle unchanged " + untouched);
        }
        Check(same == battles, "Fork: " + same + " of " + battles + " forks are the battle as it stands (positions, health, strain, phases, events)" + (same < battles && firstDiff != null ? "\n" + firstDiff : ""));
        Check(stillSame == battles, "Fork: " + stillSame + " of " + battles + " still the same after 25 more decisions given to both" + (stillSame < battles && firstDiff != null ? "\n" + firstDiff : ""));
    }
}
