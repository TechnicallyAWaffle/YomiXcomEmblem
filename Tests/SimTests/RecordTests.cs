using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// Battle records (BattleRecord, ArchitectureAudit.md C4): a unit's record holds everything its Snapshot does, and a battle
/// made again from its record is the same battle, event for event. (Saving them as JSON and the content checks need Unity:
/// BattleRecords, tested in the Editor.) ONLY=rec runs this round alone.
/// </summary>
static partial class Program
{
    static void RecordTests()
    {
        Console.WriteLine("\nBattle records: a unit's record is its snapshot; a battle replays from its record");

        // --- A unit's record, turned back into a unit, equals its Snapshot on every public field (so a field added to one
        //     and not the other shows up here).
        {
            var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "incessant", ActionId = "probe_strike", GrantsFollowup = true } } };
            var u = Unit.FromDefinition(StrategistWithProbe(), "s", Team.Player, new Vector3(1, 0, 2), null, Progression.Growth(member, config, StrategistWithProbe()));
            u.Strain = 12f; u.ReactionSpeed = 0.07f; u.Imprinted.Add("x"); u.AIControlled = true;
            var snap = u.Snapshot();
            var back = UnitRecord.From(u).ToUnit(null);
            var diffs = typeof(Unit).GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !SameValue(f.GetValue(snap), f.GetValue(back))).Select(f => f.Name).ToList();
            Check(diffs.Count == 0, "Unit record: back as a unit it equals the snapshot on every public field" + (diffs.Count > 0 ? " (differ: " + string.Join(", ", diffs) + ")" : ""));
        }

        // --- A battle with settings changed, a drop and Temperance, replayed from its record: the same timeline.
        {
            var sim = AISim(8, U(squad.Tank, "P_tk", Team.Player, 0, -6), U(squad.Forsaken, "P_f", Team.Player, 4, -8),
                               U(enemies.Brutebeast, "E_b", Team.Enemy, 0, 6), U(enemies.Caster, "E_c", Team.Enemy, 5, 8));
            sim.Temperance.Start(30f);
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 4f);
            var pick = new System.Random(81);
            var log = new List<Action<BattleSimulation>>();
            for (int guard = 0; guard < 600 && sim.Now < 10f && sim.Outcome == BattleOutcome.InProgress; guard++)
            {
                if (sim.Now >= 3f) sim.DevOneHitKills = true;
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions) Answer(sim, d, pick, log);
            }
            var record = BattleRecord.Of(sim);
            var again = record.Replay(record.OpeningState(null, sim.Timeline.InitialState.Terrain), null);
            var a = Digest(sim.Timeline); var b = Digest(again.Timeline);
            Check(record.Calls.Count > 10 && a.SequenceEqual(b), "Battle record: " + record.Calls.Count + " calls replayed give the same " + a.Count + " events" + FirstDiff(a, b));
        }
    }

    static bool SameValue(object x, object y)
    {
        if (x == null || y == null) return x == null && y == null || (x is ICollection cx && cx.Count == 0) || (y is ICollection cy && cy.Count == 0);
        if (x is IDictionary dx && y is IDictionary dy)
            return dx.Count == dy.Count && dx.Keys.Cast<object>().All(k => dy.Contains(k) && SameValue(dx[k], dy[k]));
        if (x is IEnumerable ex && y is IEnumerable ey && !(x is string))
        {
            var lx = ex.Cast<object>().ToList(); var ly = ey.Cast<object>().ToList();
            if (x.GetType().Name.StartsWith("HashSet")) return lx.Count == ly.Count && lx.All(i => ly.Contains(i));
            return lx.Count == ly.Count && lx.Zip(ly, SameValue).All(v => v);
        }
        if (x is UnitTrait tx && y is UnitTrait ty) return tx.Id == ty.Id && SameValue(tx.Params, ty.Params);
        return Equals(x, y);
    }
}
