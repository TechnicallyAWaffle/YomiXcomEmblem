using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static ActionDefinition Ability(string id, string behavior, TargetType targeting, float range, float windup = 0.1f, float recovery = 0f, params BehaviorParam[] numbers)
    {
        var d = Fake.Make<ActionDefinition>();
        d.Id = id; d.BehaviorId = behavior; d.Targeting = targeting; d.Range = range; d.Windup = windup; d.Recovery = recovery; d.BaseAccuracy = 1f;
        d.Damage = 0f; d.StunDuration = 0f; d.IsRanged = false;
        d.Params.AddRange(numbers);
        return d;
    }

    /// <summary>An enemy unit made from a definition of its own (so it can be copied, fly, have passives).</summary>
    static Unit Made(string id, Team team, float x, float z, float health, Action<UnitDefinition> set, params ActionDefinition[] actions)
    {
        var def = Fake.Make<UnitDefinition>();
        def.Id = id; def.DisplayName = id; def.MaxHealth = health; def.MaxStrain = 100f; def.BaseDodge = 0f;
        def.MaxFlightHeight = 10f; def.MinGroundClearance = 2f;
        def.Actions.AddRange(actions);
        if (set != null) set(def);
        return U(def, id, team, x, z);
    }

    static UnitDefinition Named(string id) { var u = Fake.Make<UnitDefinition>(); u.Id = u.DisplayName = id; return u; }

    static void RoundBWTests()
    {
        Console.WriteLine("\nRound BW: SOUL LINK, DESPERATE ASCENSION, flying Matriarch and Exemplar, Commune, Sapentia, Abalith");
        VoidTests();
        HealerTests();
        MonarchTests();
        FlightAbilityTests();
        CommuneTests();
        SapentiaTests();
        AbalithTests();

        // --- The mission builder only brings a unit that needs an objective when one stands on the map, and then from the start.
        var guard = Opt(Named("Guard"), 9, 1, 1, 0, 0); guard.NeedsObjective = true;
        var settings = new MissionBuilderSettings { StartingPoints = 30, FirstWavePoints = 10, ObjectivesMin = 0, ObjectivesMax = 1, Enemies = { Opt(Named("Grunt"), 2, 1, 4, 0, 0), guard }, Objectives = { Opt(Named("Shrine"), 3, 1, 1, 0, 0) } };
        int with = 0, without = 0, late = 0;
        for (int seed = 0; seed < 200; seed++)
        {
            var plan = MissionBuilder.Build(settings, 0, new[] { "map" }, id => 2, new MissionRunState(), new System.Random(seed));
            var here = plan.Enemies.Where(e => e.UnitId == guard.UnitId).ToList();
            if (here.Count == 0) continue;
            if (plan.Objectives.Count > 0) with++; else without++;
            if (here[0].ArriveAfter > 0f) late++;
        }
        Check(with > 20 && without == 0 && late == 0, "Mission builder: a guard comes only with an objective to guard (" + with + " missions, " + without + " without), from the start");
    }

    static void VoidTests()
    {
        // --- VOIDED alone leaves a unit free to move; its next ability brings it back as it starts.
        var strike = TestStrike(0.5f, 3f);
        var stratum = Ability("stratum", "stratum", TargetType.Self, 0f, 0.3f);
        var sim = DSim(Dummy("p", Team.Player, 0f, 8f, 5000f), Made("e", Team.Enemy, 0f, 0f, 100f, null, strike, stratum));
        var e = sim.GetUnit("e");
        int step = 0; bool movedGone = false, hurtGone = false;
        RunTo(sim, 3f, u =>
        {
            if (u.Id != "e") return UnitCommand.Idle(u.Id, 0.2f);
            step++;
            return step == 1 ? UnitCommand.UseAction("e", stratum, "e") : step == 2 ? UnitCommand.MoveTo("e", new Vector3(0f, 0f, 6f)) : step == 3 ? UnitCommand.UseAction("e", strike, "p") : UnitCommand.Idle("e", 0.5f);
        }, () =>
        {
            if (!sim.IsVoided(e) || e.Position.z < 1f) return;
            movedGone = true;
            float had = e.Health;
            sim.DealTickDamage(sim.GetUnit("p"), e, 10f, null);
            if (e.Health < had) hurtGone = true;
        });
        var back = FirstEv(sim, EventType.AbilityFx, x => ((FxInfo)x.Payload).Kind == "unvoid");
        var swing = FirstEv(sim, EventType.ActionStarted, x => ((ActionStartedInfo)x.Payload).ActionId == strike.Id);
        Check(movedGone && !hurtGone && back != null && swing != null && Mathf.Abs(back.Value.SimTime - swing.Value.SimTime) < 0.03f && Ev(sim, EventType.Damage).Any(x => x.TargetId == "p"),
            "Stratum: it walks about VOIDED, unharmed, and comes back as its next windup starts");

        // --- Banished: stunned for as long as it is gone.
        sim = DSim(Dummy("p", Team.Player, 0f, 8f), Dummy("e", Team.Enemy, 0f, 0f));
        sim.Voids.Banish(sim.GetUnit("e"), 1f, sim.GetUnit("p"));
        bool stunned = true;
        RunTo(sim, 2f, u => u.Id == "e" ? UnitCommand.MoveTo("e", new Vector3(9f, 0f, 0f)) : UnitCommand.Idle(u.Id, 0.2f), () => { if (sim.IsVoided(sim.GetUnit("e")) && sim.GetUnit("e").Phase != UnitPhase.Stunned) stunned = false; });
        Check(stunned && !sim.IsVoided(sim.GetUnit("e")) && sim.GetUnit("e").Position.x > 1f, "Banish: stunned while VOIDED, free once it is back");
    }

    static ActionDefinition Deluge()
    {
        var d = Ability("deluge", "soul_link_heal", TargetType.Ally, 15f, 0.5f);
        d.ChannelSeconds = 3f; d.Heal = 10f; d.CannotTargetSelf = true; d.Cooldown = 1f;
        return d;
    }

    static void HealerTests()
    {
        // --- The channel heals 10 a second and then links: 5 a second while the Healer lives. A second Healer's link adds to it.
        var deluge = Deluge();
        var hurt = Dummy("a", Team.Enemy, 3f, 0f, 300f); hurt.Health = 100f;
        var sim = DSim(Dummy("p", Team.Player, 0f, 40f, 5000f), Made("h1", Team.Enemy, 0f, 0f, 60f, null, deluge), Made("h2", Team.Enemy, 6f, 0f, 60f, null, deluge), hurt);
        var a = sim.GetUnit("a");
        bool both = false;
        RunTo(sim, 3.55f, u => u.Id == "h1" ? UnitCommand.UseAction("h1", deluge, "a") : UnitCommand.Idle(u.Id, 0.2f));
        float healed = a.Health - 100f;
        var link = a.GetStatus(StatusIds.SoulLink);
        Check(Mathf.Abs(healed - 30f) < 3f && link != null && link.Stacks == 1 && SoulLinkHealBehavior.Linked(a, sim.GetUnit("h1")), "Deluge of Creation: healed " + healed.ToString("0") + " over 3s, then SOUL LINK");
        RunTo(sim, 8f, ThenIdle(UnitCommand.UseAction("h2", deluge, "a")), () => { if (a.GetStatus(StatusIds.SoulLink).Stacks == 2) both = true; });
        float from = a.Health, at = sim.Now;
        RunTo(sim, at + 2f, u => UnitCommand.Idle(u.Id, 0.2f));
        float rate = (a.Health - from) / (sim.Now - at);
        sim.DealTickDamage(sim.GetUnit("p"), sim.GetUnit("h1"), 500f, null);
        RunTo(sim, sim.Now + 0.2f, u => UnitCommand.Idle(u.Id, 0.2f));
        Check(both && Mathf.Abs(rate - 10f) < 1f && a.GetStatus(StatusIds.SoulLink).Stacks == 1 && Mathf.Abs(a.GetStatus(StatusIds.SoulLink).HealPerSecond - 5f) < 0.01f,
            "SOUL LINK: two Healers heal " + rate.ToString("0.0") + " a second; one falls, one link is left");
        sim.DealTickDamage(sim.GetUnit("p"), sim.GetUnit("h2"), 500f, null);
        RunTo(sim, sim.Now + 0.2f, u => UnitCommand.Idle(u.Id, 0.2f));
        Check(!a.HasStatus(StatusIds.SoulLink) && Ev(sim, EventType.AbilityFx).Count(x => ((FxInfo)x.Payload).Kind == SoulLinkHealBehavior.LinkOff) == 2, "SOUL LINK: gone with the last Healer");

        // --- Broken before its end it links nobody.
        sim = DSim(Dummy("p", Team.Player, 0f, 40f, 5000f), Made("h1", Team.Enemy, 0f, 0f, 60f, null, deluge), Dummy("a", Team.Enemy, 3f, 0f, 300f));
        RunTo(sim, 2f, ThenIdle(UnitCommand.UseAction("h1", deluge, "a")));
        sim.StunUnit(sim.GetUnit("h1"), 0.2f, sim.GetUnit("p"));
        RunTo(sim, 5f, u => UnitCommand.Idle(u.Id, 0.2f));
        Check(!sim.GetUnit("a").HasStatus(StatusIds.SoulLink), "Deluge of Creation: a broken channel doesn't link");

        // --- Its AI: hurt allies first, unlinked before linked; nobody hurt: it links the rest.
        var x1 = Dummy("x1", Team.Enemy, 3f, 0f, 200f); x1.Health = 60f;
        var x2 = Dummy("x2", Team.Enemy, -3f, 0f, 200f); x2.Health = 120f;
        var healer = Made("h", Team.Enemy, 0f, 0f, 60f, d => d.AIProfile = "healer", deluge);
        sim = DSim(Dummy("p", Team.Player, 0f, 40f, 5000f), healer, x1, x2, Dummy("x3", Team.Enemy, 0f, 3f, 200f));
        var ai = new AIRouter();
        RunTo(sim, 30f, u => u.Id == "h" ? ai.Decide(sim, u) : UnitCommand.Idle(u.Id, 0.2f), () => { if (sim.Now < 20f) { sim.GetUnit("x1").Health = Mathf.Min(sim.GetUnit("x1").Health, 100f); sim.GetUnit("x2").Health = Mathf.Min(sim.GetUnit("x2").Health, 120f); } else { sim.GetUnit("x1").Health = sim.GetUnit("x2").Health = 200f; } });
        var order = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "h" && ((ActionStartedInfo)x.Payload).ActionId == "deluge").Select(x => x.TargetId).ToList();
        Check(order.Count > 3 && order[0] == "x1" && order[1] == "x2" && order[2] == "x1" && order.IndexOf("x3") > 3 && sim.GetUnit("x3").HasStatus(StatusIds.SoulLink),
            "Healer AI: worst hurt, then the unlinked one, then whoever is hurt, then links the rest (" + string.Join(" ", order) + ")");
    }

    static void MonarchTests()
    {
        // --- DESPERATE ASCENSION: below 30% it shakes off its stun, shielded and Unstoppable, and flies from then on.
        var rise = Ability("desperate_ascension", "take_flight", TargetType.Self, 0f, 1f, 0.5f);
        rise.DisplaceDistance = 8f; rise.SelfStatusesOnWindup = true;
        rise.SelfStatuses.Add(new StatusSpec { Id = StatusIds.Unstoppable, Duration = 1e6f, Flags = StatusFlags.Unstoppable });
        rise.SelfStatuses.Add(new StatusSpec { Id = StatusIds.Shielded, Duration = 1e6f, Shield = 50f });
        var m = Made("m", Team.Enemy, 0f, 0f, 200f, d => { d.Passives.Add(Passives.Ascension); d.LowHealthAction = rise; d.MaxFlightHeight = 12f; });
        var sim = DSim(Dummy("p", Team.Player, 0f, -30f, 99999f), m);
        var mu = sim.GetUnit("m"); var p = sim.GetUnit("p");
        Func<Unit, UnitCommand> idle = u => UnitCommand.Idle(u.Id, 0.1f);
        RunTo(sim, 0.1f, idle);
        sim.StunUnit(mu, 5f, p);
        sim.DealTickDamage(p, mu, 150f, null);
        RunTo(sim, 0.3f, idle);
        bool rising = mu.ActiveAction != null && mu.ActiveAction.Definition == rise && mu.IsUnstoppable && mu.HasStatus(StatusIds.Shielded) && !mu.IsFlyer;
        RunTo(sim, 4f, idle);
        sim.DealTickDamage(p, mu, 30f, null);   // the shield takes it
        RunTo(sim, 12f, idle);
        Check(rising && mu.IsFlyer && Mathf.Abs(mu.Position.y - 8f) < 0.1f && mu.IsUnstoppable && Mathf.Abs(mu.Health - 50f) < 0.1f && Ev(sim, EventType.ActionStarted).Count(x => ((ActionStartedInfo)x.Payload).ActionId == rise.Id) == 1,
            "Monarch: DESPERATE ASCENSION breaks its stun, shields it and leaves it flying " + mu.Position.y.ToString("0.0") + "m up, Unstoppable for good, once");

        // --- Mental Overload's cooldown: damage taken (after block) takes 0.05s a point off.
        var big = Ability("overload", "area_attack", TargetType.Self, 0f); big.Shape = AreaShape.Circle; big.AreaRadius = 13f; big.Damage = 30f; big.Cooldown = 18f; big.StartsOnCooldown = true; big.CooldownPerDamageTaken = 0.05f;
        sim = DSim(Dummy("p", Team.Player, 0f, -30f), Made("z", Team.Enemy, 0f, 0f, 200f, null, big));
        var z = sim.GetUnit("z");
        float ready = z.CooldownReadyAt["overload"];
        sim.DealTickDamage(sim.GetUnit("p"), z, 40f, null);
        Check(Mathf.Abs(ready - 18f) < 0.1f && Mathf.Abs(ready - z.CooldownReadyAt["overload"] - 2f) < 0.01f, "Zola: Mental Overload starts on cooldown, and 40 damage takes 2s off it");
    }

    static void FlightAbilityTests()
    {
        // --- Captivate from the air: the guard is broken for the windup, and the target is drawn up to the Matriarch, hit, and drops unhurt.
        var reel = Ability("captivate", "reel", TargetType.Enemy, 17f, 1f, 0.5f, new BehaviorParam("pull_speed", 6f), new BehaviorParam("breaks_guard", 1f));
        reel.IsRanged = true; reel.ChannelSeconds = 3f; reel.Damage = 50f; reel.StunDuration = 1.5f; reel.Impact = ImpactType.Heavy;
        var shell = Ability("carapace", "self_buff", TargetType.Self, 0f);
        shell.SelfStatuses.Add(new StatusSpec { Id = "carapace", Duration = 3f, Modifiers = new List<Modifier> { Modifier.Add(StatId.FlightHeight, -4f) } });
        Func<Unit> matriarch = () => Made("m", Team.Enemy, 0f, 0f, 300f, d => { d.Flies = true; d.FlightHeight = 6f; }, reel, shell);
        var f = U(squad.Melee, "p", Team.Player, 0f, 10f); f.MaxHealth = f.Health = 1000f; f.BaseDodge = 0f;
        var sim = DSim(f, matriarch());
        var p = sim.GetUnit("p");
        bool broken = false; float top = 0f;
        RunTo(sim, 8f, ThenIdle(UnitCommand.UseAction("m", reel, "p")), () =>
        {
            string why;
            var block = p.Actions.First(x => x.BehaviorId == "block");
            if (sim.Now > 0.3f && sim.Now < 0.9f) broken = p.HasStatus(StatusIds.GuardBroken) && !sim.CanAfford(p, block, out why);
            top = Mathf.Max(top, p.Position.y);
        });
        Check(broken && !p.HasStatus(StatusIds.GuardBroken) && top > 5f && Mathf.Abs(1000f - p.Health - 50f) < 1f && p.Position.y < 0.1f && p.Position.z < 2f,
            "Captivate: guard broken for the windup, drawn up to " + top.ToString("0.0") + "m, " + (1000f - p.Health).ToString("0") + " damage");

        // --- Carapace lowers it by 4m while it lasts.
        sim = DSim(Dummy("p", Team.Player, 0f, 30f), matriarch());
        var m = sim.GetUnit("m");
        float low = 99f;
        RunTo(sim, 8f, ThenIdle(UnitCommand.UseAction("m", shell, "m")), () => { low = Mathf.Min(low, m.Position.y); });
        Check(Mathf.Abs(low - 2f) < 0.1f && Mathf.Abs(m.Position.y - 6f) < 0.1f, "Carapace: it flies 2m up for as long as it is up, and back to 6m");

        // --- Split Apart The Sky leaves the Exemplar flying; Intrepid Advance grounds it.
        var split = Ability("split", "sky_smite", TargetType.Enemy, 14f, 0.5f, 0.5f, new BehaviorParam("flight_height", 4f)); split.IsRanged = true; split.Shape = AreaShape.Circle; split.AreaRadius = 5f; split.Damage = 16f; split.Cooldown = 3f;
        split.Roles = AbilityRole.AreaBlast;
        var advance = Ability("advance", "phantom_strike", TargetType.Enemy, 9f, 0.5f, 0.3f, new BehaviorParam("grounds_user", 1f)); advance.Damage = 15f; advance.Cooldown = 3f;
        Func<float, Unit> exemplar = at => Made("x", Team.Enemy, 0f, at, 300f, d => { d.AIProfile = "exemplar"; d.PointCost = 5; }, split, advance);
        sim = DSim(Dummy("p", Team.Player, 0f, 0f, 5000f), exemplar(8f));
        var x = sim.GetUnit("x");
        int n = 0; bool flew = false;
        RunTo(sim, 8f, u => u.Id != "x" ? UnitCommand.Idle(u.Id, 0.2f) : ++n == 1 ? UnitCommand.UseAction("x", split, "p") : n == 3 ? UnitCommand.UseActionWhenInRange("x", advance, "p") : UnitCommand.Idle("x", 1f), () => { if (x.IsFlyer && x.Position.y > 3.9f) flew = true; });
        if (n < 3) throw new Exception("the Exemplar never got to its third order");
        bool hitTwice = Ev(sim, EventType.Damage).Count(e => e.TargetId == "p") == 2;
        Check(flew && !x.IsFlyer && x.Position.y < 0.05f && hitTwice, "Exemplar: Split Apart The Sky leaves it flying 4m up, Intrepid Advance brings it down (" + hitTwice + ")");

        // --- It keeps its distance while 7 points of its side are on its target, and goes in when they aren't, or when someone is close.
        Func<int, float, BattleSimulation> play = (points, dist) =>
        {
            var friend = Made("f", Team.Enemy, 3f, 0f, 5000f, d => d.PointCost = points);
            var s = DSim(Dummy("p", Team.Player, 0f, 0f, 50000f), exemplar(dist), friend);
            var ai = new AIRouter();
            RunTo(s, 6f, u => u.Id == "x" ? ai.Decide(s, u) : UnitCommand.Idle(u.Id, 0.2f));
            return s;
        };
        Func<BattleSimulation, string> first = s => ((ActionStartedInfo)Ev(s, EventType.ActionStarted).First(e => e.ActorId == "x").Payload).ActionId;
        var crowded = play(7, 13f); var alone = play(6, 13f); var close = play(7, 8f);
        Check(first(crowded) == "split" && first(alone) == "advance" && first(close) == "advance", "Exemplar AI: with 7 points on its target " + first(crowded) + ", with 6 " + first(alone) + ", with its target within 10m " + first(close));
    }

    static void CommuneTests()
    {
        // --- Schism: a copy with half its maximums, as full as it is; both thrown apart; starts on cooldown; not under 8 health.
        var schism = Ability("schism", "schism", TargetType.Self, 0f, 0.9f); schism.DisplaceDistance = 5f; schism.Cooldown = 7f; schism.StartsOnCooldown = true;
        var blast = Ability("blast", "projectile_shot", TargetType.Enemy, 14f, 0.4f, 0.7f, new BehaviorParam("launch_spread", 0f), new BehaviorParam("launch_min_pitch", -90f));
        blast.IsRanged = true; blast.Damage = 15f; blast.ProjectileSpeed = 15f; blast.ProjectileMaxSpeed = 15f; blast.ProjectileAcceleration = 0f; blast.ProjectileRadius = 0.3f; blast.ProjectileLifetime = 4f; blast.ProjectileHoming = ProjectileHoming.None;
        var c = Made("c", Team.Enemy, 0f, 0f, 70f, d => { d.AIProfile = CommuneAI.Style; d.MaxStrain = 70f; d.BasicAttack = blast; }, schism);
        var sim = DSim(Dummy("p", Team.Player, 0f, 12f, 99999f), c);
        var cu = sim.GetUnit("c");
        cu.Health = 35f; cu.Strain = 14f;
        var ai = new AIRouter();
        bool early = false;
        RunTo(sim, 9.5f, u => u.Team == Team.Enemy ? ai.Decide(sim, u) : UnitCommand.Idle(u.Id, 0.2f), () => { if (sim.Now < 6.9f && sim.State.Units.Count > 2) early = true; });
        var clone = sim.State.Units.FirstOrDefault(u => u.Team == Team.Enemy && u.Id != "c");
        Check(!early && clone != null && clone.MaxHealth == 35f && Mathf.Abs(clone.Health - 17.5f) < 0.01f && clone.MaxStrain == 35f && Vector3.Distance(clone.Position, cu.Position) > 8f && clone.CooldownReadyAt["schism"] > sim.Now + 5f,
            "Schism: after 7s, a copy with " + (clone != null ? clone.Health + " / " + clone.MaxHealth + " health, " + Vector3.Distance(clone.Position, cu.Position).ToString("0.0") + "m away" : "nothing"));
        Check(Ev(sim, EventType.Damage).Count(x => x.TargetId == "p" && Mathf.Abs(((DamageInfo)x.Payload).Amount - 15f) < 0.1f) >= 3, "Commune AI: it shoots meanwhile");
        RunTo(sim, 60f, u => u.Team == Team.Enemy ? ai.Decide(sim, u) : UnitCommand.Idle(u.Id, 0.2f));
        var all = sim.State.Units.Where(u => u.Team == Team.Enemy).ToList();
        Check(all.Min(u => u.MaxHealth) == 8.75f && all.Count > 4, "Schism: copies split too, down to 8.75 health (" + all.Count + " Communes after a minute)");
    }

    static void SapentiaTests()
    {
        // --- Seek: an area that follows its target at 7m/s and goes off as the channel ends; gone if the channel breaks.
        var seek = Ability("seek", "seek", TargetType.Enemy, 15f, 0f, 0.5f); seek.IsRanged = true; seek.ChannelSeconds = 1.5f; seek.AreaRadius = 5f; seek.Damage = 19f; seek.StunDuration = 0.8f; seek.Impact = ImpactType.Heavy; seek.Cooldown = 3f;
        var sap = Ability("discompose", "channeled_status", TargetType.Enemy, 15f, 0.5f); sap.IsRanged = true; sap.ChannelSeconds = 2f; sap.ChannelNeedsSight = true; sap.Cooldown = 5f;
        sap.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Perplexion, Duration = 2f, StrainPerSecond = 15f });
        Func<Unit> sapentia = () => Made("s", Team.Enemy, 0f, 0f, 40f, d => { d.Flies = true; d.FlightHeight = 3f; d.AIProfile = SapentiaAI.Style; d.BasicAttack = seek; }, sap);
        foreach (bool broken in new[] { false, true })
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 8f, 5000f), Dummy("far", Team.Player, -12f, 8f, 5000f), sapentia());
            bool hurt = false;
            RunTo(sim, 3f, u => u.Id == "s" && sim.Now < 0.1f ? UnitCommand.UseAction("s", seek, "p") : u.Id == "p" ? UnitCommand.MoveTo("p", new Vector3(12f, 0f, 8f)) : UnitCommand.Idle(u.Id, 0.2f),
                () => { if (broken && !hurt && sim.Now > 0.7f) { hurt = true; sim.StunUnit(sim.GetUnit("s"), 0.2f, sim.GetUnit("p")); } });
            var boom = FirstEv(sim, EventType.BlastDetonated, x => true);
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "p" || x.TargetId == "far");
            if (broken) Check(boom == null && hits == 0 && Ev(sim, EventType.BlastCancelled).Any(), "Seek: a broken channel takes the area away");
            else Check(boom != null && Mathf.Abs(boom.Value.SimTime - 1.5f) < 0.06f && ((BlastInfo)boom.Value.Payload).Center.x > 3f && hits == 1 && Ev(sim, EventType.BlastMoved).Any(),
                "Seek: follows its target and goes off after 1.5s (" + hits + " hit)");
        }

        // --- The AI: strain on the shooter first, though a brawler is nearer.
        {
            var gun = U(gunner, "gun", Team.Player, 5f, 11f); gun.MaxHealth = gun.Health = 5000f; gun.BaseDodge = 0f;
            var sim = DSim(U(brawler, "near", Team.Player, 0f, 7f), gun, sapentia());
            var ai = new AIRouter();
            RunTo(sim, 2.2f, u => u.Id == "s" ? ai.Decide(sim, u) : UnitCommand.Idle(u.Id, 0.2f));
            var first = Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "s");
            float strain = sim.GetUnit("gun").Strain;
            Check(first.TargetId == "gun" && ((ActionStartedInfo)first.Payload).ActionId == "discompose" && strain > 20f, "Sapentia AI: Discompose on the shooter first (" + strain.ToString("0") + " strain)");
        }
    }

    static void AbalithTests()
    {
        var rake = TestStrike(0.3f, 2f); rake.Id = "rake";
        var stratum = Ability("stratum", "stratum", TargetType.Self, 0f, 0.3f); stratum.Cooldown = 7f;
        var fault = Ability("faultline", "line_dash", TargetType.Position, 7f, 0.5f, 0.3f); fault.Shape = AreaShape.Line; fault.LineWidth = 4f; fault.Damage = 17f; fault.StunDuration = 0.5f; fault.Impact = ImpactType.Heavy; fault.Cooldown = 8f; fault.ChainFollowups = 1; fault.ChainWindow = 1f;
        var sub = Ability("subduction", "subduction", TargetType.Enemy, 3f, 0.8f); sub.ChannelSeconds = 1.5f; sub.ChannelIgnoresDamage = true; sub.Damage = 25f; sub.StunDuration = 1f; sub.DisplaceDistance = 2f; sub.Impact = ImpactType.Heavy; sub.Cooldown = 10f;
        Func<float, float, Unit> abalith = (x, z) => Made("a", Team.Enemy, x, z, 125f, d => { d.AIProfile = GuardianAI.Style; d.Passives.Add(TerritoryRules.Territorial); d.BasicAttack = rake; }, stratum, fault, sub);
        Func<float, float, Unit> objective = (x, z) => Made("o", Team.Enemy, x, z, 400f, d => { d.MapObjective = true; d.CannotMove = true; });
        Func<Unit, UnitCommand> idle = u => UnitCommand.Idle(u.Id, 0.2f);

        // --- Faultline: hits everyone in its 4m wide line, and again at once; then it is on cooldown.
        {
            var e = abalith(0f, 0f);
            var sim = DSim(Dummy("p", Team.Player, 1.5f, 4f, 5000f), Dummy("q", Team.Player, 5f, 4f, 5000f), e);
            int n = 0;
            RunTo(sim, 4f, u => u.Id != "a" ? idle(u) : ++n <= 3 ? UnitCommand.UseActionAt("a", fault, new Vector3(0f, 0f, n == 2 ? -20f : 20f)) : idle(u));
            int hits = Ev(sim, EventType.Damage).Count(x => x.TargetId == "p"), missed = Ev(sim, EventType.Damage).Count(x => x.TargetId == "q");
            int casts = Ev(sim, EventType.ActionStarted).Count(x => ((ActionStartedInfo)x.Payload).ActionId == "faultline");
            Check(hits == 2 && missed == 0 && casts == 2, "Faultline: " + casts + " dashes before its cooldown, " + hits + " hits on the one in the line, " + missed + " beside it");
        }

        // --- Subduction: the target and the user are VOIDED for 1.5s while it is dragged to the objective, then it is hurt and thrown up.
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 2f, 5000f), abalith(0f, 0f), objective(-9f, 0f));
            float both = 0f, topY = 0f;
            RunTo(sim, 5f, u => u.Id == "a" && sim.Now < 0.2f ? UnitCommand.UseAction("a", sub, "p") : idle(u), () =>
            {
                if (sim.IsVoided(sim.GetUnit("p")) && sim.IsVoided(sim.GetUnit("a"))) both += 0.05f;
                topY = Mathf.Max(topY, sim.GetUnit("p").Position.y);
            });
            var p = sim.GetUnit("p");
            var hit = Ev(sim, EventType.Damage).Where(x => x.TargetId == "p").Select(x => (DamageInfo)x.Payload).ToList();
            Check(both > 1.2f && !sim.IsVoided(p) && !sim.IsVoided(sim.GetUnit("a")) && p.Position.x < -4f && Mathf.Abs(topY - 2f) < 0.1f && hit.Any(h => Mathf.Abs(h.Amount - 25f) < 0.1f),
                "Subduction: both gone " + both.ToString("0.0") + "s, dragged to x " + p.Position.x.ToString("0.0") + ", thrown " + topY.ToString("0.0") + "m up (" + string.Join(", ", hit.Select(h => h.ActionId + " " + h.Amount.ToString("0"))) + ")");

            // With nothing to guard: away from the target's nearest friend.
            sim = DSim(Dummy("p", Team.Player, 0f, 2f, 5000f), Dummy("friend", Team.Player, -6f, 2f, 5000f), abalith(0f, 0f));
            RunTo(sim, 5f, u => u.Id == "a" && sim.Now < 0.2f ? UnitCommand.UseAction("a", sub, "p") : idle(u));
            Check(sim.GetUnit("p").Position.x > 4f, "Subduction: guarding nothing, it drags its target away from its friends (x " + sim.GetUnit("p").Position.x.ToString("0.0") + ")");
        }

        // --- Guarding: it prowls until someone comes within 15m (+0.5m a second) of the objective, never leaves that ground, goes back to
        //     prowling when they leave, and hunts freely once the objective has fallen.
        {
            var sim = DSim(Dummy("p", Team.Player, 0f, 26f, 99999f), abalith(4f, -20f), objective(0f, -20f));
            var a = sim.GetUnit("a"); var o = sim.GetUnit("o"); var p = sim.GetUnit("p");
            var ai = new AIRouter();
            Func<Unit, UnitCommand> play = u => u.Id == "a" ? ai.Decide(sim, u) : idle(u);
            sim.EnemyAI = ai;
            float outside = 0f, walked = 0f; Vector3 last = a.Position;
            Action watch = () =>
            {
                Vector3 d = a.Position - o.Position; d.y = 0f;
                if (o.IsAlive) outside = Mathf.Max(outside, d.magnitude - TerritoryRules.Radius(sim));
                walked += Vector3.Distance(a.Position, last); last = a.Position;
            };
            RunTo(sim, 4f, play, watch);
            bool prowled = walked > 5f && !Ev(sim, EventType.ActionStarted).Any(x => x.ActorId == "a");
            sim.TeleportUnit(p, new Vector3(0f, 0f, -6f), p);
            RunTo(sim, 12f, play, watch);
            while (sim.IsVoided(p)) RunTo(sim, sim.Now + 0.1f, play, watch);   // not while it is being dragged
            bool fought = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p");
            sim.TeleportUnit(p, new Vector3(0f, 0f, 26f), p);
            RunTo(sim, sim.Now + 1f, play, watch);
            int acts = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "a");
            RunTo(sim, sim.Now + 4f, play, watch);
            bool calmed = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "a") == acts;
            Check(prowled && fought && calmed && outside < 0.3f, "Abalith AI: prowls (" + prowled + "), fights an intruder (" + fought + "), goes back to prowling (" + calmed + "), never " + outside.ToString("0.0") + "m outside its ground");
            o.Health = 1f;
            sim.DealTickDamage(p, o, 50f, null);
            RunTo(sim, 30f, play, watch);
            Check(a.Position.z > 15f && Ev(sim, EventType.TerritoryChanged).Count() == 2, "Abalith AI: with the objective gone it hunts freely (z " + a.Position.z.ToString("0") + ")");
        }
    }
}
