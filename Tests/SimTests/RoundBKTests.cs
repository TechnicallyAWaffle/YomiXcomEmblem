using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>BasicEnemyAI that only ever idles a moment: whatever it does besides is its evasion (asked before Decide).</summary>
    class EvadeOnlyAI : BasicEnemyAI
    {
        public override UnitCommand Decide(BattleSimulation sim, Unit unit) { return UnitCommand.Idle(unit.Id, 0.05f); }
    }

    /// <summary>BasicEnemyAI whose one order is a long slow walk to 'To' (then it idles): evasion still comes first.</summary>
    class WalkerAI : BasicEnemyAI
    {
        public Vector3 To; bool sent;
        public override UnitCommand Decide(BattleSimulation sim, Unit unit) { if (sent) return UnitCommand.Idle(unit.Id, 0.05f); sent = true; return UnitCommand.MoveTo(unit.Id, To); }
    }

    /// <summary>Run with 'ai' playing the non-squad units, the squad answered by 'decide'.</summary>
    static void RunWithAI(BattleSimulation sim, float until, IUnitAI ai, Func<Unit, UnitCommand> decide)
    {
        sim.EnemyAI = ai;
        for (int i = 0; i < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var u = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(u.Id, 0); continue; }
                sim.SubmitCommand(decide(u) ?? UnitCommand.Wait(u.Id, 0.2f));
            }
        }
    }

    static TimelineEvent? FirstEv(BattleSimulation sim, EventType t, Func<TimelineEvent, bool> f)
    {
        foreach (var e in Ev(sim, t)) if (f(e)) return e;
        return null;
    }

    /// <summary>A copy of an ability (every field), to change without touching the shared one.</summary>
    static ActionDefinition CloneDef(ActionDefinition src)
    {
        var d = Fake.Make<ActionDefinition>();
        foreach (var f in typeof(ActionDefinition).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)) f.SetValue(d, f.GetValue(src));
        return d;
    }

    /// <summary>A ground-aimed circle: 'radius' around the point, after 'windup'.</summary>
    static ActionDefinition ZoneAttack(float radius, float windup)
    {
        var a = Fake.Make<ActionDefinition>();
        a.Id = "zone"; a.DisplayName = "Zone"; a.BehaviorId = "area_attack";
        a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.AreaRadius = radius; a.Range = 30f; a.IsRanged = true;
        a.Windup = windup; a.Recovery = 0.3f; a.Damage = 30f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f;
        return a;
    }

    static void RoundBKTests()
    {
        Console.WriteLine("\nRound BK: 0.1s dodges, enemies getting out of areas and projectiles' paths, the Monarch's flying Ascension");

        // --- A dodge's dash takes 0.1s.
        {
            var p = U(gunner, "p", Team.Player, 0, 0);
            var sim = DSim(p, U(gunner, "e", Team.Enemy, 0, 8f));
            sim.GetUnit("e").BaseDodge = 1f;
            RunTo(sim, 2f, u => u.Id == "p" ? UnitCommand.UseAction("p", u.Actions[0], "e") : UnitCommand.Idle(u.Id, 0.1f));
            var dodge = FirstEv(sim, EventType.Dodge, x => x.TargetId == "e");
            var dash = dodge != null ? FirstEv(sim, EventType.Dash, x => x.ActorId == "e" && x.SimTime >= dodge.Value.SimTime - 1e-4f) : null;
            Check(dash != null && Mathf.Abs(((DashInfo)dash.Value.Payload).Duration - 0.1f) < 1e-4f && BattleSimulation.DodgeDuration == 0.1f,
                "Dodge: the dash out of the way takes 0.1s (" + (dash != null ? ((DashInfo)dash.Value.Payload).Duration.ToString("0.00") : "no dash") + ")");
        }

        // --- Reaction: noticed when ready, reacts ReactionSpeed x0.5-1.5 later, walks out of the circle before it lands.
        {
            var zone = ZoneAttack(3f, 1.6f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var es = new List<Unit>();
            for (int i = 0; i < 6; i++) { var e = U(gunner, "e" + i, Team.Enemy, -2.5f + 1f * i, 0.3f * (i % 2)); e.MaxHealth = e.Health = 500f; es.Add(e); }
            var all = new List<Unit> { p }; all.AddRange(es);
            var sim = DSim(all.ToArray());
            Check(es.All(e => Mathf.Abs(e.ReactionSpeed - 0.25f) < 1e-4f) && Mathf.Abs(Fake.Make<UnitDefinition>().ReactionSpeed - 0.25f) < 1e-4f, "Reaction Speed: 0.25s by default");
            bool cast = false;
            RunWithAI(sim, 3f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var start = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p");
            var moves = es.Select(e => FirstEv(sim, EventType.MoveStarted, x => x.ActorId == e.Id)).ToList();
            var delays = moves.Where(m => m != null).Select(m => m.Value.SimTime - start.SimTime).ToList();
            bool hit = Ev(sim, EventType.Damage).Any(x => ((DamageInfo)x.Payload).ActionId == "zone");
            Check(delays.Count == es.Count && delays.All(d => d >= 0.125f - 1e-3f && d <= 0.375f + 0.1f) && delays.Max() - delays.Min() > 0.05f,
                "Reaction: each walks off 0.125-0.375s after the windup starts (+ its next look), rolled apart (" + string.Join(", ", delays.Select(d => d.ToString("0.00"))) + ")");
            Check(!hit && es.All(e => Flat(sim.GetUnit(e.Id).Position, Vector3.zero) > 3f + e.BodyRadius - 0.05f), "Reaction: they all walk out of the circle before it lands (none hit)");
        }

        // --- Walking: it looks around every 0.5s on the way, so it notices a circle it walks into on its next look, and leaves.
        {
            var zone = ZoneAttack(3f, 4f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(gunner, "e", Team.Enemy, -5f, 0f); e.MoveSpeed = 1f; e.MaxHealth = e.Health = 500f;
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 4.5f, new WalkerAI { To = new Vector3(5f, 0f, 0f) }, u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var moves = Ev(sim, EventType.MoveStarted).Where(x => x.ActorId == "e").ToList();
            float escapeAt = moves.Count > 1 ? moves[1].SimTime : -1f;
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
            // In the circle (3m + its body) from 1.6s; its looks at 1.5s (not yet) and 2.0s (in): it turns 0.125-0.375s after that.
            Check(moves.Count >= 2 && escapeAt >= 2.1f && escapeAt <= 2.45f && !hit,
                "Walking: it notices the circle it walked into on its next look (every 0.5s) and leaves at " + escapeAt.ToString("0.00") + "s, not hit");
        }

        // --- A slow reaction doesn't make it.
        {
            var zone = ZoneAttack(3f, 0.6f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(gunner, "e", Team.Enemy, 0f, 0f); e.ReactionSpeed = 2f; e.MaxHealth = e.Health = 500f;
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 2f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            Check(!Ev(sim, EventType.MoveStarted).Any(x => x.ActorId == "e" && x.SimTime < 0.6f) && Ev(sim, EventType.Damage).Any(x => x.TargetId == "e"),
                "Reaction: a unit with a 2s Reaction Speed is still standing there when a 0.6s windup lands");
        }

        // --- Too slow to walk out: a ground-aimed dash ability of its own first (the Fighter's Polystep), if its windup is short enough.
        {
            var zone = ZoneAttack(3.5f, 1.2f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(squad.Melee, "e", Team.Enemy, 0f, 0f); e.MoveSpeed = 0.3f; e.MaxHealth = e.Health = 5000f; e.BaseDodge = 0f;
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 2.5f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var step = FirstEv(sim, EventType.ActionStarted, x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId != "idle");
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "zone");
            Check(step != null && ((ActionStartedInfo)step.Value.Payload).ActionId == "fighter_polystep" && !hit,
                "Escape: too slow to walk out, it takes its own ground-aimed dash (" + (step != null ? ((ActionStartedInfo)step.Value.Payload).ActionId : "-") + ") and isn't hit");
        }

        // --- Too slow to walk out, no dash ability of its own: a Dash, Transcended first.
        {
            var zone = ZoneAttack(3.5f, 1.2f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(squad.Melee, "e", Team.Enemy, 0f, 0f); e.MoveSpeed = 0.3f; e.MaxHealth = e.Health = 5000f; e.BaseDodge = 0f;
            e.Actions.RemoveAll(a => a.Id != "dash" && a.Id != "block");
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 2.5f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var dashes = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "dash").ToList();
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "zone");
            var tr = FirstEv(sim, EventType.Dash, x => x.ActorId == "e");
            Check(dashes.Count >= 1 && !hit && tr != null && Flat(((DashInfo)tr.Value.Payload).From, ((DashInfo)tr.Value.Payload).To) > e.DashDistance + 0.5f,
                "Escape: too slow to walk out, it Dashes, Transcended (" + (tr != null ? Flat(((DashInfo)tr.Value.Payload).From, ((DashInfo)tr.Value.Payload).To).ToString("0.0") + "m" : "no dash") + "), and isn't hit");
        }

        // --- A Dash that can't be Transcended, too short to get out at once: dashes one after another until it is out.
        {
            var zone = ZoneAttack(4.6f, 1.6f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(squad.Melee, "e", Team.Enemy, 0f, 0f); e.MoveSpeed = 0.3f; e.MaxHealth = e.Health = 5000f; e.BaseDodge = 0f;
            e.Actions.RemoveAll(a => a.Id != "dash" && a.Id != "block");
            int di = e.Actions.FindIndex(a => a.Id == "dash");
            var plainDash = CloneDef(e.Actions[di]); plainDash.CanTranscend = false; e.Actions[di] = plainDash;
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 2.5f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var dashes = Ev(sim, EventType.Dash).Where(x => x.ActorId == "e").ToList();
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "zone");
            Check(dashes.Count >= 2 && dashes.All(d => Flat(((DashInfo)d.Payload).From, ((DashInfo)d.Payload).To) <= e.DashDistance + 0.05f) && !hit,
                "Escape: one plain dash short of the edge, it dashes " + dashes.Count + " times until out (hit: " + hit + ")");
        }

        // --- No way out (it can't move or dash): Block, timed for the landing.
        {
            var zone = ZoneAttack(3f, 1.2f);
            var p = Dummy("p", Team.Player, 0, -15f, 5000f); p.Actions.Add(zone);
            var e = U(squad.Melee, "e", Team.Enemy, 0f, 0f); e.MoveSpeed = 0.3f; e.MaxHealth = e.Health = 5000f; e.BaseDodge = 0f;
            e.Actions.RemoveAll(a => a.Id != "block");
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 2f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseActionAt("p", zone, Vector3.zero); } return UnitCommand.Idle(u.Id, 0.2f); });
            var block = FirstEv(sim, EventType.ActionStarted, x => x.ActorId == "e" && ((ActionStartedInfo)x.Payload).ActionId == "block");
            var landed = FirstEv(sim, EventType.ActionResolved, x => x.ActorId == "p");
            var dmg = FirstEv(sim, EventType.Damage, x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "zone");
            Check(block != null && landed != null && block.Value.SimTime < landed.Value.SimTime && dmg != null && ((DamageInfo)dmg.Value.Payload).Amount < zone.Damage - 1f,
                "Escape: unable to get out, it Blocks, timed so the guard is up as it lands (blocked at " + (block != null ? block.Value.SimTime.ToString("0.00") : "-") + ", lands " + (landed != null ? landed.Value.SimTime.ToString("0.00") : "-") + ", took " + (dmg != null ? ((DamageInfo)dmg.Value.Payload).Amount.ToString("0") : "-") + ")");
        }

        // --- A projectile flying its way: it steps out of the path (reacting x1-2 its speed).
        {
            var shot = Fake.Make<ActionDefinition>();
            shot.Id = "slowshot"; shot.DisplayName = "Slow Shot"; shot.BehaviorId = "projectile_shot"; shot.Targeting = TargetType.Enemy; shot.Range = 30f; shot.IsRanged = true;
            shot.Windup = 0.1f; shot.Recovery = 0.3f; shot.Damage = 20f; shot.BaseAccuracy = 1f;
            shot.ProjectileSpeed = 5f; shot.ProjectileAcceleration = 0f; shot.ProjectileMaxSpeed = 5f; shot.ProjectileLifetime = 6f; shot.ProjectileHoming = ProjectileHoming.None; shot.ProjectileRadius = 0.3f;
            var p = Dummy("p", Team.Player, 0, -12f, 5000f); p.Actions.Add(shot);
            var e = U(gunner, "e", Team.Enemy, 0f, 0f); e.MaxHealth = e.Health = 500f; e.BaseDodge = 0f;
            var sim = DSim(p, e);
            bool cast = false;
            RunWithAI(sim, 4f, new EvadeOnlyAI(), u => { if (u.Id == "p" && !cast) { cast = true; return UnitCommand.UseAction("p", shot, "e"); } return UnitCommand.Idle(u.Id, 0.2f); });
            var launch = FirstEv(sim, EventType.ProjectileLaunched, x => true);
            var move = FirstEv(sim, EventType.MoveStarted, x => x.ActorId == "e");
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "e");
            float d = launch != null && move != null ? move.Value.SimTime - launch.Value.SimTime : -1f;
            Check(launch != null && move != null && d >= 0.25f - 1e-3f && d <= 0.5f + 0.1f && !hit,
                "Projectile: it steps out of the shot's path " + d.ToString("0.00") + "s after it is fired, and isn't hit");
        }

        // --- Players' units don't evade by themselves.
        {
            var zone = ZoneAttack(3f, 1.2f);
            var en = Dummy("en", Team.Enemy, 0, -15f, 5000f); en.Actions.Add(zone);
            var p = U(gunner, "p", Team.Player, 0f, 0f); p.MaxHealth = p.Health = 500f;
            var sim = DSim(p, en);
            Check(!sim.Evades(sim.GetUnit("p")) && sim.Evades(sim.GetUnit("en")), "Evasion: only enemy units the AI plays look out for hazards");
        }

        // --- The Monarch: Ascension lasts 2.5s, flies about up there, comes down, and only happens once.
        {
            var m = U(enemies.Monarch, "m", Team.Enemy, 0f, 0f);
            var p = Dummy("p", Team.Player, 0f, -30f, 99999f);
            var sim = DSim(p, m);
            var mu = sim.GetUnit("m");
            Vector3 flyTo = new Vector3(6f, 0f, 0f);
            Func<Unit, UnitCommand> plan = u => u.Id == "m" ? (u.CanFly ? UnitCommand.MoveTo("m", flyTo) : UnitCommand.Idle("m", 0.1f)) : UnitCommand.Idle(u.Id, 0.2f);
            RunTo(sim, 0.1f, plan);
            sim.DealTickDamage(sim.GetUnit("p"), mu, mu.MaxHealth * 0.75f, null);
            float at = sim.Now;
            bool flew = false, stayedUp = true; float topY = 0f, lastUp = -1f; bool unstoppableLate = false;
            while (sim.Now < at + 4f)
            {
                RunTo(sim, sim.Now + 0.05f, plan);
                if (mu.Hovering) { lastUp = sim.Now; topY = Mathf.Max(topY, mu.Position.y); }
                if (mu.Hovering && mu.Position.x > 2f) flew = true;
                if (mu.Hovering && sim.Now > at + 0.6f && mu.Position.y < 7f) stayedUp = false;
                if (sim.Now > at + 2.7f && mu.IsUnstoppable) unstoppableLate = true;
            }
            var move = FirstEv(sim, EventType.MoveStarted, x => x.ActorId == "m" && ((MoveInfo)x.Payload).Fly);
            Check(mu.HasStatus(StatusIds.Ascended) && flew && stayedUp && move != null && topY > 7.5f,
                "Monarch: Ascended, it flies across up there (x " + mu.Position.x.ToString("0.0") + ", top " + topY.ToString("0.0") + "m, flight event " + (move != null) + ")");
            Check(lastUp > at + 2.3f && lastUp < at + 3.2f && !unstoppableLate && mu.Position.y < 0.5f,
                "Monarch: Ascension ends after 2.5s: UNSTOPPABLE gone, back on the ground (up until +" + (lastUp - at).ToString("0.00") + "s)");
            sim.DealTickDamage(sim.GetUnit("p"), mu, 5f, null);
            RunTo(sim, sim.Now + 0.5f, plan);
            Check(!mu.Hovering, "Monarch: Ascension happens only once a battle");
        }
    }
}
