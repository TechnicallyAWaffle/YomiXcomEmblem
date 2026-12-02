using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static IEnumerable<UnitDefinition> SquadClasses() { return new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm, squad.Strategist, squad.Duelist }; }

    static IEnumerable<ActionDefinition> ClassActions(UnitDefinition cls)
    {
        var u = U(cls, "c", Team.Player, 0, 0);
        return u.Actions.Where(a => a != null && !a.InnatePassive && a.BehaviorId != "block").Distinct();
    }

    /// <summary>Cast 'def' from the origin at an enemy dummy 4m ahead (or its point, or self, or an ally); total damage the
    /// caster and anything it summoned dealt to enemies. 'mods': extra modifiers on the caster.</summary>
    static float DamageOf(UnitDefinition cls, ActionDefinition def, List<ActionModifier> mods, out string note, float enemyAt = 4f)
    {
        var sim = DSim(U(cls, "c", Team.Player, 0, 0), U(squad.Melee, "ally", Team.Player, -1.5f, 0f), Dummy("e", Team.Enemy, 0f, enemyAt, 50000f), Dummy("e2", Team.Enemy, 1.2f, enemyAt + 0.8f, 50000f));
        var c = sim.GetUnit("c"); c.Strain = 0f; c.StrainRecoveryPerSecond = 0f;
        if (mods != null) c.GrowthActionModifiers.AddRange(mods);
        foreach (var d in new[] { "e", "e2" }) sim.GetUnit(d).BaseDodge = 0f;
        var own = c.Actions.First(a => a.Id == def.Id);
        UnitCommand cmd;
        switch (own.Targeting)
        {
            case TargetType.Position: cmd = UnitCommand.UseActionAt("c", own, new Vector3(0f, 0f, enemyAt)); break;
            case TargetType.Self: case TargetType.None: cmd = UnitCommand.UseAction("c", own, "c"); break;
            case TargetType.Ally: cmd = UnitCommand.UseAction("c", own, "ally"); break;
            default: cmd = UnitCommand.UseAction("c", own, "e"); break;
        }
        RunTo(sim, 9f, ThenIdle(cmd));
        var started = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "c" && ((ActionStartedInfo)x.Payload).ActionId == own.Id);
        var dmg = Ev(sim, EventType.Damage).Where(x => (x.TargetId == "e" || x.TargetId == "e2") && x.ActorId != null && (x.ActorId == "c" || x.ActorId.Contains("_summon_")));
        var ids = dmg.Select(x => ((DamageInfo)x.Payload).ActionId ?? "?").Distinct();
        note = (started ? "" : "NOT STARTED ") + string.Join(",", ids);
        return dmg.Sum(x => ((DamageInfo)x.Payload).Amount);
    }

    static void ProbeEtch()
    {
        foreach (var cls in SquadClasses())
            foreach (var def in ClassActions(cls))
            {
                try
                {
                    string n1, n2;
                    float plain = DamageOf(cls, def, null, out n1);
                    float boosted = DamageOf(cls, def, new List<ActionModifier> { new ActionModifier(def.Id, ActionStat.Damage, ModOp.Multiply, 1.3f) }, out n2);
                    bool has = Stats.Has(def, ActionStat.Damage);
                    string ratio = plain > 0.01f ? (boosted / plain).ToString("0.00") : "-";
                    string flag = plain > 0.01f && !has ? "  <<< DEALS DAMAGE, NOT ETCHABLE" : plain > 0.01f && Mathf.Abs(boosted / plain - 1.3f) > 0.05f ? "  <<< x1.3 NOT APPLIED FULLY" : "";
                    Console.WriteLine("DMG " + cls.DisplayName + " " + def.Id + ": field " + def.Damage + " has " + has + " dealt " + plain.ToString("0.0") + " x" + ratio + " [" + n1 + "]" + flag);
                }
                catch (Exception ex) { Console.WriteLine("DMG " + cls.DisplayName + " " + def.Id + ": EXCEPTION " + ex.Message); }
            }
    }

    /// <summary>Range: with +50% range, is a target at 1.25x its base range reached from where the caster stands?</summary>
    static void ProbeRange()
    {
        foreach (var cls in SquadClasses())
            foreach (var def in ClassActions(cls))
            {
                if (!Stats.Has(def, ActionStat.Range) || def.BehaviorId == "dash") continue;
                try
                {
                    float far = def.Range * 1.25f;
                    var sim = DSim(U(cls, "c", Team.Player, 0, 0), U(squad.Melee, "ally", Team.Player, 0f, far), Dummy("e", Team.Enemy, 0f, far, 50000f));
                    var c = sim.GetUnit("c"); c.Strain = 0f;
                    c.GrowthActionModifiers.Add(new ActionModifier(def.Id, ActionStat.Range, ModOp.Multiply, 1.5f));
                    var own = c.Actions.First(a => a.Id == def.Id);
                    var aimAt = new Vector3(0f, 0f, far);
                    UnitCommand cmd = own.Targeting == TargetType.Position ? UnitCommand.UseActionAt("c", own, aimAt)
                                    : UnitCommand.UseAction("c", own, own.Targeting == TargetType.Ally ? "ally" : "e");
                    string why;
                    bool canNow = own.Targeting == TargetType.Position ? true : sim.CanUse(c, own, sim.GetUnit(own.Targeting == TargetType.Ally ? "ally" : "e"), out why);
                    RunTo(sim, 6f, ThenIdle(cmd));
                    bool started = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "c" && ((ActionStartedInfo)x.Payload).ActionId == own.Id);
                    bool walked = Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "c");
                    string refused = null;
                    string res = !started ? "NEVER STARTED" + (refused != null ? " (" + refused + ")" : "") : walked ? "WALKED FIRST" : "from where it stood";
                    var cpos = c.Position; cpos.y = 0f;
                    string extra = def.BehaviorId == "stride" ? " landed " + cpos.magnitude.ToString("0.0") + "m of " + far.ToString("0.0") : "";
                    Console.WriteLine("RANGE " + cls.DisplayName + " " + def.Id + " (" + own.Targeting + ", base " + def.Range + " -> " + c.RangeOf(own).ToString("0.0") + ", at " + far.ToString("0.0") + "): " + res + extra + (!started || walked ? "  <<<" : ""));
                }
                catch (Exception ex) { Console.WriteLine("RANGE " + cls.DisplayName + " " + def.Id + ": EXCEPTION " + ex.Message); }
            }
    }
}
