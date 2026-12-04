using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundATTests()
    {
        Console.WriteLine("\nRound AT: Crash Down's arc, Gift of Thought, the Incessant Etching");

        // --- Crash Down: up in an arc (its top most of the way there), speeding up then down; over and down onto the point, faster and faster.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            RunTo(sim, 3.2f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 8f))));
            var m = Makina(sim, "The Monolith");
            Vector3 start = m.Position, aim = new Vector3(4f, 0f, 8f);
            var crash = m.Actions.First(a => a.Id == "crash_down");
            RunTo(sim, sim.Now + 0.4f, ThenIdle(UnitCommand.UseActionAt(m.Id, crash, aim)));
            Vector3 mid = m.Position;
            RunTo(sim, sim.Now + 0.6f, u => UnitCommand.Idle(u.Id, 0.2f));
            var rise = EvAF(sim, EventType.Lift).Where(x => x.TargetId == m.Id && ((LiftInfo)x.Payload).Hover).Select(x => (LiftInfo)x.Payload).LastOrDefault();
            var fall = EvAF(sim, EventType.Dash).Where(x => x.ActorId == m.Id && ((DashInfo)x.Payload).Fall).Select(x => (DashInfo)x.Payload).LastOrDefault();
            var speeds = Enumerable.Range(0, 20).Select(i => Vector3.Distance(rise.Curve.At(i / 20f), rise.Curve.At((i + 1) / 20f))).ToList();
            bool crashes = true; for (int i = 1; i < 20; i++) crashes &= Vector3.Distance(fall.Curve.At(i / 20f), fall.Curve.At((i + 1) / 20f)) > Vector3.Distance(fall.Curve.At((i - 1) / 20f), fall.Curve.At(i / 20f));
            Check(speeds[0] < 0.5f * speeds[9] && speeds[19] < 0.5f * speeds[9] && crashes, "Crash Down: eases in and out on the way up, and faster and faster down");
            Check(FlatD(rise.To, Vector3.Lerp(start, aim, 0.75f)) < 0.05f && Mathf.Abs(rise.To.y - 5f) < 0.1f && mid.x > start.x + 0.5f && mid.x < aim.x - 0.5f && mid.y > 0.5f,
                "Crash Down: up to 5m above the point in an arc (mid-rise at x " + mid.x.ToString("0.0") + ", " + mid.y.ToString("0.0") + "m up)");
            Check((fall.From - rise.To).magnitude < 0.05f && FlatD(fall.To, aim) < 0.6f && FlatD(m.Position, aim) < 0.6f, "Crash Down: then over and down onto it");
        }

        // --- Gift of Thought: channel into an ally; HASTENED (+50% action speed) while it lasts.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 0, 5f), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var s = sim.GetUnit("s"); var f = sim.GetUnit("f");
            var gift = A(s, "gift_of_thought");
            string why = null;
            Check(s.Actions.Contains(gift) && !sim.CanUse(s, gift, s, out why), "Gift of Thought: on the Strategist, and not on yourself (" + why + ")");
            float baseSpeed = f.EffectiveActionSpeed();
            RunTo(sim, 0.5f, ThenIdle(UnitCommand.UseAction("s", gift, "f")));
            Check(f.HasStatus(StatusIds.Hastened) && Mathf.Abs(f.EffectiveActionSpeed() / baseSpeed - 1.5f) < 0.01f && sim.IsChanneling(s),
                "Gift of Thought: the ally is HASTENED (x" + (f.EffectiveActionSpeed() / baseSpeed).ToString("0.00") + " action speed) while you channel");
            float readyAt; s.CooldownReadyAt.TryGetValue("gift_of_thought", out readyAt);
            Check(readyAt > sim.Now + 9f && Mathf.Abs(s.Strain - 15f) < 1.5f, "Gift of Thought: 10s cooldown, +15 strain");
            RunTo(sim, 2.6f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(f.HasStatus(StatusIds.Hastened) && sim.IsChanneling(s), "Gift of Thought: still on 2.3s in");
            RunTo(sim, 3.0f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!f.HasStatus(StatusIds.Hastened) && !sim.IsChanneling(s), "Gift of Thought: over after 2.5s of channel");
        }
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 0, 5f), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var s = sim.GetUnit("s"); var f = sim.GetUnit("f");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("s", A(s, "gift_of_thought"), "f")));
            sim.StunUnit(s, 0.1f, sim.GetUnit("e"));
            RunTo(sim, 0.7f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!sim.IsChanneling(s) && !f.HasStatus(StatusIds.Hastened), "Gift of Thought: a stun breaks it, and the haste ends with it");
        }

        // --- Incessant: for 1.5s after the etched ability ends, it can be cast again on the same target for +25 strain,
        //     ignoring its cooldown.
        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        var incessant = config.Etching("incessant");
        {
            var probe = U(StrategistWithProbe(), "x", Team.Player, 0, 0);
            var duel = U(squad.Duelist, "y", Team.Player, 0, 0);
            Check(incessant != null && incessant.Scope == EtchingScope.OneAbility && incessant.CanEtch(A(probe, "probe_strike"))
                  && !incessant.CanEtch(A(duel, "opening_theorem")) && !incessant.CanEtch(A(duel, "conjecture")),
                "Incessant: goes on an ability with no follow-up (the probe strike), not on one with one (Opening Theorem) or one that is one (Conjecture)");
        }
        Func<Unit> etched = () =>
        {
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "incessant", ActionId = "probe_strike", GrantsFollowup = true } } };
            return Unit.FromDefinition(StrategistWithProbe(), "s", Team.Player, Vector3.zero, null, Progression.Growth(member, config, StrategistWithProbe()));
        };
        {
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = "incessant", ActionId = "probe_strike", GrantsFollowup = true } }, Unlocked = new List<string> { "probe_strike", "supersede" } };
            var others = Progression.Etchable(member, StrategistWithProbe(), incessant);
            Check(!others.Any(a => a.Id == "probe_strike") && others.Any(a => a.Id == "supersede"), "Incessant: an ability it is on can't take a second one");
        }
        {
            var sim = DSim(etched(), Dummy("e", Team.Enemy, 0, 6f, 5000f), Dummy("o", Team.Enemy, 4f, 6f, 5000f));
            var s = sim.GetUnit("s");
            var pp = A(s, "probe_strike");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("s", pp, "e")));
            float readyAt; s.CooldownReadyAt.TryGetValue("probe_strike", out readyAt);
            string why = null;
            Check(s.HasStatus(StatusIds.Incessant) && readyAt > sim.Now + 5f && sim.CanUse(s, pp, sim.GetUnit("e"), out why),
                "Incessant: once the probe strike is over, it can be cast again despite its cooldown (" + why + ")");
            float strain = s.Strain;
            float expect = sim.StrainCostOf(s, pp, "e");
            RunTo(sim, 1.3f, ThenIdle(UnitCommand.UseAction("s", pp, "o")));   // aimed elsewhere: the recast still goes at the first target
            var starts = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId == "probe_strike").ToList();
            float readyAfter; s.CooldownReadyAt.TryGetValue("probe_strike", out readyAfter);
            Check(starts.Count == 2 && starts[1].TargetId == "e" && Mathf.Abs(expect - 25f) < 0.01f && s.Strain >= strain + 24f,
                "Incessant: the recast goes at the same target (" + starts.Select(x => x.TargetId).Last() + "), for +25 strain (" + strain.ToString("0") + " -> " + s.Strain.ToString("0") + ")");
            Check(Mathf.Abs(readyAfter - readyAt) < 0.01f && !s.HasStatus(StatusIds.Incessant) && !sim.CanUse(s, pp, sim.GetUnit("e"), out why),
                "Incessant: the recast leaves the cooldown as it was and opens no window of its own (" + why + ")");
        }
        {
            var sim = DSim(etched(), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var s = sim.GetUnit("s");
            var pp = A(s, "probe_strike");
            RunTo(sim, 2.3f, ThenIdle(UnitCommand.UseAction("s", pp, "e")));
            string why = null;
            Check(!s.HasStatus(StatusIds.Incessant) && !sim.CanUse(s, pp, sim.GetUnit("e"), out why), "Incessant: the window closes after 1.5s (" + why + ")");
        }
        {
            var sim = DSim(etched(), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 0.1f, ThenIdle(UnitCommand.UseAction("s", A(s, "probe_strike"), "e")));
            typeof(BattleSimulation).GetMethod("Interrupt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(sim, new object[] { s, "test", true });
            RunTo(sim, 0.8f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!s.HasStatus(StatusIds.Incessant), "Incessant: an interrupted cast opens no recast");
        }
        {
            var plain = DSim(U(StrategistWithProbe(), "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var s = plain.GetUnit("s");
            RunTo(plain, 0.6f, ThenIdle(UnitCommand.UseAction("s", A(s, "probe_strike"), "e")));
            Check(!s.HasStatus(StatusIds.Incessant), "Incessant: no recast without it");
        }
    }
}
