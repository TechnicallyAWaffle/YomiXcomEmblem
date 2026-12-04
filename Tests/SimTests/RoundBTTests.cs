using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBTTests()
    {
        Console.WriteLine("\nRound BT: charges build at action speed; follow-ups lost on anything but a walk or dash, 1.5s window; Scepter as linked abilities");

        // --- A charge builds at its user's action speed, and a speed change mid-charge changes how fast the rest builds.
        {
            var f = U(squad.Forsaken, "f", Team.Player, 0, 0); f.MaxStrain = 5000f; f.MaxHealth = f.Health = 5000f;
            var howling = f.Actions.Concat(f.Actions.Where(a => a != null && a.DivergedVersion != null).Select(a => a.DivergedVersion)).FirstOrDefault(a => a != null && a.IsCharge);
            if (howling != null && !f.Actions.Contains(howling)) f.Actions.Add(howling);
            var sim = DSim(f, Dummy("e", Team.Enemy, 0, 40, 5000f));
            f = sim.GetUnit("f"); f.CooldownReadyAt.Clear(); f.Statuses.RemoveAll(s => s.Id == StatusIds.Diverged);
            if (howling != null && howling.Form == FormLock.Diverged) sim.ApplyStatus(f, new StatusEffect { Id = StatusIds.Diverged, SourceId = "f", ExpiresAt = 999f }, f);
            float started = -1f, hasteAt = -1f, level = -1f, expected = -1f; bool hasted = false, fullEvent = false;
            for (int i = 0; i < 200 && sim.Now < 1.5f; i++)
            {
                var seg = sim.RunUntilDecision(0.05f);
                var u = sim.GetUnit("f");
                if (started < 0f && u.Phase == UnitPhase.Charging) started = u.ActiveAction.StartedAt;
                if (started >= 0f && !hasted && sim.Now >= started + 0.4f)
                {
                    hasted = true; hasteAt = sim.Now;
                    float before = sim.ChargeLevel(u);
                    sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Hastened, SourceId = "f", ExpiresAt = 999f, Modifiers = new List<Modifier> { Modifier.Mult(StatId.ActionSpeed, 2f) } }, u);
                    var spd = Ev(sim, EventType.SpeedChanged).LastOrDefault(x => x.ActorId == "f");
                    fullEvent = spd.Payload != null && Mathf.Abs(((SpeedInfo)spd.Payload).ChargeFullAt - (sim.Now + (howling.MaxChargeSeconds - before * howling.MaxChargeSeconds) / 2f)) < 0.02f;
                }
                if (hasted && level < 0f && sim.Now >= hasteAt + 0.2f && u.Phase == UnitPhase.Charging)
                {
                    level = sim.ChargeLevel(u);
                    expected = Mathf.Clamp01(((hasteAt - started) + (sim.Now - hasteAt) * 2f) / howling.MaxChargeSeconds);
                }
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    var du = sim.GetUnit(d.UnitId);
                    if (du.Id != "f") { sim.SubmitCommand(UnitCommand.Wait(du.Id, 1f)); continue; }
                    if (du.Phase == UnitPhase.Charging) sim.SubmitCommand(UnitCommand.ContinueCharge(du.Id, 0.05f));
                    else if (started < 0f) sim.SubmitCommand(UnitCommand.UseAction(du.Id, howling, du.Id));
                    else sim.SubmitCommand(UnitCommand.Wait(du.Id, 1f));
                }
            }
            Check(howling != null && level > 0f && Mathf.Abs(level - expected) < 0.03f && fullEvent,
                  "Charge (" + (howling != null ? howling.Id : "none") + "): x2 action speed 0.4s in builds the rest twice as fast (level " + level.ToString("0.000") + ", expected " + expected.ToString("0.000") + "); SpeedChanged carries the new full time " + fullEvent);
        }

        // --- Rapid Slices: its window is 1.5s after recovery; Block (another ability) loses it, a Dash doesn't.
        {
            System.Func<Func<Unit, ActionDefinition>, string> run = second =>
            {
                var m = U(squad.Melee, "m", Team.Player, 0, 0); m.MaxStrain = 5000f;
                var sim = DSim(m, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
                m = sim.GetUnit("m");
                var slices = A(m, "rapid_slices");
                int step = 0; float landed = -1f; float window = -1f; bool kept = false;
                RunTo(sim, 3f, u =>
                {
                    if (u.Id != "m") return UnitCommand.Wait(u.Id, 1f);
                    var chain = u.GetStatus(StatusIds.RapidChain);
                    if (step == 0) { step = 1; return UnitCommand.UseAction(u.Id, slices, "e"); }
                    if (step == 1)
                    {
                        step = 2;
                        window = chain != null ? chain.ExpiresAt - sim.Now : -1f;
                        var s = second(u);
                        if (s == null) return UnitCommand.Wait(u.Id, 0.3f);
                        return s.BehaviorId == "dash" ? UnitCommand.UseActionAt(u.Id, s, u.Position + new Vector3(2f, 0f, 0f)) : UnitCommand.UseAction(u.Id, s, s.Targeting == TargetType.Self || s.Targeting == TargetType.None ? u.Id : "e");
                    }
                    if (step == 2) { step = 3; kept = chain != null; }
                    return UnitCommand.Wait(u.Id, 1f);
                });
                return window.ToString("0.00") + "|" + kept;
            };
            string afterBlock = run(u => u.Actions.First(a => a.BehaviorId == "block"));
            string afterDash = run(u => u.Actions.First(a => a.BehaviorId == "dash"));
            string afterWait = run(u => null);
            Check(afterBlock.StartsWith("1.50|") && afterBlock.EndsWith("False") && afterDash.EndsWith("True") && afterWait.EndsWith("False"),
                  "Rapid Slices: window " + afterBlock.Split('|')[0] + "s once ready (1.5); after a Block kept " + afterBlock.Split('|')[1] + ", after a Dash " + afterDash.Split('|')[1] + ", after a Focus " + afterWait.Split('|')[1]);
        }

        // --- Scepter of Tyranny: three linked abilities, each at any target; the last puts the first on cooldown.
        {
            var s = U(squad.Strategist, "s", Team.Player, 0, 0); s.MaxStrain = 5000f;
            var ally = U(squad.Melee, "p", Team.Player, 3, 0);
            var sim = DSim(s, ally, Dummy("e", Team.Enemy, 0, 6, 5000f));
            s = sim.GetUnit("s");
            var tyranny = A(s, "scepter_of_tyranny"); var neglect = A(s, "scepter_of_neglect"); var insanity = A(s, "scepter_of_insanity");
            string why0; bool freshRefused = !sim.CanAfford(s, neglect, out why0);
            int step = 0; bool linkedAfter1 = false, linkedAfter2 = false, hasted = false, mad = false; float cdLeft = -1f;
            RunTo(sim, 4f, u =>
            {
                if (u.Id != "s") return UnitCommand.Wait(u.Id, 1f);
                switch (step++)
                {
                    case 0: return UnitCommand.UseActionOn(u.Id, tyranny, "e", new Vector3(2f, 0f, 6f));
                    case 1: linkedAfter1 = sim.LinkedOpenFor(u, neglect); return UnitCommand.UseAction(u.Id, neglect, "p");   // another target
                    case 2: linkedAfter2 = sim.LinkedOpenFor(u, insanity); hasted = sim.GetUnit("p").HasStatus(StatusIds.Hastened); return UnitCommand.UseAction(u.Id, insanity, "e");
                    case 3:
                        mad = sim.GetUnit("e").HasStatus(StatusIds.Madness);
                        float r; cdLeft = u.CooldownReadyAt.TryGetValue(tyranny.Id, out r) ? r - sim.Now : -1f;
                        return UnitCommand.Wait(u.Id, 1f);
                    default: return UnitCommand.Wait(u.Id, 1f);
                }
            });
            float fc = ActionBehaviors.Get("scepter").Param(insanity, "final_cooldown");
            Check(tyranny != null && neglect != null && insanity != null && freshRefused && linkedAfter1 && linkedAfter2 && hasted && mad && cdLeft > 0f && cdLeft <= fc + 1e-3f && !tyranny.IsFollowup,
                  "Scepter: Neglect only linked (" + why0 + "); Tyranny -> Neglect open " + linkedAfter1 + " -> Neglect at another unit hastes it " + hasted + " -> Insanity open " + linkedAfter2 + " -> MADNESS " + mad + "; Tyranny cooldown " + cdLeft.ToString("0.00") + "s (<= " + fc + ")");
        }
    }
}
