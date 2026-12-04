using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

static partial class Program
{
    static TerrainBlock Block(float minX, float minZ, float maxX, float maxZ, float h)
    {
        return new TerrainBlock { Id = "b", MinX = minX, MinZ = minZ, MaxX = maxX, MaxZ = maxZ, Height = h };
    }

    /// <summary>The CombatTest arena's raised ground (keep in step with CombatTestSceneBuilder).</summary>
    static TerrainMap ArenaTerrain()
    {
        var t = new TerrainMap();
        t.Blocks.Add(Block(-16, -5, -10, 5, 1.2f)); t.Blocks.Add(Block(-16, -2, -13, 2, 2.4f));
        t.Blocks.Add(Block(10, -5, 16, 5, 1.2f)); t.Blocks.Add(Block(13, -2, 16, 2, 2.4f));
        t.Blocks.Add(Block(-8.5f, -13.5f, -3.5f, -10, 1.2f)); t.Blocks.Add(Block(3.5f, 10, 8.5f, 13.5f, 1.2f));
        t.Blocks.Add(Block(9, -12, 11, -10, 0.9f)); t.Blocks.Add(Block(-11, 10, -9, 12, 0.9f));
        return t;
    }

    static void ElevationTests()
    {
        Console.WriteLine("Elevation tests");

        // --- A ledge higher than the step height can't be walked up: no path onto it, and a way past goes around it. Off it: a jump down.
        {
            var p = U(brawler, "p", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 30, 30);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            st.Terrain.Blocks.Add(Block(-2, 4, 2, 8, 1.5f));
            var sim = new BattleSimulation(st, 31, enemyAI: new WaitAI());
            var path = new List<Vector3>();
            Check(!sim.PlanPath(sim.GetUnit("p"), Vector3.zero, new Vector3(0, 1.5f, 6), path), "no path up onto a 1.5m block");
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 12)) : null, 8);
            var up = sim.GetUnit("p");
            Check(!Ev(sim, EventType.Jump).Any(x => x.ActorId == "p"), "a walk past the block doesn't jump it");
            Check(up.Position.y < 0.01f && up.Position.z > 11.9f, "it goes around, and gets there (" + up.Position + ")");
            var line = ((MoveInfo)Ev(sim, EventType.MoveStarted).First(x => x.ActorId == "p").Payload).Path;
            Check(line.Count >= 3 && line.Count <= 8 && line.All(c => Math.Abs(c.x) > 1.9f || c.z < 4f || c.z > 8f), "around it in a few straight legs (" + string.Join(" ", line) + ")");

            // Off the top: one jump down, and the previews count it.
            var t = U(brawler, "p", Team.Player, 0, 6);
            var st2 = new BattleState(); st2.Units.AddRange(new[] { t, U(gunner, "e", Team.Enemy, 30, 30) });
            st2.Terrain.Blocks.Add(Block(-2, 4, 2, 8, 1.5f));
            var sim2 = new BattleSimulation(st2, 31, enemyAI: new WaitAI());
            n = 0;
            Run(sim2, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 12)) : null, 6);
            Check(Ev(sim2, EventType.Jump).Count(x => x.ActorId == "p") == 1 && sim2.GetUnit("p").Position.y < 0.01f && sim2.GetUnit("p").Position.z > 11.9f,
                "walking off the top jumps down once (" + sim2.GetUnit("p").Position + ")");
            var off = new List<Vector3> { new Vector3(0, 1.5f, 6), new Vector3(0, 0, 12) };
            Check(Math.Abs(st2.Terrain.JumpSecondsAlong(off) - TerrainMap.JumpSeconds(1.5f)) < 0.01f, "JumpSecondsAlong counts the jump down");
            Check(st2.Terrain.Drape(off).Count == 4, "Drape adds the drop (" + st2.Terrain.Drape(off).Count + " points)");
        }

        // --- A low ledge (1.2m) is walked over: straight up, across and down, without a jump.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(brawler, "p", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 30, 30) });
            st.Terrain.Blocks.Add(Block(-2, 4, 2, 8, 1.2f));
            var sim = new BattleSimulation(st, 31, enemyAI: new WaitAI());
            int n = 0; float top = 0f;
            RunTo(sim, 6f, u => u.Id == "p" && n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 12)) : UnitCommand.Idle(u.Id, 0.2f), () => top = Mathf.Max(top, sim.GetUnit("p").Position.y));
            var over = new List<Vector3> { Vector3.zero, new Vector3(0, 0, 12) };
            Check(Mathf.Abs(top - 1.2f) < 0.01f && sim.GetUnit("p").Position.y < 0.01f && sim.GetUnit("p").Position.z > 11.9f && !Ev(sim, EventType.Jump).Any(x => x.ActorId == "p") && st.Terrain.Drape(over).Count == 6,
                "a 1.2m ledge is walked over (up to " + top.ToString("0.0") + "m, then " + sim.GetUnit("p").Position + ")");
            Check((sim.Paths.ClampDash(Vector3.zero, new Vector3(0, 0, 6)) - new Vector3(0, 1.2f, 6)).magnitude < 0.01f && sim.ClampShove(Vector3.zero, new Vector3(0, 0, 6)).z < 4f, "a dash goes up onto it, a shove stops at its face");
        }

        // --- Stairs and ramps of any height are walked up: it is each step that counts.
        {
            var st = new BattleState(); st.Units.AddRange(new[] { U(brawler, "p", Team.Player, 0, 0), U(gunner, "e", Team.Enemy, 30, 30) });
            for (int i = 0; i < 4; i++) st.Terrain.Blocks.Add(Block(-2, 4 + i, 2, 12, 0.45f * (i + 1)));
            var sim = new BattleSimulation(st, 31, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 1.8f, 10)) : null, 6);
            Check(Math.Abs(sim.GetUnit("p").Position.y - 1.8f) < 0.01f && !Ev(sim, EventType.Jump).Any(x => x.ActorId == "p"), "stairs of 0.45m lead 1.8m up without a jump (" + sim.GetUnit("p").Position + ")");
        }

        // --- Hit mid-jump: knocked out of the air (no dodging while airborne), falls back down, stunned, takes fall damage.
        {
            var p = U(brawler, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var e = U(gunner, "e", Team.Enemy, 0, -10);
            var zap = Fake.Make<ActionDefinition>();
            zap.Id = "zap"; zap.Range = 50f; zap.IsRanged = true; zap.Windup = 0f; zap.Recovery = 5f; zap.Damage = 5f; zap.BaseAccuracy = 1f; zap.StunDuration = 0f;
            e.Actions.Insert(0, zap);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            st.Terrain.Blocks.Add(Block(-2, -2, 2, 2, 1.5f));
            bool fired = false;
            var sim = new BattleSimulation(st, 32, enemyAI: new FuncAI((s, u) =>
            {
                if (!fired && s.GetUnit("p").IsJumping) { fired = true; return UnitCommand.UseAction(u.Id, zap, "p"); }
                return UnitCommand.Wait(u.Id, 0.025f);
            }));
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 6)) : null, 20);
            var fall = Ev(sim, EventType.Fall).FirstOrDefault(x => x.TargetId == "p");
            Check(fired, "the enemy fired while the unit was jumping");
            Check(fall.TargetId == "p" && ((FallInfo)fall.Payload).FromJump && fall.ActorId == "e", "knocked out of the jump, credited to the shooter");
            Check(!Ev(sim, EventType.Dodge).Any(x => x.TargetId == "p"), "couldn't dodge in mid-air (dodge 100% on the ground)");
            var landing = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "p" && ((DamageInfo)x.Payload).ActionId == "fall");
            Check(landing.TargetId == "p", "took fall damage on landing");
            if (fall.TargetId == "p" && landing.TargetId == "p")
            {
                var fi = (FallInfo)fall.Payload;
                Check(Math.Abs(landing.SimTime - (fall.SimTime + fi.Duration)) < 0.03f, "landing comes when the fall ends");
                var stun = Ev(sim, EventType.Stun).First(x => x.TargetId == "p" && x.SimTime >= fall.SimTime - 1e-4f);
                Check(Math.Abs(((StunInfo)stun.Payload).Duration - (fi.Duration + sim.Rules.FallLandingSeconds)) < 0.01f, "stunned through the fall (" + ((StunInfo)stun.Payload).Duration.ToString("0.00") + "s)");
                Check(Math.Abs(((DamageInfo)landing.Payload).Amount - (sim.Rules.FallDamageBase + sim.Rules.FallDamagePerMeter * fi.Height)) < 0.01f,
                    "fall damage = base + per meter * " + fi.Height.ToString("0.00") + "m");
            }
            Check(sim.GetUnit("p").Position.y < 0.01f && sim.GetUnit("p").Position.z > 1.5f, "fell down to the low side (" + sim.GetUnit("p").Position + ")");
        }

        // --- Bash off a ledge: a fall with stun and fall damage. Bash into the face of higher ground: a wall hit.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var b = U(brawler, "b", Team.Enemy, 0, 1.6f); b.BaseDodge = 0f; b.Block = 0f; b.MaxHealth = b.Health = 999f;
            var st = new BattleState(); st.Units.AddRange(new[] { t, b });
            st.Terrain.Blocks.Add(Block(-5, -5, 5, 2.5f, 1.2f));
            var sim = new BattleSimulation(st, 93, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "bash"), new Vector3(0, 0, 3)) : UnitCommand.Wait(u.Id, 5f), 4);
            var fall = Ev(sim, EventType.Fall).FirstOrDefault(x => x.TargetId == "b");
            Check(fall.TargetId == "b" && !((FallInfo)fall.Payload).FromJump && fall.ActorId == "t", "shoved off the ledge: a fall credited to the Tank");
            Check(Ev(sim, EventType.Damage).Any(x => x.TargetId == "b" && ((DamageInfo)x.Payload).ActionId == "fall"), "took fall damage");
            Check(sim.GetUnit("b").Position.y < 0.01f && sim.GetUnit("b").Position.z > 4f, "landed on the ground below (" + sim.GetUnit("b").Position + ")");
            Check(Ev(sim, EventType.Damage).Where(x => x.TargetId == "b").Count(x => ((DamageInfo)x.Payload).ActionId == "bash") == 1, "the bash itself hit once");

            var t2 = U(squad.Tank, "t", Team.Player, 0, 0);
            var b2 = U(brawler, "b", Team.Enemy, 0, 1.6f); b2.BaseDodge = 0f; b2.Block = 0f; b2.MaxHealth = b2.Health = 999f;
            var st2 = new BattleState(); st2.Units.AddRange(new[] { t2, b2 });
            st2.Terrain.Blocks.Add(Block(-5, 3f, 5, 8, 1.2f));
            var sim2 = new BattleSimulation(st2, 93, enemyAI: new WaitAI());
            n = 0;
            Run(sim2, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "bash"), new Vector3(0, 0, 3)) : UnitCommand.Wait(u.Id, 5f), 4);
            Check(sim2.GetUnit("b").Position.y < 0.01f && sim2.GetUnit("b").Position.z < 3f, "can't be shoved up onto higher ground (" + sim2.GetUnit("b").Position + ")");
            Check(Ev(sim2, EventType.Stun).Any(x => x.TargetId == "b" && Math.Abs(((StunInfo)x.Payload).Duration - 1.2f) < 0.01f), "the ledge face counts as a wall: double stun");
        }

        // --- High ground: ranged attacks from above get the bonus, melee and attacks from below don't. Dashes can't climb.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var g = U(gunner, "g", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { s, g });
            st.Terrain.Blocks.Add(Block(-2, -2, 2, 2, 1.2f));
            var sim = new BattleSimulation(st, 34, enemyAI: new WaitAI());
            var su = sim.GetUnit("s"); var gu = sim.GetUnit("g");
            Check(Math.Abs(su.Position.y - 1.2f) < 0.01f, "a unit placed on raised ground starts on top of it");
            Check(Math.Abs(sim.HeightAccuracyBonus(su, gu, A(su, "snipe")) - sim.Rules.HighGroundAccuracyBonus) < 1e-4f, "shooting down: +" + (sim.Rules.HighGroundAccuracyBonus * 100f).ToString("0") + "% hit");
            Check(sim.HeightAccuracyBonus(gu, su, rifle) == 0f, "shooting up: no bonus");
            Check(sim.HeightAccuracyBonus(su, gu, heavy) == 0f, "melee: no bonus");
            Vector3 dash = sim.DashDestination(gu, new Vector3(0, 0, 0));
            Check(dash.z > 2f + 0.3f && dash.y < 0.01f, "a dash toward higher ground stops at its foot (z=" + dash.z.ToString("0.00") + ")");
            Vector3 off = sim.DashDestination(su, new Vector3(0, 0, 3));
            Check(off.z > 2.9f && off.y < 0.01f, "a dash off the top drops to the ground (" + off + ")");
        }
    }
}
