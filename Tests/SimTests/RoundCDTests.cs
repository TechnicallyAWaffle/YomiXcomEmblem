using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>Aiming past an ability's range, dashes that clip a corner, how far a Transcended Move goes, and shields under a charge.</summary>
static partial class Program
{
    // Open ground with one solid box on it: a straight way stops where it meets it.
    class BlockPaths : IPathService
    {
        readonly Rect box;   // x, z
        public BlockPaths(Rect box) { this.box = box; }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(from); path.Add(to); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 to)
        {
            for (int i = 1; i <= 400; i++)
                if (box.Contains(new Vector2(Mathf.Lerp(from.x, to.x, i / 400f), Mathf.Lerp(from.z, to.z, i / 400f)))) return Vector3.Lerp(from, to, (i - 1) / 400f);
            return to;
        }
    }

    // Holds its shield toward -z. No arguments to make one: a fork (Forecast) makes its own.
    class GuardingAI : IUnitAI
    {
        public UnitCommand Decide(BattleSimulation sim, Unit u)
        {
            return u.HasStatus(StatusIds.Blocking) ? UnitCommand.Idle(u.Id, 5f) : UnitCommand.UseActionAt(u.Id, A(u, "block"), new Vector3(0, 0, -40f));
        }
    }

    static void RoundCDTests()
    {
        // --- Shields that soak the hit whole keep the charge going, its stun too; ones that soak part of it don't.
        foreach (bool whole in new[] { true, false })
        {
            var strike = TestStrike(); strike.StunDuration = 1f; strike.Range = 20f;
            var sim = DSim(U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 4, 5000f));
            var p = sim.GetUnit("p"); var e = sim.GetUnit("e"); p.BaseDodge = 0f;
            sim.ApplyStatus(p, new StatusEffect { Id = StatusIds.Shielded, SourceId = "p", ExpiresAt = 30f, Shield = whole ? 500f : 1f }, p);
            int n = 0; bool struck = false, held = false;
            RunTo(sim, 1.5f, u => u != p ? UnitCommand.Wait(u.Id, 5f) : n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "lance_of_destiny")) : u.Phase == UnitPhase.Charging ? UnitCommand.ContinueCharge(u.Id, 0.1f) : UnitCommand.Wait(u.Id, 5f), () =>
            {
                if (struck || p.Phase != UnitPhase.Charging) return;
                struck = true;
                sim.StrikeNow(new AttackEffect { Source = e, TargetId = "p", Definition = strike, Unerring = true, IgnoreRange = true, IgnoreCover = true });
                held = p.Phase == UnitPhase.Charging;
            });
            Check(struck && held == whole, whole ? "a hit its shield soaked whole left the charge going" : "a hit its shield soaked part of broke the charge");
        }

        // --- Aimed past its range, a blast lands as far that way as it reaches; a cone and a line go off wherever they are aimed.
        foreach (var shape in new[] { AreaShape.Circle, AreaShape.Cone, AreaShape.Line })
        {
            var blast = TestStrike(0.5f, 5f); blast.Targeting = TargetType.Position; blast.Shape = shape; blast.AreaRadius = 5f; blast.ConeAngle = 90f; blast.LineWidth = 1f; blast.Range = 8f;
            var sim = DSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 4, 5000f));
            var p = sim.GetUnit("p");
            Vector3? at = null;
            RunTo(sim, 0.2f, ThenIdle(UnitCommand.UseActionAt("p", blast, new Vector3(0, 0, 30f))), () => { if (p.ActiveAction != null) at = p.ActiveAction.TargetPos; });
            Vector3 shown = sim.ClampAim(p, blast, p.Position, new Vector3(0, 0, 30f));
            Check(at.HasValue && (at.Value - shown).magnitude < 1e-3f && (shape != AreaShape.Circle || Mathf.Abs(shown.z - 8f) < 0.05f),
                shape + " aimed 30m away with 8m range: goes off, at " + (at.HasValue ? at.Value.ToString() : "nowhere") + ", as previewed");
            Check(sim.ClampAim(p, blast, p.Position, new Vector3(0, 0, 6f)) == new Vector3(0, 0, 6f), shape + " aimed within range: exactly there");
        }

        // --- Up a ledge the range is still 3D: the point brought in is within it.
        {
            var sim = LedgeSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 20, 20, 5000f));
            var p = sim.GetUnit("p");
            var blast = TestStrike(); blast.Targeting = TargetType.Position; blast.Shape = AreaShape.Circle; blast.AreaRadius = 2f; blast.Range = 7f;
            Vector3 at = sim.ClampAim(p, blast, p.Position, new Vector3(0, 2, 9f));
            Check(Vector3.Distance(at, p.Position) <= 7f && at.z > 6f && Mathf.Abs(at.y - sim.Terrain.HeightAt(at)) < 0.01f, "Clamped up on a ledge: on its ground and in range, " + at);
        }

        // --- A dash beside a wall's corner slips past it; one square into the wall stops at it.
        {
            Func<float, float, Vector3> dash = (x, forgiving) =>
            {
                var state = State(Runner("p", Team.Player, x, 0), Dummy("e", Team.Enemy, 30, 30, 5000f));
                var rules = new BattleRules { DashForgiveness = forgiving };
                var sim = new BattleSimulation(state, 7, null, new BlockPaths(new Rect(0f, 1f, 20f, 1f)), enemyAI: new ScriptAI(), rules: rules) { HoldVictory = true };
                var p = sim.GetUnit("p");
                Vector3 shown = sim.DashDestination(p, new Vector3(x, 0, 30f));
                sim.DashUnitTo(p, new Vector3(x, 0, 30f));
                RunTo(sim, 0.6f, u => UnitCommand.Idle(u.Id, 0.1f));
                Check((p.Position - shown).magnitude < 0.05f, "Dash from x " + x + " (forgiveness " + forgiving + "): lands where it was shown, " + shown);
                return p.Position;
            };
            Check(dash(0.3f, 0f).z < 1.01f, "With no forgiveness a clipped corner stops it");
            Vector3 past = dash(0.3f, 0.75f);
            Check(past.z > 2.5f && Mathf.Abs(past.x - 0.3f) <= 0.76f, "A dash clipping a corner by 0.3m slips past it");
            Check(dash(3f, 0.75f).z < 1.01f, "A dash square into the wall stops at it");
        }

        // --- A Transcended Move goes 25m along its way at most, up a ledge or at a unit too.
        {
            var sim = DSim(Runner("p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 40, 5000f), Dummy("near", Team.Enemy, 0, -20, 5000f));
            var p = sim.GetUnit("p");
            string why;
            var far = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(0, 0, 60f), out why);
            var close = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(0, 0, 24f), out why);
            Check(far != null && Mathf.Abs(far.End.z - 25f) < 0.1f && Mathf.Abs(close.End.z - 24f) < 0.1f, "Transcended Move aimed 60m away: stops 25m along, " + (far != null ? far.End.ToString() : why));
            TranscendedRoute route;
            Check(!sim.TranscendedMoves.CanReach(p, sim.GetUnit("e"), out route, out why) && why == "too far" && sim.TranscendedMoves.CanReach(p, sim.GetUnit("near"), out route, out why), "Transcended Move at a unit: 40m is too far, 20m isn't");
            var via = sim.TranscendedMoves.Plan(p, p.Position, new Vector3(20f, 0, 20f), out why, new List<Vector3> { new Vector3(0, 0, 20f) });
            Check(via != null && Mathf.Abs(via.End.z - 20f) < 0.2f && Mathf.Abs(via.End.x - 5f) < 0.2f, "Through a waypoint 20m off: 5m past it, " + (via != null ? via.End.ToString() : why));
        }

        // --- What an order would do if it connects (Forecast), shown on the bars while aiming.
        {
            var strike = TestStrike(0.3f, 3f); strike.BaseAccuracy = 0.05f;
            Func<IUnitAI, KeyValuePair<BattleSimulation, DecisionRequest>> set = ai =>
            {
                var e = U(squad.Melee, "e", Team.Enemy, 0, 1.6f); e.BaseDodge = 1f; e.MaxHealth = e.Health = 500f;
                var sim = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), e); sim.EnemyAI = ai;
                sim.SubmitCommand(UnitCommand.Idle("p", 0.2f));
                DecisionRequest asked1 = null;   // (RunToAsk would have the enemy only wait)
                for (int i = 0; i < 100 && asked1 == null; i++) { var seg = sim.RunUntilDecision(0.05f); if (seg.Decisions != null) asked1 = seg.Decisions.Find(d => d.UnitId == "p"); }
                return new KeyValuePair<BattleSimulation, DecisionRequest>(sim, asked1);
            };
            Func<KeyValuePair<BattleSimulation, DecisionRequest>, HitForecast> read = s =>
            {
                HitForecast f;
                return s.Key.Forecast(new List<UnitCommand> { UnitCommand.UseAction("p", strike, "e") }, new List<DecisionRequest> { s.Value }).TryGetValue("e", out f) ? f : null;
            };
            var bare = set(new IdleAI()); float now = bare.Key.Now; int events = bare.Key.Timeline.Events.Count, journal = bare.Key.JournalLength;
            var open = read(bare); var held = read(set(new GuardingAI()));
            Check(open != null && open.Damage > 0f && open.Blocked <= 0f, "Forecast: a 5% strike at a sure dodger shows the hit, " + (open != null ? open.Damage.ToString("0.0") : "nothing"));
            Check(open != null && held != null && held.Blocked > 0f && Mathf.Abs(held.Damage + held.Blocked - open.Damage) < 0.1f,
                "Forecast: into a guard, what it stops apart from what gets through (" + (held != null ? held.Blocked.ToString("0.0") + " and " + held.Damage.ToString("0.0") : "nothing") + ")");
            var again = read(bare);
            Check(again != null && again.Damage == open.Damage && bare.Key.Now == now && bare.Key.Timeline.Events.Count == events && bare.Key.JournalLength == journal, "Forecast: the same each time, and the battle itself is untouched");

            // The weakpoint a first strike opens, a second one breaks.
            strike.BaseAccuracy = 1f; strike.WeakpointsOnTarget = 4; strike.WeakpointSeconds = 9f;
            var sim2 = DSim(Grown("p", 0, 0, new UnitGrowth(), strike), Dummy("e", Team.Enemy, 0, 1.6f, 5000f));
            sim2.SubmitCommand(UnitCommand.UseAction("p", strike, "e"));
            var asked = RunToAsk(sim2, "p", 3f);
            HitForecast w;
            sim2.Forecast(new List<UnitCommand> { UnitCommand.UseAction("p", strike, "e") }, new List<DecisionRequest> { asked }).TryGetValue("e", out w);
            Check(w != null && w.Weakpoints.Count == 1 && w.Weakpoints[0].z < -0.5f && w.Damage > strike.Damage, "Forecast: names the weakpoint it breaks, on the striker's side, and its bonus is in (" + (w != null ? w.Weakpoints.Count + ", " + w.Damage.ToString("0.0") : "nothing") + ")");
        }
    }
}
