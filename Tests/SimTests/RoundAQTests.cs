using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>One order, then plain idling (not a Focus, which would start a staged follow-up over).</summary>
    static Func<Unit, UnitCommand> ThenIdle(UnitCommand cmd)
    {
        bool given = false;
        return u => { if (u.Id == cmd.UnitId && !given) { given = true; return cmd; } return UnitCommand.Idle(u.Id, 0.1f); };
    }

    static void RoundAQTests()
    {
        Console.WriteLine("\nRound AQ: Scepter's names and Focus reset, Second Mind's move, the weakpoint Etchings, the Etching reroll");

        // --- Second Mind is the Strategist's now.
        Check(squad.Strategist.Actions.Any(a => a.Id == "second_mind") && !squad.Paradigm.Actions.Any(a => a.Id == "second_mind"), "Second Mind: on the Strategist, no longer on the Paradigm User");

        // --- Scepter: each stage is an ability of its own, under its own name (linked, in the first one's slot).
        {
            var s = Unit.FromDefinition(squad.Strategist, "s", Team.Player, Vector3.zero, null, null);
            Check(new[] { "scepter_of_tyranny", "scepter_of_neglect", "scepter_of_insanity" }.All(id => s.Actions.Any(a => a.Id == id))
                  && A(s, "scepter_of_neglect").DisplayName == "Scepter of Neglect" && A(s, "scepter_of_insanity").RequiresLink && !A(s, "scepter_of_tyranny").RequiresLink,
                  "Scepter: Tyranny, Neglect and Insanity are the Strategist's, the later two only linked");
        }

        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        Func<string, string, Unit> etched = (etching, id) =>
        {
            var e = config.Etching(etching);
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = etching, ActionId = e.Scope == EtchingScope.OneAbility ? "slash" : "", GrantsTranscend = e.Grant != TranscendGrant.None } } };
            return Unit.FromDefinition(squad.Melee, id, Team.Player, Vector3.zero, null, Progression.Growth(member, config, squad.Melee));
        };

        // --- Gaps In Their Mind: the etched ability's hits open a weakpoint.
        {
            var gaps = config.Etching("gaps_in_their_mind");
            var probe = U(squad.Melee, "x", Team.Player, 0, 0);
            bool where = gaps != null && gaps.CanEtch(A(probe, "slash")) && !gaps.CanEtch(probe.Actions.First(a => a.BehaviorId == "block"));
            var sim = DSim(etched("gaps_in_their_mind", "f"), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("f", A(f, "slash"), "e")));
            int afterSlash = e.Weakpoints.Count;
            e.Weakpoints.Clear();
            StrikeFrom(sim, "f", "e", A(f, "rapid_slices"));
            Check(where && afterSlash == 1 && e.Weakpoints.Count == 0, "Gaps In Their Mind: goes on a damaging ability; the etched Slash opens 1 weakpoint on its target, its other abilities none");
        }

        // --- Brute Force: Transcended, the etched ability breaks 2 weakpoints from any side.
        {
            Func<bool, int[]> run = transcend =>
            {
                var sim = DSim(etched("brute_force", "f"), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
                var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
                sim.Weakpoints.Add(e, 1, Vector3.forward, 30f); sim.Weakpoints.Add(e, 2, Vector3.forward, 30f);   // three, none facing the Fighter... or maybe one at random
                e.Weakpoints.RemoveAll(w => sim.Weakpoints.Facing(e, f.Position) == w);
                int before = e.Weakpoints.Count;
                float cost = sim.StrainCostOf(f, A(f, "slash"), "e", transcend);
                RunTo(sim, 0.5f, Script(UnitCommand.UseAction("f", A(f, "slash"), "e").Transcended(transcend)));
                return new[] { before, e.Weakpoints.Count, Mathf.RoundToInt(cost) };
            };
            var plain = run(false); var forced = run(true);
            Check(plain[0] >= 2 && plain[1] == plain[0] && forced[1] == forced[0] - 2 && forced[2] - plain[2] == 15,
                "Brute Force: a plain Slash from the wrong side breaks none of " + plain[0] + "; Transcended (+15 strain) it breaks 2");
        }

        // --- Unwind Their Self: Transcended, 4 weakpoints for 3s on what it hits.
        {
            var sim = DSim(etched("unwind_their_self", "f"), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            float cost = sim.StrainCostOf(f, A(f, "slash"), "e", true) - sim.StrainCostOf(f, A(f, "slash"), "e", false);
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("f", A(f, "slash"), "e").Transcended()));
            bool four = e.Weakpoints.Count == 4 && e.Weakpoints.All(w => w.ExpiresAt > sim.Now + 2.5f && w.ExpiresAt < sim.Now + 3.05f);
            Check(four && Mathf.Abs(cost - 30f) < 0.01f, "Unwind Their Self: the Transcended Slash (+30 strain) opens 4 weakpoints for 3s");
        }

        // --- Sight Beyond Sight: every 1.5s, a weakpoint on the nearest enemy within 10m.
        {
            var sim = DSim(etched("sight_beyond_sight", "f"), Dummy("near", Team.Enemy, 0, 6f, 5000f), Dummy("far", Team.Enemy, 0, 14f, 5000f));
            RunTo(sim, 1.6f, u => UnitCommand.Wait(u.Id, 0.3f));
            int near = sim.GetUnit("near").Weakpoints.Count, far = sim.GetUnit("far").Weakpoints.Count;
            var sim2 = DSim(etched("sight_beyond_sight", "f"), Dummy("far", Team.Enemy, 0, 14f, 5000f));
            RunTo(sim2, 3.2f, u => UnitCommand.Wait(u.Id, 0.3f));
            Check(near == 1 && far == 0 && sim2.GetUnit("far").Weakpoints.Count == 0, "Sight Beyond Sight: after 1.5s the enemy 6m off has a weakpoint; one 14m off never does");
        }

        // --- A redraw: one member's offer swapped for new Etchings, the others' untouched.
        {
            var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
            foreach (var c in classes) c.Id = c.DisplayName;
            var cfg = TestProgression(classes); cfg.EtchingsOffered = 3;
            var catalog = Fake.Make<ContentCatalog>(); catalog.Units = classes.ToList();
            var roster = Progression.NewCampaign(classes, cfg, LoadoutStart.Default, 5);
            Progression.BeginUpgrades(roster, cfg, catalog);
            var m = roster.Members[1]; var other = roster.Members[2];
            var before = new List<string>(m.Offer); var untouched = new List<string>(other.Offer);
            Progression.RedrawEtchings(roster, m, cfg, catalog.Unit(m.Class));
            bool fresh = m.Offer.Count == before.Count && !m.Offer.Any(before.Contains) && other.Offer.SequenceEqual(untouched);
            Check(fresh, "Redraw: " + string.Join(", ", before) + " -> " + string.Join(", ", m.Offer) + "; the others' offers unchanged");
        }
    }
}
