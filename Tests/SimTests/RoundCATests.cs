using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    /// <summary>A player unit with 'growth' (its Etchings) and these abilities, nothing else (no Block, Dash or Vault).</summary>
    static Unit Grown(string id, float x, float z, UnitGrowth growth, params ActionDefinition[] actions)
    {
        var def = Fake.Make<UnitDefinition>();
        def.Id = def.DisplayName = id; def.MaxHealth = 200f; def.MaxStrain = 100f; def.BaseDodge = 0f;
        def.Actions.AddRange(actions);
        var u = Unit.FromDefinition(def, id, Team.Player, new Vector3(x, 0f, z), null, growth);
        u.StrainRecoveryPerSecond = 0f; u.StrainDrift = 0f;
        return u;
    }

    static float WindupOfStart(BattleSimulation sim, string actor, string actionId, int nth = 0)
    {
        var starts = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == actor && ((ActionStartedInfo)x.Payload).ActionId == actionId).ToList();
        return nth < starts.Count ? ((ActionStartedInfo)starts[nth].Payload).Windup : -1f;
    }

    static void RoundCATests()
    {
        Console.WriteLine("\nRound CA: the Etchings content pass (HASTE, LIFESTEAL, FORCE, EMPOWERED, new Etching rules, rituals, offers)");

        // --- HASTE on one ability: its windup and recovery are divided by 1 + HASTE.
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0.4f;
            var g = Grow(x => x.ActionModifiers.Add(new ActionModifier(strike.Id, ActionStat.Haste, ModOp.Add, 1f)));
            var p = Grown("p", 0, 0, g, strike);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("p", strike, "e")));
            var info = (ActionStartedInfo)Ev(sim, EventType.ActionStarted).First(x => x.ActorId == "p").Payload;
            Check(Mathf.Abs(info.Windup - 0.3f) < 0.02f && Mathf.Abs(info.Recovery - 0.2f) < 0.02f, "HASTE +100%: windup 0.6 -> " + info.Windup.ToString("0.00") + ", recovery 0.4 -> " + info.Recovery.ToString("0.00"));
        }

        // --- LIFESTEAL (the unit's and the ability's) heals a share of the damage dealt; Strain Heal sheds it as strain.
        {
            var strike = TestStrike(0.2f); strike.Damage = 40f;
            var g = Grow(x =>
            {
                x.Traits.Add(Trait(EtchingCombat.Lifesteal, new BehaviorParam("share", 0.2f)));
                x.ActionModifiers.Add(new ActionModifier(strike.Id, ActionStat.Lifesteal, ModOp.Add, 0.3f));
                x.ActionModifiers.Add(new ActionModifier(strike.Id, ActionStat.StrainHeal, ModOp.Add, 0.5f));
            });
            var p = Grown("p", 0, 0, g, strike); p.Health = 100f; p.Strain = 60f;
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("p", strike, "e")));
            var pu = sim.GetUnit("p");
            float dealt = DamageTo(sim, "e");
            Check(pu.HasStatus(StatusIds.Lifesteal) && dealt > 0f && Mathf.Abs(pu.Health - (100f + dealt * 0.5f)) < 0.5f && Mathf.Abs(pu.Strain - (60f - dealt * 0.5f + strike.StrainOnSelf)) < 0.5f,
                "LIFESTEAL 20% + 30% on the ability: dealt " + dealt.ToString("0") + ", health 100 -> " + pu.Health.ToString("0.0") + "; Strain Heal 50%: strain 60 -> " + pu.Strain.ToString("0.0"));
        }

        // --- FORCE: a status's Force is a FORCE status tied to it (gone with it); FORCE from different sources multiplies.
        {
            var p = Grown("p", 0, 0, new UnitGrowth(), TestStrike());
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 10f));
            var pu = sim.GetUnit("p");
            var wrath = new StatusSpec { Id = StatusIds.Wrath, Duration = 5f }.WithForce(0.3f);
            var skyward = new StatusSpec { Id = StatusIds.Skyward, Duration = 5f }.WithForce(0.5f);
            sim.ApplyStatus(pu, wrath.Create(sim.Now, "p"), pu);
            sim.ApplyStatus(pu, skyward.Create(sim.Now, "p"), pu);
            bool both = pu.Statuses.Count(s => s.Id == StatusIds.Force) == 2 && Mathf.Abs(pu.DamageDealtMult() - 1.3f * 1.5f) < 1e-3f;
            sim.RemoveStatus(pu, StatusIds.Wrath);
            bool one = pu.Statuses.Count(s => s.Id == StatusIds.Force) == 1 && Mathf.Abs(pu.DamageDealtMult() - 1.5f) < 1e-3f;
            RunTo(sim, 5.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(both && one && !pu.HasStatus(StatusIds.Force) && Mathf.Abs(pu.DamageDealtMult() - 1f) < 1e-3f,
                "FORCE: Wrath (+30%) and Skyward (+50%) multiply; each FORCE goes with its status (removed, or run out)");
        }

        // --- Shared Force: the Strategist's FORCE is on the Makina it summoned too, for as long as it has it.
        {
            var makina = Fake.Make<UnitDefinition>(); makina.Id = makina.DisplayName = "shell"; makina.Makina = true; makina.MaxHealth = 50f;
            var strat = Made("s", Team.Player, 0, 0, 200f, d => d.Passives.Add(StrategistPassives.SharedForce), TestStrike());
            var sim = DSim(strat, Dummy("e", Team.Enemy, 0, 20f));
            var s = sim.GetUnit("s");
            sim.ApplyStatus(s, new StatusSpec { Id = StatusIds.Wrath, Duration = 2f }.WithForce(0.4f).Create(sim.Now, "s"), s);   // before it is summoned
            sim.SpawnUnit(makina, Team.Player, new Vector3(2f, 0f, 0f), s);
            RunTo(sim, 0.3f, u => UnitCommand.Idle(u.Id, 0.1f));
            var m = sim.State.Units.FirstOrDefault(u => u.IsMakina);
            bool shared = m != null && Mathf.Abs(m.DamageDealtMult() - 1.4f) < 1e-3f;
            RunTo(sim, 2.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool gone = m != null && !m.HasStatus(StatusIds.Force);
            Check(shared && gone, "Shared Force: a Makina summoned under +40% FORCE has it too, and loses it with the Strategist");
        }

        // --- EMPOWERED (Emergency): under 30% health the ability is EMPOWERED, +30% HASTE and +20% LIFESTEAL; not above.
        foreach (bool low in new[] { false, true })
        {
            var strike = TestStrike(0.6f);
            var g = Grow(x => x.Conditions.Add(new GrantedCondition
            {
                ActionId = strike.Id, When = AbilityCondition.LowHealth, Empowered = true, Slot = 1,
                Params = new List<BehaviorParam> { new BehaviorParam("health_below", 0.3f) },
                Modifiers = new List<ActionModifier> { new ActionModifier(strike.Id, ActionStat.Haste, ModOp.Add, 0.3f), new ActionModifier(strike.Id, ActionStat.Lifesteal, ModOp.Add, 0.2f) },
            }));
            var p = Grown("p", 0, 0, g, strike); p.Health = low ? 40f : 150f;
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
            bool empowered = Empowerment.IsEmpowered(sim.GetUnit("p"), strike.Id);
            RunTo(sim, 1f, ThenIdle(UnitCommand.UseAction("p", strike, "e")));
            float w = WindupOfStart(sim, "p", strike.Id);
            Check(empowered == low && Mathf.Abs(w - (low ? 0.6f / 1.3f : 0.6f)) < 0.02f,
                "Emergency at " + (low ? "40" : "150") + "/200 health: EMPOWERED " + empowered + ", windup " + w.ToString("0.00"));
        }

        // --- Burst: the first 2 uses in a battle are hastened (not EMPOWERED), the third isn't.
        {
            var strike = TestStrike(0.5f); strike.Recovery = 0f;
            var g = Grow(x => x.Conditions.Add(new GrantedCondition
            {
                ActionId = strike.Id, When = AbilityCondition.FirstUses, Empowered = false, Slot = 1,
                Params = new List<BehaviorParam> { new BehaviorParam("uses", 2f) },
                Modifiers = new List<ActionModifier> { new ActionModifier(strike.Id, ActionStat.Haste, ModOp.Add, 1f) },
            }));
            var p = Grown("p", 0, 0, g, strike);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim, 3f, u => u.Id == "p" ? UnitCommand.UseAction("p", strike, "e") : UnitCommand.Idle(u.Id, 0.1f));
            float a = WindupOfStart(sim, "p", strike.Id, 0), b = WindupOfStart(sim, "p", strike.Id, 1), c = WindupOfStart(sim, "p", strike.Id, 2);
            Check(Mathf.Abs(a - 0.25f) < 0.02f && Mathf.Abs(b - 0.25f) < 0.02f && Mathf.Abs(c - 0.5f) < 0.02f && !Empowerment.IsEmpowered(sim.GetUnit("p"), strike.Id),
                "Burst: windups " + a.ToString("0.00") + ", " + b.ToString("0.00") + ", then " + c.ToString("0.00"));
        }

        // --- Go and Wait: EMPOWERED for the first second off cooldown / once off cooldown for half of it.
        {
            var zap = TestStrike(0.1f); zap.Cooldown = 4f; zap.Recovery = 0f;
            Func<AbilityCondition, BehaviorParam, UnitGrowth> cond = (when, p) => Grow(x => x.Conditions.Add(new GrantedCondition
            {
                ActionId = zap.Id, When = when, Empowered = true, Slot = 1, Params = new List<BehaviorParam> { p },
                Modifiers = new List<ActionModifier> { new ActionModifier(zap.Id, ActionStat.Haste, ModOp.Add, 0.4f) },
            }));
            var simGo = DSim(Grown("p", 0, 0, cond(AbilityCondition.JustReady, new BehaviorParam("seconds", 1f)), zap), Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(simGo, 0.5f, ThenIdle(UnitCommand.UseAction("p", zap, "e")));   // used at once: on cooldown until ~4.1
            bool offDuring = !Empowerment.IsEmpowered(simGo.GetUnit("p"), zap.Id);
            RunTo(simGo, 4.6f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool onAfter = Empowerment.IsEmpowered(simGo.GetUnit("p"), zap.Id);
            RunTo(simGo, 5.6f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool offLater = !Empowerment.IsEmpowered(simGo.GetUnit("p"), zap.Id);
            Check(offDuring && onAfter && offLater, "Go: not EMPOWERED on cooldown, EMPOWERED in its first second off it, then not");

            var simWait = DSim(Grown("p", 0, 0, cond(AbilityCondition.ReadyFor, new BehaviorParam("ready_share", 0.5f)), zap), Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(simWait, 1.5f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool waitEarly = !Empowerment.IsEmpowered(simWait.GetUnit("p"), zap.Id);
            RunTo(simWait, 2.3f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(waitEarly && Empowerment.IsEmpowered(simWait.GetUnit("p"), zap.Id), "Wait: EMPOWERED once off cooldown for half its 4s cooldown");
        }

        // --- Buffer Overflow: at max strain, half of max strain shed once, split among the enemies within 15m.
        {
            var g = Grow(x => x.Traits.Add(Trait(EtchingCombat.BufferOverflow, new BehaviorParam("share", 0.5f), new BehaviorParam("radius", 15f))));
            var p = Grown("p", 0, 0, g, TestStrike()); p.Strain = p.MaxStrain;
            var e1 = Dummy("e1", Team.Enemy, 0, 5f); var e2 = Dummy("e2", Team.Enemy, 5f, 0); var far = Dummy("e3", Team.Enemy, 30f, 0);
            e1.Strain = e2.Strain = far.Strain = 0f; e1.StrainRecoveryPerSecond = e2.StrainRecoveryPerSecond = 0f;
            var sim = DSim(p, e1, e2, far);
            RunTo(sim, 0.1f, u => UnitCommand.Idle(u.Id, 0.05f));
            var pu = sim.GetUnit("p");
            float s1 = sim.GetUnit("e1").Strain, s2 = sim.GetUnit("e2").Strain, s3 = sim.GetUnit("e3").Strain;
            pu.Strain = pu.MaxStrain;   // back at max: once a battle
            RunTo(sim, 0.3f, u => UnitCommand.Idle(u.Id, 0.05f));
            Check(Mathf.Abs(s1 - 25f) < 0.5f && Mathf.Abs(s2 - 25f) < 0.5f && s3 < 0.01f && pu.Strain > 99f,
                "Buffer Overflow: 50 strain shed, 25 to each of the two enemies in range, none to the far one; only once");
        }

        // --- Break: a Heavy impact stuns 40% longer.
        {
            var heavy = TestStrike(0.2f); heavy.Impact = ImpactType.Heavy; heavy.StunDuration = 1f;
            var p = Grown("p", 0, 0, Grow(x => x.Traits.Add(Trait(EtchingCombat.Break, new BehaviorParam("force_loss", 0.2f), new BehaviorParam("stun_bonus", 0.4f)))), heavy);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            RunTo(sim, 0.6f, ThenIdle(UnitCommand.UseAction("p", heavy, "e")));
            float stun = Ev(sim, EventType.Stun).Where(x => x.TargetId == "e").Select(x => ((StunInfo)x.Payload).Duration).DefaultIfEmpty(0f).Max();
            float dealt = DamageTo(sim, "e");
            Check(Mathf.Abs(stun - 1.4f) < 0.05f && Mathf.Abs(dealt - 10f * 0.8f) < 0.5f, "Break: Heavy stun 1s -> " + stun.ToString("0.00") + "s, damage with 20% less FORCE: " + dealt.ToString("0.0"));
        }

        // --- Weights: damage dealt makes the enemy WEIGHTED (slower walking) for a second.
        {
            var p = Grown("p", 0, 0, Grow(x => x.Traits.Add(Trait(EtchingCombat.Weights, new BehaviorParam("seconds", 1f), new BehaviorParam("move_slow", 0.3f), new BehaviorParam("height_slow", 0.6f)))), TestStrike(0.2f));
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            var e = sim.GetUnit("e"); float speed = e.EffectiveMoveSpeed();
            RunTo(sim, 0.45f, ThenIdle(UnitCommand.UseAction("p", p.Actions[0], "e")));
            Check(e.HasStatus(StatusIds.Weighted) && Mathf.Abs(e.EffectiveMoveSpeed() - speed * 0.7f) < 0.01f, "Weights: the struck enemy walks 30% slower");
        }

        // --- Commitment: a plan of 3 abilities gets +30% HASTE on each; a plan of 2 none.
        foreach (int n in new[] { 2, 3 })
        {
            var strike = TestStrike(0.6f); strike.Recovery = 0f;
            var p = Grown("p", 0, 0, Grow(x => x.Traits.Add(Trait(EtchingCombat.Commitment, new BehaviorParam("min_abilities", 3f), new BehaviorParam("haste", 0.3f)))), strike);
            var sim = DSim(p, Dummy("e", Team.Enemy, 0, 1.2f, 5000f));
            bool given = false;
            RunTo(sim, 3f, u =>
            {
                if (u.Id != "p") return UnitCommand.Idle(u.Id, 0.1f);
                if (given) return UnitCommand.Idle(u.Id, 0.1f);
                given = true;
                for (int i = 1; i < n; i++) sim.SubmitCommand(UnitCommand.UseAction("p", strike, "e"));
                return UnitCommand.UseAction("p", strike, "e");
            });
            var ws = Enumerable.Range(0, n).Select(i => WindupOfStart(sim, "p", strike.Id, i)).ToList();
            float want = n >= 3 ? 0.6f / 1.3f : 0.6f;
            Check(ws.All(w => Mathf.Abs(w - want) < 0.02f) && !sim.GetUnit("p").HasStatus(StatusIds.Committed),
                "Commitment: " + n + " queued abilities wind up in " + string.Join(", ", ws.Select(w => w.ToString("0.00"))));
        }

        // --- A Transcended walk (Transcend Move, Void Move): faster, can't be cancelled, VOIDED for 5 strain a second; over when it ends.
        {
            var g = Grow(x =>
            {
                x.Traits.Add(Trait(EtchingCombat.TranscendMove, new BehaviorParam("speed", 1f)));
                x.Traits.Add(Trait(EtchingCombat.VoidMove, new BehaviorParam("strain_per_second", 5f)));
            });
            var p = Grown("p", 0, 0, g, TestStrike()); p.Strain = 0f;
            var sim = DSim(p, Dummy("e", Team.Enemy, 20f, 20f));
            var pu = sim.GetUnit("p");
            float walk = pu.EffectiveMoveSpeed();
            bool can = sim.CanTranscendWalk(pu);
            RunTo(sim, 0.3f, ThenIdle(UnitCommand.MoveTo("p", new Vector3(0f, 0f, 12f)).Transcended()));
            string why;
            bool during = pu.GetState<TranscendedWalkState>() != null && sim.IsVoided(pu) && Mathf.Abs(pu.EffectiveMoveSpeed() - walk * 2f) < 0.05f && !sim.CanCancelMove("p", out why);
            RunTo(sim, 6f, u => UnitCommand.Idle(u.Id, 0.1f));
            bool after = pu.GetState<TranscendedWalkState>() == null && !sim.IsVoided(pu) && !pu.HasStatus(EtchingCombat.TranscendedWalkStatus) && pu.Strain > 0.5f;
            Check(can && during && after, "Transcended walk: twice as fast, VOIDED, can't be cancelled; all over at its end (strain " + pu.Strain.ToString("0.0") + ")");
        }

        // --- Rituals: Bind (-25% for the next battle, then +50%), Amass (+5%, then +10% the same phase).
        {
            var classes = new[] { squad.Melee };
            foreach (var c in classes) c.Id = c.DisplayName;
            var config = TestProgression(classes);
            config.Rituals = ProgressionConfig.DefaultRituals();
            var m = new RosterMember { Class = "Fighter", Progressing = true, GraspEarned = 400 };
            var rng = new System.Random(3);
            var bind = Progression.DoRitual(m, "bind", StatId.MaxHealth, config, rng);
            float during = Progression.RitualShare(m, StatId.MaxHealth, config);
            Progression.BattleFought(m);
            float afterBind = Progression.RitualShare(m, StatId.MaxHealth, config);
            var a1 = Progression.DoRitual(m, "amass", StatId.MoveSpeed, config, rng);
            var a2 = Progression.DoRitual(m, "amass", StatId.MoveSpeed, config, rng);
            var roster = new SquadRoster(); roster.Members.Add(m);
            Progression.EndUpgrades(roster);
            var a3 = Progression.DoRitual(m, "amass", StatId.MoveSpeed, config, rng);
            Check(bind != null && bind.Grasp == 50 && Mathf.Abs(during + 0.25f) < 1e-3f && Mathf.Abs(afterBind - 0.5f) < 1e-3f,
                "Bind: 50 Grasp, -25% of base for the next battle (" + during.ToString("+0.00;-0.00") + "), then +50% (" + afterBind.ToString("+0.00") + ")");
            Check(a1.Grasp == 25 && Mathf.Abs(a1.Share - 0.05f) < 1e-3f && Mathf.Abs(a2.Share - 0.10f) < 1e-3f && Mathf.Abs(a3.Share - 0.05f) < 1e-3f,
                "Amass: 25 Grasp, +5% then +10% in one phase, +5% again in the next");
        }

        // --- Offered once: an Etching marked so is never offered to a member that has it; others can repeat.
        {
            var classes = new[] { squad.Melee };
            foreach (var c in classes) c.Id = c.DisplayName;
            var catalog = Fake.Make<ContentCatalog>(); catalog.Units = classes.ToList();
            var config = TestProgression(classes);
            var once = Fake.Make<EtchingDefinition>(); once.Id = "void_dash"; once.Name = "Void Dash"; once.OfferedOnce = true; once.Weight = 1f; once.Trait = EtchingCombat.VoidDash;
            var again = Fake.Make<EtchingDefinition>(); again.Id = "red_haze"; again.Name = "Red Haze"; again.Trait = EtchingCombat.RedHaze; again.Weight = 1f;
            config.Etchings = new List<EtchingDefinition> { once, again }; config.EtchingsOffered = 2;
            var roster = Progression.NewCampaign(classes, config, LoadoutStart.Default, 5);
            var m = roster.Members[0];
            m.Etchings.Add(new EtchingPick { Id = "void_dash" }); m.Etchings.Add(new EtchingPick { Id = "red_haze" });
            Progression.BeginUpgrades(roster, config, catalog);
            Check(!m.Offer.Contains("void_dash") && m.Offer.Contains("red_haze"), "Offered once: Void Dash isn't offered again; Red Haze still is");
        }

        // --- {block} reads as the unit's own guard; Suppress takes the Block slot.
        {
            Check(EtchingText.Resolve("You can no longer {block}.", "Parry") == "You can no longer Parry." && EtchingText.Resolve("After a Transcended {block}", null) == "After a Transcended Block",
                "{block}: the guard's name (Parry), Block when there is none");
            var block = Fake.Make<ActionDefinition>(); block.Id = "block"; block.DisplayName = "Block"; block.BehaviorId = "block"; block.Targeting = TargetType.Self;
            var suppress = Fake.Make<ActionDefinition>(); suppress.Id = "suppress"; suppress.DisplayName = "Suppress"; suppress.BehaviorId = "suppress"; suppress.Targeting = TargetType.Enemy; suppress.Range = 15f; suppress.IsRanged = true; suppress.BaseAccuracy = 1f; suppress.Windup = 0f; suppress.Recovery = 0f;
            suppress.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Fated, Duration = 0.5f, AppliesTo = StatusTarget.Enemies }.Mult(StatId.ActionSpeed, 0.1f));
            var def = Fake.Make<UnitDefinition>(); def.Id = def.DisplayName = "g"; def.MaxHealth = 100f; def.MaxStrain = 100f; def.Universal = block;
            var g = new UnitGrowth(); g.Replacements[block.Id] = suppress;
            var u = Unit.FromDefinition(def, "g", Team.Player, Vector3.zero, new List<ActionDefinition>(), g);
            Check(u.Actions.Contains(suppress) && !u.Actions.Contains(block) && EtchingText.BlockNameOf(u) == "Suppress", "Suppress: replaces Block on the unit, and {block} reads Suppress");
            var sim = DSim(u, Made("f", Team.Enemy, 0, 10f, 100f, d => { d.Flies = true; d.FlightHeight = 6f; }));
            RunTo(sim, 0.2f, ThenIdle(UnitCommand.UseAction("g", suppress, "f")));
            var f = sim.GetUnit("f");
            float h0 = 6f;   // its hover height when the pull began
            Check(f.HasStatus(StatusIds.Fated) && f.EffectiveActionSpeed() < 0.2f, "Suppress: FATED, 90% slower actions");
            RunTo(sim, 0.8f, u => UnitCommand.Idle(u.Id, 0.1f));
            Check(f.Position.y < h0 - 2f && Mathf.Abs(f.Position.z - 10f) < 0.1f, "Suppress: a flyer is pulled straight down (height " + h0.ToString("0.0") + " -> " + f.Position.y.ToString("0.0") + ", z " + f.Position.z.ToString("0.0") + ")");
        }
    }
}
