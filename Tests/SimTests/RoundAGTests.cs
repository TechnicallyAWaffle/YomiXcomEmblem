using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAGTests()
    {
        Console.WriteLine("\nRound AG: Baneful Domain's follow-up, Joyous Dance always dashes, Imprint copies at random with a growing cooldown, catching the squad up");

        // --- Baneful Domain: its follow-up is open only while its zone is up, aimed at the zone, and within reach even from far off.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 10));
            p = sim.GetUnit("p");
            var bd = A(p, "baneful_domain");
            var b = ActionBehaviors.Get(bd.BehaviorId);
            bool closedBefore = !b.FollowupOpen(sim, p, bd);
            RunTo(sim, 1.2f, Script(UnitCommand.UseActionAt("p", bd, new Vector3(0, 0, 10))));
            p = sim.GetUnit("p");
            bool open = b.FollowupOpen(sim, p, bd);
            Vector3 at = b.FollowupPoint(sim, p, bd, p.Position);
            Vector3 far = b.FollowupPoint(sim, p, bd, new Vector3(0, 0, -30));
            Check(closedBefore && open && FlatD(at, new Vector3(0, 0, 10)) < 0.01f && FlatD(far, new Vector3(0, 0, -30)) <= p.ActionStat(bd, ActionStat.Range),
                "Baneful Domain: no follow-up before a zone; with one up it is open, aimed at the zone, and from 40m off the aim stays in range");
            RunTo(sim, 3f, Script(UnitCommand.UseActionAt("p", bd, b.FollowupPoint(sim, p, bd, p.Position))));
            Check(EvAF(sim, EventType.AuraStarted).Count() == 2 && !EvAF(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "p"), "Baneful Domain: an order at that point renews the same zone");
            RunTo(sim, 8f, u => UnitCommand.Wait(u.Id, 0.3f));
            Check(!b.FollowupOpen(sim, sim.GetUnit("p"), bd), "Baneful Domain: once the zone is gone, it is aimed as usual again");
        }

        // --- Joyous Dance: a dash lasting the whole windup, even when where it stands is already the safest spot; the attack lands.
        {
            int dashes = 0, tries = 0; float worst = 0f; bool zapped = true;
            foreach (var targetZ in new[] { 8f, 1.5f })
            {
                var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
                var units = new List<Unit> { d, Dummy("t", Team.Enemy, 0, targetZ, 2000f) };
                // Ringed by enemies at the edge of its dash: nowhere is clearly safer than the middle.
                if (targetZ < 2f) for (int i = 0; i < 8; i++) units.Add(Dummy("r" + i, Team.Enemy, 5f * Mathf.Cos(i * Mathf.PI / 4f), 5f * Mathf.Sin(i * Mathf.PI / 4f), 2000f));
                var sim = DSim(units.ToArray());
                int n = 0;
                RunAll(sim, u =>
                {
                    if (u.Id != "d") return UnitCommand.Wait(u.Id, 0.3f);
                    n++;
                    if (n == 1) return UnitCommand.UseAction(u.Id, A(u, "festival_of_colors"), "d");
                    if (n == 2) return UnitCommand.UseAction(u.Id, A(u, "joyous_dance"), "t");
                    return UnitCommand.Wait(u.Id, 0.5f);
                }, 8);
                tries++;
                var start = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "d" && ((ActionStartedInfo)x.Payload).ActionId == "joyous_dance").ToList();
                var dash = EvAF(sim, EventType.Dash).Where(x => start.Count > 0 && x.ActorId == "d" && Mathf.Abs(x.SimTime - start[0].SimTime) < 0.03f).ToList();
                if (dash.Count > 0 && start.Count > 0)
                {
                    dashes++;
                    worst = Mathf.Max(worst, Mathf.Abs(((DashInfo)dash[0].Payload).Duration - ((ActionStartedInfo)start[0].Payload).Windup));
                }
                zapped &= EvAF(sim, EventType.Damage).Any(x => x.ActorId == "d" && x.TargetId == "t" && ((DamageInfo)x.Payload).ActionId == "joyous_dance");
            }
            Check(dashes == tries && worst < 0.03f && zapped, "Joyous Dance: dashed " + dashes + " of " + tries + " times (even ringed in), each dash as long as the windup (off by " + worst.ToString("0.000") + "s), and the attack landed");
        }

        // --- Imprint: a random ability of the target's loadout, used or not; +0.25s cooldown per use.
        {
            var seen = new HashSet<string>();
            bool fromLoadout = true;
            for (int seed = 0; seed < 12; seed++)
            {
                var a = U(enemies.Alio, "a", Team.Rogue, 0, 0); var f = U(squad.Tank, "f", Team.Player, 0, 5);
                var st = new BattleState(); st.Units.Add(a); st.Units.Add(f);
                var sim = new BattleSimulation(st, 900 + seed, enemyAI: new ScriptAI()) { HoldVictory = true };
                a = sim.GetUnit("a"); f = sim.GetUnit("f");
                string why;
                var imprint = A(a, "imprint_upon_itself");
                bool ready = imprint.BehaviorId == "imprint" && ActionBehaviors.Get("imprint").CanStart(sim, a, UnitCommand.UseAction("a", imprint, "f"), out why);
                DeliveranceParts.Imprint(sim, a, f, imprint, 0f, 0f, 0f, 0.25f);
                var got = a.Imprinted.FirstOrDefault();
                if (got != null) seen.Add(got);
                fromLoadout &= ready && got != null && f.Actions.Any(x => x.Id == got && DeliveranceParts.Copyable(x));
            }
            Check(fromLoadout && seen.Count >= 3, "Imprint: copies from the loadout of a unit that has used nothing; " + seen.Count + " different abilities over 12 seeds (" + string.Join(", ", seen) + ")");

            var alio = U(enemies.Alio, "a", Team.Rogue, 0, 0);
            var t = U(squad.Tank, "f", Team.Player, 0, 5);
            var s2 = DSim(alio, t);
            alio = s2.GetUnit("a");
            var imp = A(alio, "imprint_upon_itself");
            float baseCd = alio.ActionStat(imp, ActionStat.Cooldown);
            var used = new List<float>();
            s2.Triggers.Subscribe(TriggerType.ActionResolved, c => { if (c.Subject.Id == "a" && c.Action == imp) used.Add(c.Sim.Now); });
            Func<Unit, UnitCommand> go = u =>
            {
                string why;
                if (u.Id == "a" && s2.CanUse(u, imp, s2.GetUnit("f"), out why)) return UnitCommand.UseAction("a", imp, "f");
                return UnitCommand.Wait(u.Id, 0.05f);
            };
            RunTo(s2, 6f, go);
            float afterThree = baseCd + 3 * 0.25f;
            var cooldowns = new List<float>();
            float now = s2.GetUnit("a").ActionStat(imp, ActionStat.Cooldown);
            Check(Mathf.Abs(baseCd - imp.Cooldown) < 0.001f && used.Count >= 3 && Mathf.Abs(now - (baseCd + used.Count * 0.25f)) < 0.001f && now >= afterThree - 0.001f,
                "Imprint: cooldown " + baseCd + "s, +0.25s per use: " + now + "s after " + used.Count + " uses");
        }

        // --- Catching up: tops a member up to the mission's Etchings and points, spent on random abilities; targeted Etchings go on abilities it has.
        {
            var classes = new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm };
            foreach (var c in classes) c.Id = c.DisplayName;
            var config = TestProgression(classes);
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 5);
            var rng = new System.Random(3);
            bool counts = true, targets = true, again = true, spent = true;
            for (int i = 0; i < roster.Members.Count; i++)
            {
                var m = roster.Members[i]; var def = classes[i];
                int starters = m.Unlocked.Count;
                Progression.CatchUp(m, def, config, 300, rng);
                counts &= m.Etchings.Count > 0 && m.Unlocked.Count > starters;
                foreach (var p in m.Etchings)
                {
                    var e = config.Etching(p.Id);
                    if (e.Scope != EtchingScope.Unit) targets &= Progression.Abilities(m, def).Exists(a => a.Id == p.ActionId) && (e.Scope == EtchingScope.OneAbility || Progression.Abilities(m, def).Exists(a => a.Id == p.SecondActionId && a.Id != p.ActionId));
                    else targets &= string.IsNullOrEmpty(p.ActionId);
                }
                int free = Progression.MaxGrasp(m, config) - Progression.UsedGrasp(m);
                spent &= Progression.MaxGrasp(m, config) == 300 && free >= 0 && free < Math.Max(config.EtchingGrasp, Progression.AbilityPrice(m, config)) + 1
                         && (free < config.EtchingGrasp || !config.Etchings.Exists(e => Progression.CanBeEtched(m, def, e)));
                int unlocked = m.Unlocked.Count, etch = m.Etchings.Count;
                var second = Progression.CatchUp(m, def, config, 300, rng);
                again &= second.Key == 0 && second.Value == 0 && m.Unlocked.Count == unlocked && m.Etchings.Count == etch;
            }
            Check(counts, "Catch up: every member spends the mission's 300 Grasp on Etchings and new abilities");
            Check(targets, "Catch up: targeted Etchings sit on abilities the member has, the rest on none");
            Check(spent, "Catch up: the Grasp is spent until nothing more fits, never over");
            Check(again, "Catch up: pressing it again adds nothing");
        }
    }
}
