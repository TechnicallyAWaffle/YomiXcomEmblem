using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A battle played by the real enemy AI (AIRouter); the squad's units only Wait.</summary>
    static BattleSimulation AISim(int seed, params Unit[] units)
    {
        var st = new BattleState(); st.Units.AddRange(units);
        return new BattleSimulation(st, seed) { HoldVictory = true };
    }

    static void RunAI(BattleSimulation sim, float until, Action each = null)
    {
        for (int i = 0; i < 40000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (each != null) each();
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }
                sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.2f));
            }
        }
    }

    static float Flat2(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

    static void RoundBATests()
    {
        Console.WriteLine("\nRound BA: Howler packs (PackAI), the Matriarch (projectiles, Carapace, Captivate), Guarded Approach");

        // --- The Howler's kit: no Block, no Focus.
        {
            var h = U(enemies.Howler, "h", Team.Enemy, 0, 0);
            Check(!h.Actions.Any(a => a.BehaviorId == "block") && h.Actions.Any(a => a.BehaviorId == "dash") && h.BasicAttackId == "ravenous_jaws", "Howler: no Block, a Dash, Ravenous Jaws as its basic attack");
            Check(UnitAIs.StyleFor(h) == HowlerAI.Style && UnitAIs.StyleFor(U(enemies.Matriarch, "m", Team.Enemy, 0, 0)) == MatriarchAI.Style, "auto: a Signal kit plays the howler, a Volley / Reel kit the matriarch");
            var sim = DSim(h, Dummy("p", Team.Player, 0, 30));
            h = sim.GetUnit("h");
            RunTo(sim, 1f, u => UnitCommand.Wait(u.Id, 0.3f));
            Check(h.FocusSince < 0f && !h.HasStatus(StatusIds.Focusing), "Howler: a Wait never becomes Focus");
        }

        // --- A pack: one leader; it prowls at a distance, howls, and the pack goes in faster on the FATED target.
        {
            var sim = AISim(11, U(enemies.Howler, "h1", Team.Enemy, 0, 22), U(enemies.Howler, "h2", Team.Enemy, 2, 22), U(enemies.Howler, "h3", Team.Enemy, -2, 22), U(enemies.Howler, "h4", Team.Enemy, 0, 24),
                                Dummy("p", Team.Player, 0, 0, 5000f));
            float minLeader = 99f; string leader0 = null; bool fatedSeen = false, slowSeen = false, frenzy = false;
            RunAI(sim, 0.3f);
            var book = sim.Memory<PackBook>();
            Check(book.Packs.Count == 1 && book.Packs[0].Members.Count == 4 && book.Packs[0].LeaderId != null, "Pack: the four Howlers make one pack with a leader (" + (book.Packs.Count > 0 ? book.Packs[0].LeaderId : "none") + ")");
            leader0 = book.Packs[0].LeaderId;
            float ready; sim.GetUnit(leader0).CooldownReadyAt.TryGetValue("howling_lament", out ready);
            Check(ready > sim.Now + 5f, "Howling Lament starts the battle on cooldown (ready at " + ready.ToString("0.0") + "s)");
            foreach (var u in sim.State.Units) u.CooldownReadyAt.Remove("howling_lament");   // the rest is the howl itself
            var p = sim.GetUnit("p");
            RunAI(sim, 6f, () =>   // the howl waits for the leader's prowl order to finish (its cooldown was cleared mid-order)
            {
                var l = sim.GetUnit(leader0);
                if (book.Packs[0].Mood == PackMood.Prowl) minLeader = Mathf.Min(minLeader, Flat2(l.Position, p.Position));
                fatedSeen |= p.HasStatus(StatusIds.Fated);
                slowSeen |= p.HasStatus(StatusIds.MovementSlowed);
                frenzy |= sim.State.Units.Any(u => u.HasStatus(StatusIds.Swiftness));
            });
            int howls = Ev(sim, EventType.ActionStarted).Count(e => ((ActionStartedInfo)e.Payload).ActionId == "howling_lament");
            int howlsByOthers = Ev(sim, EventType.ActionStarted).Count(e => ((ActionStartedInfo)e.Payload).ActionId == "howling_lament" && e.ActorId != leader0);
            Check(howls >= 1 && howlsByOthers == 0, "Pack: only the leader howls (" + howls + " howl(s), " + howlsByOthers + " by others, first at " + Ev(sim, EventType.ActionStarted).Where(e => ((ActionStartedInfo)e.Payload).ActionId == "howling_lament").Select(e => e.SimTime.ToString("0.00")).FirstOrDefault() + "s)");
            Check(fatedSeen && slowSeen, "Howling Lament: the target is FATED and slowed");
            Check(frenzy, "Pack: the howl sets the pack on its target (SWIFTNESS: +4 move speed)");
            float bites = DamageBy(sim, "ravenous_jaws", "p");
            Check(bites > 0f, "Attack: the pack bites its prey (" + bites.ToString("0") + " damage)");
            Check(minLeader >= 8f, "Prowl: the leader keeps its distance while prowling (closest " + minLeader.ToString("0.0") + "m)");

            sim.DevKillUnit(sim.GetUnit(leader0));
            RunAI(sim, sim.Now + 0.3f);
            var pk = book.Packs[0];
            Check(pk.LeaderId != null && pk.LeaderId != leader0 && sim.GetUnit(pk.LeaderId).IsAlive && pk.Members.Count == 3, "Pack: the leader falls, another of the three is picked (" + pk.LeaderId + ")");
        }

        // --- Retaliate: an enemy within 7m of a member; the others bite it, the leader doesn't; nobody chases past 15m of the leader.
        {
            var sim = AISim(5, U(enemies.Howler, "h1", Team.Enemy, 0, 20), U(enemies.Howler, "h2", Team.Enemy, 2, 20), U(enemies.Howler, "h3", Team.Enemy, -2, 20),
                               Dummy("p", Team.Player, 0, 14.5f, 5000f), Dummy("far", Team.Player, 0, -30, 5000f));
            foreach (var u in sim.State.Units) u.CooldownReadyAt["howling_lament"] = 999f;   // no howl: only the retaliation
            RunAI(sim, 0.05f);
            var pack = sim.Memory<PackBook>().Packs[0];
            var lead = sim.GetUnit(pack.LeaderId);
            lead.CooldownReadyAt["howling_lament"] = 999f;   // no howl: only the retaliation
            bool retaliated = false;
            RunAI(sim, 3f, () => retaliated |= pack.Mood == PackMood.Retaliate && pack.PreyId == "p");
            var byLeader = Ev(sim, EventType.Damage).Where(e => e.TargetId == "p" && ((DamageInfo)e.Payload).ActionId == "ravenous_jaws").Count(e => e.ActorId == pack.LeaderId);
            Check(retaliated, "Retaliate: an enemy within 7m sets the pack on it");
            Check(DamageBy(sim, "ravenous_jaws", "p") > 0f && byLeader == 0, "Retaliate: the others bite it, the leader doesn't (" + byLeader + " leader bites)");
        }

        // --- Attack on an opening: an enemy within 30m stunned for over 1.5s sets the pack off.
        {
            var sim = AISim(9, U(enemies.Howler, "h1", Team.Enemy, 0, 22), U(enemies.Howler, "h2", Team.Enemy, 2, 22), Dummy("p", Team.Player, 0, 0, 5000f));
            foreach (var u in sim.State.Units) u.CooldownReadyAt["howling_lament"] = 999f;
            RunAI(sim, 0.05f);
            var pack = sim.Memory<PackBook>().Packs[0];
            sim.GetUnit(pack.LeaderId).CooldownReadyAt["howling_lament"] = 999f;
            RunAI(sim, 1f);
            Check(pack.Mood == PackMood.Prowl, "Opening: prowling before it (" + pack.Mood + ")");
            sim.StunUnit(sim.GetUnit("p"), 2.5f, null);
            RunAI(sim, sim.Now + 0.1f);
            Check(pack.Mood == PackMood.Attack && pack.PreyId == "p", "Opening: a 2.5s stun on an enemy within 30m sets the pack on it");
            RunAI(sim, sim.Now + 3.2f);
            Check(pack.Mood != PackMood.Attack, "Attack: over after 3s (" + pack.Mood + ")");
        }

        // --- The Matriarch: Needlestorm's barbs, Captivate on cooldown at the start, then its pull.
        {
            var sim = AISim(3, U(enemies.Matriarch, "m", Team.Enemy, 0, 12), Dummy("p", Team.Player, 0, 0, 5000f));
            var m = sim.GetUnit("m");
            float cd;
            Check(m.CooldownReadyAt.TryGetValue("captivate", out cd) && cd >= 9.9f, "Captivate: starts on cooldown (ready at " + cd.ToString("0.0") + "s)");
            RunAI(sim, 6f);
            var launched = Ev(sim, EventType.ProjectileLaunched).Select(e => (ProjectilePath)e.Payload).ToList();
            bool upward = launched.All(pp => pp.Points.Count < 2 || pp.Points[1].y >= pp.Points[0].y - 0.02f);
            Check(launched.Count >= 10, "Needlestorm: barbs fly (" + launched.Count + " in 6s)");
            Check(upward, "Needlestorm: no barb leaves toward the floor");
            float barbs = DamageBy(sim, "needlestorm", "p");
            int hits = Ev(sim, EventType.ProjectileEnded).Count(e => ((ProjectilePath)e.Payload).HitId == "p");
            Check(hits >= 5 && barbs > 0f, "Needlestorm: the barbs home in and hit (" + hits + " hits, " + barbs.ToString("0") + " damage)");
            var first = launched.FirstOrDefault(pp => pp.Points.Count > 6);
            bool faster = first != null && Vector3.Distance(first.Points[first.Points.Count - 1], first.Points[first.Points.Count - 2]) > Vector3.Distance(first.Points[1], first.Points[0]) * 1.2f;
            Check(faster, "Needlestorm: barbs gain speed as they travel");
            int captivatesEarly = Ev(sim, EventType.ActionStarted).Count(e => ((ActionStartedInfo)e.Payload).ActionId == "captivate");
            Check(captivatesEarly == 0, "Captivate: not used while on its opening cooldown");
            RunAI(sim, 16f);
            float pulled = DamageBy(sim, "captivate", "p");
            Check(Ev(sim, EventType.ActionStarted).Any(e => ((ActionStartedInfo)e.Payload).ActionId == "captivate"), "Captivate: used once ready");
            Check(pulled >= 49f, "Captivate: the target is dragged in and takes the blow (" + pulled.ToString("0") + ")");
        }

        // --- Carapace: an enemy close: shield 35 and 50% faster for 3s, and barbs keep coming meanwhile.
        {
            var sim = AISim(4, U(enemies.Matriarch, "m", Team.Enemy, 0, 3), Dummy("p", Team.Player, 0, 0, 5000f));
            var m = sim.GetUnit("m");
            m.CooldownReadyAt["needlestorm"] = 999f;
            float shield = 0f, speed = 0f;
            RunAI(sim, 1.5f, () => { var s = m.GetStatus(StatusIds.Shielded); if (s != null) shield = Mathf.Max(shield, s.Shield); speed = Mathf.Max(speed, m.EffectiveMoveSpeed()); });
            int stream = Ev(sim, EventType.ProjectileLaunched).Count(e => ((ProjectilePath)e.Payload).ActionId == "needlestorm");
            Check(Ev(sim, EventType.ActionStarted).Any(e => ((ActionStartedInfo)e.Payload).ActionId == "carapace"), "Carapace: used with an enemy close");
            Check(Mathf.Abs(shield - 35f) < 0.5f && Mathf.Abs(speed - 7.5f) < 0.1f, "Carapace: a 35 shield and 50% more move speed (" + shield.ToString("0") + ", " + speed.ToString("0.0") + ")");
            Check(stream >= 3, "Carapace: barbs stream out every 0.4s with Needlestorm on cooldown (" + stream + " by 1.5s)");
        }
    }
}
