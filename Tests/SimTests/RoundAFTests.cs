using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>Orders handed out once each, in turn, per unit (then Wait 0.2s): a script for a test battle.</summary>
    static Func<Unit, UnitCommand> Script(params UnitCommand[] cmds)
    {
        var left = cmds.GroupBy(c => c.UnitId).ToDictionary(g => g.Key, g => new Queue<UnitCommand>(g));
        return u => { Queue<UnitCommand> q; return left.TryGetValue(u.Id, out q) && q.Count > 0 ? q.Dequeue() : UnitCommand.Wait(u.Id, 0.2f); };
    }

    /// <summary>Run in small steps until 'until' (sim seconds), answering decisions with 'decide' (player and AI alike).</summary>
    static void RunTo(BattleSimulation sim, float until, Func<Unit, UnitCommand> decide)
    {
        sim.EnemyAI = new ScriptAI { F = decide };
        for (int i = 0; i < 20000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
        {
            var seg = sim.RunUntilDecision(Mathf.Min(0.05f, until - sim.Now + 0.001f));
            if (seg.End != SegmentEnd.DecisionNeeded) continue;
            foreach (var d in seg.Decisions)
            {
                var u = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(u.Id, 0); continue; }
                if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                sim.SubmitCommand(decide(u) ?? UnitCommand.Wait(u.Id, 0.2f));
            }
        }
    }

    static IEnumerable<TimelineEvent> EvAF(BattleSimulation sim, EventType type) { return sim.Timeline.Events.Where(e => e.Type == type); }
    static float DamageBy(BattleSimulation sim, string actionId, string targetId)
    {
        return EvAF(sim, EventType.Damage).Where(e => e.TargetId == targetId && ((DamageInfo)e.Payload).ActionId == actionId).Sum(e => ((DamageInfo)e.Payload).Amount);
    }

    static void RoundAFTests()
    {
        Console.WriteLine("\nRound AF: Withering End, Madness, Splinters, Baneful Domain, Mindshatter (Paradigm User); Dreadful Fixation, Crippling Pursuit, Mental Weapon (Sharpshooter)");
        var pDef = squad.Paradigm; var sDef = squad.Sharpshooter;

        // --- Withering End: 25 ticks of 1 over the 2.5s channel, slowed meanwhile, then a heavy 15 that stuns; breaking it (out of range) skips the burst.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 8);
            var sim = DSim(p, e);
            var we = A(sim.GetUnit("p"), "withering_end");
            bool slowed = false;
            sim.EnemyAI = new ScriptAI();
            var decide = Script(UnitCommand.UseAction("p", we, "e"));
            for (int i = 0; i < 400 && sim.Now < 4.5f; i++)
            {
                RunTo(sim, sim.Now + 0.05f, decide);
                var ee = sim.GetUnit("e");
                if (ee.HasStatus(StatusIds.Withering) && ee.EffectiveMoveSpeed() < ee.MoveSpeed * 0.65f) slowed = true;
            }
            float ticks = EvAF(sim, EventType.Damage).Count(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "withering_end" && ((DamageInfo)x.Payload).Impact == ImpactType.Light);
            var burst = EvAF(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "withering_end" && ((DamageInfo)x.Payload).Impact == ImpactType.Heavy).ToList();
            bool stunned = EvAF(sim, EventType.Stun).Any(x => x.TargetId == "e");
            Check(ticks >= 24 && ticks <= 26 && burst.Count == 1 && Mathf.Abs(((DamageInfo)burst[0].Payload).Amount - 15f) < 0.01f && stunned && slowed && !sim.GetUnit("e").HasStatus(StatusIds.Withering),
                "Withering End: " + ticks + " ticks of 1, slowed " + slowed + ", stunned " + stunned + ", bursts " + burst.Count + ", then a heavy " + (burst.Count > 0 ? ((DamageInfo)burst[0].Payload).Amount.ToString("0") : "-") + " and a stun; the slow is gone after");

            var p2 = U(pDef, "p", Team.Player, 0, 0); var e2 = Dummy("e", Team.Enemy, 0, 8);
            var sim2 = DSim(p2, e2);
            var decide2 = Script(UnitCommand.UseAction("p", we, "e"));
            RunTo(sim2, 1.2f, decide2);
            sim2.GetUnit("e").Position = new Vector3(0, 0, 30);   // out of its range
            RunTo(sim2, 4f, decide2);
            var endedList = EvAF(sim2, EventType.ChannelEnded).Select(x => (ChannelInfo)x.Payload).ToList(); bool hasEnd = endedList.Count > 0; var ended = hasEnd ? endedList[0] : default(ChannelInfo);
            bool noBurst = !EvAF(sim2, EventType.Damage).Any(x => x.TargetId == "e" && ((DamageInfo)x.Payload).Impact == ImpactType.Heavy);
            Check(hasEnd && ended.Broken && noBurst, "Withering End: the target leaving its range breaks the channel (" + (hasEnd ? ended.Reason : "-") + ") and there is no burst");
        }

        // --- Madness on an enemy: it only basic-attacks the nearest of the squad while it lasts, 50% harder and 75% faster; then its own AI again.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var f = U(squad.Melee, "f", Team.Player, 3, 0);
            var b = U(enemies.Skirmisher, "b", Team.Enemy, 0, 6);
            var sim = DSim(p, f, b);
            var mad = A(sim.GetUnit("p"), "madness");
            var decide = Script(UnitCommand.UseAction("p", mad, "b"));
            float dealt = 0f, speed = 0f;
            for (int i = 0; i < 200 && sim.Now < 6f; i++)
            {
                RunTo(sim, sim.Now + 0.05f, decide);
                var bb = sim.GetUnit("b");
                if (bb.IsMaddened) { dealt = bb.DamageDealtMult(); speed = bb.EffectiveActionSpeed() / bb.ActionSpeed; }
            }
            var bu = sim.GetUnit("b");
            var madAt = EvAF(sim, EventType.StatusApplied).Where(x => x.TargetId == "b" && (string)x.Payload == StatusIds.Madness).Select(x => x.SimTime).FirstOrDefault();
            var started = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "b" && x.SimTime > madAt && x.SimTime < madAt + 3f).Select(x => ((ActionStartedInfo)x.Payload).ActionId).ToList();
            var after = EvAF(sim, EventType.ActionStarted).Where(x => x.ActorId == "b" && x.SimTime > madAt + 3.05f).Select(x => ((ActionStartedInfo)x.Payload).ActionId).ToList();
            bool onlyStrike = started.Count > 0 && started.All(id => id == bu.BasicAttackId);
            Check(madAt > 0f && onlyStrike && Mathf.Abs(dealt - 1.5f) < 0.01f && Mathf.Abs(speed - 1.75f) < 0.01f && after.All(id => id == "wait"),
                "Madness on an enemy: " + started.Count + " actions while mad, all its basic attack (" + bu.BasicAttackId + "); x" + dealt.ToString("0.##") + " damage, x" + speed.ToString("0.##") + " action speed; after it, its own (scripted) waits");
        }

        // --- Madness on a squad unit: no orders asked of it while it lasts; it strikes on its own; its orders come back after.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var f = U(squad.Melee, "f", Team.Player, 3, 0);
            var e = Dummy("e", Team.Enemy, 3, 7);
            var sim = DSim(p, f, e);
            var mad = A(sim.GetUnit("p"), "madness");
            sim.SubmitCommand(UnitCommand.UseAction("p", mad, "f"));
            var asked = new List<float>();
            for (int i = 0; i < 2000 && sim.Now < 6f; i++)
            {
                var seg = sim.RunUntilDecision(0.05f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    if (d.UnitId == "f" && d.Kind == DecisionKind.Action) asked.Add(sim.Now);
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.3f));
                }
            }
            var madAt = EvAF(sim, EventType.StatusApplied).Where(x => x.TargetId == "f" && (string)x.Payload == StatusIds.Madness).Select(x => x.SimTime).FirstOrDefault();
            int slashes = EvAF(sim, EventType.ActionStarted).Count(x => x.ActorId == "f" && x.SimTime > madAt && x.SimTime < madAt + 3f && ((ActionStartedInfo)x.Payload).ActionId == "slash");
            bool none = !asked.Any(t => t > madAt + 0.05f && t < madAt + 2.9f), back = asked.Any(t => t > madAt + 3f);
            Check(madAt > 0f && slashes >= 2 && none && back, "Madness on the Fighter: it slashed " + slashes + " times by itself, was asked for no orders while mad, and is asked again after");
        }

        // --- Madness without a basic attack: it comes at the nearest enemy with what MADNESS lends it (RoundAITests).
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 6);
            var sim = DSim(p, e);
            float before = FlatD(sim.GetUnit("e").Position, sim.GetUnit("p").Position);
            RunTo(sim, 3.5f, Script(UnitCommand.UseAction("p", A(sim.GetUnit("p"), "madness"), "e")));
            float d = FlatD(sim.GetUnit("e").Position, sim.GetUnit("p").Position);
            Check(string.IsNullOrEmpty(sim.GetUnit("e").BasicAttackId) && d < before - 3f, "Madness on a unit with no basic attack: it closed in, " + before.ToString("0.0") + "m -> " + d.ToString("0.0") + "m");
        }

        // --- Splinters: three stacks; an Unravel deals 3 x 15 more and stuns 0.6s longer, and they are gone.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 8);
            var sim = DSim(p, e);
            var sp = A(sim.GetUnit("p"), "splinters");
            RunTo(sim, 3f, Script(UnitCommand.UseAction("p", sp, "e"), UnitCommand.UseAction("p", sp, "e"), UnitCommand.UseAction("p", sp, "e")));
            var ee = sim.GetUnit("e");
            var st = ee.GetStatus(StatusIds.Splinter);
            int stacks = st != null ? st.Stacks : 0;
            float hp = ee.Health;
            sim.UnravelUnit(ee, sim.GetUnit("p"));
            float stun = ee.PhaseEndsAt - sim.Now;
            Check(stacks == 3 && Mathf.Abs(hp - ee.Health - 45f) < 0.01f && Mathf.Abs(stun - (BattleSimulation.UnravelStunSeconds + 0.6f)) < 0.01f && !ee.HasStatus(StatusIds.Splinter),
                "Splinters: " + stacks + " stacks; the Unravel dealt " + (hp - ee.Health).ToString("0") + " more and stuns for " + stun.ToString("0.00") + "s; none left");
            Check(EvAF(sim, EventType.StatusStacks).Count(x => x.ActorId == "e" && ((StatusStacksInfo)x.Payload).Id == StatusIds.Splinter) == 3 && EvAF(sim, EventType.AbilityFx).Any(x => ((FxInfo)x.Payload).Kind == "splinters_burst"),
                "Splinters: the view hears each stack (to draw them lodged) and the burst");
        }

        // --- Baneful Domain: about 5/s growing 20% a second (12 over 2s); recast while up: +15 strain, the same zone renewed, its growth kept.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 10);
            var sim = DSim(p, e);
            var bd = A(sim.GetUnit("p"), "baneful_domain");
            RunTo(sim, 4f, Script(UnitCommand.UseActionAt("p", bd, new Vector3(0, 0, 10))));
            float one = DamageBy(sim, "baneful_domain", "e");
            Check(Mathf.Abs(one - 12f) < 1.2f && sim.GetUnit("p").Strain < 0.01f, "Baneful Domain: " + one.ToString("0.0") + " damage over its 2s (about 12: 5/s growing 20% a second), no strain");

            var p2 = U(pDef, "p", Team.Player, 0, 0); var e2 = Dummy("e", Team.Enemy, 0, 10);
            var sim2 = DSim(p2, e2);
            var bd2 = A(sim2.GetUnit("p"), "baneful_domain");
            RunTo(sim2, 6f, Script(UnitCommand.UseActionAt("p", bd2, new Vector3(0, 0, 10)), UnitCommand.UseActionAt("p", bd2, new Vector3(5, 0, 0))));
            var starts = EvAF(sim2, EventType.AuraStarted).Select(x => (AuraInfo)x.Payload).ToList();
            var endAt = EvAF(sim2, EventType.AuraEnded).Select(x => x.SimTime).FirstOrDefault();
            var first = EvAF(sim2, EventType.AuraStarted).First().SimTime;
            float two = DamageBy(sim2, "baneful_domain", "e");
            var spent = EvAF(sim2, EventType.ActionStarted).Where(x => x.ActorId == "p" && ((ActionStartedInfo)x.Payload).ActionId == "baneful_domain").ToList();
            Check(starts.Count == 2 && starts[0].Id == starts[1].Id && Vector3.Distance(starts[1].Center, starts[0].Center) < 0.01f && endAt - first > 3f && two > one * 1.9f,
                "Baneful Domain recast: the same zone renewed in place (up " + (endAt - first).ToString("0.0") + "s), " + two.ToString("0.0") + " damage in all");
            float cost = ActionBehaviors.Get("baneful_domain").StrainCost(sim2, sim2.GetUnit("p"), bd2, null);
            Check(Mathf.Abs(cost) < 0.01f && spent.Count == 2, "Baneful Domain: no zone up, no strain cost (" + cost + ")");
            var p3 = U(pDef, "p", Team.Player, 0, 0); var sim3 = DSim(p3, Dummy("e", Team.Enemy, 0, 10));
            RunTo(sim3, 1.75f, Script(UnitCommand.UseActionAt("p", A(sim3.GetUnit("p"), "baneful_domain"), new Vector3(0, 0, 10))));
            float upCost = ActionBehaviors.Get("baneful_domain").StrainCost(sim3, sim3.GetUnit("p"), A(sim3.GetUnit("p"), "baneful_domain"), null);
            Check(sim3.HasAura(sim3.GetUnit("p"), A(sim3.GetUnit("p"), "baneful_domain")) && Mathf.Abs(upCost - 15f) < 0.01f, "Baneful Domain: with its zone up, a recast costs " + upCost + " strain");
        }

        // --- Mindshatter: 15 heavy; Transcended at 50 strain on the target, +1% per strain on each, then its user Unravels.
        {
            var p = U(pDef, "p", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 8);
            var sim = DSim(p, e);
            var ms = A(sim.GetUnit("p"), "mindshatter");
            RunTo(sim, 2.5f, Script(UnitCommand.UseAction("p", ms, "e")));
            float plain = DamageBy(sim, "mindshatter", "e");

            var p2 = U(pDef, "p", Team.Player, 0, 0); var e2 = Dummy("e", Team.Enemy, 0, 8);
            e2.Strain = 50f; e2.LastStrainGainAt = 999f;   // no recovery during the test
            var sim2 = DSim(p2, e2);
            float own = 0f;
            sim2.Triggers.Subscribe(TriggerType.ActionResolved, c => { if (c.Subject.Id == "p") own = c.Subject.Strain; });
            sim2.GetUnit("e").LastStrainGainAt = 999f;
            RunTo(sim2, 2.5f, Script(UnitCommand.UseAction("p", ms, "e").Transcended(true)));
            float tr = DamageBy(sim2, "mindshatter", "e");
            float tStrain = 50f;
            float expect = 15f * (1f + tStrain * 0.01f + own * 0.01f);
            bool unravelled = EvAF(sim2, EventType.Unravel).Any(x => x.TargetId == "p");
            Check(Mathf.Abs(plain - 15f) < 0.01f && Mathf.Abs(tr - expect) < 0.6f && own >= 49f && unravelled,
                "Mindshatter: " + plain.ToString("0") + "; Transcended at " + tStrain + " target / " + own.ToString("0") + " own strain: " + tr.ToString("0.0") + " (expected " + expect.ToString("0.0") + "), and the Paradigm User Unraveled");
        }

        // --- Dreadful Fixation: rooted 2s (a walk order is refused), no hit roll.
        {
            var s = U(sDef, "s", Team.Player, 0, 0); var e = Dummy("e", Team.Enemy, 0, 12);
            var sim = DSim(s, e);
            RunTo(sim, 0.6f, Script(UnitCommand.UseAction("s", A(sim.GetUnit("s"), "dreadful_fixation"), "e")));
            var ee = sim.GetUnit("e");
            var root = ee.GetStatus(StatusIds.Rooted);
            Check(root != null && ee.IsRooted && Mathf.Abs(root.ExpiresAt - sim.Now - 2f) < 0.25f, "Dreadful Fixation: the target is ROOTED for " + (root != null ? (root.ExpiresAt - sim.Now).ToString("0.0") : "-") + "s more");
        }

        // --- Crippling Pursuit: a 6m dash; for 2s the Sharpshooter deals 30% less and its hits CRIPPLE (half speed and dodges, no dashes).
        {
            var s = U(sDef, "s", Team.Player, 0, 0); var e = U(enemies.Skirmisher, "e", Team.Enemy, 0, 14); e.BaseDodge = 0f;
            var sim = DSim(s, e);
            var su = sim.GetUnit("s");
            var cp = A(su, "crippling_pursuit");
            var rifleShot = su.Actions.First(a => a.Id == su.BasicAttackId);
            RunTo(sim, 0.6f, Script(UnitCommand.UseActionAt("s", cp, new Vector3(0, 0, 6))));
            float moved = FlatD(sim.GetUnit("s").Position, Vector3.zero);
            bool rounds = sim.GetUnit("s").HasStatus(StatusIds.CripplingRounds);
            RunTo(sim, 1.6f, Script(UnitCommand.UseAction("s", rifleShot, "e")));
            var ee = sim.GetUnit("e");
            float shot = DamageBy(sim, rifleShot.Id, "e");
            bool crippled = EvAF(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Crippled);
            float move = 0f, dash = 0f; string why = null;
            var cr = ee.GetStatus(StatusIds.Crippled);
            if (cr != null)
            {
                move = ee.EffectiveMoveSpeed() / (ee.MoveSpeed * ee.StatusMultiplier(StatId.ActionSpeed));
                dash = ee.DashDistanceNow() / ee.DashDistance;
            }
            Check(Mathf.Abs(moved - 6f) < 0.3f && rounds, "Crippling Pursuit: dashed " + moved.ToString("0.0") + "m and loaded CRIPPLING ROUNDS");
            Check(Mathf.Abs(shot - rifleShot.Damage * 0.7f) < 0.05f && crippled && Mathf.Abs(move - 0.5f) < 0.01f && Mathf.Abs(dash - 0.5f) < 0.01f,
                "Crippling Pursuit: the shot did " + shot.ToString("0.0") + " (70% of " + rifleShot.Damage + ") and CRIPPLED: x" + move.ToString("0.##") + " walking, x" + dash.ToString("0.##") + " dodges");
            var e2 = U(enemies.Skirmisher, "e", Team.Enemy, 0, 6); var s2 = U(sDef, "s", Team.Player, 0, 0);
            var sim2 = DSim(s2, e2);
            var ce = sim2.GetUnit("e");
            sim2.ApplyStatus(ce, cp.TargetStatusesOnHit[0].Create(sim2.Now, "s"), sim2.GetUnit("s"));
            var args = new object[] { ce, UnitCommand.UseActionAt("e", ce.DashAction(), ce.Position + Vector3.right * 2f), null };
            bool ok = (bool)typeof(BattleSimulation).GetMethod("TryStartCommand", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(sim2, args);
            Check(!ok && ((string)args[2] ?? "").StartsWith("crippled"), "CRIPPLED: a Dash is refused (" + args[2] + ")");
        }

        // --- Mental Weapon: the ally's next single-target hit fires the bullet 0.5s later (13 heavy, stun); one bullet only.
        {
            var s = U(sDef, "s", Team.Player, 0, -6); var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, 1.5f);
            var sim = DSim(s, f, e);
            var mw = A(sim.GetUnit("s"), "mental_weapon");
            var slash = A(sim.GetUnit("f"), "slash");
            var decide = Script(UnitCommand.UseAction("s", mw, "f"), UnitCommand.Wait("f", 1.0f), UnitCommand.UseAction("f", slash, "e"), UnitCommand.UseAction("f", slash, "e"), UnitCommand.UseAction("f", slash, "e"));
            RunTo(sim, 4f, decide);
            var slashes = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "f" && x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "slash").Select(x => x.SimTime).ToList();
            var bullets = EvAF(sim, EventType.Damage).Where(x => x.ActorId == "s" && x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "mental_weapon").ToList();
            var fx = EvAF(sim, EventType.AbilityFx).Where(x => ((FxInfo)x.Payload).Kind == MentalWeaponBehavior.FxKind).ToList();
            float delay = bullets.Count > 0 && slashes.Count > 0 ? bullets[0].SimTime - slashes[0] : -1f;
            var bi = bullets.Count > 0 ? (DamageInfo)bullets[0].Payload : default(DamageInfo);
            Check(slashes.Count >= 2 && bullets.Count == 1 && Mathf.Abs(delay - 0.5f) < 0.06f && bi.Impact == ImpactType.Heavy && Mathf.Abs(bi.Amount - 13f) < 0.01f && fx.Count == 1 && fx[0].ActorId == "f"
                  && EvAF(sim, EventType.Stun).Any(x => x.TargetId == "e" && x.SimTime >= bullets[0].SimTime - 1e-3f) && !sim.GetUnit("f").HasStatus(StatusIds.MentalWeapon),
                "Mental Weapon: " + slashes.Count + " slashes, one bullet " + delay.ToString("0.00") + "s after the first (" + (bullets.Count > 0 ? bi.Amount.ToString("0") + " " + bi.Impact : "-") + "), out of the Fighter, and the status is spent");
        }

        // --- Smoke: random battles where the squad uses everything (the new abilities included), no errors.
        {
            var used = new HashSet<string>();
            var ids = new[] { "withering_end", "splinters", "baneful_domain", "mindshatter", "dreadful_fixation", "crippling_pursuit", "mental_weapon" };
            int errors = 0;
            for (int seed = 0; seed < 8; seed++)
            {
                try
                {
                    var units = new List<Unit>
                    {
                        U(pDef, "p", Team.Player, -3, -8), U(sDef, "s", Team.Player, 3, -8), U(squad.Melee, "f", Team.Player, 0, -6), U(squad.Tank, "t", Team.Player, -6, -6),
                        U(enemies.Skirmisher, "x0", Team.Enemy, -4, 8), U(enemies.Brutebeast, "x1", Team.Enemy, 4, 8), U(enemies.Caster, "x2", Team.Enemy, 0, 10), U(enemies.Healer, "x3", Team.Enemy, 6, 12),
                    };
                    var st = new BattleState(); st.Units.AddRange(units);
                    var sim = new BattleSimulation(st, 500 + seed);
                    var rnd = new RandomAI(seed);
                    sim.EnemyAI = new RandomAI(seed + 50);
                    var pick = new System.Random(seed + 7);
                    Func<Unit, UnitCommand> decide = u =>
                    {
                        // Now and then a dash of Crippling Pursuit toward the nearest enemy (the random AI only aims a point already in reach).
                        var cp = u.Actions.FirstOrDefault(a => a.Id == "crippling_pursuit");
                        var near = sim.NearestEnemy(u);
                        string why;
                        if (cp != null && near != null && pick.NextDouble() < 0.25 && sim.CanAfford(u, cp, out why))
                        {
                            Vector3 d = near.Position - u.Position; d.y = 0f;
                            return UnitCommand.UseActionAt(u.Id, cp, u.Position + d.normalized * Mathf.Min(5f, d.magnitude));
                        }
                        return rnd.Decide(sim, u);
                    };
                    Run(sim, decide, 400);
                    foreach (var x in EvAF(sim, EventType.ActionStarted)) { var id = ((ActionStartedInfo)x.Payload).ActionId; if (ids.Contains(id)) used.Add(id); }
                }
                catch (Exception ex) { errors++; if (errors <= 2) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
            }
            Check(errors == 0 && used.Count == ids.Length, "Smoke: 8 random battles, no errors; new abilities used: " + string.Join(", ", used) + (used.Count < ids.Length ? "; never: " + string.Join(", ", ids.Except(used)) : ""));
        }
    }
}
