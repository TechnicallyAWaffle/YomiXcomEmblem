using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>An ability that channels 'channel' seconds and then lands a Heavy hit (ActionDefinition.LandsAfterChannel).</summary>
    static ActionDefinition HeavyChannel(string behavior, TargetType targeting, float channel)
    {
        var d = Ability("heavy_channel", behavior, targeting, 20f, 0f, 0.5f);
        d.IsRanged = true; d.Impact = ImpactType.Heavy; d.Damage = 20f; d.StunDuration = 1f; d.Cooldown = 10f;
        d.ChannelSeconds = channel; d.LandsAfterChannel = true;
        if (targeting == TargetType.Position) { d.Shape = AreaShape.Circle; d.AreaRadius = 3f; }
        return d;
    }

    static void RoundBXTests()
    {
        Console.WriteLine("\nRound BX: abilities that land after their channel, strain relief on a heal");
        foreach (var targeting in new[] { TargetType.Enemy, TargetType.Position })
        {
            bool area = targeting == TargetType.Position;
            var def = HeavyChannel(area ? "area_attack" : "basic_attack", targeting, 1.5f);
            Func<UnitCommand> order = () => area ? UnitCommand.UseActionAt("p", def, new Vector3(0, 0, 8)) : UnitCommand.UseAction("p", def, "e");
            Func<Unit> caster = () => Made("p", Team.Player, 0, 0, 100f, null, def);

            // Runs its course: the hit lands at its end, once, and the recovery follows.
            {
                var sim = DSim(caster(), Dummy("e", Team.Enemy, 0, 8));
                bool incoming = false; float free = -1f;
                RunTo(sim, 4f, ThenIdle(order()), () =>
                {
                    if (sim.Now > 0.5f && sim.Now < 0.6f) { incoming = sim.GetUnit("p").LandingAction != null; free = sim.NextFreeAt(sim.GetUnit("p")); }
                });
                var hits = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e").ToList();
                var started = Ev(sim, EventType.ChannelStarted).ToList();
                int resolved = Ev(sim, EventType.ActionResolved).Count(x => ((ActionResolvedInfo)x.Payload).ActionId == def.Id);
                Check(started.Count == 1 && hits.Count == 1 && resolved == 1 && Mathf.Abs(hits[0].SimTime - started[0].SimTime - 1.5f) < 0.06f && Ev(sim, EventType.Stun).Any(x => x.TargetId == "e"),
                    "Heavy channel (" + def.BehaviorId + "): lands once, " + (hits.Count > 0 ? (hits[0].SimTime - started[0].SimTime).ToString("0.00") : "-") + "s in, and stuns");
                Check(incoming && Mathf.Abs(free - 2f) < 0.12f && def.ShowsHeavyChannel, "Heavy channel (" + def.BehaviorId + "): counts as an attack on its way, and its user as busy until " + free.ToString("0.00"));
            }

            // Damage breaks it: nothing lands.
            {
                var sim = DSim(caster(), Dummy("e", Team.Enemy, 0, 8));
                var tap = TestStrike(); tap.StunDuration = 0f;
                bool done = false;
                RunTo(sim, 4f, ThenIdle(order()), () =>
                {
                    if (done || sim.Now < 1f) return;
                    done = true;
                    sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = tap, TargetId = "p", IgnoreRange = true, Unerring = true }, 0f);
                });
                var ended = Ev(sim, EventType.ChannelEnded).Select(x => (ChannelInfo)x.Payload).ToList();
                Check(ended.Count == 1 && ended[0].Broken && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"), "Heavy channel (" + def.BehaviorId + "): damage breaks it and nothing lands");
            }
        }

        // A shield that soaks a Heavy hit whole keeps its holder's windup going (its stun too); one it breaks through doesn't.
        foreach (float shield in new[] { 0f, 5f, 40f })
            foreach (bool frail in new[] { false, true })
            {
                var swing = TestStrike(1f, 20f); swing.IsRanged = true; swing.InterruptedByStun = swing.InterruptedByDamage = frail;
                var blow = TestStrike(); blow.Impact = ImpactType.Heavy; blow.StunDuration = 1f;   // 10 damage
                var sim = DSim(Made("p", Team.Player, 0, 0, 100f, null, swing), Dummy("e", Team.Enemy, 0, 8));
                bool done = false;
                RunTo(sim, 3f, ThenIdle(UnitCommand.UseAction("p", swing, "e")), () =>
                {
                    if (done || sim.Now < 0.4f) return;
                    done = true;
                    var p = sim.GetUnit("p");
                    if (shield > 0f) sim.ApplyStatus(p, new StatusEffect { Id = StatusIds.Shielded, SourceId = "p", ExpiresAt = sim.Now + 5f, Shield = shield }, p);
                    sim.ScheduleStrike(new AttackEffect { Source = sim.GetUnit("e"), Definition = blow, TargetId = "p", IgnoreRange = true, Unerring = true }, 0f);
                });
                bool struck = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p"), landed = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
                Check(struck && landed == (shield > 10f), "Shield of " + shield + " against a Heavy 10 during a windup" + (frail ? " that damage and stuns break" : "") + ": " + (landed ? "it carries on" : "interrupted"));
            }

        // A heal with a negative StrainOnTarget relieves strain (Reconstruct).
        {
            var heal = Ability("mend", "heal_displace", TargetType.Ally, 10f);
            heal.Heal = 20f; heal.StrainOnTarget = -30f;
            var p = Made("p", Team.Player, 0, 0, 100f, null, heal); var a = Dummy("a", Team.Player, 0, 4);
            a.MaxStrain = 100f; a.Strain = 50f;
            var sim = DSim(p, a, Dummy("e", Team.Enemy, 0, 40));
            float drop = 0f;
            RunTo(sim, 0.5f, ThenIdle(UnitCommand.UseAction("p", heal, "a")));
            foreach (var x in Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "a")) drop = Mathf.Min(drop, ((StrainInfo)x.Payload).Amount);
            Check(Mathf.Abs(drop + 30f) < 0.01f, "Heal: its strain relief lands (" + drop + ")");
        }
    }
}
