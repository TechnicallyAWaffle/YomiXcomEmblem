using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBDTests()
    {
        Console.WriteLine("\nRound BD: Etchings on domes and summons, Stride's range and radius");
        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        Func<UnitDefinition, string, string, string, Unit> etched = (def, id, etching, on) =>
        {
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = etching, ActionId = on ?? "" } } };
            return Unit.FromDefinition(def, id, Team.Player, Vector3.zero, null, Progression.Growth(member, config, def));
        };
        var summation = config.Etching("etching_of_summation");
        Func<UnitDefinition, string, ActionDefinition> act = (cls, id) => cls.Actions.First(a => a != null && a.Id == id);

        // --- What can take a damage Etching: a dome that hurts, and summons whose units hit.
        {
            var ok = new[] { act(squad.Paradigm, "baneful_domain"), act(squad.Strategist, "termouls_monolith"), act(squad.Strategist, "karraerms_hedron"),
                             act(squad.Strategist, "schalys_convextion"), act(squad.Paradigm, "recollections_of_self") };
            Check(ok.All(a => summation.CanEtch(a)), "Summation: goes on Baneful Domain and on every summon whose unit deals damage (" + string.Join(",", ok.Where(a => !summation.CanEtch(a)).Select(a => a.Id)) + ")");
            Check(!summation.CanEtch(act(squad.Strategist, "stride_in_unison")) && !summation.CanEtch(act(squad.Paradigm, "chronosphere")), "Summation: still not on abilities that deal no damage");
        }

        // Damage dealt to the dummies by 'caster' and anything it summoned, after using 'id'.
        Func<Unit, string, float, float> dealt = (caster, id, seconds) =>
        {
            var sim = DSim(caster, Dummy("e", Team.Enemy, 0f, 4f, 50000f), Dummy("e2", Team.Enemy, 1.2f, 4.8f, 50000f));
            var c = sim.GetUnit(caster.Id); c.Strain = 0f; c.StrainRecoveryPerSecond = 0f;
            foreach (var d in new[] { "e", "e2" }) sim.GetUnit(d).BaseDodge = 0f;
            var own = c.Actions.First(a => a.Id == id);
            var cmd = own.Targeting == TargetType.Position ? UnitCommand.UseActionAt(c.Id, own, new Vector3(0f, 0f, 4f)) : UnitCommand.UseAction(c.Id, own, own.Targeting == TargetType.Enemy ? "e" : c.Id);
            RunTo(sim, seconds, ThenIdle(cmd));
            return Ev(sim, EventType.Damage).Where(x => (x.TargetId == "e" || x.TargetId == "e2") && x.ActorId != null && (x.ActorId == c.Id || x.ActorId.Contains("_summon_")) && ((DamageInfo)x.Payload).ActionId != "fall")
                                             .Sum(x => ((DamageInfo)x.Payload).Amount);
        };

        // --- Baneful Domain: Summation on it makes its dome hurt 30% more.
        {
            float plain = dealt(U(squad.Paradigm, "p", Team.Player, 0, 0), "baneful_domain", 7f);
            float more = dealt(etched(squad.Paradigm, "p", "etching_of_summation", "baneful_domain"), "baneful_domain", 7f);
            Check(plain > 1f && Mathf.Abs(more / plain - 1.3f) < 0.02f, "Baneful Domain: Summation on it makes the dome deal x1.3 (" + plain.ToString("0.0") + " -> " + more.ToString("0.0") + ")");
        }

        // --- Summons: an Etching on the summoning ability goes on what it brings in.
        foreach (var pair in new[] { new[] { "strategist", "termouls_monolith" }, new[] { "strategist", "karraerms_hedron" }, new[] { "strategist", "schalys_convextion" }, new[] { "paradigm", "recollections_of_self" } })
        {
            var cls = pair[0] == "strategist" ? squad.Strategist : squad.Paradigm;
            float plain = dealt(U(cls, "s", Team.Player, 0, 0), pair[1], 9f);
            float more = dealt(etched(cls, "s", "etching_of_summation", pair[1]), pair[1], 9f);
            Check(plain > 1f && Mathf.Abs(more / plain - 1.3f) < 0.03f, "Summon " + pair[1] + ": Summation on it makes what it summons hit x1.3 (" + plain.ToString("0.0") + " -> " + more.ToString("0.0") + ")");
        }

        // --- Only what is etched onto the summon carries over: not the summoner's unit-wide Etchings.
        {
            var s = etched(squad.Strategist, "s", "minds_reach", null);
            var sim = DSim(s, Dummy("e", Team.Enemy, 0f, 30f, 50000f));
            s = sim.GetUnit("s"); s.Strain = 0f;
            RunTo(sim, 2f, ThenIdle(UnitCommand.UseActionAt("s", s.Actions.First(a => a.Id == "termouls_monolith"), new Vector3(0f, 0f, 4f))));
            var m = sim.State.Units.FirstOrDefault(u => u.IsMakina);
            Check(m != null && m.GrowthActionModifiers.Count == 0, "Summons: the summoner's unit-wide Etchings (The Mind's Reach) don't pass to the Makina");
            var s2 = etched(squad.Strategist, "s", "etching_of_complexity", "termouls_monolith");
            var sim2 = DSim(s2, Dummy("e", Team.Enemy, 0f, 30f, 50000f));
            s2 = sim2.GetUnit("s"); s2.Strain = 0f;
            RunTo(sim2, 2f, ThenIdle(UnitCommand.UseActionAt("s", s2.Actions.First(a => a.Id == "termouls_monolith"), new Vector3(0f, 0f, 4f))));
            var m2 = sim2.State.Units.FirstOrDefault(u => u.IsMakina);
            var crash = m2 != null ? m2.Actions.FirstOrDefault(a => a.Id == "crash_down") : null;
            Check(crash != null && Mathf.Abs(m2.ActionStat(crash, ActionStat.AreaRadius) - crash.AreaRadius * 1.5f) < 1e-3f,
                "Summons: Complexity on Termoul's Monolith gives The Monolith's Crash Down 50% more radius");
        }

        // --- Stride In Unison: its radius (who it takes along) counts as a radius, and range Etchings reach it.
        {
            var stride = act(squad.Strategist, "stride_in_unison");
            Check(Stats.Has(stride, ActionStat.AreaRadius) && Stats.Has(stride, ActionStat.Range), "Stride In Unison: has a range and a radius for Etchings to change");
            var s = etched(squad.Strategist, "s", "etching_of_complexity", "stride_in_unison");
            var own = s.Actions.First(a => a.Id == "stride_in_unison");
            float far = stride.Range * 1.4f;
            var sim = DSim(s, U(squad.Melee, "ally", Team.Player, 6.5f, 0f), Dummy("e", Team.Enemy, 40f, 40f, 5000f));
            RunTo(sim, 3f, ThenIdle(UnitCommand.UseActionAt("s", own, new Vector3(0f, 0f, far))));
            var sp = sim.GetUnit("s").Position; var ap = sim.GetUnit("ally").Position;
            Check(Mathf.Abs(new Vector2(sp.x, sp.z).magnitude - far) < 0.3f && ap.z > far - 1f,
                "Stride In Unison with Complexity: blinks 1.4x its base range, and takes an ally 6.5m away (base radius 5m) along");
        }
    }
}
