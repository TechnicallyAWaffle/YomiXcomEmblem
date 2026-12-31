using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    class ScriptAI : IUnitAI
    {
        public Func<Unit, UnitCommand> F;
        public UnitCommand Decide(BattleSimulation sim, Unit unit) { return (F != null ? F(unit) : null) ?? UnitCommand.Wait(unit.Id, 0.3f); }
    }

    /// <summary>Run with 'decide' giving every unit's orders: the squad's and (through the sim's AI) everyone else's.</summary>
    static void RunAll(BattleSimulation sim, Func<Unit, UnitCommand> decide, int segments)
    {
        sim.EnemyAI = new ScriptAI { F = decide };
        Run(sim, decide, segments);
    }

    static BattleSimulation DSim(params Unit[] units) { return DScript(null, units); }

    /// <summary>A battle whose non-squad units follow 'ai' (null: wait), with a squad dummy far off so it doesn't end at once.</summary>
    static BattleSimulation DScript(Func<Unit, UnitCommand> ai, params Unit[] units)
    {
        var st = new BattleState(); st.Units.AddRange(units);
        if (!units.Any(u => u.Team == Team.Player)) st.Units.Add(Dummy("pp", Team.Player, 26, -26, 99999f));
        return new BattleSimulation(st, 7, enemyAI: new ScriptAI { F = ai }) { HoldVictory = true };
    }

    static void RoundACTests()
    {
        Console.WriteLine("\nRound AC: Deliverance (three sides, boss wins, Split The Minds, its kit, Freedom's Embrace, time creep), Syne");

        // --- Three sides: Rogue fights both; the boss rule wins with reinforcements still up.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var p = Dummy("p", Team.Player, 0, 10); var e = Dummy("e", Team.Enemy, 10, 0);
            var sim = DSim(d, p, e);
            d = sim.GetUnit("d");
            var ofD = sim.EnemiesOf(d).Select(u => u.Id).ToList();
            var ofE = sim.EnemiesOf(sim.GetUnit("e")).Select(u => u.Id).ToList();
            Check(ofD.Contains("p") && ofD.Contains("e") && ofE.Contains("d") && ofE.Contains("p"), "Three sides: Deliverance's foes are " + string.Join(",", ofD) + "; the reinforcement's are " + string.Join(",", ofE));

            var syne = U(enemies.Syne, "s", Team.Rogue, 0, 0);
            var sim2 = DSim(syne, Dummy("p", Team.Player, 0, 30), Dummy("e1", Team.Enemy, 20, 0), Dummy("e2", Team.Enemy, -20, 0));
            sim2.HoldVictory = false; sim2.DevKillUnit(sim2.GetUnit("s"));
            Check(sim2.Outcome == BattleOutcome.PlayerVictory && sim2.GetUnit("e1").IsAlive, "Boss rule: the last boss down wins, with two reinforcements still standing");
        }

        // --- Split The Minds: the killing blow leaves it at 1, Unkillable and Unstoppable for a 2s windup no Unravel stops;
        //     then four parts, every Team.Enemy unit down 75% of its maximum health, the waves stopped, and the fight goes on.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0); d.Health = 5f;
            var sim = DSim(d, U(squad.Melee, "f", Team.Player, 0, 1.6f), Dummy("e1", Team.Enemy, 12, 0), Dummy("e2", Team.Enemy, -12, 0));
            sim.Reinforcements.StartWaves(new[] { enemies.Brutebeast }, Team.Enemy, 50f, 5f, 2, 6);
            d = sim.GetUnit("d");
            int n = 0;
            float splitAt = -1f; bool stoodAtOne = false, unstoppable = false; float stunAfterUnravel = -1f;
            Run(sim, u =>
            {
                if (u.Id != "f") return UnitCommand.Wait(u.Id, 0.3f);
                if (n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "slash"), "d");
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 1);
            // Everyone is stunned through the windup (no orders come): step in short slices until the blow has landed.
            for (int k = 0; k < 400 && !d.HasStatus(StatusIds.Unkillable) && d.IsAlive; k++) sim.RunUntilDecision(0.05f);
            // The blow landed: check the hold, then try to Unravel it out of the split.
            if (d.HasStatus(StatusIds.Unkillable)) { stoodAtOne = Math.Abs(d.Health - 1f) < 1e-3f; unstoppable = d.IsUnstoppable; splitAt = sim.Now; sim.UnravelUnit(d, sim.GetUnit("f")); stunAfterUnravel = d.Phase == UnitPhase.Stunned ? 1f : 0f; }
            Run(sim, u => UnitCommand.Wait(u.Id, 0.3f), 30);
            var partDefs = new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex };
            var parts = sim.State.Units.Where(u => u.Team == Team.Enemy && u.IsAlive && partDefs.Contains(u.Definition)).Select(u => u.DisplayName).OrderBy(x => x).ToList();
            bool noRogueLeft = !sim.State.Units.Any(u => u.Team == Team.Rogue && u.IsAlive);
            bool partsWhole = sim.State.Units.Where(u => partDefs.Contains(u.Definition)).All(u => u.Health >= u.MaxHealth - 0.01f);
            bool enemiesHit = sim.State.Units.Where(u => u.Team == Team.Enemy && !partDefs.Contains(u.Definition)).All(u => u.IsAlive && Math.Abs(u.Health - 0.25f * u.MaxHealth) < 0.01f);
            Check(stoodAtOne && unstoppable && stunAfterUnravel == 0f, "Split The Minds: the killing blow leaves it at 1 health, Unkillable and Unstoppable; an Unravel doesn't stop the windup");
            Check(!sim.GetUnit("d").IsAlive && parts.SequenceEqual(new[] { "Alio", "Revl", "Syne", "Wex" }) && noRogueLeft && partsWhole && enemiesHit && !sim.Reinforcements.WavesRunning && sim.Outcome == BattleOutcome.InProgress,
                "Split The Minds: " + string.Join(", ", parts) + " take its place on the enemies' side (none left on Deliverance's own, the pulse spares them); the pulse took 75% of every reinforcement's maximum health; waves stopped; the fight goes on");
            Check(DeliverancePassives.DecisionCreepActive(sim) && DeliverancePassives.FreedomsEmbraceHolder(sim) == null, "Phase two: time creeps while orders are given; Freedom's Embrace's clock is gone with phase one");
        }

        // --- Praa's Hatred: 10 a hit; past the 2nd follow-up, Heavy and 20.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, Dummy("t", Team.Enemy, 0, 1.4f, 2000f));
            var hatred = A(sim.GetUnit("d"), "praas_hatred");
            RunAll(sim, u => u.Id == "d" ? UnitCommand.UseAction(u.Id, hatred, "t") : UnitCommand.Wait(u.Id, 0.3f), 6);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "d" && x.TargetId == "t").Select(x => (DamageInfo)x.Payload).Take(6).ToList();
            bool shape = hits.Count >= 5 && hits.Take(3).All(h => Math.Abs(h.Amount - 10f) < 0.01f && h.Impact == ImpactType.Light) && hits.Skip(3).All(h => Math.Abs(h.Amount - 20f) < 0.01f && h.Impact == ImpactType.Heavy);
            Check(shape, "Praa's Hatred: " + string.Join(" ", hits.Select(h => h.Amount.ToString("0") + (h.Impact == ImpactType.Heavy ? "H" : "")).ToArray()));
        }

        // --- Disassociate's PERPLEXITY opens Slip: behind the target at once, from across the map.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, Dummy("t", Team.Enemy, 0, 2.2f, 2000f), Dummy("far", Team.Enemy, 0, 30f, 2000f));
            d = sim.GetUnit("d");
            string why;
            bool lockedBefore = !sim.CanUse(d, A(d, "slip"), sim.GetUnit("far"), out why) || !ActionBehaviors.Get("perplexity_step").CanStart(sim, d, UnitCommand.UseAction("d", A(d, "slip"), "far"), out why);
            sim.ApplyStatus(sim.GetUnit("far"), new StatusEffect { Id = StatusIds.Perplexity, SourceId = "d", ExpiresAt = 10f }, d);
            int n = 0;
            RunAll(sim, u =>
            {
                if (u.Id != "d") return UnitCommand.Wait(u.Id, 0.3f);
                n++;
                if (n == 1) return UnitCommand.UseAction(u.Id, A(u, "disassociate"), "t");
                if (n == 2) return UnitCommand.UseAction(u.Id, A(u, "slip"), "far");
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 6);
            bool perplexed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "t" && (string)x.Payload == StatusIds.Perplexity);
            var tp = Ev(sim, EventType.Dash).Where(x => x.ActorId == "d" && ((DashInfo)x.Payload).Teleport).Select(x => (DashInfo)x.Payload).FirstOrDefault();
            bool behind = tp.Teleport && tp.To.z > 30f;
            Check(lockedBefore && perplexed && behind, "Disassociate: PERPLEXITY on its target; Slip teleports from z=" + tp.From.z.ToString("0") + " to behind a perplexed foe at z=" + tp.To.z.ToString("0.0"));
        }

        // --- Close The Loop: dodged, it teleports to the target and FATES it.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, Dummy("p", Team.Player, 0, 20f, 2000f));
            sim.PlayersAlwaysDodge = true; sim.HoldVictory = true;
            int n = 0;
            RunAll(sim, u => u.Id == "d" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "close_the_loop"), "p") : UnitCommand.Wait(u.Id, 0.5f), 6);
            var p = sim.GetUnit("p");
            bool dodged = Ev(sim, EventType.Dodge).Any(x => x.TargetId == "p");
            bool fated = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "p" && (string)x.Payload == StatusIds.Fated);
            float near = Flat(sim.GetUnit("d").Position, p.Position);
            Check(dodged && fated && near < 2f, "Close The Loop: dodged, Deliverance teleported to " + near.ToString("0.0") + "m of its target and made it FATED");
        }

        // --- Stitch: the target goes up, Deliverance melds into it (untargetable, healing), then dashes out.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0); d.Health = 100f;
            var sim = DSim(d, Dummy("t", Team.Enemy, 0, 1.4f, 2000f));
            d = sim.GetUnit("d");
            bool meldSeen = false, untargetable = false; float liftedTo = 0f;
            int n = 0;
            RunAll(sim, u =>
            {
                var t = sim.GetUnit("t");
                if (d.HasStatus(StatusIds.Melded)) { meldSeen = true; untargetable = !sim.IsTargetableBy(d, t); }
                if (t.IsHeldAloft) liftedTo = Mathf.Max(liftedTo, t.Position.y);
                return u.Id == "d" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "stitch"), "t") : UnitCommand.Wait(u.Id, 0.1f);
            }, 40);
            float healed = Ev(sim, EventType.Heal).Where(x => x.TargetId == "d").Sum(x => Convert.ToSingle(x.Payload));
            bool out_ = Ev(sim, EventType.AbilityFx).Any(x => ((FxInfo)x.Payload).Kind == "unmeld") && !d.HasStatus(StatusIds.Melded);
            bool lifted = Ev(sim, EventType.Lift).Any(x => x.TargetId == "t");
            Check(lifted && meldSeen && untargetable && healed >= 60f && out_, "Stitch: target lifted, Deliverance melded (untargetable), healed " + healed.ToString("0") + " over the meld, then came out");
        }

        // --- Festival Of Colors opens Joyous Dance, which zaps with one of its random statuses.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, Dummy("t", Team.Enemy, 0, 8f, 2000f));
            d = sim.GetUnit("d");
            string why;
            bool lockedBefore = !sim.CanAfford(d, A(d, "joyous_dance"), out why);
            int n = 0;
            RunAll(sim, u =>
            {
                if (u.Id != "d") return UnitCommand.Wait(u.Id, 0.3f);
                n++;
                if (n == 1) return UnitCommand.UseAction(u.Id, A(u, "festival_of_colors"), "d");
                if (n == 2) return UnitCommand.UseAction(u.Id, A(u, "joyous_dance"), "t");
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 6);
            var ids = new[] { StatusIds.Marked, StatusIds.Fated, StatusIds.Immobilized };
            var got = Ev(sim, EventType.StatusApplied).Where(x => x.TargetId == "t" && ids.Contains((string)x.Payload)).Select(x => (string)x.Payload).ToList();
            bool danced = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "d" && ((ActionStartedInfo)x.Payload).ActionId == "joyous_dance");
            Check(lockedBefore && danced && got.Count == 1, "Festival Of Colors opens Joyous Dance; its zap put " + (got.Count > 0 ? got[0] : "nothing") + " on the target");
        }

        // --- The corrupted line: REDUCTION halves move speed and builds strain (1 per 0.1s).
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, Dummy("t", Team.Enemy, 0, 6f, 2000f));
            int n = 0;
            float baseSpeed = sim.GetUnit("t").EffectiveMoveSpeed();
            RunAll(sim, u => u.Id == "d" && n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "reduction_line"), new Vector3(0, 0, 6)) : UnitCommand.Wait(u.Id, 0.5f), 8);
            var t = sim.GetUnit("t");
            float gained = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "t" && ((StrainInfo)x.Payload).Amount > 0f).Sum(x => ((StrainInfo)x.Payload).Amount);
            bool slowed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "t" && (string)x.Payload == StatusIds.MovementSlowed)
                       && Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "t" && (string)x.Payload == StatusIds.Perplexion);
            Check(slowed && gained > 20f, "Reduction: SLOWED and PERPLEXION on the target in the line; it gained " + gained.ToString("0") + " strain in " + sim.Now.ToString("0.0") + "s");
        }

        // --- Unravel stuns it half as long.
        {
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), Dummy("t", Team.Enemy, 0, 20));
            sim.UnravelUnit(sim.GetUnit("d"), null);
            float stun = Ev(sim, EventType.Stun).Where(x => x.TargetId == "d").Select(x => ((StunInfo)x.Payload).Duration).FirstOrDefault();
            Check(Math.Abs(stun - BattleSimulation.UnravelStunSeconds * 0.5f) < 0.01f, "Unravel resistance: Deliverance's Unravel stun is " + stun.ToString("0.0") + "s");
        }

        // --- Freedom's Embrace: the clock ran out: the squad is stunned, its orders dropped; Deliverance is Unstoppable and acts.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0);
            var sim = DSim(d, U(squad.Melee, "f", Team.Player, 0, 8), U(squad.Sharpshooter, "s", Team.Player, 4, 8));
            var seg = sim.RunUntilDecision(30f);
            var holder = DeliverancePassives.FreedomsEmbraceHolder(sim);
            DeliverancePassives.UnleashFreedomsEmbrace(sim, holder);
            bool stunned = sim.GetUnit("f").Phase == UnitPhase.Stunned && sim.GetUnit("s").Phase == UnitPhase.Stunned;
            bool unstoppable = sim.GetUnit("d").IsUnstoppable;
            var seg2 = sim.RunUntilDecision(0.2f);
            bool acted = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "d") || sim.GetUnit("d").Phase != UnitPhase.Ready;
            Check(holder != null && holder.Id == "d" && stunned && unstoppable && acted, "Freedom's Embrace: both squad units stunned, Deliverance Unstoppable and moving at once");
        }

        // --- Time creep (phase two): the world runs on while orders are given; the squad's waiting units stay put.
        {
            var syne = U(enemies.Syne, "s", Team.Rogue, 0, 14);
            var st = new BattleState(); st.Units.AddRange(new[] { syne, U(squad.Melee, "f", Team.Player, 0, 0) });
            var sim = new BattleSimulation(st, 9);
            var seg = sim.RunUntilDecision(30f);
            Vector3 fAt = sim.GetUnit("f").Position;
            float t0 = sim.Now;
            for (int i = 0; i < 200; i++) sim.CreepWhileDeciding(0.05f);
            bool syneActed = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "s" && x.SimTime > t0) || Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "s" && x.SimTime > t0);
            bool fIdle = !Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "f" && x.SimTime > t0) && !Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "f" && x.SimTime > t0);   // it may be hit, or dodge: it starts nothing itself
            Check(sim.Now - t0 >= 9.9f && fIdle, "Time creep: " + (sim.Now - t0).ToString("0.0") + "s passed while deciding; Syne acted: " + syneActed);
            Check(syneActed && Math.Abs(sim.Rules.Deliverance.DecisionCreepRate - 0.01f) < 1e-6f, "Time creep: a flat 1% of speed; the boss acts through it");
        }

        // --- Endless waves: random drops on a timer, never past the cap.
        {
            var sim = DSim(Dummy("p", Team.Player, 0, -10, 5000f), U(enemies.Syne, "boss", Team.Rogue, 0, 30));
            sim.HoldVictory = true;
            sim.Reinforcements.StartWaves(new[] { enemies.Brutebeast, enemies.Caster }, Team.Enemy, 1f, 2f, 2, 5);
            int most = 0;
            Run(sim, u => { most = Math.Max(most, sim.State.Units.Count(x => x.Team == Team.Enemy && x.IsAlive)); return UnitCommand.Wait(u.Id, 0.25f); }, 60);
            int spawned = Ev(sim, EventType.DropStarted).Count();
            Check(spawned >= 4 && most <= 5, "Waves: " + spawned + " reinforcements dropped in over " + sim.Now.ToString("0") + "s, never more than " + most + " up (cap 5)");
        }

        // --- Smoke: Deliverance's AI against the squad and the reinforcements, through to its split.
        {
            int errors = 0, splits = 0; var used = new HashSet<string>();
            for (int seed = 0; seed < 6; seed++)
            {
                try
                {
                    var units = new List<Unit> { U(enemies.Deliverance, "d", Team.Rogue, 0, 6) };
                    var cls = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm };
                    for (int i = 0; i < 4; i++) units.Add(U(cls[i], "p" + i, Team.Player, -4.5f + 3f * i, -8f));
                    var st = new BattleState(); st.Units.AddRange(units);
                    var sim = new BattleSimulation(st, 60 + seed);
                    sim.Reinforcements.StartWaves(new[] { enemies.Brutebeast, enemies.Assassin, enemies.Caster }, Team.Enemy, 3f, 8f, 2, 4);
                    var rng = new System.Random(seed);
                    for (int i = 0; i < 400 && sim.Outcome == BattleOutcome.InProgress && sim.Now < 120f; i++)
                    {
                        var seg = sim.RunUntilDecision(30f);
                        if (seg.End != SegmentEnd.DecisionNeeded) break;
                        foreach (var dq in seg.Decisions)
                        {
                            var u = sim.GetUnit(dq.UnitId);
                            if (dq.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(u.Id, rng.Next(8)); continue; }
                            if (dq.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                            sim.SubmitCommand(AutoDecideFor(sim, u, rng));
                        }
                    }
                    foreach (var x in Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "d")) used.Add(((ActionStartedInfo)x.Payload).ActionId);
                    if (Ev(sim, EventType.AbilityFx).Any(x => ((FxInfo)x.Payload).Kind == "split")) splits++;
                }
                catch (Exception ex) { errors++; if (errors <= 2) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
            }
            Check(errors == 0 && used.Count >= 5, "Deliverance AI: 6 battles, no errors; it used " + string.Join(", ", used.OrderBy(x => x)) + "; split in " + splits);
        }
    }

    /// <summary>A squad unit's order in the smoke test: an attack on the nearest foe it can afford, else walk at it.</summary>
    static UnitCommand AutoDecideFor(BattleSimulation sim, Unit u, System.Random rng)
    {
        var foe = sim.NearestEnemy(u);
        if (foe == null) return UnitCommand.Wait(u.Id, 0.5f);
        string why;
        var attacks = u.Actions.Where(a => a != null && a.Targeting == TargetType.Enemy && a.Damage > 0f && sim.CanUse(u, a, foe, out why)).ToList();
        if (attacks.Count > 0) return UnitCommand.UseAction(u.Id, attacks[rng.Next(attacks.Count)], foe.Id);
        var basic = u.Actions.FirstOrDefault(a => a != null && a.Id == u.BasicAttackId);
        return basic != null ? UnitCommand.UseActionWhenInRange(u.Id, basic, foe.Id) : UnitCommand.MoveTo(u.Id, foe.Position);
    }
}
