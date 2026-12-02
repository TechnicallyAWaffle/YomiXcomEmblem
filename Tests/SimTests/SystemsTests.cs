using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// The battle's owned subsystems (ArchitectureAudit.md C3, Phase 6): Temperance, reinforcements, projectiles, tethers and
/// grapples are objects the battle holds, each battle its own; the rules are grouped per subsystem, and a copy of them
/// shares nothing with the original. ONLY=sys runs this round alone.
/// </summary>
static partial class Program
{
    static void SystemsTests()
    {
        Console.WriteLine("\nSubsystems: owned per battle; the rules grouped per subsystem");

        // --- The rules' groups are copied with them: a fork's or a record's copy can't change the original.
        {
            var rules = new BattleRules();
            rules.Temperance.BlastDamage = 33f;
            var copy = rules.Clone();
            copy.Temperance.BlastDamage = 1f; copy.Grapples.ThrowDistance = 9f; copy.Passives.NemesisSeconds = 2f; copy.DodgeLead = 0.5f;
            Check(rules.Temperance.BlastDamage == 33f && rules.Grapples.ThrowDistance == 4f && rules.Passives.NemesisSeconds == 5f && rules.DodgeLead == 0.1f
                  && copy.Temperance.BlastDamage == 1f && !ReferenceEquals(copy.Temperance, rules.Temperance),
                "Rules: a copy's groups are its own (changing one leaves the original as it was)");
            var sim = AISim(3, U(squad.Tank, "p", Team.Player, 0, 0), U(enemies.Brutebeast, "e", Team.Enemy, 0, 6));
            Check(!ReferenceEquals(sim.Rules.Temperance, new BattleSimulation(sim.State, 3, null, null, null, sim.Rules).Rules.Temperance),
                "Rules: a battle made with another's rules has its own copy of every group");
            rules.Temperance = null;
            Check(rules.Clone().Temperance != null && rules.Clone().Temperance.BlastDamage == 20f, "Rules: a group missing from old data comes back as its defaults");
        }

        // --- Each battle has its own subsystems, and a fork rebuilds theirs from the journal.
        {
            var sim = AISim(5, U(squad.Tank, "p", Team.Player, 0, 0), U(enemies.Caster, "e", Team.Enemy, 0, 8));
            Check(sim.Temperance != null && sim.Reinforcements != null && sim.Projectiles != null && sim.Tethers != null && sim.Grapples != null,
                "Subsystems: a battle has Temperance, reinforcements, projectiles, tethers and grapples");
            sim.Temperance.Start(2f);
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 50f);
            RunAI(sim, 1f);
            var fork = sim.Fork();
            Check(!ReferenceEquals(fork.Temperance, sim.Temperance) && fork.Temperance.Coming && Math.Abs(fork.Temperance.ArrivesAt - sim.Temperance.ArrivesAt) < 1e-5f
                  && fork.Reinforcements.Pending.Count == 1 && sim.Reinforcements.Pending.Count == 1,
                "Subsystems: a fork has its own, in the same state (Temperance coming at " + sim.Temperance.ArrivesAt.ToString("0.0") + "s, one drop to come)");
            fork.Reinforcements.CancelDrops(d => true);
            Check(sim.Reinforcements.Pending.Count == 1, "Subsystems: calling off the fork's drop leaves the battle's");
        }

        // --- Records made before the rules were grouped are refused (their rules don't read into the new layout).
        Check(BattleRecord.CurrentFormat >= 2, "Records: format 2 (rules grouped per subsystem)");
    }
}
