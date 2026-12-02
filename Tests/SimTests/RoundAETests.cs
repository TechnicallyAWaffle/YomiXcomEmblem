using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static float PartValue(ActionDefinition def)
    {
        return (float)typeof(DeliverancePartAI).GetMethod("Value", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { def });
    }

    static float FlatD(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

    /// <summary>
    /// The battle log run over a whole timeline the way the HUD sees it (units known from the start and as they spawn),
    /// collecting every "?" case and one line written for it.
    /// </summary>
    static List<string> LogLines(BattleSimulation sim, Dictionary<string, KeyValuePair<int, string>> unknown)
    {
        var names = new Dictionary<string, string>();
        var defs = new Dictionary<string, ActionDefinition>();
        Action<Unit> know = u => { names[u.Id] = u.DisplayName; foreach (var a in u.Actions) for (var d = a; d != null && !defs.ContainsKey(d.Id); d = d.LinkedAction) defs[d.Id] = d; };
        foreach (var u in sim.Timeline.InitialState.Units) know(u);
        var lines = new List<string>();
        string current = null;
        var text = new BattleLogText
        {
            UnitName = id => { string n; return id != null && names.TryGetValue(id, out n) ? n : null; },
            Action = id => { ActionDefinition d; return id != null && defs.TryGetValue(id, out d) ? d : null; },
            Suspended = id => false,
            Unknown = c => { current = c; },
        };
        foreach (var e in sim.Timeline.Events)
        {
            current = null;
            string line = text.Line(e);
            if (line != null) lines.Add(line);
            if (current != null && unknown != null)
            {
                KeyValuePair<int, string> was;
                unknown.TryGetValue(current, out was);
                unknown[current] = new KeyValuePair<int, string>(was.Key + 1, was.Value ?? line + "   [" + e.Type + "]");
            }
            if (e.Type == EventType.UnitSpawned && ((SpawnInfo)e.Payload).Unit != null) know(((SpawnInfo)e.Payload).Unit);
        }
        return lines;
    }

    /// <summary>A free-for-all smoke battle: the squad against 'foes' (by the sim's AI), random squad orders.</summary>
    static BattleSimulation SmokeBattle(int seed, IEnumerable<KeyValuePair<UnitDefinition, Team>> foes, float seconds, Action<BattleSimulation> setup = null)
    {
        var units = new List<Unit>();
        var cls = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm };
        for (int i = 0; i < 4; i++) units.Add(U(cls[i], "p" + i, Team.Player, -4.5f + 3f * i, -8f));
        int k = 0;
        foreach (var f in foes) { units.Add(U(f.Key, "x" + k, f.Value, -6f + 3f * (k % 5), 8f + 3f * (k / 5))); k++; }
        var st = new BattleState(); st.Units.AddRange(units);
        var sim = new BattleSimulation(st, 300 + seed);
        if (setup != null) setup(sim);
        var rng = new System.Random(seed);
        for (int i = 0; i < 600 && sim.Outcome == BattleOutcome.InProgress && sim.Now < seconds; i++)
        {
            var seg = sim.RunUntilDecision(30f);
            if (seg.End != SegmentEnd.DecisionNeeded) break;
            foreach (var dq in seg.Decisions)
            {
                var u = sim.GetUnit(dq.UnitId);
                if (dq.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(u.Id, rng.Next(8)); continue; }
                if (dq.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(u)); continue; }
                // Now and then a self-cast or a point-aimed ability, so the log's wording for those shows up too.
                var odd = u.Actions.Where(a => a != null && (a.Targeting == TargetType.Self || a.Targeting == TargetType.Position) && sim.CanAfford(u, a, out _, null)).ToList();
                if (odd.Count > 0 && rng.NextDouble() < 0.2)
                {
                    var a = odd[rng.Next(odd.Count)];
                    var foe = sim.NearestEnemy(u);
                    sim.SubmitCommand(a.Targeting == TargetType.Self ? UnitCommand.UseAction(u.Id, a, u.Id) : UnitCommand.UseActionAt(u.Id, a, foe != null ? foe.Position : u.Position));
                    continue;
                }
                sim.SubmitCommand(AutoDecideFor(sim, u, rng));
            }
        }
        return sim;
    }

    static void RoundAETests()
    {
        Console.WriteLine("\nRound AE: the battle log, enemy passives, Deliverance phase one (everyone stunned, the split rises), phase two (parts scatter, Imprint first, range)");

        // --- The log: a self-cast reads "uses"; a Heavy impact is red and in capitals, a Light one blue.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var g = U(squad.Tank, "g", Team.Player, 0, 2);
            var defs = f.Actions.Concat(g.Actions).GroupBy(a => a.Id).ToDictionary(x => x.Key, x => x.First());
            var text = new BattleLogText { UnitName = id => id == "f" ? "Fighter" : id == "g" ? "Tank" : null, Action = id => { ActionDefinition d; return id != null && defs.TryGetValue(id, out d) ? d : null; } };
            var block = f.Actions.First(a => a.BehaviorId == "block");
            string self = text.Line(new TimelineEvent { Type = EventType.ActionStarted, ActorId = "f", TargetId = "f", Payload = new ActionStartedInfo { ActionId = block.Id } });
            string selfT = text.Line(new TimelineEvent { Type = EventType.ActionStarted, ActorId = "f", TargetId = "f", Payload = new ActionStartedInfo { ActionId = block.Id, Transcended = true } });
            string on = text.Line(new TimelineEvent { Type = EventType.ActionStarted, ActorId = "f", TargetId = "g", Payload = new ActionStartedInfo { ActionId = "slash" } });
            string heavy = text.Line(new TimelineEvent { Type = EventType.Damage, ActorId = "f", TargetId = "g", Payload = new DamageInfo { ActionId = "slash", Amount = 12f, Impact = ImpactType.Heavy } });
            string light = text.Line(new TimelineEvent { Type = EventType.Damage, ActorId = "f", TargetId = "g", Payload = new DamageInfo { ActionId = "slash", Amount = 5f, Impact = ImpactType.Light } });
            Check(self == "Fighter uses " + block.DisplayName && selfT == "Fighter uses TRANSCENDED " + block.DisplayName && on.StartsWith("Fighter winds up Slash on Tank"),
                "Log: \"" + self + "\", \"" + selfT + "\", \"" + on + "\"");
            var point = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm }.SelectMany(c => U(c, "z", Team.Player, 0, 0).Actions).First(a => a != null && a.Targeting == TargetType.Position);
            defs[point.Id] = point;
            string prepares = text.Line(new TimelineEvent { Type = EventType.ActionStarted, ActorId = "f", TargetId = null, Payload = new ActionStartedInfo { ActionId = point.Id } });
            string arrives = text.Line(new TimelineEvent { Type = EventType.UnitSpawned, ActorId = null, TargetId = "g", Payload = new SpawnInfo { Unit = g } });
            string summons = text.Line(new TimelineEvent { Type = EventType.UnitSpawned, ActorId = "f", TargetId = "g", Payload = new SpawnInfo { Unit = g } });
            Check(prepares == "Fighter prepares " + point.DisplayName && arrives == null && summons != null, "Log: \"" + prepares + "\"; a reinforcement's arrival writes nothing; a summon still does (\"" + summons + "\")");
            Check(heavy == "<color=" + BattleLogText.HeavyColor + ">FIGHTER HITS TANK WITH SLASH FOR 12</color>" && light == "<color=" + BattleLogText.LightColor + ">Fighter hits Tank with Slash for 5</color>",
                "Log: heavy \"" + heavy + "\", light \"" + light + "\"");
        }

        // --- Every "?" the log writes, across battles of every kind (reported, for the user to word).
        {
            var unknown = new Dictionary<string, KeyValuePair<int, string>>();
            int errors = 0, lines = 0;
            var all = new[] { enemies.Sniper, enemies.Assassin, enemies.Skirmisher, enemies.Healer, enemies.Caster, enemies.Brutebeast, enemies.Wraith, enemies.Monarch, enemies.Zola, enemies.Primavaeran, enemies.Exemplar };
            var battles = new List<Func<BattleSimulation>>();
            for (int s = 0; s < 3; s++)
            {
                int seed = s;
                battles.Add(() => SmokeBattle(seed, all.Skip(seed * 4).Take(4).Select(d => new KeyValuePair<UnitDefinition, Team>(d, Team.Enemy)), 90f));
                battles.Add(() => SmokeBattle(10 + seed, new[] { new KeyValuePair<UnitDefinition, Team>(enemies.Deliverance, Team.Rogue) }, 100f,
                    sim => sim.Reinforcements.StartWaves(new[] { enemies.Brutebeast, enemies.Assassin, enemies.Caster }, Team.Enemy, 3f, 8f, 2, 4)));
                battles.Add(() => SmokeBattle(20 + seed, new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex }.Select(d => new KeyValuePair<UnitDefinition, Team>(d, Team.Rogue)), 100f));
            }
            battles.Add(() => SmokeBattle(40, all.Select(d => new KeyValuePair<UnitDefinition, Team>(d, Team.Enemy)), 60f));
            foreach (var b in battles)
            {
                try { lines += LogLines(b(), unknown).Count; }
                catch (Exception ex) { errors++; if (errors <= 2) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
            }
            foreach (var u in unknown.OrderByDescending(x => x.Value.Key)) Console.WriteLine("     ? x" + u.Value.Key + "  " + u.Key + "\n         e.g. " + u.Value.Value);
            Check(errors == 0 && lines > 1000 && unknown.Count == 0, "Log: " + battles.Count + " battles, " + lines + " lines, no errors; " + unknown.Count + " kinds of \"?\" (listed above)");
        }

        // --- Enemy passives have a name and a description.
        {
            var ids = new[] { enemies.Monarch, enemies.Deliverance, enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex }.SelectMany(d => d.Passives).Distinct().ToList();
            var missing = ids.Where(id => PassiveDisplay.DescriptionOf(id) == null).ToList();
            Check(ids.Count >= 9 && missing.Count == 0, "Passives: " + ids.Count + " enemy passives all described (" + string.Join(", ", ids.Select(PassiveDisplay.NameOf)) + ")" + (missing.Count > 0 ? "; missing " + string.Join(", ", missing) : ""));
        }

        // --- Freedom's Embrace stuns every other unit on the map, either side's, even an Unstoppable one.
        {
            var sim = DSim(U(enemies.Deliverance, "d", Team.Rogue, 0, 0), U(squad.Melee, "f", Team.Player, 0, 8), Dummy("e1", Team.Enemy, 10, 0), Dummy("e2", Team.Enemy, -10, 0));
            var e2 = sim.GetUnit("e2");
            sim.ApplyStatus(e2, new StatusEffect { Id = StatusIds.Unstoppable, SourceId = "e2", ExpiresAt = float.MaxValue, Flags = StatusFlags.Unstoppable }, e2);
            DeliverancePassives.UnleashFreedomsEmbrace(sim, sim.GetUnit("d"));
            bool all = new[] { "f", "e1", "e2" }.All(id => sim.GetUnit(id).Phase == UnitPhase.Stunned);
            Check(all && sim.GetUnit("d").Phase != UnitPhase.Stunned && Math.Abs(sim.Rules.Deliverance.FreedomsEmbraceResetAfter - 0.5f) < 1e-4f,
                "Freedom's Embrace: the squad, both enemies (one Unstoppable) stunned; Deliverance free; orders under 0.5s don't reset its clock");
        }

        // --- Split The Minds: everyone else stunned for the windup; it rises into the air; the parts land and dash 20m+ out.
        {
            var d = U(enemies.Deliverance, "d", Team.Rogue, 0, 0); d.Health = 5f;
            var sim = DSim(d, U(squad.Melee, "f", Team.Player, 0, 1.6f), U(squad.Tank, "t", Team.Player, 6, 6), Dummy("e1", Team.Enemy, 12, 0));
            d = sim.GetUnit("d");
            int n = 0; bool stunned = false; float windup = 0f;
            Run(sim, u =>
            {
                if (u.Id == "f" && n++ == 0) return UnitCommand.UseAction(u.Id, A(u, "slash"), "d");
                return UnitCommand.Wait(u.Id, 0.3f);
            }, 3);
            Run(sim, u => UnitCommand.Wait(u.Id, 0.3f), 40);
            // Read it back from the timeline: no one decides anything during the windup (everyone is stunned).
            var start = Ev(sim, EventType.ActionStarted).FirstOrDefault(x => x.ActorId == "d" && ((ActionStartedInfo)x.Payload).ActionId == "split_the_minds");
            if (start.Payload != null)
            {
                windup = ((ActionStartedInfo)start.Payload).Windup;
                stunned = new[] { "f", "t", "e1" }.All(id => Ev(sim, EventType.Stun).Any(x => x.TargetId == id && Math.Abs(x.SimTime - start.SimTime) < 1e-3f && ((StunInfo)x.Payload).Duration >= windup - 0.05f));
            }
            var rise = Ev(sim, EventType.Lift).Where(x => x.ActorId == "d" && ((LiftInfo)x.Payload).Hover).Select(x => (LiftInfo)x.Payload).FirstOrDefault();
            bool rose = rise.To.y - rise.From.y >= sim.Rules.Deliverance.SplitRiseHeight - 0.01f && Math.Abs(rise.RiseSeconds - windup) < 0.1f;
            var parts = sim.State.Units.Where(u => u.Team == Team.Enemy && u.IsAlive && new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex }.Contains(u.Definition)).ToList();
            var dist = parts.Select(p => FlatD(p.Position, Vector3.zero)).ToList();
            bool landed = parts.All(p => Math.Abs(p.Position.y) < 0.1f);
            Check(stunned && windup > 1f, "Split The Minds: the squad and the enemy are stunned for the whole " + windup.ToString("0.0") + "s windup");
            Check(rose, "Split The Minds: Deliverance rises " + (rise.To.y - rise.From.y).ToString("0.#") + "m over " + rise.RiseSeconds.ToString("0.0") + "s");
            Check(parts.Count == 4 && landed && dist.All(x => x >= sim.Rules.Deliverance.PartScatterDistance - 0.05f), "Split The Minds: the parts land and dash out to " + string.Join(", ", dist.Select(x => x.ToString("0.#") + "m")));
        }

        // --- Enemies would rather fight the squad than Deliverance's side: 20% by distance.
        {
            var sim = DSim(Dummy("e", Team.Enemy, 0, 0), Dummy("r", Team.Rogue, 9, 0), Dummy("p", Team.Player, -10, 0), Dummy("r2", Team.Rogue, 0, 8.5f), Dummy("p2", Team.Player, 0, -10.5f));
            var e = sim.GetUnit("e");
            var first = sim.NearestEnemy(e);
            sim.GetUnit("p").Health = 0f; sim.GetUnit("p").Phase = UnitPhase.Dead;
            var second = sim.NearestEnemy(e);
            var r = sim.GetUnit("r");
            Check(first.Id == "p" && second.Id == "r2" && Math.Abs(sim.TargetWeight(e, r) - 1.2f) < 1e-4f && sim.TargetWeight(r, e) == 1f && sim.TargetWeight(e, sim.GetUnit("p2")) == 1f,
                "Target weight: the enemy picks the squad unit 10m off over Deliverance's 9m; 10.5m loses to 8.5m; only the Enemy side weighs it");
        }

        // --- Imprint comes first until 5 copies; then the copies come first.
        {
            var pool = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm }.Select((c, i) => U(c, "c" + i, Team.Player, 40, i)).SelectMany(u => u.Actions)
                       .Where(a => a != null && DeliveranceParts.Copyable(a)).GroupBy(a => a.Id).Select(x => x.First()).ToList();
            var slash = pool.First(a => a.Id == "slash");
            var others = pool.Where(a => a.Id != "slash").ToList();
            Func<int, string> decideWith = copies =>
            {
                var wex = U(enemies.Wex, "w", Team.Rogue, 0, 0);
                var f = U(squad.Melee, "f", Team.Player, 0, 1.4f);
                var sim = DScript(null, wex, f);
                wex = sim.GetUnit("w"); f = sim.GetUnit("f");
                var imprint = A(wex, "imprint_upon_itself");
                DeliveranceParts.Imprint(sim, wex, f, imprint, 0f, 0f, 0f, 0f, slash);
                for (int i = 1; i < copies; i++) { DeliveranceParts.Imprint(sim, wex, f, imprint, 0f, 0f, 0f, 0f, others[i]); }
                var cmd = new WexAI().Decide(sim, wex);
                return cmd != null && cmd.Action != null ? cmd.Action.Id : cmd != null ? cmd.Type.ToString() : "null";
            };
            string at1 = decideWith(1), at4 = decideWith(4), at5 = decideWith(5);
            Check(at1 == "imprint_upon_itself" && at4 == "imprint_upon_itself" && at5 != "imprint_upon_itself",
                "Imprint first: with 1 and 4 copies it Imprints over a Slash in reach (" + at1 + ", " + at4 + "); with 5 it uses " + at5);

            // Out of Imprint's reach with fewer than 5: it walks toward the squad unit that has something to copy.
            var w2 = U(enemies.Wex, "w", Team.Rogue, 0, 0);
            var far = U(squad.Melee, "f", Team.Player, 0, 40f);
            var sim2 = DScript(null, w2, far);
            var go = new WexAI().Decide(sim2, sim2.GetUnit("w"));
            Check(go != null && go.Type == CommandType.Move && go.TargetPos.z > 10f, "Imprint first: out of its reach, it walks toward the squad unit to copy (to z=" + (go != null ? go.TargetPos.z.ToString("0") : "-") + ")");
        }

        // --- Range: a long-range copy isn't used at point blank when a short one is there, or at all if it can back off.
        {
            var pool = new[] { squad.Melee, squad.Sharpshooter, squad.Tank, squad.Paradigm }.Select((c, i) => U(c, "c" + i, Team.Player, 40, i)).SelectMany(u => u.Actions)
                       .Where(a => a != null && DeliveranceParts.Copyable(a) && a.Targeting == TargetType.Enemy && a.Damage > 0f && !a.IsCharge && a.ChannelSeconds <= 0f && string.IsNullOrEmpty(a.RequiredStatus))
                       .GroupBy(a => a.Id).Select(x => x.First()).ToList();
            var longShot = pool.Where(a => a.IsRanged && a.Range > 12f && a.StrainOnSelf <= 10f).OrderByDescending(PartValue).First();
            var shortHit = pool.Where(a => !a.IsRanged && a.Range <= 3f && PartValue(a) < PartValue(longShot)).OrderByDescending(PartValue).First();
            Func<float, bool, string> pick = (dist, withShort) =>
            {
                var wex = U(enemies.Wex, "w", Team.Rogue, 0, 0);
                var t = Dummy("t", Team.Player, 0, dist, 5000f);
                var sim = DScript(null, wex, t);
                wex = sim.GetUnit("w"); t = sim.GetUnit("t");
                var imprint = A(wex, "imprint_upon_itself");
                var copies = new List<ActionDefinition> { longShot };
                if (withShort) copies.Add(shortHit);
                foreach (var c in copies) { DeliveranceParts.Imprint(sim, wex, t, imprint, 0f, 0f, 0f, 0f, c); }
                for (int i = copies.Count; i < 5; i++) wex.Imprinted.Add("pad" + i);   // past Imprint-first
                t.Actions = new List<ActionDefinition>();   // nothing new to copy
                var cmd = new WexAI().Decide(sim, wex);
                return cmd == null ? "null" : cmd.Action != null ? cmd.Action.Id : cmd.Type.ToString();
            };
            string close = pick(1.3f, true), mid = pick(longShot.Range * 0.8f, true), alone = pick(1.3f, false);
            Check(close == shortHit.Id && mid == longShot.Id && alone == "Move",
                "Range: " + longShot.DisplayName + " (" + longShot.Range.ToString("0") + "m, worth " + PartValue(longShot).ToString("0") + ") vs " + shortHit.DisplayName + " (worth " + PartValue(shortHit).ToString("0") + "): at 1.3m " + close + ", at " + (longShot.Range * 0.8f).ToString("0") + "m " + mid + "; with only the long one at 1.3m it backs off (" + alone + ")");
        }

        // --- Smoke: phase two with the new AI, and the scatter, through a real split.
        {
            int errors = 0, imprints = 0, copiedUses = 0, maxCopies = 0;
            for (int seed = 0; seed < 4; seed++)
            {
                try
                {
                    var sim = SmokeBattle(50 + seed, new[] { enemies.Syne, enemies.Alio, enemies.Revl, enemies.Wex }.Select(d => new KeyValuePair<UnitDefinition, Team>(d, Team.Rogue)), 120f);
                    imprints += Ev(sim, EventType.AbilityFx).Count(x => ((FxInfo)x.Payload).Kind == "imprint");
                    copiedUses += Ev(sim, EventType.ActionStarted).Count(x => x.ActorId != null && x.ActorId.StartsWith("x") && sim.GetUnit(x.ActorId) != null && sim.GetUnit(x.ActorId).Imprinted.Contains(((ActionStartedInfo)x.Payload).ActionId));
                    maxCopies = Math.Max(maxCopies, sim.State.Units.Where(u => u.Team == Team.Rogue).Select(u => u.Imprinted.Count).DefaultIfEmpty(0).Max());
                }
                catch (Exception ex) { errors++; if (errors <= 2) Console.WriteLine("     " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace); }
            }
            Check(errors == 0 && imprints > 0 && copiedUses > 0, "Phase two smoke: 4 battles, no errors; " + imprints + " imprints, " + copiedUses + " copied uses; most copies on one part " + maxCopies);
        }
    }
}
