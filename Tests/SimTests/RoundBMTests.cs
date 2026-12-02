using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundBMTests()
    {
        Console.WriteLine("\nRound BM: hitscan shots lock their aim 0.1s early (dodges and blinks make them miss), windup display override");

        var rifle = gunner.Actions[0];

        // --- What is hitscan: a plain ranged shot; not a projectile, a melee swing or an area.
        {
            var f = U(squad.Forsaken, "f", Team.Player, 0, 0);
            Check(ActionBehaviors.Get(rifle.BehaviorId).IsHitscan(rifle) && !ActionBehaviors.Get(A(f, "divulge").BehaviorId).IsHitscan(A(f, "divulge"))
                  && !ActionBehaviors.Get(squad.Melee.Actions[0].BehaviorId).IsHitscan(squad.Melee.Actions[0]),
                "Hitscan: the rifle shot is; a projectile (Divulge) and a melee swing aren't");
        }

        // --- Standing still: locked 0.1s before it fires, and it hits.
        {
            var sim = DSim(U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f));
            RunTo(sim, 2f, u => u.Id == "p" ? UnitCommand.UseAction("p", u.Actions[0], "e") : UnitCommand.Idle(u.Id, 0.2f));
            var lockEv = FirstEv(sim, EventType.AimLocked, x => x.ActorId == "p");
            var res = FirstEv(sim, EventType.ActionResolved, x => x.ActorId == "p");
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e") || Ev(sim, EventType.Miss).Any(x => x.TargetId == "e" && ((MissInfo)x.Payload).Reason == "miss");
            Check(lockEv != null && res != null && Mathf.Abs(res.Value.SimTime - lockEv.Value.SimTime - 0.1f) < 0.03f && hit && !Ev(sim, EventType.Miss).Any(x => ((MissInfo)x.Payload).Reason == "off_line"),
                "Lock: the aim locks 0.1s before it fires (" + (lockEv != null && res != null ? (res.Value.SimTime - lockEv.Value.SimTime).ToString("0.000") : "-") + "s); a target standing still is on the line");
        }

        // --- A dodge sidesteps the line: the shot misses (out of the line of fire).
        {
            var e = U(gunner, "e", Team.Enemy, 0, 10f); e.BaseDodge = 1f; e.MaxHealth = e.Health = 5000f;
            var sim = DSim(U(gunner, "p", Team.Player, 0, 0), e);
            RunTo(sim, 1.2f, u => u.Id == "p" ? UnitCommand.UseAction("p", u.Actions[0], "e") : UnitCommand.Idle(u.Id, 0.2f));
            var dash = FirstEv(sim, EventType.Dash, x => x.ActorId == "e");
            var miss = FirstEv(sim, EventType.Miss, x => x.TargetId == "e");
            bool across = dash != null && Mathf.Abs(((DashInfo)dash.Value.Payload).To.x - ((DashInfo)dash.Value.Payload).From.x) > 1.5f;
            Check(dash != null && across && miss != null && ((MissInfo)miss.Value.Payload).Reason == "off_line" && !Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"),
                "Dodge: it dashes across the line (" + (dash != null ? ((DashInfo)dash.Value.Payload).From.ToString("0.0") + "->" + ((DashInfo)dash.Value.Payload).To.ToString("0.0") : "none") + ") and the shot misses (" + (miss != null ? ((MissInfo)miss.Value.Payload).Reason : "-") + ")");
        }

        // --- Moving before the lock: the shot follows. A blink after it: missed.
        {
            var sim = DSim(U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f));
            var pu = sim.GetUnit("p"); var eu = sim.GetUnit("e");
            pu.Actions[0] = CloneDef(rifle); pu.Actions[0].BaseAccuracy = 1f;
            bool moved = false;
            Func<Unit, UnitCommand> shoot = u => u.Id == "p" ? UnitCommand.UseAction("p", u.Actions[0], "e") : UnitCommand.Idle(u.Id, 0.05f);
            for (int i = 0; i < 400 && !Ev(sim, EventType.ActionResolved).Any(x => x.ActorId == "p"); i++)
            {
                RunTo(sim, sim.Now + 0.025f, shoot);
                var a = pu.ActiveAction;
                if (!moved && a != null && a.ResolveAt - sim.Now < 0.3f && a.ResolveAt - sim.Now > 0.15f) { sim.TeleportUnit(eu, new Vector3(4f, 0f, 10f), eu); moved = true; }
            }
            bool hitEarly = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
            Check(moved && hitEarly, "Tracking: a target that moves before the lock is still hit");

            var sim2 = DSim(U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 10f, 5000f));
            var pu2 = sim2.GetUnit("p"); var eu2 = sim2.GetUnit("e");
            pu2.Actions[0] = CloneDef(rifle); pu2.Actions[0].BaseAccuracy = 1f;
            bool blinked = false;
            for (int i = 0; i < 400 && !Ev(sim2, EventType.ActionResolved).Any(x => x.ActorId == "p"); i++)
            {
                RunTo(sim2, sim2.Now + 0.025f, shoot);
                if (!blinked && Ev(sim2, EventType.AimLocked).Any()) { sim2.TeleportUnit(eu2, new Vector3(3f, 0f, 10f), eu2); blinked = true; }
            }
            var miss = FirstEv(sim2, EventType.Miss, x => x.TargetId == "e");
            Check(blinked && miss != null && ((MissInfo)miss.Value.Payload).Reason == "off_line" && !Ev(sim2, EventType.Damage).Any(x => x.TargetId == "e"),
                "Blink: gone off the line after the lock, the shot misses");
        }

        // --- Windup display: Auto from the impact (an attack only); Light / Heavy override it for flavour.
        {
            var d = Fake.Make<ActionDefinition>(); d.Targeting = TargetType.Self; d.Damage = 0f; d.Impact = ImpactType.Heavy;
            bool autoNone = !d.ShowsHeavyWindup;
            d.WindupDisplay = WindupDisplay.Heavy; bool forced = d.ShowsHeavyWindup;
            var h = Fake.Make<ActionDefinition>(); h.Targeting = TargetType.Enemy; h.Damage = 10f; h.Impact = ImpactType.Heavy;
            bool autoHeavy = h.ShowsHeavyWindup;
            h.WindupDisplay = WindupDisplay.Light; bool forcedLight = !h.ShowsHeavyWindup;
            Check(autoNone && forced && autoHeavy && forcedLight && h.Impact == ImpactType.Heavy,
                "Windup display: Auto shows a Heavy attack heavy and a harmless one light; Heavy / Light override it (the impact stays)");
        }
    }
}
