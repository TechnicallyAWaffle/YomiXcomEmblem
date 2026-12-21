using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>
    /// How often each AI starts Focusing ("wait" orders) when it isn't resting off high strain: a Focus that starts below
    /// the AI's HighStrain and isn't the continuation of a rest that did. Returns that count per unit type.
    /// </summary>
    static Dictionary<string, int[]> FocusAudit(int count)
    {
        var stats = new Dictionary<string, int[]>();   // type -> { focus orders, combat focus orders, rests begun }
        float high = new BasicEnemyAI().Defaults.HighStrain;
        for (int seed = 0; seed < count; seed++)
        {
            var st = new BattleState();
            st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
            st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
            st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
            st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
            var pool = new[] { enemies.Sniper, enemies.Healer, enemies.Assassin, enemies.Skirmisher, enemies.Caster, enemies.Brutebeast };
            for (int i = 0; i < 5; i++) st.Units.Add(U(pool[(seed + i) % pool.Length], "E" + i, Team.Enemy, -6 + i * 3, 9 + (i % 2) * 3));
            if (seed % 2 == 0) st.Terrain = ArenaTerrain();
            var sim = new BattleSimulation(st, 4000 + seed, seed % 3 == 0 ? new BoxOcclusion() : null, new BoxedPaths());
            var players = new AIRouter();
            Run(sim, u => players.Decide(sim, u), 3000);

            var strain = new Dictionary<string, float>();
            var resting = new HashSet<string>();
            foreach (var e in sim.Timeline.Events)
            {
                if (e.Type == EventType.StrainChanged) { strain[e.ActorId] = ((StrainInfo)e.Payload).Total; continue; }
                if (e.Type != EventType.ActionStarted || ((ActionStartedInfo)e.Payload).Free) continue;
                var u = sim.GetUnit(e.ActorId);
                string type = u.DisplayName;
                if (!stats.ContainsKey(type)) stats[type] = new int[3];
                if (((ActionStartedInfo)e.Payload).ActionId != "wait") { resting.Remove(u.Id); continue; }
                stats[type][0]++;
                float s; strain.TryGetValue(u.Id, out s);
                if (s >= high * u.MaxStrain - 1e-3f) { if (resting.Add(u.Id)) stats[type][2]++; }
                else if (!resting.Contains(u.Id)) stats[type][1]++;
            }
        }
        return stats;
    }

    static void PrintFocusAudit(int count)
    {
        Console.WriteLine("\nFocus audit (" + count + " AI battles): focus orders / of them started in combat (low strain, no rest) / rests begun");
        foreach (var kv in FocusAudit(count).OrderBy(k => k.Key))
            Console.WriteLine(string.Format("  {0,-14} {1,6} / {2,6} / {3,4}", kv.Key, kv.Value[0], kv.Value[1], kv.Value[2]));
    }
}

static partial class Program
{
    static ActionDefinition HeavyBlow(float windup)
    {
        var d = Fake.Make<ActionDefinition>();
        d.Id = "big_blow"; d.Range = 30f; d.Windup = windup; d.Recovery = 5f; d.Damage = 10f; d.BaseAccuracy = 5f; d.StunDuration = 1f; d.Impact = ImpactType.Heavy;
        return d;
    }

