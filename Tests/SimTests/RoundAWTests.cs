using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static void RoundAWTests()
    {
        Console.WriteLine("\nRound AW: free move cancels, no Block wear, weakpoint breaks, shields, eight Etchings, the Tank's new four");

        // --- Cancelling a walk on another unit's turn costs nothing.
        {
            var a = U(squad.Melee, "a", Team.Player, 0, 0); var b = U(squad.Melee, "b", Team.Player, 3, 0);
            var sim = DSim(a, b, Dummy("e", Team.Enemy, 25f, 25f, 5000f));
            int asked = 0; bool checkedIt = false; float before = 0f, after = 0f;
            for (int i = 0; i < 60 && !checkedIt; i++)
            {
                var seg = sim.RunUntilDecision(0.5f);
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    var u = sim.GetUnit(d.UnitId);
                    if (u.Id == "a" && asked == 0) { asked++; sim.SubmitCommand(UnitCommand.MoveTo("a", new Vector3(0, 0, 20f))); continue; }
                    if (u.Id == "b" && asked >= 1 && sim.GetUnit("a").Phase == UnitPhase.Moving && !checkedIt)
                    {
                        string why;
                        if (sim.CanCancelMove("a", out why))
                        {
                            before = sim.GetUnit("a").Strain;
                            sim.CancelMove("a");
                            after = sim.GetUnit("a").Strain;
                            checkedIt = true;
                        }
                    }
                    sim.SubmitCommand(UnitCommand.Wait(u.Id, 0.3f));
                }
            }
            Check(checkedIt && Mathf.Abs(after - before) < 1e-4f, "Cancelling another unit's walk costs no strain (" + before.ToString("0.0") + " -> " + after.ToString("0.0") + ")");
        }

        // --- Block isn't worn down by hits any more.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            var f = sim.GetUnit("f");
            sim.ApplyStatus(f, new StatusEffect { Id = "test_guard", SourceId = "f", ExpiresAt = 30f, Modifiers = new List<Modifier> { Modifier.Add(StatId.Block, 0.5f) } }, f);
            float block = f.EffectiveBlock();
            var slash = A(sim.GetUnit("e"), "slash");
            for (int i = 0; i < 3; i++) StrikeFrom(sim, "e", "f", slash);
            Check(block > 0.49f && Mathf.Abs(f.EffectiveBlock() - block) < 1e-4f, "Block: three hits later it is still " + (f.EffectiveBlock() * 100f).ToString("0") + "%");
        }

        // --- Each weakpoint a hit breaks makes it land harder: damage and stun.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f), Dummy("g", Team.Enemy, 3f, 1.5f, 5000f));
            var slash = A(sim.GetUnit("f"), "slash");
            sim.Weakpoints.Add(sim.GetUnit("e"), 3, Vector3.forward, 30f, sim.GetUnit("f"));
            var plain = StrikeFrom(sim, "f", "g", slash);
            sim.StrikeNow(new AttackEffect { Source = sim.GetUnit("f"), TargetId = "e", Definition = slash, Unerring = true, IgnoreRange = true, BreakWeakpoints = 3 });
            var broke = (DamageInfo)EvAF(sim, EventType.Damage).Last(x => x.TargetId == "e").Payload;
            var stuns = EvAF(sim, EventType.Stun).Where(x => x.ActorId == "f").Select(x => ((StunInfo)x.Payload).Duration).ToList();
            Check(broke.WeakpointsBroken == 3 && Mathf.Abs(broke.Amount / plain.Amount - 1.9f) < 0.02f,
                "Weakpoints: breaking 3 with one hit deals x" + (broke.Amount / plain.Amount).ToString("0.00") + " (+30% each)");
            Check(stuns.Count == 2 && Mathf.Abs(stuns[1] / stuns[0] - 1.9f) < 0.02f, "Weakpoints: and stuns x" + (stuns.Count == 2 ? (stuns[1] / stuns[0]).ToString("0.00") : "-") + " as long");
        }

        // --- Shields soak up damage first; used up, they end.
        {
            var sim = DSim(U(squad.Melee, "f", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            var f = sim.GetUnit("f"); var slash = A(sim.GetUnit("e"), "slash");
            float raw = StrikeFrom(sim, "e", "f", slash).Amount;
            f.Health = f.MaxHealth;
            sim.ApplyStatus(f, new StatusEffect { Id = StatusIds.Shielded, SourceId = "f", ExpiresAt = 30f, Shield = raw * 1.5f }, f);
            var first = StrikeFrom(sim, "e", "f", slash);
            bool still = f.HasStatus(StatusIds.Shielded);
            var second = StrikeFrom(sim, "e", "f", slash);
            Check(first.Amount < 0.01f && still && Mathf.Abs(second.Amount - raw * 0.5f) < 0.05f && !f.HasStatus(StatusIds.Shielded),
                "Shield: the first hit is soaked up whole; the second breaks it and half gets through (" + second.Amount.ToString("0.0") + " of " + raw.ToString("0.0") + ")");
        }

        var config = Fake.Make<ProgressionConfig>(); config.Etchings = TestEtchings.All();
        Func<UnitDefinition, string, string, string, string, Unit> etched = (def, id, etching, on, second) =>
        {
            var member = new RosterMember { Etchings = new List<EtchingPick> { new EtchingPick { Id = etching, ActionId = on ?? "", SecondActionId = second ?? "", GrantsTranscend = on != null && config.Etching(etching).Grant != TranscendGrant.None, GrantsFollowup = on != null && config.Etching(etching).GrantsFollowup != FollowupGrant.None } } };
            return Unit.FromDefinition(def, id, Team.Player, Vector3.zero, null, Progression.Growth(member, config, def));
        };
        Check(new[] { "related_concepts", "dissipation", "acceleration_bypass", "steady_center", "clarity_from_aggravation", "hone_the_body", "hone_the_mind", "guarded_approach" }.All(id => config.Etching(id) != null),
            "The eight new Etchings are in the pool");

        // --- Related Concepts: two abilities linked; after one, the other follows up with half its windup and recovery.
        {
            var member = new RosterMember { Unlocked = new List<string> { "probe_strike", "gift_of_thought", "supersede" } };
            var rc = config.Etching("related_concepts");
            member.Offer.Add(rc.Id);
            var holder = new SquadRoster(); holder.Members.Add(member);
            bool took = Progression.TakeEtching(holder, member, StrategistWithProbe(), rc, config, "probe_strike", "gift_of_thought");
            var g = Progression.Growth(member, config, StrategistWithProbe());
            GrantedFollowup gp, gg;
            Check(took && rc.Scope == EtchingScope.TwoAbilities && g.Followups.TryGetValue("probe_strike", out gp) && gp.PartnerId == "gift_of_thought"
                  && g.Followups.TryGetValue("gift_of_thought", out gg) && gg.PartnerId == "probe_strike",
                "Related Concepts: etched into two abilities, each linked to the other");
            var s = Unit.FromDefinition(StrategistWithProbe(), "s", Team.Player, Vector3.zero, null, g);
            var sim = DSim(s, U(squad.Melee, "f", Team.Player, 0, 4f), Dummy("e", Team.Enemy, 0, 7f, 5000f));
            s = sim.GetUnit("s");
            var pp = A(s, "probe_strike"); var gift = A(s, "gift_of_thought");
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("s", pp, "e")));
            RunTo(sim, 3.5f, u => UnitCommand.Idle(u.Id, 0.2f));   // no window: still open after waiting
            bool open = s.HasStatus(StatusIds.Linked) && sim.LinkedOpenFor(s, gift) && !sim.LinkedOpenFor(s, pp);
            RunTo(sim, 3.75f, ThenIdle(UnitCommand.UseAction("s", gift, "f")));
            var start = EvAF(sim, EventType.ActionStarted).Last(x => x.ActorId == "s" && ((ActionStartedInfo)x.Payload).ActionId == "gift_of_thought");
            float windup = ((ActionStartedInfo)start.Payload).Windup;
            Check(open && Mathf.Abs(windup - gift.Windup * 0.5f) < 0.01f && !s.HasStatus(StatusIds.Linked),
                "Related Concepts: after the probe strike (3s later, no window), Gift of Thought is linked, with half its windup (" + windup.ToString("0.00") + "s)");
            RunTo(sim, 6f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!s.HasStatus(StatusIds.Linked) && !sim.LinkedOpenFor(s, pp), "Related Concepts: the linked use opens nothing back");
        }

        // --- Dissipation: Block costs +10 strain; what Block stops sheds that much strain.
        {
            var f = etched(squad.Melee, "f", "dissipation", null, null);
            var plain = U(squad.Melee, "p", Team.Player, 0, 0);
            var sim = DSim(f, U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            f = sim.GetUnit("f");
            var block = f.Actions.First(a => a.BehaviorId == "block");
            Check(Mathf.Abs(sim.StrainCostOf(f, block) - sim.StrainCostOf(plain, block) - 10f) < 0.01f, "Dissipation: Block costs +10 strain");
            f.Strain = 50f; f.StrainRecoveryPerSecond = 0f;
            sim.ApplyStatus(f, new StatusEffect { Id = "test_guard", SourceId = "f", ExpiresAt = 30f, Modifiers = new List<Modifier> { Modifier.Add(StatId.Block, 0.5f) } }, f);
            var hit = StrikeFrom(sim, "e", "f", A(sim.GetUnit("e"), "slash"));
            float gainOnHit = sim.GetUnit("e").ActionStat(A(sim.GetUnit("e"), "slash"), ActionStat.StrainOnTarget);
            Check(hit.BlockedAmount > 1f && Mathf.Abs(f.Strain - (50f - hit.BlockedAmount + gainOnHit)) < 0.2f,
                "Dissipation: the " + hit.BlockedAmount.ToString("0.0") + " damage blocked sheds as much strain");
        }

        // --- Acceleration Bypass: the Dash is 50% faster; Transcended, an instant blink.
        {
            var f = etched(squad.Melee, "f", "acceleration_bypass", null, null);
            var sim = DSim(f, Dummy("e", Team.Enemy, 25f, 25f, 5000f));
            f = sim.GetUnit("f");
            sim.DashUnitTo(f, new Vector3(0, 0, 3f));
            var dash = EvAF(sim, EventType.Dash).Last(x => x.ActorId == "f");
            Check(Mathf.Abs(((DashInfo)dash.Payload).Duration - BattleSimulation.DashDuration / 1.5f) < 0.005f, "Acceleration Bypass: the Dash takes " + ((DashInfo)dash.Payload).Duration.ToString("0.000") + "s (50% faster)");
            RunTo(sim, 0.5f, u => UnitCommand.Idle(u.Id, 0.2f));
            Vector3 at = f.Position;
            sim.DashUnitTo(f, at + new Vector3(4f, 0, 0), true);
            var blink = EvAF(sim, EventType.Dash).Last(x => x.ActorId == "f");
            Check(((DashInfo)blink.Payload).Teleport && FlatD(f.Position, at) > 3f, "Acceleration Bypass: a Transcended Dash blinks there at once");
        }

        // --- Steady Center, Clarity From Aggravation, Hone The Body / Mind.
        {
            var f = etched(squad.Melee, "f", "steady_center", null, null);
            var sim = DSim(f, Dummy("e", Team.Enemy, 25f, 25f, 5000f));
            f = sim.GetUnit("f"); f.Strain = 50f; f.StrainRecoveryPerSecond = 0f;
            RunTo(sim, 2f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(Mathf.Abs(f.Strain - 40f) < 1.5f, "Steady Center: 5 strain a second, always (50 -> " + f.Strain.ToString("0") + " in 2s)");
        }
        {
            var f = etched(squad.Melee, "f", "clarity_from_aggravation", null, null);
            var sim = DSim(f, U(squad.Melee, "e", Team.Enemy, 0, 1.5f));
            f = sim.GetUnit("f"); f.Strain = 60f; f.StrainRecoveryPerSecond = 0f;
            var slash = A(sim.GetUnit("e"), "slash");
            StrikeFrom(sim, "e", "f", slash);
            float after = f.Strain;
            RunTo(sim, 1.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(Mathf.Abs(after - f.Strain - 20f) < 1.5f && !f.HasStatus(StatusIds.Clarity), "Clarity From Aggravation: a hit sheds 20 strain over the next second (" + (after - f.Strain).ToString("0") + ")");
        }
        {
            var body = etched(squad.Melee, "b", "hone_the_body", null, null);
            var mind = etched(squad.Melee, "m", "hone_the_mind", null, null);
            var plain = U(squad.Melee, "p", Team.Player, 0, 0);
            Check(Mathf.Abs(body.MaxHealth - plain.MaxHealth - 50f) < 0.01f && Mathf.Abs(mind.MaxStrain - plain.MaxStrain - 50f) < 0.01f, "Hone The Body / Mind: +50 maximum health / strain");
        }

        // --- Guarded Approach: Transcended, a 40 health shield for 1.5s from the cast (not tied to the windup).
        {
            var ga = config.Etching("guarded_approach");
            var probe = U(squad.Melee, "x", Team.Player, 0, 0);
            Check(ga.CanEtch(A(probe, "slash")), "Guarded Approach: goes on an ability with no Transcend");
            var f = etched(squad.Melee, "f", "guarded_approach", "slash", null);
            var sim = DSim(f, Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            f = sim.GetUnit("f");
            var slash = A(f, "slash");
            RunTo(sim, 0.06f, ThenIdle(UnitCommand.UseAction("f", slash, "e").Transcended()));
            var shield = f.GetStatus(StatusIds.Shielded);
            bool during = shield != null && Mathf.Abs(shield.Shield - 40f) < 0.01f;
            RunTo(sim, 1.4f, u => UnitCommand.Idle(u.Id, 0.2f));
            bool past = f.HasStatus(StatusIds.Shielded) && f.Phase != UnitPhase.Windup;
            RunTo(sim, 1.7f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(during && past && !f.HasStatus(StatusIds.Shielded), "Guarded Approach: a 40 health shield from the cast, still up after the windup, gone after 1.5s");
        }

        // --- Counterpoise: a zone where allies (the Tank too) have 100% Block for 1.5s.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 2f, 2f), U(squad.Melee, "far", Team.Player, 12f, 0f), Dummy("e", Team.Enemy, 20f, 20f, 5000f));
            var t = sim.GetUnit("t"); var f = sim.GetUnit("f");
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseActionAt("t", A(t, "counterpoise"), new Vector3(1f, 0, 1f))));
            Check(f.EffectiveBlock() > 0.999f && t.EffectiveBlock() > 0.999f && sim.GetUnit("far").EffectiveBlock() < 0.5f, "Counterpoise: the ally and the Tank inside it have 100% Block; the one outside doesn't");
            RunTo(sim, 2.1f, u => UnitCommand.Idle(u.Id, 0.2f));
            Check(!f.HasStatus(StatusIds.Counterpoise), "Counterpoise: over after 1.5s");
        }

        // --- Delayed Crush: knocked 6m away and RUPTURED; when it runs out, a heavy 25 damage blow and a 1.5s stun.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var t = sim.GetUnit("t"); var e = sim.GetUnit("e");
            RunTo(sim, 0.65f, ThenIdle(UnitCommand.UseAction("t", A(t, "delayed_crush"), "e")));
            RunTo(sim, 0.95f, u => UnitCommand.Idle(u.Id, 0.2f));
            float knocked = FlatD(e.Position, t.Position);
            bool ruptured = e.HasStatus(StatusIds.Ruptured);
            RunTo(sim, 2.3f, u => UnitCommand.Idle(u.Id, 0.2f));
            var blow = EvAF(sim, EventType.Damage).Where(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "rupture").Select(x => (DamageInfo)x.Payload).ToList();
            Check(ruptured && knocked > 6f, "Delayed Crush: knocked " + knocked.ToString("0.0") + "m away and RUPTURED");
            Check(blow.Count == 1 && Mathf.Abs(blow[0].Amount - 25f) < 0.5f && blow[0].Impact == ImpactType.Heavy && EvAF(sim, EventType.Stun).Any(x => x.TargetId == "e" && Mathf.Abs(((StunInfo)x.Payload).Duration - 1.5f) < 0.05f),
                "Delayed Crush: when RUPTURED runs out, a heavy 25 damage blow and a 1.5s stun");
        }

        // --- Fissure: a crack along the line at 4 m/s; each enemy it reaches is hit and knocked up 4m.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), Dummy("near", Team.Enemy, 0, 3f, 5000f), Dummy("far", Team.Enemy, 0.5f, 11f, 5000f), Dummy("off", Team.Enemy, 5f, 6f, 5000f));
            var t = sim.GetUnit("t");
            RunTo(sim, 4.5f, ThenIdle(UnitCommand.UseActionAt("t", A(t, "fissure"), new Vector3(0, 0, 16f))));
            float resolved = EvAF(sim, EventType.ActionResolved).First(x => x.ActorId == "t" && ((ActionResolvedInfo)x.Payload).ActionId == "fissure").SimTime;
            Func<string, float> hitAt = id => EvAF(sim, EventType.Damage).Where(x => x.TargetId == id && ((DamageInfo)x.Payload).ActionId == "fissure").Select(x => x.SimTime).DefaultIfEmpty(-1f).First();
            float near = hitAt("near") - resolved, far = hitAt("far") - resolved;
            bool lifted = EvAF(sim, EventType.Lift).Any(x => x.TargetId == "far" && Mathf.Abs(((LiftInfo)x.Payload).To.y - ((LiftInfo)x.Payload).From.y - 4f) < 0.1f);
            Check(near > 0.4f && near < 0.75f && far > 2.4f && far < 2.85f && hitAt("off") < 0f && lifted,
                "Fissure: the crack reaches the enemy 3m out at " + near.ToString("0.00") + "s and the one 11m out at " + far.ToString("0.00") + "s (knocked 4m up); the one off the line is untouched");
        }

        // --- Grasp and Impel: the ally is pulled in and held (it can't act), then thrown: shielded, it flies until it strikes an enemy.
        {
            var sim = DSim(U(squad.Tank, "t", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 8f, 0f), Dummy("e", Team.Enemy, 0f, 9f, 5000f));
            var t = sim.GetUnit("t"); var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            var grasp = A(t, "grasp_and_impel");
            Check(grasp.WindupLabel == "Grasp" && grasp.LinkedAction != null && grasp.LinkedAction.DisplayName == "Impel", "Grasp and Impel: its windup reads Grasp, its throw Impel");
            int fOrders = 0;
            RunTo(sim, 1.4f, u =>
            {
                if (u.Id == "t" && t.Grapple == null && sim.Now < 0.3f) return UnitCommand.UseAction("t", grasp, "f");
                if (u.Id == "f" && t.Grapple != null) fOrders++;   // asked for orders while held
                return UnitCommand.Idle(u.Id, 0.1f);
            });
            bool held = t.Grapple != null && t.Grapple.TargetId == "f" && FlatD(f.Position, t.Position) < 1.6f && f.HasStatus(StatusIds.Grappled);
            int ordersWhileHeld = fOrders;
            RunTo(sim, 1.6f, u => u.Id == "t" ? UnitCommand.ReleaseGrapple("t", new Vector3(0, 0, 9f)) : UnitCommand.Idle(u.Id, 0.1f));
            Check(held, "Grasp: the ally 8m off is pulled in and held");
            RunTo(sim, 3.6f, u => UnitCommand.Idle(u.Id, 0.1f));
            var start = EvAF(sim, EventType.ActionStarted).LastOrDefault(x => x.ActorId == "t" && ((ActionStartedInfo)x.Payload).ActionId == "impel");
            var hit = EvAF(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "impel");
            bool shielded = EvAF(sim, EventType.StatusApplied).Any(x => x.TargetId == "f" && (string)x.Payload == StatusIds.Shielded);
            Check(start.Type == EventType.ActionStarted && Mathf.Abs(((ActionStartedInfo)start.Payload).Windup - 0.5f) < 0.02f && shielded
                  && hit.Type == EventType.Damage && Mathf.Abs(((DamageInfo)hit.Payload).Amount - 20f) < 0.5f && ((DamageInfo)hit.Payload).Impact == ImpactType.Heavy
                  && FlatD(f.Position, e.Position) < 2f && EvAF(sim, EventType.Stun).Any(x => x.TargetId == "e"),
                "Impel: a 0.5s throw; the shielded ally flies out, stops at the enemy and hits it for 20 heavy, stunning it");
            Check(hit.Type == EventType.Damage && EvAF(sim, EventType.ActionStarted).Any(x => x.ActorId == "f" && x.SimTime > hit.SimTime) && t.Grapple == null && ordersWhileHeld == 0, "Grasp and Impel: no orders for the ally while held; once thrown it acts again");
        }
    }
}
