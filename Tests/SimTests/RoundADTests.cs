using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A copyable squad attack on one enemy that costs strain (for Alio's ghosts).</summary>
    static ActionDefinition StrainAttack(Unit squadUnit)
    {
        return squadUnit.Actions.First(a => a != null && DeliveranceParts.Copyable(a) && a.Targeting == TargetType.Enemy && a.Damage > 0f && a.StrainOnSelf > 0f && !a.IsCharge && a.ChannelSeconds <= 0f);
    }

    static void RoundADTests()
    {
        Console.WriteLine("\nRound AD: Deliverance's parts: Imprint Upon Itself, Path To Victory, Plight Upon Structure, Singleminded Perfection, Last Attachments");

        // --- They start with Imprint alone (Revl: and EQUIPOSE), at their numbers.
        {
            var parts = new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex }.Select(d => U(d, d.DisplayName, Team.Rogue, 0, 0)).ToList();
            bool kits = parts.All(p => p.Actions.Count(a => a.BehaviorId != "block" && a.BehaviorId != "dash" && a.BehaviorId != "equipose") == 1 && p.Actions.Any(a => a.BehaviorId == "imprint"))
                        && parts[2].Actions.Any(a => a.BehaviorId == "equipose");
            string stats = string.Join("; ", parts.Select(p => p.DisplayName + " " + p.MaxHealth.ToString("0") + "hp/" + p.MaxStrain.ToString("0") + "st/" + p.MoveSpeed.ToString("0.#") + "m/s"));
            bool numbers = parts[0].MaxHealth == 75f && parts[0].MaxStrain == 75f && parts[0].MoveSpeed == 9f && parts[1].MaxHealth == 100f && parts[1].MaxStrain == 125f && parts[1].MoveSpeed == 6f
                        && parts[2].MaxHealth == 125f && parts[2].MaxStrain == 75f && parts[2].MoveSpeed == 12f && Math.Abs(parts[2].EffectiveDodge() - 0.25f) < 1e-3f
                        && parts[3].MaxHealth == 145f && parts[3].MaxStrain == 125f && parts[3].MoveSpeed == 7.5f && Math.Abs(parts[3].EffectiveBlock() - 0.2f) < 1e-3f;
            Check(kits && numbers, "Parts: Imprint alone (Revl also holds EQUIPOSE); " + stats);
        }

        // --- Imprint copies the last ability a squad unit used, for real; each use slows it and shortens it.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var alio = U(enemies.Alio, "a", Team.Rogue, 0, 12);
            var sim = DScript(null, f, alio, Dummy("t", Team.Rogue, 0, 1.6f, 2000f));
            var imprint = A(sim.GetUnit("a"), "imprint_upon_itself");
            { var ff = sim.GetUnit("f"); ff.Actions = ff.Actions.Where(x => x.Id == "slash" || !DeliveranceParts.Copyable(x)).ToList(); }   // the only thing to copy
            int n = 0, m = 0;
            RunAll(sim, u =>
            {
                if (u.Id == "f") return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "t") : UnitCommand.Wait(u.Id, 0.5f);
                if (u.Id == "a") return n > 0 && m++ == 0 ? UnitCommand.UseAction(u.Id, imprint, "f") : UnitCommand.Wait(u.Id, 0.5f);
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 12);
            alio = sim.GetUnit("a");
            bool copied = alio.Actions.Any(x => x.Id == "slash") && alio.Imprinted.Contains("slash");
            float w = alio.ActionStat(imprint, ActionStat.Windup), r = alio.ActionStat(imprint, ActionStat.Recovery), range = alio.ActionStat(imprint, ActionStat.Range);
            Check(copied && Math.Abs(w - 0.2f) < 1e-3f && Math.Abs(r - 0.2f) < 1e-3f && Math.Abs(range - 23f) < 1e-3f,
                "Imprint: Alio copied the Fighter's Slash; Imprint now winds up " + w.ToString("0.0") + "s, recovers " + r.ToString("0.0") + "s, reaches " + range.ToString("0") + "m");
            string why;
            Check(!ActionBehaviors.Get("imprint").CanStart(sim, alio, UnitCommand.UseAction("a", imprint, "f"), out why), "Imprint: the same ability can't be copied twice (" + why + ")");
        }

        // --- The passives' changes reach only what was imprinted (Wex's Block aside, which it names).
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var shot = A(s, "rifle_shot");
            var f = U(squad.Melee, "f", Team.Player, 3, 0);
            var atk = StrainAttack(f);
            var syne = U(enemies.Syne, "syne", Team.Rogue, 0, 10); var alio = U(enemies.Alio, "alio", Team.Rogue, 3, 10);
            var revl = U(enemies.Revl, "revl", Team.Rogue, 6, 10); var wex = U(enemies.Wex, "wex", Team.Rogue, 9, 10);
            var sim = DScript(null, s, f, syne, alio, revl, wex);
            syne = sim.GetUnit("syne"); alio = sim.GetUnit("alio"); revl = sim.GetUnit("revl"); wex = sim.GetUnit("wex");
            var imprint = A(syne, "imprint_upon_itself");
            DeliveranceParts.Imprint(sim, syne, sim.GetUnit("s"), imprint, 0.1f, 0.1f, 2f, 0f, shot);
            DeliveranceParts.Imprint(sim, alio, sim.GetUnit("f"), imprint, 0.1f, 0.1f, 2f, 0f, atk);
            DeliveranceParts.Imprint(sim, revl, sim.GetUnit("s"), imprint, 0.1f, 0.1f, 2f, 0f, shot);
            bool syneRange = Math.Abs(syne.ActionStat(shot, ActionStat.Range) - shot.Range * 1.75f) < 0.01f && Math.Abs(syne.ActionStat(imprint, ActionStat.Range) - 23f) < 0.01f;
            bool alioCost = Math.Abs(sim.StrainCostOf(alio, atk) - atk.StrainOnSelf * 0.5f) < 0.01f && Math.Abs(alio.ActionStat(atk, ActionStat.Cooldown) - atk.Cooldown * 0.5f) < 0.01f
                            && Math.Abs(alio.ActionStat(imprint, ActionStat.Cooldown) - imprint.Cooldown) < 0.01f;
            bool revlSpeed = Math.Abs(revl.ActionStat(shot, ActionStat.Windup) - shot.Windup * 0.7f) < 1e-3f && Math.Abs(revl.ActionStat(shot, ActionStat.Recovery) - shot.Recovery * 0.7f) < 1e-3f
                             && Math.Abs(revl.ActionStat(imprint, ActionStat.Windup) - 0.2f) < 1e-3f;
                        var block = A(wex, "block");
            float wexBlock = sim.StrainCostOf(wex, block), plainBlock = sim.StrainCostOf(syne, block);
            float wexT = sim.StrainCostOf(wex, block, null, true), plainT = sim.StrainCostOf(syne, block, null, true);
            bool wexGuard = Math.Abs(wexBlock - plainBlock * 0.25f) < 0.01f && Math.Abs(wexT - plainT * 0.25f) < 0.01f;
            Check(syneRange, "Path To Victory: Syne's copied Rifle Shot reaches " + syne.ActionStat(shot, ActionStat.Range).ToString("0.#") + "m (x1.75); its Imprint isn't lengthened");
            Check(alioCost, "Plight Upon Structure: Alio's copied " + atk.DisplayName + " costs " + sim.StrainCostOf(alio, atk).ToString("0.#") + " strain (of " + atk.StrainOnSelf.ToString("0") + "), half the cooldown; Imprint's cooldown untouched");
            Check(revlSpeed, "Singleminded Perfection: Revl's copied Rifle Shot winds up " + revl.ActionStat(shot, ActionStat.Windup).ToString("0.###") + "s (x0.7); its Imprint isn't faster");
            Check(wexGuard, "Last Attachments: Wex's Block costs " + wexBlock.ToString("0.##") + " (of " + plainBlock.ToString("0") + "), Transcended " + wexT.ToString("0.##") + " (of " + plainT.ToString("0") + ")");
        }

        // --- SEE BEFORE ITSELF: a stack every 5s up to 3; with one, 100% dodge; a dodge spends one.
        {
            var sim = DScript(null, U(enemies.Syne, "syne", Team.Rogue, 0, 20), Dummy("pp", Team.Player, 0, -20, 99999f));
            var syne = sim.GetUnit("syne");
            float dodgeEarly = -1f; int stacksAt16 = -1;
            Run(sim, u =>
            {
                if (sim.Now > 2f && dodgeEarly < 0f) dodgeEarly = syne.EffectiveDodge();
                var st = syne.GetStatus(DeliveranceParts.SeeBeforeItself);
                if (sim.Now > 16f && stacksAt16 < 0) stacksAt16 = st != null ? st.Stacks : 0;
                return UnitCommand.Wait(u.Id, 0.5f);
            }, 40);
            float dodgeLate = syne.EffectiveDodge();
            sim.PlayersAlwaysDodge = false;
            var shooter = U(gunner, "g", Team.Player, 0, 5);
            sim.State.Units.Add(shooter);
            int before = syne.GetStatus(DeliveranceParts.SeeBeforeItself).Stacks;
            sim.RollDodgeAgainst(shooter, syne, shooter.Actions.First(a => a.Targeting == TargetType.Enemy && a.Damage > 0f));   // the dodge roll, as a shot is about to land
            var after = syne.GetStatus(DeliveranceParts.SeeBeforeItself);
            bool spent = Ev(sim, EventType.Dodge).Any(x => x.TargetId == "syne") && after != null && after.Stacks == before - 1;
            Check(dodgeEarly < 0.5f && dodgeLate >= 1f && stacksAt16 == 3 && spent, "Path To Victory: dodge " + (dodgeEarly * 100f).ToString("0") + "% at first, 100% with SEE BEFORE ITSELF; 3 stacks by 16s; a dodge spent one (" + before + " -> " + (after != null ? after.Stacks : 0) + ")");
        }

        // --- Alio's ghost: a Transcended imprinted ability that costs strain is cast again by a 1-health ghost, at another target.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var atk = StrainAttack(f);
            var alio = U(enemies.Alio, "alio", Team.Rogue, 0, 2);
            var e1 = Dummy("e1", Team.Player, 0.8f, 3.2f, 3000f); var e2 = Dummy("e2", Team.Player, -0.8f, 3.4f, 3000f);
            var sim = DScript(null, alio, e1, e2);
            alio = sim.GetUnit("alio");
            DeliveranceParts.Imprint(sim, alio, sim.GetUnit("e1"), A(alio, "imprint_upon_itself"), 0.1f, 0.1f, 2f, 0f, atk);
            int n = 0;
            float strainBefore = alio.Strain;
            RunAll(sim, u => u.Id == "alio" && n++ == 0 ? UnitCommand.UseAction(u.Id, atk, "e1").Transcended() : UnitCommand.Wait(u.Id, 0.5f), 20);
            var spawned = Ev(sim, EventType.UnitSpawned).Select(x => x.TargetId).Where(id => id != null && id.Contains("_ghost_")).ToList();
            string gid = spawned.FirstOrDefault();
            var ghostCast = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == gid);
            var ghostSpawn = gid != null ? (SpawnInfo)Ev(sim, EventType.UnitSpawned).First(x => x.TargetId == gid).Payload : default(SpawnInfo);
            bool gone = gid != null && Ev(sim, EventType.Death).Any(x => x.TargetId == gid);
            float paid = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "alio" && ((StrainInfo)x.Payload).Amount > 0f).Select(x => ((StrainInfo)x.Payload).Amount).FirstOrDefault();
            Check(spawned.Count == 1 && ghostSpawn.Unit != null && ghostSpawn.Unit.MaxHealth == 1f && ghostCast.ActorId == gid && ghostCast.TargetId == "e2" && gone && Math.Abs(paid - atk.StrainOnSelf * 0.5f) < 0.01f,
                "Plight Upon Structure: Transcended, a 1-health ghost cast " + atk.DisplayName + " again at " + ghostCast.TargetId + " (Alio's at e1), then was gone; Alio paid " + paid.ToString("0.#") + " strain once");
            var ai = new AlioAI();
            var simB = DScript(null, U(enemies.Alio, "alio", Team.Rogue, 0, 2), Dummy("e1", Team.Player, 0, 3.4f, 3000f));
            var al = simB.GetUnit("alio");
            DeliveranceParts.Imprint(simB, al, simB.GetUnit("e1"), A(al, "imprint_upon_itself"), 0.1f, 0.1f, 2f, 0f, atk);
            al.CooldownReadyAt["imprint_upon_itself"] = 99f;
            var low = ai.Decide(simB, al);
            al.Strain = al.MaxStrain * 0.6f;
            var high = ai.Decide(simB, al);
            Check(low != null && low.Action == atk && low.Transcend && high != null && high.Action == atk && !high.Transcend,
                "Alio's AI: Transcends its copied " + atk.DisplayName + " at low strain, not at 60%");
        }

        // --- Revl at max strain: EQUIPOSE, never Unravel: Unstoppable, strain drained to 0, then the wave.
        {
            var revl = U(enemies.Revl, "revl", Team.Rogue, 0, 0);
            var near = Dummy("near", Team.Player, 0, 6f, 3000f); var far = Dummy("far", Team.Player, 0, 20f, 3000f);
            var sim = DScript(null, revl, near, far);
            revl = sim.GetUnit("revl");
            sim.AddStrain(revl, revl.MaxStrain);
            bool unstoppable = false; float strainMid = -1f;
            Run(sim, u =>
            {
                if (revl.HasStatus(DeliveranceParts.EquiposeStatus)) { unstoppable |= revl.IsUnstoppable; if (strainMid < 0f && sim.Now > 1f) strainMid = revl.Strain; }
                return UnitCommand.Wait(u.Id, 0.25f);
            }, 30);
            bool cast = Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "revl" && ((ActionStartedInfo)x.Payload).ActionId == "equipose");
            float hitNear = Ev(sim, EventType.Damage).Where(x => x.ActorId == "revl" && x.TargetId == "near").Sum(x => ((DamageInfo)x.Payload).Amount);
            bool hitFar = Ev(sim, EventType.Damage).Any(x => x.ActorId == "revl" && x.TargetId == "far");
            bool slowed = Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "near" && (string)x.Payload == StatusIds.MovementSlowed);
            Check(cast && unstoppable && strainMid > 0f && strainMid < revl.MaxStrain && revl.Strain < 1f && Math.Abs(hitNear - 25f) < 0.01f && !hitFar && slowed,
                "Singleminded Perfection: at max strain, EQUIPOSE (Unstoppable, strain " + strainMid.ToString("0") + " midway, " + revl.Strain.ToString("0") + " after); the wave hit the near one for " + hitNear.ToString("0") + " and slowed it, not the far one");
            var sim2 = DScript(null, U(enemies.Revl, "revl", Team.Rogue, 0, 0), Dummy("pp", Team.Player, 0, 30, 3000f));
            sim2.UnravelUnit(sim2.GetUnit("revl"), null);
            bool noStun = !Ev(sim2, EventType.Stun).Any(x => x.TargetId == "revl") && Ev(sim2, EventType.ActionStarted).Any(x => x.ActorId == "revl" && ((ActionStartedInfo)x.Payload).ActionId == "equipose");
            Check(noStun, "Singleminded Perfection: an Unravel doesn't stun Revl; it casts EQUIPOSE instead");
        }

        // --- Last Attachments: allies within 15m have +50% Block; out of reach, it comes off.
        {
            var wex = U(enemies.Wex, "wex", Team.Rogue, 0, 0);
            var close = U(enemies.Syne, "close", Team.Rogue, 6, 0); var away = U(enemies.Alio, "away", Team.Rogue, 30, 0);
            var sim = DScript(null, wex, close, away, Dummy("pp", Team.Player, 0, -25, 3000f));
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 4);
            bool closeHas = sim.GetUnit("close").HasStatus(DeliveranceParts.AttachmentsStatus) && Math.Abs(sim.GetUnit("close").EffectiveBlock() - 0.5f) < 1e-3f;
            bool awayHas = sim.GetUnit("away").HasStatus(DeliveranceParts.AttachmentsStatus);
            bool selfHas = sim.GetUnit("wex").HasStatus(DeliveranceParts.AttachmentsStatus);
            sim.TeleportUnit(sim.GetUnit("close"), new Vector3(-25, 0, 0), sim.GetUnit("close"));
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 4);
            bool dropped = !sim.GetUnit("close").HasStatus(DeliveranceParts.AttachmentsStatus);
            Check(closeHas && !awayHas && !selfHas && dropped, "Last Attachments: the ally 6m off has 50% Block, the one 30m off and Wex itself don't; moved away, it comes off");
        }

        // --- Smoke: phase two, the four parts against the squad, copying as they go.
        {
            int errors = 0, imprints = 0, ghosts = 0, copiedUses = 0, equiposes = 0;
            for (int seed = 0; seed < 6; seed++)
            {
                try
                {
                    var units = new List<Unit>();
                    var parts = new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex };
                    for (int i = 0; i < 4; i++) units.Add(U(parts[i], "x" + i, Team.Rogue, -4.5f + 3f * i, 10f));
                    var cls = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm };
                    for (int i = 0; i < 4; i++) units.Add(U(cls[i], "p" + i, Team.Player, -4.5f + 3f * i, -8f));
                    var st = new BattleState(); st.Units.AddRange(units);
                    var sim = new BattleSimulation(st, 80 + seed);
                    var rng = new System.Random(seed);
                    for (int i = 0; i < 500 && sim.Outcome == BattleOutcome.InProgress && sim.Now < 150f; i++)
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
                    imprints += Ev(sim, EventType.AbilityFx).Count(x => ((FxInfo)x.Payload).Kind == "imprint");
                    ghosts += Ev(sim, EventType.UnitSpawned).Count(x => x.TargetId != null && x.TargetId.Contains("_ghost_"));
                    equiposes += Ev(sim, EventType.ActionStarted).Count(x => ((ActionStartedInfo)x.Payload).ActionId == "equipose");
                    copiedUses += Ev(sim, EventType.ActionStarted).Count(x => x.ActorId != null && x.ActorId.StartsWith("x") && sim.GetUnit(x.ActorId) != null &&
                                                                         sim.GetUnit(x.ActorId).Imprinted.Contains(((ActionStartedInfo)x.Payload).ActionId));
                }
                catch (Exception ex) { errors++; if (errors <= 2) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
            }
            Check(errors == 0 && imprints > 0 && copiedUses > 0, "Phase two: 6 battles, no errors; " + imprints + " imprints, " + copiedUses + " uses of copied abilities, " + ghosts + " ghosts, " + equiposes + " EQUIPOSEs");
        }
    }
}
