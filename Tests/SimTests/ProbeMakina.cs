using System;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Probe: every ally-targeted squad ability, used on The Monolith: refused, or what it did.</summary>
    static void ProbeMakina()
    {
        foreach (var cls in new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Strategist, squad.Duelist })
            foreach (var def in cls.Actions.Where(a => a != null && (a.Targeting == TargetType.Ally || a.Targeting == TargetType.AnyUnit)))
            {
                var sim = DSim(U(squad.Strategist, "s", Team.Player, -3f, 0), U(cls, "c", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
                RunTo(sim, 1.6f, ThenIdle(UnitCommand.UseActionAt("s", A(sim.GetUnit("s"), "termouls_monolith"), new Vector3(0, 0, 4f))));
                var m = Makina(sim, "The Monolith");
                var c = sim.GetUnit("c");
                c.Strain = 0f;
                string why;
                bool ok = sim.CanUse(c, def, m, out why);
                int before = sim.Timeline.Events.Count;
                if (ok) RunTo(sim, sim.Now + 2.5f, ThenIdle(UnitCommand.UseAction("c", def, m.Id)));
                var evs = sim.Timeline.Events.Skip(before).Where(x => x.TargetId == m.Id && (x.Type == EventType.StatusApplied || x.Type == EventType.Heal || x.Type == EventType.Dash || x.Type == EventType.Damage)).Select(x => x.Type + (x.Payload is string ? ":" + x.Payload : "")).Distinct();
                var interrupted = sim.Timeline.Events.Skip(before).Where(x => x.ActorId == "c" && x.Type == EventType.ActionInterrupted).Select(x => ((InterruptInfo)x.Payload).Reason);
                Console.WriteLine("PROBE " + cls.DisplayName + " " + def.Id + ": " + (ok ? "used -> " + string.Join(", ", evs) + (interrupted.Any() ? " interrupted " + string.Join(",", interrupted) : "") : "refused (" + why + ")"));
            }
    }
}

static partial class Program
{
    /// <summary>Probe: every free-aimable squad ability, aimed at a unit in front: crash, hit, or nothing.</summary>
    static void ProbeFreeAim()
    {
        foreach (var cls in new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Strategist, squad.Duelist })
            foreach (var def in cls.Actions.Where(a => a != null && BattleSimulation.CanFreeAim(a)))
            {
                string result;
                try
                {
                    var sim = DSim(U(cls, "c", Team.Player, 0, 0), U(squad.Melee, "ally", Team.Player, 0.5f, 2.5f), Dummy("e", Team.Enemy, -0.5f, 2.5f, 5000f));
                    var c = sim.GetUnit("c"); c.Strain = 0f;
                    int before = sim.Timeline.Events.Count;
                    RunTo(sim, 3f, ThenIdle(UnitCommand.UseActionToward("c", def, new Vector3(0, 0, 6f))));
                    var mine = sim.Timeline.Events.Skip(before).Where(x => x.ActorId == "c").ToList();
                    bool started = mine.Any(x => x.Type == EventType.ActionStarted && ((ActionStartedInfo)x.Payload).ActionId == def.Id);
                    var touched = sim.Timeline.Events.Skip(before).Where(x => (x.TargetId == "e" || x.TargetId == "ally") && x.ActorId == "c").Select(x => x.TargetId).Distinct();
                    var cut = mine.Where(x => x.Type == EventType.ActionInterrupted).Select(x => ((InterruptInfo)x.Payload).Reason); result = started ? "ok -> " + string.Join(",", touched) + (cut.Any() ? " interrupted " + string.Join(",", cut) : "") + " range " + c.RangeOf(def).ToString("0.0") : "not started";
                }
                catch (Exception ex) { result = "EXCEPTION " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace.Split('\n')[0]; }
                Console.WriteLine("FREEAIM " + cls.DisplayName + " " + def.Id + ": " + result);
            }
    }
}