    static void RoundKTests()
    {
        Console.WriteLine("\nRound K: AI Focus only in safety, Idle, Unstoppable, Unravel pierces everything");

        // --- AIs never start Focusing in combat (only to rest off high strain), and still do rest.
        {
            var stats = FocusAudit(12);
            int combat = stats.Values.Sum(v => v[1]), rests = stats.Values.Sum(v => v[2]);
            Check(combat == 0 && rests > 0, "AI: no Focus started in combat (" + combat + "), " + rests + " rests off high strain");
        }

        // --- Idle: standing still that never becomes Focus.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(gunner, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 1, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.Idle(u.Id, 0.5f), 12);
            Check(!Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "p" && ((string)x.Payload == StatusIds.ClearMind || (string)x.Payload == StatusIds.Focusing)) && sim.Now > 4f,
                "Idle: " + sim.Now.ToString("0") + "s of Idle orders never Focus");
        }

        // --- Subjugate: Unstoppable while winding up: a heavy hit and a Stutter don't stop the grab; Unravel does.
        foreach (string hitWith in new[] { "heavy", "stutter", "unravel" })
        {
            var st = new BattleState();
            st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.6f, 500f),
                                      hitWith == "stutter" ? U(squad.Paradigm, "g", Team.Enemy, 6, 0) : U(gunner, "g", Team.Enemy, 6, 0) });
            var blow = HeavyBlow(0.2f);
            bool hit = false;
            var sim = new BattleSimulation(st, 11, enemyAI: new FuncAI((sm, u) =>
            {
                if (u.Id != "g" || hit || sm.Now < 0.1f) return UnitCommand.Idle(u.Id, 0.1f);
                hit = true;
                if (hitWith == "stutter") return UnitCommand.UseAction(u.Id, A(u, "stutter"), "t");
                if (hitWith == "unravel") { var t = sm.GetUnit("t"); t.Strain = t.MaxStrain; t.LastStrainGainAt = sm.Now; }
                return UnitCommand.UseAction(u.Id, blow, "t");
            }));
            sim.GetUnit("t").BaseDodge = 0f;
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "subjugate"), "e") : UnitCommand.Wait(u.Id, 5f), 10);
            bool unstoppable = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "t" && (string)x.Payload == StatusIds.Unstoppable);
            bool interrupted = Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "t");
            bool grabbed = Ev(sim, EventType.Carry).Any(x => x.ActorId == "t");
            bool struck = hitWith == "stutter" ? Ev(sim, EventType.ActionResolved).Any(x => x.ActorId == "g" && ((ActionResolvedInfo)x.Payload).ActionId == "stutter")
                                               : Ev(sim, EventType.Damage).Any(x => x.ActorId == "g" && x.TargetId == "t");
            bool unravelled = Ev(sim, EventType.Unravel).Any(x => x.TargetId == "t");
            if (hitWith == "unravel")
                Check(unstoppable && struck && unravelled && interrupted && !grabbed, "Subjugate: Unravel still stops an Unstoppable windup");
            else
                Check(unstoppable && struck && !interrupted && grabbed, "Subjugate: Unstoppable through the windup: a " + (hitWith == "heavy" ? "heavy hit" : "Stutter") + " doesn't stop the grab");
        }

        // --- Unravel goes through a Transcended Block (which stops the hit's damage).
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(squad.Tank, "t", Team.Player, 0, 0), U(gunner, "g", Team.Enemy, 0, 6) });
            var blow = HeavyBlow(0.5f);
            bool hit = false;
            var sim = new BattleSimulation(st, 3, enemyAI: new FuncAI((sm, u) => { if (hit) return UnitCommand.Idle(u.Id, 5f); hit = true; return UnitCommand.UseAction(u.Id, blow, "t"); }));
            sim.GetUnit("t").BaseDodge = 0f;
            int n = 0;
            Run(sim, u =>
            {
                if (n++ > 0) return UnitCommand.Wait(u.Id, 5f);
                u.Strain = u.MaxStrain - 30f;   // room to pay for the guard (15 + 15) and end at max
                return UnitCommand.UseAction(u.Id, A(u, "block"), u.Id).Transcended();
            }, 8);
            var dmg = Ev(sim, EventType.Damage).FirstOrDefault(x => x.ActorId == "g");
            Check(dmg.Type == EventType.Damage && ((DamageInfo)dmg.Payload).Amount < 1e-3f && Ev(sim, EventType.Unravel).Any(x => x.TargetId == "t"),
                "Unravel: a Transcended Block stops the damage but not the Unravel");
        }
    }
}
