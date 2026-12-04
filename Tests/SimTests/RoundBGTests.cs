using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static List<ActionStartedInfo> Starts(BattleSimulation sim, string actor, string action)
    {
        return Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == actor).Select(x => (ActionStartedInfo)x.Payload).Where(i => i.ActionId == action).ToList();
    }

    /// <summary>'id' gives each answer from 'orders' in turn, then idles; everyone else idles.</summary>
    static Func<Unit, UnitCommand> InTurn(string id, params Func<UnitCommand>[] orders)
    {
        int next = 0;
        return u => u.Id == id && next < orders.Length ? orders[next++]() : UnitCommand.Idle(u.Id, 0.1f);
    }

    static void RoundBGTests()
    {
        Console.WriteLine("\nRound BG: next-ability statuses, Duelist's tempo kit, Strategist's works, Vipers, status descriptions");

        // --- Clear and Steady: the next ability has no windup; the one after has its own.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var d = sim.GetUnit("d");
            RunTo(sim, 3f, InTurn("d", () => UnitCommand.UseAction("d", A(d, "clear_and_steady"), "d"), () => UnitCommand.UseAction("d", A(d, "finite_blade"), "e"), () => UnitCommand.UseAction("d", A(d, "finite_blade"), "e")));
            var blades = Starts(sim, "d", "finite_blade");
            Check(blades.Count >= 2 && blades[0].Windup < 1e-3f && blades[1].Windup > 0.2f && !d.HasStatus(StatusIds.ClearAndSteady),
                "Clear and Steady: the next ability winds up in " + (blades.Count > 0 ? blades[0].Windup.ToString("0.00") : "-") + "s, the one after in " + (blades.Count > 1 ? blades[1].Windup.ToString("0.00") : "-") + "s; spent");
        }
        // --- ...and it runs out unused after 4s.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var d = sim.GetUnit("d");
            RunTo(sim, 5f, ThenIdle(UnitCommand.UseAction("d", A(d, "clear_and_steady"), "d")));
            Check(!d.HasStatus(StatusIds.ClearAndSteady), "Clear and Steady: gone after 4s unused");
        }

        // --- Third Intention: the next two abilities have no recovery; the third does.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 1.5f, 5000f));
            var d = sim.GetUnit("d"); d.StrainRecoveryPerSecond = 50f;
            Func<UnitCommand> blade = () => UnitCommand.UseAction("d", A(d, "finite_blade"), "e");
            RunTo(sim, 4f, InTurn("d", () => UnitCommand.UseAction("d", A(d, "third_intention"), "d"), blade, blade, blade));
            var r = Starts(sim, "d", "finite_blade").Select(i => i.Recovery).ToList();
            Check(r.Count >= 3 && r[0] < 1e-3f && r[1] < 1e-3f && r[2] > 0.05f && !d.HasStatus(StatusIds.Intention),
                "Third Intention: recoveries " + string.Join(", ", r.Select(x => x.ToString("0.00"))) + " (two free, then normal); spent");
        }

        // --- Vipers: five homing barbs, all in the same instant.
        {
            var sim = DSim(U(squad.Paradigm, "p", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8f, 5000f));
            var p = sim.GetUnit("p"); p.StrainRecoveryPerSecond = 0f;
            RunTo(sim, 3f, ThenIdle(UnitCommand.UseAction("p", A(p, "vipers"), "p")));
            var launched = Ev(sim, EventType.ProjectileLaunched).Where(x => x.ActorId == "p").ToList();
            bool together = launched.Count == 5 && launched.Max(x => x.SimTime) - launched.Min(x => x.SimTime) < 1e-4f;
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "e" && ((DamageInfo)x.Payload).ActionId == "vipers");
            Check(together && hits >= 3 && Mathf.Abs(p.Strain - 15f) < 3f, "Vipers: " + launched.Count + " barbs at once, " + hits + " found the target; +15 strain (" + p.Strain.ToString("0") + ")");
        }

        // --- Strange Axis: damage on a unit inside costs no health; 75% of it comes as strain, plus the hit's own strain.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 6f, 5000f), Dummy("g", Team.Player, 2, 0, 5000f));
            var s = sim.GetUnit("s"); var e = sim.GetUnit("e"); var g = sim.GetUnit("g");
            RunTo(sim, 0.7f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "strange_axis"), new Vector3(0, 0, 6f))));
            e.StrainRecoveryPerSecond = 0f; float strain0 = e.Strain, hp0 = e.Health;
            sim.StrikeNow(new AttackEffect { Source = g, TargetId = "e", Definition = rifle, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            var dmg = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e").Select(x => (DamageInfo)x.Payload).LastOrDefault();
            float want = 14f * 0.75f + 5f;
            Check(e.HasStatus(StatusIds.StrangeAxis) && Mathf.Abs(e.Health - hp0) < 1e-3f && dmg.Amount < 1e-3f && Mathf.Abs(dmg.AsStrain - 10.5f) < 0.2f && Mathf.Abs(e.Strain - strain0 - want) < 0.5f,
                "Strange Axis: a 14-damage, +5-strain hit inside takes no health and gives " + (e.Strain - strain0).ToString("0.0") + " strain (want " + want.ToString("0.0") + ")");
            RunTo(sim, sim.Now + 3f, u => UnitCommand.Idle(u.Id, 0.1f));
            hp0 = e.Health;
            sim.StrikeNow(new AttackEffect { Source = g, TargetId = "e", Definition = rifle, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            Check(!e.HasStatus(StatusIds.StrangeAxis) && hp0 - e.Health > 10f, "Strange Axis: once the zone is gone, hits take health again");
        }

        // --- Wrathful Reflection: a shield on an ally; half of what an attack deals it (shield included) goes back 0.25s later.
        {
            var sim = DSim(U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 2, 0), Dummy("e", Team.Enemy, 2, 8f, 5000f));
            var s = sim.GetUnit("s"); var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseAction("s", A(s, "wrathful_reflection"), "f")));
            var shieldSt = f.GetStatus(StatusIds.WrathfulReflection); float shield = shieldSt != null ? shieldSt.Shield : 0f;
            sim.StrikeNow(new AttackEffect { Source = e, TargetId = "f", Definition = heavy, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            var inc = Ev(sim, EventType.Damage).Where(x => x.TargetId == "f").Select(x => (DamageInfo)x.Payload).Last();
            float took = inc.Amount + inc.ShieldedAmount;
            float at = sim.Now;
            RunTo(sim, sim.Now + 0.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            var back = Ev(sim, EventType.Damage).Where(x => x.TargetId == "e" && x.ActorId == "f").ToList();
            var bi = back.Count > 0 ? (DamageInfo)back[0].Payload : default(DamageInfo);
            float raw = bi.Amount + bi.BlockedAmount + bi.ShieldedAmount;
            Check(shield > 34f && inc.ShieldedAmount > 20f && back.Count == 1 && Mathf.Abs(raw - took * 0.5f) < 0.6f && bi.Impact == ImpactType.Heavy && Mathf.Abs(back[0].SimTime - at - 0.25f) < 0.06f,
                "Wrathful Reflection: shielded " + inc.ShieldedAmount.ToString("0") + " of a " + took.ToString("0") + " hit; " + raw.ToString("0.0") + " heavy went back " + (back.Count > 0 ? (back[0].SimTime - at).ToString("0.00") : "-") + "s later");
            bool stunnedBack = Ev(sim, EventType.Stun).Any(x => x.TargetId == "e");
            Check(stunnedBack, "Wrathful Reflection: half the stun went back too");
        }

        // --- Feint: a free target Blocks at once; a stunned one takes 25 strain instead.
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.6f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            RunTo(sim, 0.5f, ThenIdle(UnitCommand.UseAction("d", A(d, "feint"), "e")));
            bool blocked = Starts(sim, "e", "block").Count > 0 || e.HasStatus(StatusIds.Blocking);
            Check(blocked && e.Strain < 24f, "Feint: the free target Blocks at once (strain " + e.Strain.ToString("0") + ")");

            var sim2 = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 1.6f));
            var d2 = sim2.GetUnit("d"); var e2 = sim2.GetUnit("e"); e2.StrainRecoveryPerSecond = 0f;
            RunTo(sim2, 0.05f, u => UnitCommand.Idle(u.Id, 0.1f));
            e2.Phase = UnitPhase.Stunned; e2.PhaseEndsAt = sim2.Now + 3f;
            RunTo(sim2, 0.5f, ThenIdle(UnitCommand.UseAction("d", A(d2, "feint"), "e")));
            Check(Starts(sim2, "e", "block").Count == 0 && Mathf.Abs(e2.Strain - 25f) < 0.5f, "Feint: a stunned target can't Block and takes 25 strain (" + e2.Strain.ToString("0") + ")");
        }

        // --- Contempt: dash in and IMMOBILIZE for 1s; against the NEMESIS, 1.5s.
        foreach (bool nemesis in new[] { false, true })
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 7f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            if (nemesis) sim.ApplyStatus(e, new StatusEffect { Id = StatusIds.Nemesis, SourceId = "d", ExpiresAt = 100f }, d);
            RunTo(sim, 0.65f, ThenIdle(UnitCommand.UseAction("d", A(d, "contempt"), "e")));
            var resolved = Ev(sim, EventType.ActionResolved).First(x => x.ActorId == "d" && ((ActionResolvedInfo)x.Payload).ActionId == "contempt").SimTime;
            var st = e.GetStatus(StatusIds.Immobilized);
            float lasts = st != null ? st.ExpiresAt - resolved : 0f;
            RunTo(sim, 1f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(st != null && Mathf.Abs(lasts - (nemesis ? 1.5f : 1f)) < 0.03f && FlatD(d.Position, e.Position) < 1.6f && e.IsRooted == (lasts > 0.4f),
                "Contempt" + (nemesis ? " on the NEMESIS" : "") + ": dashed in (" + FlatD(d.Position, e.Position).ToString("0.0") + "m) and IMMOBILIZED for " + lasts.ToString("0.00") + "s");
        }

        // --- Countersign: the marked enemy's next hit on an ally goes to the Duelist, who blinks in front of the ally; on the NEMESIS it is parried.
        foreach (bool nemesis in new[] { false, true })
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), U(squad.Melee, "f", Team.Player, 6, 0), Dummy("e", Team.Enemy, 6, 8f, 5000f));
            var d = sim.GetUnit("d"); var f = sim.GetUnit("f"); var e = sim.GetUnit("e");
            if (nemesis) sim.ApplyStatus(e, new StatusEffect { Id = StatusIds.Nemesis, SourceId = "d", ExpiresAt = 100f }, d);
            RunTo(sim, 0.4f, ThenIdle(UnitCommand.UseAction("d", A(d, "countersign"), "e")));
            bool marked = e.HasStatus(StatusIds.Countersign);
            float fHp = f.Health, dHp = d.Health;
            sim.StrikeNow(new AttackEffect { Source = e, TargetId = "f", Definition = rifle, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            bool inFront = FlatD(d.Position, f.Position) < 1.5f && d.Position.z > f.Position.z;
            Check(marked && !e.HasStatus(StatusIds.Countersign) && f.Health == fHp && inFront && (nemesis ? d.Health == dHp && e.GetStatus(StatusIds.Nemesis) == null : d.Health < dHp - 5f),
                "Countersign" + (nemesis ? " on the NEMESIS" : "") + ": the Duelist blinked in front of its ally and " + (nemesis ? "parried the hit" : "took it") + " (ally " + (fHp - f.Health).ToString("0") + ", Duelist " + (dHp - d.Health).ToString("0") + ")");
        }

        // --- Obstruction: a wall across the line blocks sight, and an enemy walking through it is CRIPPLED.
        {
            Func<Unit, UnitCommand> walker = null;
            var sim = DScript(u => u.Id == "e" && walker != null ? walker(u) : UnitCommand.Idle(u.Id, 0.1f),
                              U(squad.Strategist, "s", Team.Player, 0, 0), U(squad.Melee, "e", Team.Enemy, 0, 9f));
            var s = sim.GetUnit("s"); var e = sim.GetUnit("e");
            bool sawBefore = sim.HasSightOf(s, rifle, e);
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseActionAt("s", A(s, "obstruction"), new Vector3(0, 0, 5f))));
            bool sawAfter = sim.HasSightOf(s, rifle, e);
            bool gotThere = false;
            walker = u => { if (gotThere) return UnitCommand.Idle(u.Id, 0.1f); gotThere = true; return UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 1f)); };
            sim.EnemyAI = new ScriptAI { F = u => u.Id == "e" ? walker(u) : UnitCommand.Idle(u.Id, 0.1f) };
            bool crippled = false;
            for (int i = 0; i < 80 && sim.Now < 2.5f; i++)
            {
                RunTo(sim, sim.Now + 0.05f, u => u.Id == "e" ? walker(u) : UnitCommand.Idle(u.Id, 0.1f));
                crippled |= e.HasStatus(StatusIds.Crippled);
            }
            RunTo(sim, 6f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool sawLater = sim.HasSightOf(s, rifle, e);
            Check(sawBefore && !sawAfter && crippled && sawLater, "Obstruction: sight " + sawBefore + " -> " + sawAfter + " with the wall up; walking through CRIPPLED it: " + crippled + "; gone after 4s: sight " + sawLater);
        }

        // --- Breakthrough: a heavy stab down a 6m line, through both enemies on it.
        {
            var e1 = Dummy("e1", Team.Enemy, 0, 2f, 5000f); var e2 = Dummy("e2", Team.Enemy, 0.3f, 4.5f, 5000f);
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), e1, e2);
            var d = sim.GetUnit("d");
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseActionAt("d", A(d, "breakthrough"), new Vector3(0, 0, 6f))));
            var hits = Ev(sim, EventType.Damage).Where(x => ((DamageInfo)x.Payload).ActionId == "breakthrough").Select(x => (DamageInfo)x.Payload).ToList();
            Check(hits.Count == 2 && hits.All(h => h.Impact == ImpactType.Heavy), "Breakthrough: " + hits.Count + " enemies hit along the line, heavy");
        }

        // --- Unsigned Rebuttal: a plain parry that parries opens a follow-up free of cooldown; a Transcended one keeps its 4s cooldown.
        foreach (bool transcend in new[] { false, true })
        {
            var sim = DSim(U(squad.Duelist, "d", Team.Player, 0, 0), Dummy("e", Team.Enemy, 0, 8f, 5000f));
            var d = sim.GetUnit("d"); var e = sim.GetUnit("e");
            var parry = d.Actions.First(a => a.Id == "unsigned_rebuttal");
            RunTo(sim, 0.02f, ThenIdle(UnitCommand.UseAction("d", parry, "d").Transcended(transcend)));
            for (int i = 0; i < 40 && !d.HasStatus(StatusIds.Parrying); i++) RunTo(sim, sim.Now + 0.025f, u => UnitCommand.Idle(u.Id, 0.1f));
            sim.StrikeNow(new AttackEffect { Source = e, TargetId = "d", Definition = rifle, Unerring = true, IgnoreRange = true, IgnoreCover = true });
            string why;
            bool free = sim.CanAfford(d, parry, out why);
            Check(d.HasStatus(StatusIds.Rebuttal) && free == !transcend, "Unsigned Rebuttal" + (transcend ? " Transcended" : "") + ": parried; the follow-up " + (free ? "is usable at once" : "waits on its cooldown (" + why + ")"));
        }

        // --- Status descriptions and looks come from the status catalog, the same whichever ability applies the status.
        //     (Whether every squad status has a description is a content check: Tools > Combat Test > Validate Content.)
        {
            var catalog = FixtureCatalog(
                new StatusCatalog.Entry { Id = StatusIds.Countersign, Description = "Countersign text." },
                new StatusCatalog.Entry { Id = StatusIds.Immobilized, Description = "Can't move or dash." },
                new StatusCatalog.Entry { Id = StatusIds.Crippled, Name = "crippled!", Word = "CRIPPLED", Color = new Color(1f, 0f, 0f, 1f), Important = true, Description = "Walks slower." },
                new StatusCatalog.Entry { Id = "secret", Hidden = true, Description = "Not for the player." });
            StatusCatalog.Use(catalog);
            try
            {
                var c = StatusGlossary.For(squad.Duelist.Actions.First(a => a.Id == "countersign"));
                var t = StatusGlossary.For(squad.Duelist.Actions.First(a => a.Id == "contempt"));
                Check(c.Any(x => x.Key == StatusIds.Countersign && x.Value == "Countersign text.") && t.Any(x => x.Key == StatusIds.Immobilized),
                      "Status descriptions: Countersign (applied in code) and Contempt list theirs, from the catalog");
                Check(StatusGlossary.Describe(StatusIds.Crippled) == "Walks slower." && StatusGlossary.Describe("not_in_catalog") == null,
                      "Status descriptions: the catalog's text; a status it lacks has none");
                TacticsGame.Presentation.StatusDisplay.Look look;
                bool has = TacticsGame.Presentation.StatusDisplay.TryGet(StatusIds.Crippled, out look);
                Check(has && look.Word == "CRIPPLED" && look.Important && look.Color == new Color(1f, 0f, 0f, 1f) && TacticsGame.Presentation.StatusDisplay.NameOf(StatusIds.Crippled) == "crippled!"
                      && !TacticsGame.Presentation.StatusDisplay.TryGet("not_in_catalog", out look) && TacticsGame.Presentation.StatusDisplay.NameOf("not_in_catalog") == "not in catalog"
                      && TacticsGame.Presentation.StatusDisplay.IsHidden("secret") && TacticsGame.Presentation.StatusDisplay.IsHidden("rapid_slices_chain") && !TacticsGame.Presentation.StatusDisplay.IsHidden(StatusIds.Crippled),
                      "Status looks: the catalog's word, colour, name and bars; an unknown id gets a made-up name; hidden and chain windows stay hidden");
            }
            finally { StatusCatalog.Use(null); }
        }
    }
}
