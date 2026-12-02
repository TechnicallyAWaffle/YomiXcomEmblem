using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A unit grown through the real Progression path from the default Etchings: (etching id, ability id or "").</summary>
    static Unit Etched(UnitDefinition def, string id, Team team, float x, float z, params string[] picks)
    {
        var config = Fake.Make<ProgressionConfig>();
        config.Etchings = ProgressionConfig.DefaultEtchings();
        var m = new RosterMember { Id = id };
        foreach (var p in picks)
        {
            var parts = p.Split(':');
            var e = config.Etching(parts[0]);
            if (e == null) throw new Exception("no etching " + parts[0]);
            string on = parts.Length > 1 ? parts[1] : "";
            m.Etchings.Add(new EtchingPick { Id = e.Id, ActionId = on, GrantsTranscend = on != "" && e.Grant != TranscendGrant.None });
        }
        return Unit.FromDefinition(def, id, team, new Vector3(x, 0f, z), null, Progression.Growth(m, config, def));
    }

    static void RoundZTests()
    {
        Console.WriteLine("\nRound Z: Flow State, Untethered, Quickness And Lethargy, Stepweaver, Avidous March, Desecrate, Instinct, Lucid Dreams");
        var plainFighter = U(squad.Melee, "x", Team.Player, 0, 0);

        // --- Flow State: a granted Transcend; Transcended, +75% dodge for 2s from the cast.
        {
            var cfg = ProgressionConfig.DefaultEtchings();
            var flow = cfg.First(e => e.Id == "flow_state");
            bool etchable = flow.CanEtch(A(plainFighter, "slash")) && !flow.CanEtch(A(plainFighter, "dash"));
            var f = Etched(squad.Melee, "f", Team.Player, 0, 0, "flow_state:slash"); f.BaseDodge = 0.1f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, Dummy("e", Team.Enemy, 0, 1.6f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float strainBefore = f.Strain, normal = sim.StrainCostOf(f, A(f, "slash"));
            float dodgeAtCast = -1f, dodgeLater = -1f;
            int n = 0;
            Run(sim, u =>
            {
                if (n == 1 && dodgeAtCast < 0f) dodgeAtCast = u.EffectiveDodge();
                if (sim.Now > 2.6f && dodgeLater < 0f) dodgeLater = u.EffectiveDodge();
                return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e").Transcended(true) : UnitCommand.Wait(u.Id, 0.5f);
            }, 20);
            var ap = Ev(sim, EventType.StatusApplied).Where(x => x.TargetId == "f" && (string)x.Payload == EtchingTraits.FlowStateStatus).Select(x => (float?)x.SimTime).FirstOrDefault();
            var ex = Ev(sim, EventType.StatusExpired).Where(x => x.ActorId == "f" && (string)x.Payload == EtchingTraits.FlowStateStatus).Select(x => (float?)x.SimTime).FirstOrDefault();
            float paid = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault(a => a > 0f);
            Check(etchable && f.CanTranscend(A(f, "slash")) && ap != null && ex != null && Math.Abs(ex.Value - ap.Value - 2f) < 0.05f && Math.Abs(paid - normal - 15f) < 0.01f,
                "Flow State: slash Transcends for +" + (paid - normal).ToString("0") + " strain; Flow State lasts " + (ex != null && ap != null ? (ex.Value - ap.Value).ToString("0.00") : "-") + "s");
            Check(dodgeAtCast >= 0.84f && Math.Abs(dodgeLater - 0.1f) < 0.01f, "Flow State: dodge " + (dodgeAtCast * 100f).ToString("0") + "% while it lasts, back to " + (dodgeLater * 100f).ToString("0") + "% after");
        }

        // --- Quickness And Lethargy: Transcended, the windup is a quarter as long and the recovery 25% longer.
        {
            var f = Etched(squad.Melee, "f", Team.Player, 0, 0, "quickness_and_lethargy:slash");
            var st = new BattleState(); st.Units.AddRange(new[] { f, Dummy("e", Team.Enemy, 0, 1.6f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ < 2 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e").Transcended(n == 2) : UnitCommand.Wait(u.Id, 0.5f), 20);
            var starts = Starts(sim, "f").ToList();
            var resolved = Ev(sim, EventType.ActionResolved).Where(x => x.ActorId == "f").Select(x => ((ActionResolvedInfo)x.Payload).Recovery).ToList();
            bool ok = starts.Count >= 2 && resolved.Count >= 2 && !starts[0].Transcended && starts[1].Transcended
                && Math.Abs(starts[1].Windup - starts[0].Windup * 0.25f) < 0.03f && Math.Abs(resolved[1] - resolved[0] * 1.25f) < 0.03f;
            Check(ok, "Quickness And Lethargy: windup " + (starts.Count > 1 ? starts[0].Windup.ToString("0.00") + " -> " + starts[1].Windup.ToString("0.00") : "-") + "s, recovery "
                + (resolved.Count > 1 ? resolved[0].ToString("0.00") + " -> " + resolved[1].ToString("0.00") : "-") + "s");
        }

        // --- Untethered To Sanity: 30% less max strain; an Unravel stuns 1s instead of 4s.
        {
            var u = Etched(squad.Melee, "u", Team.Player, 0, 0, "untethered_to_sanity");
            var st = new BattleState(); st.Units.AddRange(new[] { u, Dummy("e", Team.Enemy, 0, 20) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            sim.UnravelUnit(sim.GetUnit("u"), null); u = sim.GetUnit("u");
            var stun = Ev(sim, EventType.Stun).Where(x => x.TargetId == "u").Select(x => ((StunInfo)x.Payload).Duration).FirstOrDefault();
            Check(Math.Abs(u.MaxStrain - plainFighter.MaxStrain * 0.7f) < 0.01f && Math.Abs(stun - BattleSimulation.UnravelStunSeconds * 0.25f) < 0.01f,
                "Untethered To Sanity: max strain " + plainFighter.MaxStrain.ToString("0") + " -> " + u.MaxStrain.ToString("0") + "; Unravel stuns " + stun.ToString("0.00") + "s");
        }

        // --- Desecrate Your Being: an Unravel costs 35% max health and doesn't stun.
        {
            var u = Etched(squad.Melee, "u", Team.Player, 0, 0, "desecrate_your_being"); u.Strain = u.MaxStrain;
            var st = new BattleState(); st.Units.AddRange(new[] { u, Dummy("e", Team.Enemy, 0, 20) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float before = u.Health;
            sim.UnravelUnit(sim.GetUnit("u"), null); u = sim.GetUnit("u");
            bool stunned = Ev(sim, EventType.Stun).Any(x => x.TargetId == "u") || u.Phase == UnitPhase.Stunned;
            Check(!stunned && Math.Abs(before - u.Health - 0.35f * u.MaxHealth) < 0.01f && u.Strain == 0f && Ev(sim, EventType.Unravel).Any(),
                "Desecrate Your Being: Unravel costs " + (before - u.Health).ToString("0") + " health of " + u.MaxHealth.ToString("0") + ", resets strain, no stun");
            // And a lethal one kills.
            var v = Etched(squad.Melee, "v", Team.Player, 0, 0, "desecrate_your_being"); v.Health = v.MaxHealth * 0.2f;
            var st2 = new BattleState(); st2.Units.AddRange(new[] { v, U(squad.Melee, "w", Team.Player, 4, 0), Dummy("e", Team.Enemy, 0, 20) });
            var sim2 = new BattleSimulation(st2, 3, enemyAI: new WaitAI());
            sim2.UnravelUnit(sim2.GetUnit("v"), null);
            sim2.RunUntilDecision(0.5f);
            Check(!sim2.GetUnit("v").IsAlive, "Desecrate Your Being: an Unravel under 35% health is lethal");
        }

        // --- Stepweaver: 30% less max health and strain; Dash 75% cheaper, Transcended too.
        {
            var u = Etched(squad.Melee, "u", Team.Player, 0, 0, "stepweaver");
            var st = new BattleState(); st.Units.AddRange(new[] { u, Dummy("e", Team.Enemy, 0, 20) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            var dash = A(u, "dash");
            float plainCost = sim.StrainCostOf(plainFighter, dash), plainT = sim.StrainCostOf(plainFighter, dash, null, true);
            float cost = sim.StrainCostOf(u, dash), costT = sim.StrainCostOf(u, dash, null, true);
            bool others = Math.Abs(sim.StrainCostOf(u, A(u, "slash")) - sim.StrainCostOf(plainFighter, A(plainFighter, "slash"))) < 0.01f;
            Check(Math.Abs(u.MaxHealth - plainFighter.MaxHealth * 0.7f) < 0.01f && Math.Abs(u.MaxStrain - plainFighter.MaxStrain * 0.7f) < 0.01f
                && Math.Abs(cost - plainCost * 0.25f) < 0.01f && Math.Abs(costT - plainT * 0.25f) < 0.01f && others,
                "Stepweaver: health " + plainFighter.MaxHealth.ToString("0") + " -> " + u.MaxHealth.ToString("0") + ", strain " + plainFighter.MaxStrain.ToString("0") + " -> " + u.MaxStrain.ToString("0")
                + "; Dash " + plainCost.ToString("0.##") + " -> " + cost.ToString("0.##") + ", Transcended " + plainT.ToString("0.##") + " -> " + costT.ToString("0.##") + " (other abilities unchanged)");
        }

        // --- Avidous March: each new walk starts at +100% speed, fading to +25% over 0.75s, then normal.
        {
            var u = Etched(squad.Melee, "u", Team.Player, 0, 0, "avidous_march");
            var st = new BattleState(); st.Units.AddRange(new[] { u, Dummy("e", Team.Enemy, 30, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            float baseSpeed = u.EffectiveMoveSpeed();
            int n = 0;
            Run(sim, x => n++ < 2 ? UnitCommand.MoveTo(x.Id, new Vector3(0, 0, n == 1 ? -12f : 12f)) : UnitCommand.Wait(x.Id, 0.5f), 6);
            var moves = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "u").Select(x => new { t = x.SimTime, s = ((MoveInfo)x.Payload).Speed }).ToList();
            var first = moves.First();
            var during = moves.Where(m => m.t > first.t + 0.05f && m.t < first.t + 0.74f).ToList();
            var settle = moves.Where(m => m.t >= first.t + 0.74f).ToList();
            bool fades = during.Count >= 3 && during.Zip(during.Skip(1), (a, b) => b.s <= a.s + 1e-3f).All(b => b) && during.Last().s >= baseSpeed * 1.24f;
            bool ends = settle.Any(m => Math.Abs(m.s - baseSpeed) < 0.01f);
            int bursts = moves.Count(m => Math.Abs(m.s - baseSpeed * 2f) < 0.02f);
            Check(Math.Abs(first.s - baseSpeed * 2f) < 0.02f && fades && ends && bursts >= 2,
                "Avidous March: walk starts at " + first.s.ToString("0.0") + " m/s (base " + baseSpeed.ToString("0.0") + "), fades to " + (during.Count > 0 ? during.Last().s.ToString("0.0") : "-") + ", then normal; " + bursts + " bursts for 2 orders");
        }

        // --- Instinct Overtakes Methods: +50% dodge; a dodge dashes straight at its own target, never asking.
        {
            var p = Etched(squad.Sharpshooter, "p", Team.Player, 0, 0, "instinct_overtakes_methods");
            float plainDodge = U(squad.Sharpshooter, "y", Team.Player, 0, 0).EffectiveDodge();
            var shot = A(p, "snipe");   // a long windup to dodge out of
            var target = Dummy("t", Team.Enemy, 0, 14, 1000f); target.AIProfile = "idle"; target.AI = null;
            var shooter = U(gunner, "g", Team.Enemy, 9, 0);
            foreach (var ga in shooter.Actions) shooter.GrowthActionModifiers.Add(new ActionModifier(ga.Id, ActionStat.StunDuration, ModOp.Multiply, 0f));   // dodged shots land anyway now: no stun to cut the snipe
            var st = new BattleState(); st.Units.AddRange(new[] { p, target, shooter });
            var sim = new BattleSimulation(st, 3) { PlayersAlwaysDodge = true, HoldVictory = true };
            bool askedDodge = false;
            int n = 0;
            for (int i = 0; i < 40 && sim.Now < 4f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End != SegmentEnd.DecisionNeeded) break;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.DodgeDash) { askedDodge = true; sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    var u = sim.GetUnit(d.UnitId);
                    sim.SubmitCommand(u.Id == "p" && n++ == 0 ? UnitCommand.UseAction(u.Id, shot, "t") : UnitCommand.Wait(u.Id, 0.5f));
                }
            }
            var dodges = Ev(sim, EventType.Dodge).Where(x => x.TargetId == "p").ToList();
            float shotAt = Ev(sim, EventType.ActionResolved).Where(x => x.ActorId == "p").Select(x => x.SimTime).DefaultIfEmpty(99f).First();
            var dashes = Ev(sim, EventType.Dash).Where(x => x.ActorId == "p").Select(x => new { t = x.SimTime, d = (DashInfo)x.Payload }).ToList();
            Func<Vector3, Vector3, Vector3, bool> closer = (from, to, aim) => Flat(to, aim) < Flat(from, aim) - 0.5f;
            if (Environment.GetEnvironmentVariable("DBG") == "1") foreach (var e in sim.Timeline.Events.Where(e => (e.Type == EventType.Dash && e.ActorId == "p") || e.Type == EventType.Dodge || (e.Type == EventType.ActionStarted && e.ActorId == "p") || (e.Type == EventType.ActionResolved && e.ActorId == "p"))) Console.WriteLine("    " + e.SimTime.ToString("0.00") + " " + e.Type + " " + e.ActorId + "->" + e.TargetId + (e.Type == EventType.Dash ? " " + ((DashInfo)e.Payload).From + " -> " + ((DashInfo)e.Payload).To : ""));
            bool toward = dashes.Any(x => x.t <= shotAt) && dashes.Any(x => x.t > shotAt) && dashes.All(x => x.t <= shotAt ? closer(x.d.From, x.d.To, new Vector3(0, 0, 14)) && Math.Abs(x.d.To.x) < 0.3f : closer(x.d.From, x.d.To, new Vector3(9, 0, 0)));
            Check(Math.Abs(p.EffectiveDodge() - plainDodge - 0.5f) < 0.01f && dodges.Count > 0 && !askedDodge && toward,
                "Instinct Overtakes Methods: dodge " + (plainDodge * 100f).ToString("0") + "% -> " + (p.EffectiveDodge() * 100f).ToString("0") + "%; " + dodges.Count + " dodges, " + dashes.Count + " dashes, those during the snipe straight at its target, the rest at the attacker, never asked");
        }

        // --- Lucid Dreams: in Clear Mind, cooldowns tick 0.1s further every 0.25s.
        {
            var l = Etched(squad.Melee, "l", Team.Player, 0, 0, "lucid_dreams");
            var c = U(squad.Melee, "c", Team.Player, 4, 0);
            var st = new BattleState(); st.Units.AddRange(new[] { l, c, Dummy("e", Team.Enemy, 0, 30) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            foreach (var u in new[] { sim.GetUnit("l"), sim.GetUnit("c") }) { u.CooldownReadyAt["slash"] = 20f; sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.ClearMind, SourceId = u.Id, ExpiresAt = float.MaxValue }, u); }
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 12);
            l = sim.GetUnit("l"); c = sim.GetUnit("c");
            float lt = l.CooldownReadyAt["slash"], ct = c.CooldownReadyAt["slash"];
            float expected = 0.1f * Mathf.Floor(sim.Now / 0.25f);
            bool clear = l.HasStatus(StatusIds.ClearMind);
            Check(clear && ct == 20f && Math.Abs((ct - lt) - expected) < 0.11f && ct - lt > 0.5f,
                "Lucid Dreams: after " + sim.Now.ToString("0.0") + "s in Clear Mind, its cooldown is " + (ct - lt).ToString("0.0") + "s further along (expected ~" + expected.ToString("0.0") + ")");
        }

        // --- The new Etchings are in the shipped Progression asset as well as the defaults.
        {
            string asset = System.IO.File.ReadAllText(System.IO.Path.Combine(RepoRoot(), "Assets/Campaign/Progression.asset"));
            var ids = new[] { "flow_state", "untethered_to_sanity", "quickness_and_lethargy", "stepweaver", "avidous_march", "desecrate_your_being", "instinct_overtakes_methods", "lucid_dreams" };
            // Each Etching is an asset under Assets/Etchings; the config's pool refers to it by GUID.
            var inPool = new HashSet<string>();
            foreach (var f in System.IO.Directory.GetFiles(System.IO.Path.Combine(RepoRoot(), "Assets/Etchings"), "*.asset"))
            {
                var idLine = System.IO.File.ReadAllLines(f).FirstOrDefault(l => l.StartsWith("  Id: "));
                var guidLine = System.IO.File.ReadAllLines(f + ".meta").FirstOrDefault(l => l.StartsWith("guid: "));
                if (idLine != null && guidLine != null && asset.Contains("guid: " + guidLine.Substring(6).Trim() + ",")) inPool.Add(idLine.Substring(6).Trim());
            }
            var missing = ids.Where(id => !inPool.Contains(id)).ToList();
            var defaults = ProgressionConfig.DefaultEtchings().Select(e => e.Id).ToList();
            Check(missing.Count == 0 && ids.All(defaults.Contains), "Progression asset: all 8 new Etchings present" + (missing.Count > 0 ? " (missing " + string.Join(", ", missing) + ")" : ""));
        }
    }

    static string RepoRoot() { return "E:/Documents/Github/YomiXcomEmblem"; }
}
