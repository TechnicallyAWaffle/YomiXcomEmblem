using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>
    /// Block as a shield held toward one side (GuardSystem): what it covers, how it moves over and breaks, what it costs;
    /// Transcended, all round; and whoever raises one otherwise (Feint, Savior, the AI).
    /// </summary>
    static void GuardTests()
    {
        Console.WriteLine("\nBlock: a shield toward one side");
        // A fighter at the origin, four enemies around it.
        Func<BattleSimulation> ring = () => DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("n", Team.Enemy, 0f, 3f), Dummy("s", Team.Enemy, 0f, -3f), Dummy("e", Team.Enemy, 3f, 0f), Dummy("ne", Team.Enemy, 1.9f, 2.1f));
        Func<ImpactType, AreaShape, ActionDefinition> blow = (impact, shape) =>
        {
            var a = Fake.Make<ActionDefinition>(); a.Id = "blow"; a.IsRanged = false; a.Range = 50f; a.Damage = 10f; a.StunDuration = 0.4f; a.Impact = impact; a.Shape = shape; a.AreaRadius = 5f; return a;
        };
        // What one hit from 'by' does to the fighter: damage, and seconds of stun.
        Func<BattleSimulation, string, ActionDefinition, Vector2> hit = (sim, by, def) =>
        {
            var f = sim.GetUnit("f"); f.StunnedUntilClear();
            int before = Ev(sim, EventType.Stun).Count();
            float health = f.Health;
            sim.StrikeNow(new AttackEffect { Source = sim.GetUnit(by), TargetId = "f", Definition = def, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            float stun = Ev(sim, EventType.Stun).Count() > before ? f.PhaseEndsAt - sim.Now : 0f;
            return new Vector2(health - f.Health, stun);
        };
        var light = blow(ImpactType.Light, AreaShape.None); var heavy = blow(ImpactType.Heavy, AreaShape.None); var area = blow(ImpactType.Light, AreaShape.Circle);
        Func<BattleSimulation, Vector3, bool, bool> raise = (sim, at, transcended) =>
        {
            var f = sim.GetUnit("f"); string why;
            return sim.TryStartCommand(f, UnitCommand.UseActionAt("f", A(f, "block"), at).Transcended(transcended), out why);
        };
        Vector3 north = new Vector3(0f, 0f, 40f), east = new Vector3(40f, 0f, 0f);

        // --- What it covers. Each hit on a battle of its own, so knockback and stun from one don't touch the next.
        {
            Func<string, ActionDefinition, bool, Vector2> on = (by, def, guarded) =>
            {
                var sim = ring(); RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
                if (guarded) raise(sim, north, false);
                RunTo(sim, 0.17f, u => UnitCommand.Idle(u.Id, 0.05f));   // past the tick it starts in (an instant ability is not interrupted)
                return hit(sim, by, def);
            };
            var open = on("n", light, false); var front = on("n", light, true); var edge = on("ne", light, true); var side = on("e", light, true); var back = on("s", light, true); var blast = on("n", area, true);
            Check(open.x > 0f && Mathf.Abs(front.x - open.x * 0.5f) < 0.01f && Mathf.Abs(edge.x - front.x) < 0.01f, "Shield: a hit from its side does " + front.x.ToString("0.0") + " of " + open.x.ToString("0.0") + ", out to 45 degrees");
            Check(Mathf.Abs(side.x - open.x) < 0.01f && Mathf.Abs(back.x - open.x) < 0.01f, "Shield: hits from the side and behind do all their damage");
            Check(open.y > 0f && Mathf.Abs(front.y - open.y * 0.5f) < 0.03f && Mathf.Abs(back.y - open.y) < 0.03f, "Shield: stun is halved too (" + front.y.ToString("0.00") + "s of " + open.y.ToString("0.00") + "s), not from behind");
            Check(Mathf.Abs(blast.x - open.x) < 0.01f && Mathf.Abs(blast.y - open.y) < 0.03f, "Shield: an area set down away from its user goes round it");
            var around = blow(ImpactType.Light, AreaShape.Circle); around.Targeting = TargetType.Self;
            foreach (var spread in new[] { around, blow(ImpactType.Light, AreaShape.Line), blow(ImpactType.Light, AreaShape.Cone) })
            {
                var met = on("n", spread, true); var past = on("s", spread, true);
                Check(Mathf.Abs(met.x - open.x * 0.5f) < 0.01f && Mathf.Abs(met.y - open.y * 0.5f) < 0.03f && Mathf.Abs(past.x - open.x) < 0.01f, "Shield: a " + spread.Shape + " spreading from its user is met from its side, not from behind");
            }
        }

        // --- An AI unit that can't get out of an area raises its shield at it, once; Transcended only if the area goes round one.
        foreach (bool round in new[] { false, true })
        {
            var a = blow(ImpactType.Light, round ? AreaShape.Circle : AreaShape.Line); a.BehaviorId = "area_attack"; a.Targeting = TargetType.Position; a.Range = 12f; a.LineWidth = 2f; a.AreaRadius = 3f; a.Windup = 1.6f; a.Damage = 30f;
            var p = Dummy("p", Team.Player, 0f, 0f, 5000f); p.Actions.Add(a);
            var e = U(squad.Melee, "e", Team.Enemy, 0f, 6f); e.BaseDodge = 0f; e.MaxHealth = e.Health = 60f; e.Strain = 0f;
            e.Actions.RemoveAll(x => x != null && x.Id != "block");
            var sim = DSim(p, e); e = sim.GetUnit("e"); sim.ApplyStatus(e, new StatusEffect { Id = StatusIds.Immobilized, SourceId = "p", ExpiresAt = 99f, Flags = StatusFlags.Rooted }, p);
            bool sent = false;
            RunWithAI(sim, 2.2f, new BasicEnemyAI(), u => { if (sent) return UnitCommand.Idle(u.Id, 0.1f); sent = true; return UnitCommand.UseActionAt("p", a, new Vector3(0f, 0f, 6f)); });
            var ups = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "block").Select(x => ((ActionStartedInfo)x.Payload).Transcended).ToList();
            float took = 60f - e.Health;
            Check(ups.Count == 1 && ups[0] == round && Mathf.Abs(took - (round ? 0f : 15f)) < 0.1f, "AI: held in " + (round ? "a circle set on it, it raises a Transcended Block" : "a line, it raises its shield toward it") + ", once (" + ups.Count + ", took " + took.ToString("0.0") + " of 30)");
        }

        // --- Areas whose user moves: a line dashed through the unit comes from where it set off, a burst from the middle of it.
        {
            Func<string, AreaShape, Vector3, Vector3, bool[]> used = (behavior, shape, to, side) =>
            {
                var a = blow(ImpactType.Heavy, shape); a.BehaviorId = behavior; a.Targeting = TargetType.Position; a.Range = 8f; a.LineWidth = 2f; a.Windup = 0.1f; a.AreaRadius = 3f;
                var n = Dummy("n", Team.Enemy, 0f, 3f, 5000f); n.Actions.Add(a);
                var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f; f.MaxHealth = f.Health = 5000f;
                var sim = DSim(f, n); bool sent = false;
                RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
                raise(sim, side, false);
                RunTo(sim, 1f, u => { if (u.Id != "n" || sent) return UnitCommand.Idle(u.Id, 0.05f); sent = true; return UnitCommand.UseActionAt("n", a, to); });
                return new[] { Ev(sim, EventType.Damage).Any(x => x.TargetId == "f"), Ev(sim, EventType.GuardBroke).Any() };
            };
            Vector3 south = new Vector3(0f, 0f, -40f), through = new Vector3(0f, 0f, -5f);
            foreach (string dash in new[] { "gouge", "massacre", "line_dash" })
            {
                var front = used(dash, AreaShape.Line, through, north); var back = used(dash, AreaShape.Line, through, south);
                Check(front[0] && front[1] && back[0] && !back[1], "Shield: a dash through it (" + dash + ") is met on the side it came from, not the one it ends on");
            }
            Vector3 beyond = new Vector3(0f, 0f, -2f);
            foreach (string burst in new[] { "outburst", "arrival" })
            {
                var near = used(burst, AreaShape.Circle, beyond, south); var far = used(burst, AreaShape.Circle, beyond, north);
                Check(near[0] && near[1] && far[0] && !far[1], "Shield: a burst (" + burst + ") is met toward where its user comes down");
            }
        }

        // --- Costs 10 strain, no windup, no recovery; up for 1s; raised again it moves over in 0.1s and lasts anew.
        {
            var sim = ring(); var f = sim.GetUnit("f"); f.Strain = 0f;
            bool first = true, second = false; float freeAt = -1f; float at30 = -1f, at75 = -1f, turned = -1f;
            RunTo(sim, 0.65f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                if (first) { first = false; return UnitCommand.UseActionAt("f", A(u, "block"), north); }
                if (freeAt < 0f) freeAt = sim.Now;
                if (sim.Now > 0.5f && !second) { second = true; turned = sim.Now; return UnitCommand.UseActionAt("f", A(u, "block"), east); }
                if (second && at30 < 0f && sim.Now > turned + 0.02f) at30 = sim.Guards.YawNow(sim.Guards.Of(u));
                return UnitCommand.Idle(u.Id, 0.05f);
            });
            at75 = sim.Guards.YawNow(sim.Guards.Of(f));
            var cost = Ev(sim, EventType.StrainChanged).Where(x => x.ActorId == "f").Select(x => ((StrainInfo)x.Payload).Amount).First(x => x > 0f);
            Check(Mathf.Abs(cost - 10f) < 0.01f && freeAt >= 0f && freeAt <= 0.06f, "Block: 10 strain, and free to act again at once (" + freeAt.ToString("0.00") + "s)");
            Check(at30 > 1f && at30 < 89f && Mathf.Abs(at75 - 90f) < 0.1f, "Block again: the shield moves over (at " + at30.ToString("0") + " degrees on the way, then " + at75.ToString("0") + ")");
            var raised = Ev(sim, EventType.GuardRaised).Select(x => (GuardInfo)x.Payload).ToList();
            float ends = f.GetStatus(StatusIds.Blocking).ExpiresAt;
            Check(raised.Count == 2 && raised[1].TurnSeconds == 0.1f && Mathf.Abs(raised[1].FromYaw) < 0.1f && Mathf.Abs(ends - turned - 1f) < 0.06f, "Block again: it lasts 1s from then (until " + ends.ToString("0.00") + "s)");
            RunTo(sim, ends + 0.1f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(sim.Guards.Of(f) == null, "Block: it is down once its time is up");
        }

        // --- Winding up: a Heavy hit the shield meets breaks the shield, and the windup goes on to land when it would have.
        {
            var slow = Fake.Make<ActionDefinition>(); slow.Id = "slow_self"; slow.BehaviorId = "self_buff"; slow.Targeting = TargetType.Self; slow.Windup = 0.6f; slow.Recovery = 0.1f;
            Func<string, bool, bool[]> struck = (by, fragile) =>
            {
                slow.InterruptedByDamage = fragile;
                var sim = ring(); var f = sim.GetUnit("f"); string why;
                RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
                raise(sim, north, false);
                RunTo(sim, 0.17f, u => UnitCommand.Idle(u.Id, 0.05f));
                bool began = sim.TryStartCommand(f, UnitCommand.UseAction("f", slow, "f"), out why);
                RunTo(sim, 0.3f, u => UnitCommand.Idle(u.Id, 0.05f));
                bool winding = began && f.Phase == UnitPhase.Windup;
                float due = winding ? f.ActiveAction.ResolveAt : -1f;
                sim.StrikeNow(new AttackEffect { Source = sim.GetUnit(by), TargetId = "f", Definition = heavy, Unerring = true, IgnoreRange = true, IgnoreCover = true });
                bool on = f.Phase == UnitPhase.Windup && f.ActiveAction != null && Mathf.Abs(f.ActiveAction.ResolveAt - due) < 1e-3f;
                return new[] { winding, on, f.HasStatus(StatusIds.GuardBroken) };
            };
            var front = struck("n", false); var back = struck("s", false); var brittle = struck("n", true);
            Check(front[0] && front[1] && front[2], "Shield: a Heavy hit on it mid-windup breaks the shield, not the windup");
            Check(back[0] && !back[1] && !back[2] && brittle[0] && !brittle[1], "Shield: from behind a Heavy hit still breaks the windup, and one any damage breaks breaks as ever");
        }

        // --- It keeps its side as the unit walks and turns.
        {
            var sim = ring(); var f = sim.GetUnit("f"); bool up = false, went = false;
            RunTo(sim, 0.6f, u =>
            {
                if (u.Id != "f") return UnitCommand.Idle(u.Id, 0.1f);
                if (!up) { up = true; return UnitCommand.UseActionAt("f", A(u, "block"), north); }
                if (!went) { went = true; return UnitCommand.MoveTo("f", new Vector3(8f, 0f, 0f)); }
                return UnitCommand.Idle(u.Id, 0.05f);
            });
            Check(f.Position.x > 0.5f && Mathf.Abs(sim.Guards.YawNow(sim.Guards.Of(f))) < 0.1f, "Shield: walking east it still faces north");
        }

        // --- A Heavy hit breaks it: Guard Broken; one from behind doesn't touch it.
        {
            var sim = ring(); var f = sim.GetUnit("f"); string why;
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
            raise(sim, north, false);
            hit(sim, "s", heavy);
            bool held = sim.Guards.Of(f) != null;
            f.StunnedUntilClear();
            var both = hit(sim, "n", heavy); var with = hit(sim, "n", light);   // two that land together: the shield meets both
            Check(held && sim.Guards.Of(f) == null && !f.HasStatus(StatusIds.Blocking) && f.HasStatus(StatusIds.GuardBroken) && Ev(sim, EventType.GuardBroke).Count() == 1 && !sim.CanAfford(f, A(f, "block"), out why),
                "Shield: a Heavy hit on it breaks it, leaving Guard Broken (from behind it doesn't)");
            Check(both.x > 0f && Mathf.Abs(both.x - with.x) < 0.01f, "Shield: it halves the hit that breaks it, and one landing with it");
        }

        // --- Transcended: 30 strain, 1s of recovery, all round, areas too, and nothing breaks it.
        {
            var sim = ring(); var f = sim.GetUnit("f"); f.Strain = 0f; f.StrainRecoveryPerSecond = 0f; string why;
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
            bool started = raise(sim, north, true);
            RunTo(sim, 0.3f, u => UnitCommand.Idle(u.Id, 0.05f));
            bool recovering = f.Phase == UnitPhase.Recovery && Mathf.Abs(f.PhaseEndsAt - 1.1f) < 0.1f;
            var all = new[] { hit(sim, "s", light), hit(sim, "e", heavy), hit(sim, "n", area) };
            Check(started && Mathf.Abs(f.Strain - 30f) < 0.01f && recovering, "Transcended Block: " + f.Strain.ToString("0") + " strain, then a 1s recovery");
            Check(all.All(h => h.x < 0.01f && h.y < 0.01f) && f.HasStatus(StatusIds.Blocking) && !f.HasStatus(StatusIds.GuardBroken) && sim.CanAfford(f, A(f, "block"), out why), "Transcended Block: nothing from any side, areas included, and a Heavy hit doesn't break it");
        }

        // --- Raised by others: Feint's faces whoever feinted; the AI's its attacker, and it doesn't do it over and over.
        {
            var sim = ring(); var f = sim.GetUnit("f");
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
            bool forced = sim.ForceBlock(f, sim.GetUnit("s"));
            Check(forced && sim.Guards.Covers(f, sim.GetUnit("s").Position) && !sim.Guards.Covers(f, sim.GetUnit("n").Position), "Feint: the Block it forces faces the one who feinted");
        }
        {
            var foe = U(squad.Melee, "g", Team.Enemy, 0f, 0f); foe.MaxHealth = foe.Health = 500f;
            var slow = blow(ImpactType.Light, AreaShape.None); slow.Id = "slow"; slow.Windup = 1.2f; slow.Range = 3f; slow.IsRanged = false;
            var p = Dummy("p", Team.Player, 1.5f, 0f); p.Actions.Add(slow);
            var sim = DSim(p, foe); bool sent = false;
            RunWithAI(sim, 1.4f, new GuardOnlyAI(), u => { if (sent) return UnitCommand.Idle(u.Id, 0.1f); sent = true; return UnitCommand.UseAction(u.Id, slow, "g"); });
            int blocks = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "g" && ((ActionStartedInfo)x.Payload).ActionId == "block");
            var info = Ev(sim, EventType.GuardRaised).Where(x => x.ActorId == "g").Select(x => (GuardInfo)x.Payload).FirstOrDefault();
            Check(blocks == 1 && Mathf.Abs(info.Yaw - 90f) < 1f, "AI: it blocks once (" + blocks + ") toward its attacker (" + info.Yaw.ToString("0") + " degrees)");
        }
    }

    /// <summary>Only answers what is coming at it.</summary>
    class GuardOnlyAI : BasicEnemyAI
    {
        public override UnitCommand Decide(BattleSimulation sim, Unit unit) { return React(sim, unit) ?? UnitCommand.Idle(unit.Id, 0.05f); }
    }

    /// <summary>On its feet again, ready to be hit afresh.</summary>
    static void StunnedUntilClear(this Unit u) { if (u.Phase == UnitPhase.Stunned) { u.Phase = UnitPhase.Ready; u.PhaseEndsAt = 0f; } }
}
