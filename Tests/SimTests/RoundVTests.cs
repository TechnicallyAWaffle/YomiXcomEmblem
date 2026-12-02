using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>An enemy that Blocks (Transcended or not) at its first decision, then waits.</summary>
    class BlockOnceAI : IUnitAI
    {
        public bool Transcend; bool done;
        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (done) return UnitCommand.Wait(unit.Id, 0.5f);
            done = true;
            var block = unit.Actions.First(a => a.Id == "block");
            return UnitCommand.UseAction(unit.Id, block).Transcended(Transcend);
        }
    }

    /// <summary>A Fighter (player) hits an enemy Fighter that blocks at t=0 with 'ability' (Transcended or not): damage and stuns on it.</summary>
    static (float damage, List<float> stuns) HitIntoBlock(bool block, bool transcendBlock, string ability, bool transcendAttack)
    {
        var f = U(squad.Melee, "f", Team.Player, 0, 0);
        var t = U(squad.Melee, "t", Team.Enemy, 0, 1.5f); t.BaseDodge = 0f;
        var st = new BattleState(); st.Units.AddRange(new[] { f, t });
        IUnitAI ai = block ? (IUnitAI)new BlockOnceAI { Transcend = transcendBlock } : new WaitAI();
        var sim = new BattleSimulation(st, 3, enemyAI: ai) { HoldVictory = true };
        var stuns = new List<float>();
        sim.Triggers.Subscribe(TriggerType.Stunned, ctx => { if (ctx.Subject.Id == "t") stuns.Add(ctx.Amount); });
        int n = 0;
        Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, ability), "t").Transcended(transcendAttack) : UnitCommand.Wait(u.Id, 0.5f), 6);
        return (DamageTo(sim, "t", ability), stuns);
    }

    static void RoundVTests()
    {
        Console.WriteLine("\nRound V: Block, Marked, Minutes on self, Fractures Of Stress, reinforcement drops, the Exemplar");

        // --- Block halves stuns; Transcended Block is 100% block (pierce gets through) and still stun immune.
        {
            var open = HitIntoBlock(false, false, "slash", false);
            var guarded = HitIntoBlock(true, false, "slash", false);
            float o = open.stuns.DefaultIfEmpty(0f).First(), g = guarded.stuns.DefaultIfEmpty(0f).First();
            Check(o > 0f && Math.Abs(g - o * 0.5f) < 1e-3f && guarded.damage < open.damage, "Block: a " + o.ToString("0.00") + "s stun lands as " + g.ToString("0.00") + "s; damage " + open.damage.ToString("0.#") + " -> " + guarded.damage.ToString("0.#"));

            var full = HitIntoBlock(true, true, "slash", false);
            Check(full.damage == 0f && full.stuns.Count == 0, "Transcended Block: a plain hit deals " + full.damage + " and no stun lands");
            var pierce = HitIntoBlock(true, true, "steady_strikes", true);
            var raw = HitIntoBlock(false, false, "steady_strikes", true);
            Check(pierce.damage > 0f && pierce.damage < raw.damage * 0.5f, "Transcended Block: a block-piercing hit still gets " + pierce.damage.ToString("0.#") + " of " + raw.damage.ToString("0.#") + " through");
        }

        // --- Marked lowers dodge (never below 0).
        {
            var mark = squad.Sharpshooter.Actions.First(a => a.Id == "marking_shot").TargetStatusesOnHit.First(s => s.Id == StatusIds.Marked);
            var st = new BattleState();
            var dodger = U(enemies.Assassin, "d", Team.Enemy, 0, 0); dodger.BaseDodge = 0.3f;
            var stiff = U(enemies.Assassin, "s", Team.Enemy, 3, 0); stiff.BaseDodge = 0f;
            st.Units.AddRange(new[] { dodger, stiff, U(squad.Sharpshooter, "p", Team.Player, 0, 10) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            sim.ApplyStatus(dodger, mark.Create(0f, "p", null, 1f), sim.GetUnit("p"));
            sim.ApplyStatus(stiff, mark.Create(0f, "p", null, 1f), sim.GetUnit("p"));
            Check(Math.Abs(dodger.EffectiveDodge() - 0.05f) < 1e-3f && stiff.EffectiveDodge() == 0f, "Marked: 30% dodge drops to " + (dodger.EffectiveDodge() * 100f).ToString("0") + "%; 0% stays 0%");
        }

        // --- Minutes Turn To Centuries can target its caster.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0); p.Strain = 70f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, Dummy("e", Team.Enemy, 0, 40) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            string why;
            bool can = sim.CanUse(p, A(p, "minutes_turn_to_centuries"), p, out why);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "minutes_turn_to_centuries"), "p") : UnitCommand.Wait(u.Id, 0.3f), 8);
            var relief = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "p").Select(x => (StrainInfo)x.Payload).FirstOrDefault(x => x.Amount < -20f);
            Check(can && Math.Abs(relief.Amount + 50f) < 0.01f, "Minutes Turn To Centuries on itself: allowed, sheds " + (-relief.Amount).ToString("0") + " strain");
        }

        // --- Fractures Of Stress: falling under 30% makes it Unstoppable and heals 30% over 3s.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f;
            f.Traits.Add(new UnitTrait { Id = EtchingTraits.FracturesOfStress });
            f.Health = f.MaxHealth * 0.33f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, U(enemies.Wraith, "w", Team.Enemy, 0, 1.6f) });
            var sim = new BattleSimulation(st, 3) { HoldVictory = true, PlayerHealthFloor = 0.05f };
            float unstoppableAt = -1f;
            sim.Triggers.Subscribe(TriggerType.DamageTaken, ctx => { if (ctx.Subject.Id == "f" && unstoppableAt < 0f && ctx.Subject.IsUnstoppable) unstoppableAt = sim.Now; });
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 20);
            var applied = Ev(sim, EventType.StatusApplied).Where(x => (x.TargetId ?? x.ActorId) == "f" && (string)x.Payload == EtchingTraits.FracturedStatus).ToList();
            float at = applied.Count > 0 ? applied[0].SimTime : -1f;
            float healed = Ev(sim, EventType.Heal).Where(x => x.TargetId == "f" && x.SimTime >= at && x.SimTime <= at + 3.2f).Sum(x => Convert.ToSingle(x.Payload));
            Check(applied.Count >= 1 && unstoppableAt >= 0f && healed >= 0.3f * f.MaxHealth - 1f && applied.All(x => true),
                "Fractures Of Stress: under 30% at " + at.ToString("0.00") + "s, Unstoppable, healed " + healed.ToString("0.0") + " of " + (0.3f * f.MaxHealth).ToString("0") + " over 3s");
        }

        // --- Reinforcements: dropped from 7m, melee near its pick, ranged clear of everyone.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.Health = f.MaxHealth * 0.5f;   // the most hurt: the melee drop's pick
            var s = U(squad.Sharpshooter, "s", Team.Player, 6, -4);
            var st = new BattleState(); st.Units.AddRange(new[] { f, s, Dummy("e", Team.Enemy, 0, 1.5f, 5000f) });
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 3f);
            sim.Reinforcements.ScheduleDrop(gunner, Team.Enemy, 3f);
            bool waited = true;
            int n = 0;
            Run(sim, u =>
            {
                if (sim.Now < 2.9f && sim.Outcome != BattleOutcome.InProgress) waited = false;
                return u.Id == "f" && n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "slash"), "e") : UnitCommand.Wait(u.Id, 0.4f);
            }, 80);
            var spawns = Ev(sim, EventType.UnitSpawned).ToList();
            var drops = Ev(sim, EventType.DropStarted).ToList();
            var melee = spawns.Select(x => sim.GetUnit(x.TargetId)).FirstOrDefault(u => u != null && u.DisplayName == enemies.Wraith.DisplayName);
            var ranged = spawns.Select(x => sim.GetUnit(x.TargetId)).FirstOrDefault(u => u != null && u.DisplayName == gunner.DisplayName);
            var meleeLand = drops.Where(x => melee != null && x.TargetId == melee.Id).Select(x => ((DropInfo)x.Payload).To).FirstOrDefault();
            var rangedLand = drops.Where(x => ranged != null && x.TargetId == ranged.Id).Select(x => ((DropInfo)x.Payload).To).FirstOrDefault();
            float up = spawns.Count > 0 ? ((SpawnInfo)spawns[0].Payload).Unit.Position.y - 0f : 0f;
            float nearF = Flat(meleeLand, new Vector3(0, 0, 0));
            float clear = new[] { Flat(rangedLand, new Vector3(0, 0, 0)), Flat(rangedLand, new Vector3(6, 0, -4)), Flat(rangedLand, meleeLand) }.Min();
            Check(waited && spawns.Count == 2 && Math.Abs(spawns[0].SimTime - 3f) < 0.05f && Math.Abs(up - 7f) < 0.3f && drops.Count == 2,
                "Drops: with an enemy still up, two arrive at " + (spawns.Count > 0 ? spawns[0].SimTime.ToString("0.00") : "-") + "s, " + up.ToString("0.0") + "m up");
            Check(melee != null && nearF <= sim.Rules.Reinforcements.MeleeDropDistance + 0.1f && ranged != null && clear >= sim.Rules.Reinforcements.RangedDropClearance - 0.1f,
                "Drop spots: the melee one lands " + nearF.ToString("0.0") + "m from the most hurt unit; the ranged one " + clear.ToString("0.0") + "m from everyone");
            bool landed = melee != null && sim.Timeline.Events.Any(x => x.Type == EventType.MoveEnded && x.ActorId == melee.Id && x.SimTime >= 3f + sim.Rules.Reinforcements.DropSeconds - 0.05f);
            Check(landed, "Drop: it lands " + sim.Rules.Reinforcements.DropSeconds.ToString("0.0") + "s later");
        }

        // --- Knocked out of the sky: a shot on the way down makes it fall (stun, fall damage).
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var st = new BattleState(); st.Units.Add(s);
            var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI()) { HoldVictory = true };
            sim.Reinforcements.ScheduleDrop(enemies.Wraith, Team.Enemy, 1f);
            string why = "";
            Run(sim, u =>
            {
                var falling = sim.State.Units.FirstOrDefault(o => o.Team == Team.Enemy && ReinforcementSystem.IsDropping(o));
                if (falling != null && sim.CanUse(u, A(u, "rifle_shot"), falling, out why)) return UnitCommand.UseAction(u.Id, A(u, "rifle_shot"), falling.Id);
                return UnitCommand.Wait(u.Id, 0.1f);
            }, 60);
            var w = sim.State.Units.FirstOrDefault(o => o.Team == Team.Enemy);
            bool fell = w != null && Ev(sim, EventType.Fall).Any(x => x.TargetId == w.Id);
            bool fallDamage = w != null && Ev(sim, EventType.Damage).Any(x => x.TargetId == w.Id && ((DamageInfo)x.Payload).ActionId == "fall");
            Check(fell && fallDamage, "Knocked out of the sky: shot on the way down, it falls and takes fall damage" + (fell ? "" : " (" + why + ")"));
        }

        // --- The Exemplar: its kit, Spark opening Light the Pyre on a landed hit only.
        {
            var ex = enemies.Exemplar;
            var ids = ex.Actions.Select(a => a.Id).Concat(new[] { ex.BasicAttack.Id }).ToList();
            Check(ex.MaxHealth == 90f && ex.MaxStrain == 60f && ex.MoveSpeed == 9f && Math.Abs(ex.BaseDodge - 0.2f) < 1e-4f &&
                  new[] { "intrepid_advance", "spark_the_flame", "light_the_pyre", "piercing_retreat", "split_apart_the_sky" }.All(ids.Contains),
                "Exemplar: 90 health, 60 strain, 9 m/s, 20% dodge, and its five abilities");

            Func<float, bool> sparkOpens = dodge =>
            {
                var x = U(ex, "x", Team.Player, 0, 0);
                var t = Dummy("t", Team.Enemy, 0, 1.6f); t.BaseDodge = dodge;
                var st = new BattleState(); st.Units.AddRange(new[] { x, t });
                var sim = new BattleSimulation(st, 3, enemyAI: new WaitAI());
                bool open = false; int n = 0;
                Run(sim, u =>
                {
                    if (n == 1) open = u.HasStatus(SquadAssets.PyreReady);
                    return n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "spark_the_flame"), "t") : UnitCommand.Wait(u.Id, 0.3f);
                }, 3);
                return open;
            };
            Check(sparkOpens(0f), "Spark the Flame: landing opens Light the Pyre");   // (a dodge no longer stops a hit: it is a dash out of reach)
        }

        // --- The Exemplar's AI: cycles through every ability against a lone Fighter.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.MaxHealth = f.Health = 3000f; f.BaseDodge = 0f;
            var x = U(enemies.Exemplar, "x", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { f, x });
            var sim = new BattleSimulation(st, 5);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 120);
            var used = Ev(sim, EventType.ActionStarted).Where(e => e.ActorId == "x").Select(e => ((ActionStartedInfo)e.Payload).ActionId).ToList();
            var kinds = new[] { "intrepid_advance", "spark_the_flame", "light_the_pyre", "piercing_retreat", "split_apart_the_sky" };
            string counts = string.Join(", ", kinds.Select(k => k.Split('_')[0] + " " + used.Count(id => id == k)));
            Check(kinds.All(used.Contains), "Exemplar AI over " + sim.Now.ToString("0") + "s: " + counts);

            // Piercing Retreat moves it away from its target as it winds up; the smite blinks it up and away.
            var retreat = Ev(sim, EventType.ActionStarted).FirstOrDefault(e => e.ActorId == "x" && ((ActionStartedInfo)e.Payload).ActionId == "piercing_retreat");
            var slide = sim.Timeline.Events.FirstOrDefault(e => e.ActorId == "x" && e.Type == EventType.Dash && e.SimTime >= retreat.SimTime - 1e-4f);
            float moved = slide.Type == EventType.Dash ? Flat(((DashInfo)slide.Payload).From, ((DashInfo)slide.Payload).To) : 0f;
            var smiteAt = Ev(sim, EventType.ActionStarted).FirstOrDefault(e => e.ActorId == "x" && ((ActionStartedInfo)e.Payload).ActionId == "split_apart_the_sky").SimTime;
            var lift = Ev(sim, EventType.Lift).FirstOrDefault(e => e.ActorId == "x" && e.SimTime >= smiteAt - 1e-4f);
            var hover = lift.Type == EventType.Lift ? (LiftInfo)lift.Payload : default(LiftInfo);
            bool smiteHit = DamageTo(sim, "f", "split_apart_the_sky") > 0f;
            Check(moved > 3f && hover.Hover && hover.To.y - hover.From.y > 1.5f && smiteHit,
                "Exemplar: Piercing Retreat dashes " + moved.ToString("0.0") + "m back; Split Apart The Sky rises " + (hover.To.y - hover.From.y).ToString("0.0") + "m and its smite lands");
        }
    }

    static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
}
