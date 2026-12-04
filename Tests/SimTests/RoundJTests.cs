using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundJTests()
    {
        Console.WriteLine("\nRound J: Lethal Prescience, Swift Engagement, Sanctity, Chronosphere (channels), Heretic's Ascent, battle tuning");

        // --- Lethal Prescience: triple damage on a stunned target, plain damage otherwise.
        foreach (bool stunned in new[] { false, true })
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                if (stunned) { var e = s.GetUnit("e"); e.Phase = UnitPhase.Stunned; e.PhaseEndsAt = 5f; }
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "lethal_prescience"), "e") : UnitCommand.Wait(u.Id, 5f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "lethal_prescience"));
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => ((DamageInfo)x.Payload).ActionId == "lethal_prescience");
            float dealt = hit.Type == EventType.Damage ? ((DamageInfo)hit.Payload).Amount : -1f;
            Check(Math.Abs(dealt - (stunned ? 36f : 12f)) < 0.01f, "Lethal Prescience: " + dealt.ToString("0.#") + " damage on a " + (stunned ? "stunned" : "standing") + " target");
        }

        // --- Swift Engagement: 0.2s windup, 0.1s recovery, 15 strain on the user, 0.7s stun.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.4f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "swift_engagement"), "e") : UnitCommand.Wait(u.Id, 5f), 6);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "swift_engagement"));
            var start = Ev(sim, EventType.ActionStarted).First(x => ((ActionStartedInfo)x.Payload).ActionId == "swift_engagement");
            var hit = Ev(sim, EventType.Damage).First(x => ((DamageInfo)x.Payload).ActionId == "swift_engagement");
            var stun = Ev(sim, EventType.Stun).FirstOrDefault(x => x.TargetId == "e");
            var info = (ActionStartedInfo)start.Payload;
            Check(Math.Abs(info.Windup - 0.2f) < 1e-3f && Math.Abs(info.Recovery - 0.1f) < 1e-3f && Math.Abs(hit.SimTime - start.SimTime - 0.2f) < 0.03f
                  && Math.Abs(Gained(sim, "f") - 15f) < 0.01f && stun.Type == EventType.Stun && Math.Abs(((StunInfo)stun.Payload).Duration - 0.7f) < 0.03f,
                "Swift Engagement: lands 0.2s after it starts, 0.1s recovery, 15 strain, 0.7s stun");
        }

        // --- Sanctity: a shot at an ally inside the dome hits the Tank; one at an ally outside it doesn't.
        foreach (bool inside in new[] { true, false })
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState();
                st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, inside ? 1.6f : 6f, 0), U(gunner, "e", Team.Enemy, 0, 12) });
                bool shot = false;
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((sm, u) =>
                {
                    if (!shot && sm.Now >= 0.25f) { shot = true; return UnitCommand.UseAction(u.Id, u.Actions[0], "f"); }
                    return UnitCommand.Wait(u.Id, shot ? 5f : 0.25f);
                }));
                s.GetUnit("t").BaseDodge = 0f; s.GetUnit("f").BaseDodge = 0f;
                int n = 0;
                Run(s, u => u.Id == "t" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "sanctity"), u.Id) : UnitCommand.Wait(u.Id, 5f), 10);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.ActorId == "e"));
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "e");
            bool redirected = Ev(sim, EventType.HitRedirected).Any(x => x.ActorId == "t" && x.TargetId == "f");
            var dome = Ev(sim, EventType.AuraStarted).FirstOrDefault(x => x.ActorId == "t");
            Check(dome.Type == EventType.AuraStarted && hit.Type == EventType.Damage && hit.TargetId == (inside ? "t" : "f") && redirected == inside,
                "Sanctity: a shot at an ally " + (inside ? "inside the dome hits the Tank instead" : "outside the dome hits the ally") + " (hit " + hit.TargetId + ")");
        }

        // --- Sanctity: a melee strike on an ally inside the dome goes to the Tank too.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState();
                st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, -1.5f, 0), U(squad.Paradigm, "p", Team.Player, 0.5f, 0), U(squad.Melee, "m", Team.Enemy, 0.5f, 1.4f) });
                bool hitOnce = false;
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((sm, u) =>
                {
                    if (!hitOnce && sm.Now >= 0.25f) { hitOnce = true; return UnitCommand.UseAction(u.Id, A(u, "slash"), "p"); }
                    return UnitCommand.Wait(u.Id, hitOnce ? 5f : 0.25f);
                }));
                s.GetUnit("t").BaseDodge = 0f; s.GetUnit("p").BaseDodge = 0f;
                int n = 0;
                Run(s, u => u.Id == "t" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "sanctity"), u.Id) : UnitCommand.Wait(u.Id, 5f), 10);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.ActorId == "m"));
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "m");
            Check(hit.Type == EventType.Damage && hit.TargetId == "t", "Sanctity: a melee strike on an ally in the dome hits the Tank (hit " + hit.TargetId + ")");
        }

        // --- Chronosphere: a 2.5s channel slowing enemies inside 6m (not outside), no orders meanwhile, then 1s recovery.
        {
            var st = new BattleState();
            st.Units.AddRange(new[] { U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("near", Team.Enemy, 4, 0), Dummy("far", Team.Enemy, 11, 0) });
            var sim = new BattleSimulation(st, 5, enemyAI: new WaitAI());
            int n = 0;
            var asked = new List<float>();
            Run(sim, u => { asked.Add(sim.Now); return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "chronosphere"), u.Id) : UnitCommand.Wait(u.Id, 5f); }, 6);
            var start = Ev(sim, EventType.ChannelStarted).FirstOrDefault(x => x.ActorId == "p");
            var end = Ev(sim, EventType.ChannelEnded).FirstOrDefault(x => x.ActorId == "p");
            bool nearSlowed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "near" && (string)x.Payload == StatusIds.TimeSlowed);
            bool farSlowed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "far" && (string)x.Payload == StatusIds.TimeSlowed);
            var speed = Ev(sim, EventType.SpeedChanged).FirstOrDefault(x => x.ActorId == "near");
            var off = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "near" && (string)x.Payload == StatusIds.TimeSlowed);
            float secondOrder = asked.Count > 1 ? asked[1] : -1f;
            Check(start.Type == EventType.ChannelStarted && end.Type == EventType.ChannelEnded && !((ChannelInfo)end.Payload).Broken
                  && Math.Abs(start.SimTime - 0.3f) < 0.03f && Math.Abs(end.SimTime - start.SimTime - 2.5f) < 0.03f,
                "Chronosphere: channels from 0.3s for 2.5s (" + start.SimTime.ToString("0.00") + " -> " + end.SimTime.ToString("0.00") + ")");
            Check(nearSlowed && !farSlowed && speed.Type == EventType.SpeedChanged && Math.Abs(((SpeedInfo)speed.Payload).ActionSpeed - 0.5f * sim.GetUnit("near").ActionSpeed) < 1e-3f
                  && off.Type == EventType.StatusExpired && Math.Abs(off.SimTime - end.SimTime) < 0.03f,
                "Chronosphere: halves the action speed of an enemy inside the dome (not one outside), until the channel ends");
            Check(Math.Abs(secondOrder - 3.8f) < 0.05f, "Chronosphere: no orders until channel and recovery are over (asked again at " + secondOrder.ToString("0.00") + "s)");
        }

        // --- Chronosphere: a hit breaks the channel, and the slow comes off.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState();
                st.Units.AddRange(new[] { U(squad.Paradigm, "p", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 0, 5) });
                bool shot = false;
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((sm, u) =>
                {
                    if (!shot && sm.Now >= 0.5f) { shot = true; return UnitCommand.UseAction(u.Id, u.Actions[0], "p"); }
                    return UnitCommand.Wait(u.Id, shot ? 5f : 0.25f);
                }));
                s.GetUnit("p").BaseDodge = 0f;
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "chronosphere"), u.Id) : UnitCommand.Wait(u.Id, 5f), 8);
                return s;
            }, s => Ev(s, EventType.Damage).Any(x => x.ActorId == "e" && x.TargetId == "p"));
            var hit = Ev(sim, EventType.Damage).First(x => x.ActorId == "e" && x.TargetId == "p");
            var end = Ev(sim, EventType.ChannelEnded).FirstOrDefault(x => x.ActorId == "p");
            var off = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "e" && (string)x.Payload == StatusIds.TimeSlowed);
            Check(end.Type == EventType.ChannelEnded && ((ChannelInfo)end.Payload).Broken && Math.Abs(end.SimTime - hit.SimTime) < 1e-3f && off.Type == EventType.StatusExpired && Math.Abs(off.SimTime - hit.SimTime) < 1e-3f,
                "Chronosphere: a hit breaks the channel at once and the slow comes off");
        }

        // --- Heretic's Ascent: up 5m, slammed down behind the Tank 2s later for fall damage from 5m and a 0.5s stun; the Tank is unhurt.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 500f) });
                var s = new BattleSimulation(st, seed, enemyAI: new WaitAI());
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "heretics_ascent"), "e") : UnitCommand.Wait(u.Id, 5f), 10);
                return s;
            }, s => Ev(s, EventType.AerialSlam).Any());
            var slam = Ev(sim, EventType.AerialSlam).First();
            var p = (AerialSlamInfo)slam.Payload;
            var ended = Ev(sim, EventType.AerialSlamEnded).FirstOrDefault();
            var fall = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            bool tankHurt = Ev(sim, EventType.Damage).Any(x => x.TargetId == "t");
            var stun = Ev(sim, EventType.Stun).LastOrDefault(x => x.TargetId == "e");
            float peak = 0f;
            for (float t = p.Start; t <= AerialSlamPath.End(p); t += 0.05f) peak = Mathf.Max(peak, AerialSlamPath.HeldFeet(p, t).y);
            Check(ended.Type == EventType.AerialSlamEnded && !(bool)ended.Payload && Math.Abs(ended.SimTime - slam.SimTime - 2f) < 0.03f
                  && fall.Type == EventType.Damage && Math.Abs(((DamageInfo)fall.Payload).Amount - (sim.Rules.FallDamageBase + sim.Rules.FallDamagePerMeter * 5f)) < 0.01f
                  && !tankHurt && stun.Type == EventType.Stun && Math.Abs(((StunInfo)stun.Payload).Duration - 0.5f) < 0.03f,
                "Heretic's Ascent: slams 2s after the grab for " + (fall.Type == EventType.Damage ? ((DamageInfo)fall.Payload).Amount.ToString("0") : "?") + " fall damage and a 0.5s stun; the Tank is unhurt");
            var t0 = sim.GetUnit("t"); var e0 = sim.GetUnit("e");
            Check(p.Landing.z < p.CarrierStart.z - 0.5f && Math.Abs(t0.Position.z - p.CarrierStart.z) < 0.05f && peak > 5f && Math.Abs(AerialSlamPath.Carrier(p, p.Start + p.Rise).y - 5f) < 0.01f,
                "Heretic's Ascent: the Tank rises 5m and lands where it took off; the target goes over it and lands behind (z=" + p.Landing.z.ToString("0.0") + ", peak " + peak.ToString("0.0") + "m)");
            // The path joins up with where both really stand at each end.
            Check((AerialSlamPath.HeldFeet(p, p.Start) - p.HeldStart).magnitude < 1e-3f && (AerialSlamPath.HeldFeet(p, AerialSlamPath.End(p)) - p.Landing).magnitude < 1e-3f
                  && (AerialSlamPath.Carrier(p, AerialSlamPath.End(p)) - p.CarrierStart).magnitude < 1e-3f,
                "Heretic's Ascent: the flight starts where they stood and ends where they land");
        }

        // --- Heretic's Ascent: a hit on the Tank on the way up drops both, stunned, with fall damage.
        {
            var sim = FirstSeed(seed =>
            {
                var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 500f), U(gunner, "g", Team.Enemy, 8, 0) });
                bool shot = false;
                var s = new BattleSimulation(st, seed, enemyAI: new FuncAI((sm, u) =>
                {
                    if (u.Id == "g" && !shot && sm.GetUnit("t").Slam != null) { shot = true; return UnitCommand.UseAction(u.Id, u.Actions[0], "t"); }
                    return UnitCommand.Wait(u.Id, 0.1f);
                }));
                s.GetUnit("t").BaseDodge = 0f;
                int n = 0;
                Run(s, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "heretics_ascent"), "e") : UnitCommand.Wait(u.Id, 5f), 40);
                return s;
            }, s => Ev(s, EventType.AerialSlamEnded).Any(x => (bool)x.Payload), 20);
            var broke = Ev(sim, EventType.AerialSlamEnded).FirstOrDefault();
            bool tankFell = Ev(sim, EventType.Damage).Any(x => x.TargetId == "t" && ((DamageInfo)x.Payload).ActionId == "fall");
            bool targetFell = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "fall");
            bool bothFall = Ev(sim, EventType.Fall).Count(x => (x.TargetId == "t" || x.TargetId == "e") && x.SimTime == broke.SimTime) == 2;
            Check(broke.Type == EventType.AerialSlamEnded && (bool)broke.Payload && tankFell && targetFell && bothFall,
                "Heretic's Ascent: shot on the way up, both drop and take fall damage");
        }

        // --- Battle rules: a battle plays by its own copy of the rules it was made with.
        {
            var rules = new BattleRules { FallDamagePerMeter = 7f, AlertAiTargets = false };
            var sim = new BattleSimulation(new BattleState(), 1, rules: rules);
            rules.FallDamagePerMeter = 99f;   // an edit after the battle was made doesn't reach it
            var plain = new BattleSimulation(new BattleState(), 1);
            Check(Math.Abs(sim.Rules.FallDamagePerMeter - 7f) < 1e-4f && !sim.Rules.AlertAiTargets && sim.Rules.FallDamageBase == plain.Rules.FallDamageBase && plain.Rules.AlertAiTargets,
                "Battle rules: a battle takes its own copy of the rules (7/m fall damage, AI alerts off); the defaults otherwise");
        }
    }
}
