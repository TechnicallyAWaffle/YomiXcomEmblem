using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBITests()
    {
        Console.WriteLine("\nRound BI: Forsaken Block/Dash past max Entropy, HYSTERIA's cap and damage, follow-ups losing their target");
        var fd = squad.Forsaken;

        // --- Block and Dash (and their Transcends) at any Entropy; the cost stops at max.
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 30f, 5000f), U(squad.Melee, "m", Team.Player, 4f, 0));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
            var m = sim.GetUnit("m");
            var block = f.Actions.First(a => a.BehaviorId == "block"); var dash = f.Actions.First(a => a.BehaviorId == "dash");
            f.Strain = f.MaxStrain - 2f; m.Strain = m.MaxStrain - 2f;
            string w1 = "", w2 = "", w3 = "", w4 = "", w5;
            bool b1 = sim.CanAfford(f, block, out w1), b2 = sim.CanAfford(f, block, out w2, null, true), b3 = sim.CanAfford(f, dash, out w3), b4 = sim.CanAfford(f, dash, out w4, null, true);
            bool ok = b1 && b2 && b3 && b4;
            bool other = !sim.CanAfford(f, A(f, "measurement"), out w5) || A(f, "measurement").StrainOnSelf <= 2f;
            string wm;
            bool melee = !sim.CanAfford(m, m.Actions.First(a => a.BehaviorId == "dash"), out wm, null, true);
            Check(ok && melee, "Forsaken: Block, Dash and their Transcends usable 2 short of max Entropy (" + b1 + b2 + b3 + b4 + " " + w1 + w2 + w3 + w4 + ", cost " + sim.StrainCostOf(m, m.Actions.First(a => a.BehaviorId == "block")) + "); another class's Transcended Dash isn't (" + wm + ")");
            RunTo(sim, 0.1f, u => u.Id == "f" ? UnitCommand.UseAction("f", block, "f") : UnitCommand.Idle(u.Id, 0.1f));
            Check(f.Strain <= f.MaxStrain + 1e-4f && f.Strain >= f.MaxStrain - 1e-3f, "Forsaken: Block's Entropy past max leaves it at max (" + f.Strain.ToString("0.0") + ")");
        }

        // --- Any Composed ability can go past max: it is cast in full, then NEUROSIS comes before anything else it was to do.
        foreach (bool channelled in new[] { false, true })
        {
            var sim = DSim(U(fd, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8f, 5000f));
            var f = sim.GetUnit("f"); f.StrainRecoveryPerSecond = 0f;
            string id = channelled ? "porcupine" : "overcompute", why;
            var def = f.Actions.Concat(fd.Actions).First(a => a.Id == id);
            if (!f.Actions.Contains(def)) f.Actions.Add(def);
            float cost = def.StrainOnSelf; def.StrainOnSelf = 35f;
            f.Strain = f.MaxStrain - 5f;
            bool can = sim.CanAfford(f, def, out why);
            var use = def.Targeting == TargetType.Enemy ? UnitCommand.UseAction("f", def, "e") : def.Targeting == TargetType.Position ? UnitCommand.UseActionAt("f", def, new Vector3(0, 0, 8)) : UnitCommand.UseAction("f", def, "f");
            bool asked = false;   // for orders between the ability and NEUROSIS
            RunTo(sim, 12f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                if (!Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "f")) return use;
                if (!Ev(sim, EventType.FormChanged).Any()) asked = true;   // (it is Composed again by the end)
                return UnitCommand.Idle("f", 0.1f);
            }, () => { if (f.Strain > f.MaxStrain) asked = true; });
            var started = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "f").Select(x => ((ActionStartedInfo)x.Payload).ActionId).Take(2).ToList();
            bool cut = Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "f");
            Check(can && !cut && !asked && started.SequenceEqual(new[] { id, "neurosis" }) && Ev(sim, EventType.Damage).Any(x => x.ActorId == "f") && Ev(sim, EventType.FormChanged).Any(),
                "Forsaken: " + def.DisplayName + " (" + def.StrainOnSelf + ") 5 short of max is cast in full, then NEUROSIS (" + string.Join(", ", started) + (cut ? ", cut" : "") + (asked ? ", asked" : "") + " " + why + ")");
            def.StrainOnSelf = cost;
        }
        // ...a shove of strain from elsewhere still cuts in, and Diverged there must be room.
        {
            Unit f; string why;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            var def = f.Actions.First(a => sim.StrainCostOf(f, a) > 0f); f.Strain = f.MaxStrain - 1f;
            Check(!sim.CanAfford(f, def, out why) && why == "too much strain", "Forsaken: Diverged, " + def.DisplayName + " still needs the room (" + why + ")");
        }

        // --- HYSTERIA stops at INSANITY.
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            f.MaxHealth = f.Health = 5000f;
            ForsakenRules.AddHysteria(sim, f, 19);
            bool before = !f.HasStatus(StatusIds.Insanity);
            ForsakenRules.AddHysteria(sim, f, 1);
            int at = f.GetStatus(StatusIds.Hysteria).Stacks;
            RunTo(sim, sim.Now + 2.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            ForsakenRules.AddHysteria(sim, f, 3);
            Check(before && at == 20 && f.HasStatus(StatusIds.Insanity) && f.GetStatus(StatusIds.Hysteria).Stacks == at, "HYSTERIA: INSANITY at 20, not 19, and no more stacks after (" + at + " -> " + f.GetStatus(StatusIds.Hysteria).Stacks + ")");
        }

        // --- HYSTERIA hurts: 1 a second per stack, straight off health (its +30% Block doesn't touch it).
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            float t0 = sim.Now;
            int from = sim.Timeline.Events.Count;
            RunTo(sim, t0 + 3.05f, u => UnitCommand.Idle(u.Id, 0.1f));
            var ticks = sim.Timeline.Events.Skip(from).Where(x => x.Type == EventType.Damage && x.TargetId == "f" && ((DamageInfo)x.Payload).ActionId == StatusIds.Hysteria)
                .Select(x => ((DamageInfo)x.Payload).Amount).ToList();
            bool rising = ticks.Count >= 2 && Enumerable.Range(1, ticks.Count - 1).All(i => Mathf.Abs(ticks[i] - ticks[i - 1] - 1f) < 1e-3f);
            Check(rising && f.EffectiveBlock() >= 0.3f - 1e-3f, "HYSTERIA damage: a stack's worth more each second, unblocked (" + string.Join(", ", ticks.Select(t => t.ToString("0.#"))) + ")");
        }

        // --- Diverged, Block and Dash need room under max Entropy; the faster drain waits for INSANITY, not full HYSTERIA.
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 40f, 5000f));
            f.MaxHealth = f.Health = 5000f;
            var block = f.Actions.First(a => a.BehaviorId == "block");
            var dash = f.Actions.First(a => a.BehaviorId == "dash");
            f.Strain = f.MaxStrain - 0.5f;
            string why;
            bool blockBarred = !sim.CanAfford(f, block, out why) && why == "too much strain";
            bool dashBarred = !sim.CanAfford(f, dash, out why) && why == "too much strain";
            f.Strain = 0f;
            bool roomy = sim.CanAfford(f, block, out why) && sim.CanAfford(f, dash, out why);
            Check(blockBarred && dashBarred && roomy, "Diverged: Block and Dash can't go past max Entropy (block barred " + blockBarred + ", dash barred " + dashBarred + ", fine with room " + roomy + ")");

            var div = f.Definition.DivergeAction;
            var rules = (FormShiftBehavior)ActionBehaviors.Get(div.BehaviorId);
            f.Strain = 60f;
            ForsakenRules.AddHysteria(sim, f, 20);
            f.Statuses.RemoveAll(s => s.Id == StatusIds.Insanity);
            float s0 = f.Strain;
            sim.State.Units.Find(u => u.Id == "f").Phase = UnitPhase.Stunned;   // can't act: SHATTERED MIND waits, so no INSANITY yet
            f.PhaseEndsAt = sim.Now + 5f;
            RunTo(sim, sim.Now + 1f, u => UnitCommand.Idle(u.Id, 0.1f));
            float perSecond = s0 - f.Strain;
            Check(!f.HasStatus(StatusIds.Insanity) && Mathf.Abs(perSecond - rules.Drain(div, false)) < 1.5f, "Full HYSTERIA, not yet INSANE: the usual drain (" + perSecond.ToString("0.0") + " a second, insane " + f.HasStatus(StatusIds.Insanity) + ")");
        }

        // --- A chain follow-up (Flickershots) closes when its target becomes HIDDEN; another when it is VOIDED.
        foreach (bool voided in new[] { false, true })
        {
            var sim = DSim(U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var s = sim.GetUnit("s"); var e = sim.GetUnit("e");
            var flick = A(s, "flickershots");
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseAction("s", flick, "e")));
            bool open = s.GetStatus("flickershots_chain") != null && s.LastActionId == "flickershots";
            if (voided) sim.Voids.Begin(e, 3f, e);
            else sim.ApplyStatus(e, new StatusEffect { Id = "test_hidden", SourceId = "e", ExpiresAt = sim.Now + 3f, Flags = StatusFlags.Untargetable }, e);
            RunTo(sim, sim.Now + 0.1f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool closed = s.GetStatus("flickershots_chain") == null && s.LastActionId == null;
            RunTo(sim, sim.Now + 3.2f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool back = sim.IsTargetableBy(e, s) && !sim.IsVoided(e);
            Check(open && closed && back && s.GetStatus("flickershots_chain") == null && s.LastActionId == null,
                "Follow-ups: Flickershots' chain and re-cast close the moment its target is " + (voided ? "VOIDED" : "HIDDEN") + ", and stay closed once it is back");
        }
        // ...but not when an ally of the follow-up's user goes untargetable to the enemy (it is still the user's to target).
        {
            var sim = DSim(U(squad.Sharpshooter, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f));
            var s = sim.GetUnit("s");
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseAction("s", A(s, "flickershots"), "e")));
            sim.ApplyStatus(s, new StatusEffect { Id = "test_hidden", SourceId = "s", ExpiresAt = sim.Now + 3f, Flags = StatusFlags.Untargetable }, s);
            RunTo(sim, sim.Now + 0.1f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(s.GetStatus("flickershots_chain") != null, "Follow-ups: the user itself going HIDDEN leaves its chain open");
        }
        // --- Devour: +1 HYSTERIA each use (beyond the one a second).
        {
            Unit f;
            var sim = DivergedSim(out f, Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            int h0 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            float t0 = sim.Now; float s0 = f.Psyche.FormSeconds;
            RunTo(sim, t0 + 0.1f, u => u.Id == "f" ? UnitCommand.UseAction("f", A(f, "devour"), "e") : UnitCommand.Idle(u.Id, 0.1f));
            int h1 = f.GetStatus(StatusIds.Hysteria) != null ? f.GetStatus(StatusIds.Hysteria).Stacks : 0;
            int fromTime = Mathf.FloorToInt(s0 + 0.1f + 1e-3f);
            Check(A(f, "devour").HysteriaOnUse == 1 && h1 - h0 - fromTime == 1, "Devour: +1 HYSTERIA on use (" + h0 + " -> " + h1 + ", " + fromTime + " from time)");
        }

        // --- One-ability Etchings land on both forms: a stat change, and a granted Transcend.
        {
            var growth = new UnitGrowth();
            growth.ActionModifiers.Add(new ActionModifier("overcompute", ActionStat.Cooldown, ModOp.Multiply, 0.5f));
            growth.Transcends["overcompute"] = new GrantedTranscend { Kind = TranscendGrant.NoRecovery, Strain = 10f };
            var u = Unit.FromDefinition(fd, "f", Team.Player, Vector3.zero, null, growth);
            var comp = u.Actions.First(a => a.Id == "overcompute"); var div = comp.DivergedVersion;
            Check(Mathf.Abs(u.ActionStat(div, ActionStat.Cooldown) - div.Cooldown * 0.5f) < 1e-3f && u.CanTranscend(div) && u.GrantOf(div) == TranscendGrant.NoRecovery,
                "Etchings: one on Overcompute also halves " + div.DisplayName + "'s cooldown and gives it the Transcend");
            var known = u.KnownActions().Select(a => a.Id).ToList();
            var sim = DSim(U(fd, "f2", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 40f, 5000f));
            var f2 = sim.GetUnit("f2"); ForsakenRules.SetForm(sim, f2, true);
            Check(f2.KnownActions().Any(a => a.Id == "overcompute") && f2.KnownActions().Any(a => a.Id == div.Id), "KnownActions: while Diverged, the Composed forms are still known (for the Etchings list)");
        }
    }
}
