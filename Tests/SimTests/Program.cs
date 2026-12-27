using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;


static class Fake
{
    static int nextId = 1;
    public static T Make<T>() where T : ScriptableObject
    {
        var o = (T)FormatterServices.GetUninitializedObject(typeof(T));
        var baseType = typeof(UnityEngine.Object);
        baseType.GetField("m_CachedPtr", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(o, new IntPtr(nextId));
        var idField = baseType.GetField("m_InstanceID", BindingFlags.NonPublic | BindingFlags.Instance);
        if (idField != null) idField.SetValue(o, nextId);
        nextId++;
        // Field initializers don't run for uninitialized objects: apply the declared defaults.
        if (o is ActionDefinition a)
        {
            a.Id = "basic_attack"; a.DisplayName = "Attack"; a.BehaviorId = "basic_attack"; a.Targeting = TargetType.Enemy;
            a.Range = 15f; a.IsRanged = true; a.Windup = 0.5f; a.Recovery = 0.5f; a.RequiredStatus = ""; a.ProjectileHoming = ProjectileHoming.ClosestEnemy; a.ProjectileHomingDelay = 0.25f; a.ProjectileTurnRate = 200f; a.ProjectileTurnGrowth = 500f;
            a.Damage = 10f; a.BaseAccuracy = 1f; a.StunDuration = 0.5f; a.LineWidth = 1f; a.TrapArmDelay = 1f; a.TrapLifetime = 30f;
            a.SelfStatuses = new List<StatusSpec>(); a.TargetStatusesOnHit = new List<StatusSpec>(); a.TargetStatusesDuringWindup = new List<StatusSpec>();
            a.StunnedDamageMultiplier = 1f; a.AuraStatuses = new List<StatusSpec>(); a.Params = new List<BehaviorParam>(); a.AirRiseSeconds = 0.75f; a.AirHoldSeconds = 0.75f; a.AirSlamSeconds = 0.5f; a.TranscendCooldown = -1f; a.TranscendRecovery = -1f;
        }
        if (o is UnitDefinition u)
        {
            u.MaxHealth = 100f; u.BaseDodge = 0.1f; u.MaxStrain = 100f; u.StrainRecoveryPerSecond = 6f; u.StrainRecoveryDelay = 1.5f; u.ActionSpeed = 1f; u.MoveSpeed = 4f; u.DashDistance = 3f;
            u.EyeHeight = 1.6f; u.BodyHeight = 1.8f; u.BodyRadius = 0.4f; u.ReactionSpeed = 0.25f;
            u.Actions = new List<ActionDefinition>(); u.Passives = new List<string>();
        }
        return o;
    }
}

/// <summary>Picks a random usable action (any targeting), else closes in. Exercises every behavior.</summary>
class RandomAI : IUnitAI
{
    readonly System.Random rng;
    readonly BasicEnemyAI fallback = new BasicEnemyAI();
    public RandomAI(int seed) { rng = new System.Random(seed); }

    public UnitCommand Decide(BattleSimulation sim, Unit unit)
    {
        if (unit.Phase == UnitPhase.Charging) return fallback.Decide(sim, unit);   // keep charging or release
        if (unit.Grapple != null) return rng.Next(3) == 0 ? UnitCommand.ReleaseGrapple(unit.Id) : rng.Next(2) == 0 ? UnitCommand.MoveTo(unit.Id, unit.Position + new Vector3(rng.Next(-3, 4), 0f, rng.Next(-3, 4))) : UnitCommand.HoldGrapple(unit.Id);
        if (unit.MesmerStrikesLeft > 0 && rng.Next(4) > 0) return UnitCommand.UseAction(unit.Id, unit.MesmerStrike, unit.MesmerTargetId);
        var options = new List<UnitCommand>();
        var nearest = sim.NearestEnemy(unit);
        foreach (var def in unit.Actions)
        {
            string why;
            if (!sim.CanAfford(unit, def, out why)) continue;
            bool tr = def.CanTranscend && rng.Next(3) == 0 && sim.CanAfford(unit, def, out why, null, true);
            switch (def.Targeting)
            {
                case TargetType.Enemy:
                    foreach (var e in sim.EnemiesOf(unit).ToList())
                        if (sim.CanUse(unit, def, e, out why)) options.Add(UnitCommand.UseAction(unit.Id, def, e.Id).Transcended(tr));
                    break;
                case TargetType.AnyUnit:
                    foreach (var any in sim.State.Units.Where(x => x.IsAlive).ToList())
                        if (sim.CanUse(unit, def, any, out why))
                            options.Add(def.DestinationRange > 0f ? UnitCommand.UseActionOn(unit.Id, def, any.Id, any.Position + new Vector3(rng.Next(-8, 9), 0f, rng.Next(-8, 9)) * (def.DestinationRange / 12f)) : UnitCommand.UseAction(unit.Id, def, any.Id));
                    break;
                case TargetType.Ally:
                    foreach (var al in sim.State.Units.Where(x => x.IsAlive && x.Team == unit.Team && x.Health < x.MaxHealth * 0.8f))
                        if (sim.CanUse(unit, def, al, out why)) options.Add(UnitCommand.UseAction(unit.Id, def, al.Id));
                    break;
                case TargetType.Self:
                    options.Add(UnitCommand.UseAction(unit.Id, def, unit.Id).Transcended(tr));
                    break;
                case TargetType.Position:
                    if (nearest == null) break;
                    if (def.Shape == AreaShape.Line || ActionBehaviors.Get(def.BehaviorId).AimsDirection || Vector3.Distance(unit.Position, nearest.Position) <= def.Range)
                        options.Add(UnitCommand.UseActionAt(unit.Id, def, nearest.Position).Transcended(tr));
                    break;
            }
        }
        if (options.Count > 0) return options[rng.Next(options.Count)];
        return fallback.Decide(sim, unit);
    }
}

static partial class Program
{
    static int failures;
    static void Check(bool ok, string what) { if (!ok) { failures++; Console.WriteLine("  FAIL: " + what); } else Console.WriteLine("  ok:   " + what); }

    static bool diag;
    static ActionDefinition rifle, heavy;
    static TestKits.Squad squad;
    static UnitDefinition gunner, brawler;

    static void Main()
    {
        CoreLog.Error = message => Console.WriteLine("  core error: " + message);   // Unity's logger isn't available outside Unity
        EtchingDefinition.Allocate = () => Fake.Make<EtchingDefinition>();   // no ScriptableObject.CreateInstance outside Unity
        rifle = Fake.Make<ActionDefinition>();
        rifle.Id = "rifle_shot"; rifle.DisplayName = "Rifle Shot"; rifle.Range = 14f; rifle.Windup = 0.6f; rifle.Damage = 14f; rifle.BaseAccuracy = 1f; rifle.StunDuration = 0.15f; rifle.StrainOnTarget = 5f;
        heavy = Fake.Make<ActionDefinition>();
        heavy.Id = "heavy_strike"; heavy.Range = 1.8f; heavy.IsRanged = false; heavy.Windup = 0.9f; heavy.Recovery = 0.7f; heavy.Impact = ImpactType.Heavy; heavy.Damage = 28f; heavy.BaseAccuracy = 1f; heavy.StunDuration = 0.8f; heavy.StrainOnTarget = 25f;
        gunner = Fake.Make<UnitDefinition>(); gunner.DisplayName = "Gunner"; gunner.MaxHealth = 80f; gunner.BaseDodge = 0.15f; gunner.Actions.Add(rifle);
        brawler = Fake.Make<UnitDefinition>(); brawler.DisplayName = "Brawler"; brawler.MaxHealth = 130f; brawler.BaseDodge = 0.05f; brawler.BaseBlock = 0.2f; brawler.MoveSpeed = 5f; brawler.Actions.Add(heavy);
        squad = TestKits.Create(null, rifle);
        enemies = TestKits.CreateEnemies(null);
        if (Environment.GetEnvironmentVariable("AI0") == "1") ZeroTacticsForAll();   // every kit at AI Tactics 0: the AI as it was before tiers
        if (Environment.GetEnvironmentVariable("ONLY") == "aoe") { AoeTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "enemy60") { EnemyTests(); EnemyBattles(60); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "enemy") { EnemyTests(); EnemyBattles(40); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }

        if (Environment.GetEnvironmentVariable("ONLY") == "rb") { RandomBattles(300); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_makina") { ProbeMakina(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_etch") { ProbeEtch(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_range") { ProbeRange(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_stride") { ProbeStride(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_any") { ProbeAnyUnit(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_ranged") { ProbeRanged(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_caster") { ProbeCaster(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_sniper") { ProbeSniper(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "probe_freeaim") { ProbeFreeAim(); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "n") { RoundNTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "r") { RoundRTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "z") { RoundZTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bkp") { ProbeBK(); return; }
        if (Environment.GetEnvironmentVariable("ONLY") == "bp") { RoundBPTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bo") { RoundBOTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bs") { RoundBSTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "sys") { SystemsTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "rec") { RecordTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ids") { ContentIdTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "det") { DeterminismTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bt") { RoundBTTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bu") { ElevationTests(); RoundAYTests(); RoundBUTests(); RoundBXTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bv") { RoundBVTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bw") { RoundBWTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "br") { RoundBRTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "by") { RoundBYTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bz") { RoundBZTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "plan") { RoundPlanTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "kw") { StatusKeywordTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ca") { RoundCATests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "cb") { RoundCBTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "cd") { RoundCDTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ce") { RoundCETests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "cc") { RoundCCTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "mv") { MovementTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "gd") { GuardTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bq") { RoundBQTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bn") { RoundBNTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bm") { RoundBMTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bl") { RoundBLTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bk") { RoundBKTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bj") { RoundBJTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bi") { RoundBITests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bh") { RoundBHTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bg") { RoundBGTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bf") { RoundBFTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "be") { RoundBETests(); RoundBCTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bd") { RoundBDTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bc") { RoundBCTests(); RoundBATests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "bb") { RoundBBTests(); RoundXTests(); RoundAPTests(); RoundAWTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ba") { RoundBATests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ad") { RoundADTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ah") { RoundAHTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ai") { RoundAITests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "aj") { RoundAJTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ak") { RoundAKTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "al") { RoundALTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "am") { RoundAMTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "an") { RoundANTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ao") { RoundAOTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ap") { RoundAPTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "aq") { RoundAQTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ar") { RoundARTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "as") { RoundASTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "at") { RoundATTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "au") { RoundAUTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "av") { RoundAVTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "aw") { RoundAWTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "stk") { StatusStackingTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "az") { RoundAZTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ay") { RoundAYTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ax") { RoundAXTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ag") { RoundAGTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "af") { RoundAFTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ae") { RoundAETests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ac") { RoundACTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ab") { RoundAATests(); RoundABTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "aa") { RoundAATests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "s") { RoundSTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "t") { RoundTTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "u") { RoundUTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "v") { RoundVTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "w") { RoundWTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "x") { RoundXTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "y") { RoundYTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "ai") { AIBattles(100); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "q") { RoundQTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p") { RoundPTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "o") { RoundOTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "dev") { DevTests(); OfferTests(); FocusTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "m") { RoundMTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "l") { RoundLTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p5") { Phase5Tests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p4") { Phase4Tests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p3") { Phase3Tests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p2") { Phase2Tests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "p1") { Phase1Tests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "k") { RoundKTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "focus") { PrintFocusAudit(40); Environment.Exit(0); }
        if (Environment.GetEnvironmentVariable("ONLY") == "j") { RoundJTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "i") { RoundITests(); RoundHTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "h") { RoundHTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "g") { RoundGTests(); CasterBruteBattles(20); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "cp") { ContentPassTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("ONLY") == "new") { NewAbilityTests(); Console.WriteLine(failures == 0 ? "ALL CHECKS PASSED" : failures + " CHECK(S) FAILED"); Environment.Exit(failures == 0 ? 0 : 1); }
        if (Environment.GetEnvironmentVariable("SNIPEDIAG") == "1") { ActionBehaviors.Register("snipe", new DiagSnipe()); diag = true; }
        ScriptedTests();
        ElevationTests();
        AITests();
        AoeTests();
        TranscendTests();
        LineTests();
        StatusTests();
        StatusStackingTests();
        NewAbilityTests();
        ContentPassTests();
        EnemyTests();
        EnemyBattles(60);
        RoundGTests();
        CasterBruteBattles(40);
        RoundHTests();
        RoundITests();
        RoundJTests();
        RoundKTests();
        Phase1Tests();
        Phase2Tests();
        Phase3Tests();
        Phase4Tests();
        Phase5Tests();
        RoundLTests();
        RoundMTests();
        RoundNTests();
        DevTests();
        OfferTests();
        FocusTests();
        RoundOTests();
        RoundPTests();
        RoundQTests();
        RoundRTests();
        RoundSTests();
        RoundTTests();
        RoundUTests();
        RoundVTests();
        RoundWTests();
        RoundXTests();
        RoundYTests();
        RoundZTests();
        RoundAATests();
        RoundABTests();
        RoundACTests();
        RoundADTests();
        RoundAETests();
        RoundAFTests();
        RoundAGTests();
        RoundAHTests();
        RoundAITests();
        RoundAJTests();
        RoundAKTests();
        RoundALTests();
        RoundAMTests();
        RoundANTests();
        RoundAOTests();
        RoundAPTests();
        RoundAQTests();
        RoundARTests();
        RoundASTests();
        RoundATTests();
        RoundAUTests();
        RoundAVTests();
        RoundAWTests();
        RoundAXTests();
        RoundAYTests();
        RoundAZTests();
        RoundBATests();
        RoundBBTests();
        RoundBCTests();
        RoundBDTests();
        RoundBETests();
        RoundBFTests();
        RoundBGTests();
        RoundBHTests();
        RoundBITests();
        RoundBJTests();
        RoundBKTests();
        RoundBLTests();
        RoundBMTests();
        RoundBNTests();
        RoundBOTests();
        RoundBPTests();
        RoundBQTests();
        RoundBRTests();
        RoundBSTests();
        RoundBTTests();
        RoundBUTests();
        RoundBXTests();
        RoundBVTests();
        RoundBWTests();
        RoundBYTests();
        RoundBZTests();
        RoundCATests();
        RoundCBTests();
        RoundCCTests();
        RoundCDTests();
        RoundCETests();
        MovementTests();
        GuardTests();
        StatusKeywordTests();
        RoundPlanTests();
        DeterminismTests();
        ContentIdTests();
        RecordTests();
        SystemsTests();
        AIBattles(100);
        RandomBattles(300);

        if (diag) Console.WriteLine("snipe windup ticks=" + DiagSnipe.Ticks + " cancels: " + string.Join(", ", DiagSnipe.Reasons.Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine(failures == 0 ? "\nALL CHECKS PASSED" : "\n" + failures + " CHECK(S) FAILED");
        Environment.Exit(failures == 0 ? 0 : 1);
    }

    static Unit U(UnitDefinition def, string id, Team team, float x, float z) { return Unit.FromDefinition(def, id, team, new Vector3(x, 0f, z)); }
    // An ability the unit has; one moved to another class since (Madness, Wrinkles Of Reality: the Strategist's now) is still found, so its own tests keep running.
    static ActionDefinition A(Unit u, string id) { return u.Actions.FirstOrDefault(a => a.Id == id) ?? squad.Strategist.Actions.Concat(squad.Duelist.Actions).First(a => a.Id == id); }

    /// <summary>Runs the sim, answering every decision with 'decide' (null = wait), until done or maxSegments.</summary>
    static void Run(BattleSimulation sim, Func<Unit, UnitCommand> decide, int maxSegments = 200)
    {
        float at = -1f; int refused = 0;   // orders turned down in a row with no time passing: a player would pick another
        for (int i = 0; i < maxSegments; i++)
        {
            var seg = sim.RunUntilDecision(30f);
            if (sim.Now != at) { at = sim.Now; refused = 0; }
            CountOverlaps(sim);
            if (seg.End == SegmentEnd.BattleOver || seg.End == SegmentEnd.TimedOut) return;
            foreach (var d in seg.Decisions)
            {
                if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                var unit = sim.GetUnit(d.UnitId);
                if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(unit.Id, 0); continue; }
                if (d.Reason != null) refused++;
                sim.SubmitCommand((refused > 20 ? null : decide(unit)) ?? UnitCommand.Wait(unit.Id, 0.5f));
            }
        }
    }

    static int overlapSamples, overlaps;
    static void CountOverlaps(BattleSimulation sim)
    {
        var still = sim.State.Units.Where(u => u.IsAlive && u.Phase != UnitPhase.Moving && !u.IsLifted && u.GetState<SettleState>() == null && !sim.IsGliding(u) && u.HeldById == null).ToList();   // hovering (Skyward Demise) is above whoever is below; one mid-dash or mid-shove is only passing by, and one held is carried along
        for (int i = 0; i < still.Count; i++)
            for (int j = i + 1; j < still.Count; j++)
            {
                overlapSamples++;
                var d = still[i].Position - still[j].Position; d.y = 0f;
                if (d.magnitude < still[i].BodyRadius + still[j].BodyRadius)
                {
                    overlaps++;
                    if (overlaps <= 12 && Environment.GetEnvironmentVariable("OVL") == "1")
                    {
                        var recent = sim.Timeline.Events.Skip(Math.Max(0, sim.Timeline.Events.Count - 400))
                            .Where(x => (x.ActorId == still[i].Id || x.ActorId == still[j].Id) && (x.Type == EventType.Dash || x.Type == EventType.MoveEnded || x.Type == EventType.MoveStarted))
                            .Select(x => x.ActorId + ":" + x.Type + (x.Type == EventType.Dash && ((DashInfo)x.Payload).Forced ? "(forced)" : "")).Reverse().Take(4);
                        Console.WriteLine("     ovl t=" + sim.Now.ToString("0.00") + " " + still[i].Id + "(" + still[i].Phase + ") " + still[j].Id + "(" + still[j].Phase + ") d=" + d.magnitude.ToString("0.00") + " recent: " + string.Join(", ", recent));
                    }
                }
            }
    }

    static IEnumerable<TimelineEvent> Ev(BattleSimulation sim, EventType t) { return sim.Timeline.Events.Where(e => e.Type == t); }

    class WaitAI : IUnitAI { public UnitCommand Decide(BattleSimulation sim, Unit unit) { return UnitCommand.Wait(unit.Id, 0.5f); } }
    // Open ground with a wall across the field at z = WallZ: dashes and pushes stop short of it.
    class WallPaths : IPathService
    {
        readonly float wallZ;
        public WallPaths(float wallZ) { this.wallZ = wallZ; }
        public bool TryGetPath(Vector3 from, Vector3 to, List<Vector3> path) { path.Clear(); path.Add(from); path.Add(ClampDash(from, to)); return true; }
        public Vector3 ClampDash(Vector3 from, Vector3 desired) { return desired.z > wallZ ? new Vector3(desired.x, desired.y, wallZ) : desired; }
    }

    class FuncAI : IUnitAI
    {
        readonly Func<BattleSimulation, Unit, UnitCommand> f;
        public FuncAI(Func<BattleSimulation, Unit, UnitCommand> f) { this.f = f; }
        public UnitCommand Decide(BattleSimulation sim, Unit unit) { return f(sim, unit); }
    }

    static void ScriptedTests()
    {
        Console.WriteLine("Scripted ability tests");

        // --- Dodge dashes go to the chosen point when it is in range, and stop at max range when it is not.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var e = U(gunner, "e", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 11, enemyAI: new BasicEnemyAI());
            var unit = sim.GetUnit("p");
            var lands = new List<float>();
            float max = 0f;
            for (int i = 0; i < 60 && lands.Count < 2; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End == SegmentEnd.BattleOver) break;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                    if (d.Kind != DecisionKind.DodgeDash) { sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.5f)); continue; }
                    Vector3 before = unit.Position;
                    max = unit.DashDistanceNow();
                    sim.SubmitDodgeDashTo(unit.Id, before + new Vector3(lands.Count == 0 ? 1f : 100f, 0, 0));
                    lands.Add(Vector3.Distance(before, unit.GlideTo));   // the dash takes DashDuration to land
                }
            }
            Check(lands.Count == 2, "player got two dodge decisions");
            if (lands.Count == 2)
            {
                Check(Math.Abs(lands[0] - 1f) < 0.01f, "short dodge lands on the chosen point (moved " + lands[0].ToString("0.00") + "m)");
                Check(Math.Abs(lands[1] - max) < 0.01f, "far dodge stops at dash range (moved " + lands[1].ToString("0.00") + "m of " + max.ToString("0.00") + ")");
            }
            Check(A(U(squad.Sharpshooter, "s", Team.Player, 0, 0), "tracking_shot").ExtraCinematic && A(U(squad.Melee, "m", Team.Player, 0, 0), "final_cut").ExtraCinematic, "Tracking Shot and Final Cut are extra cinematic");
            Check(squad.Sharpshooter.Actions.Concat(squad.Melee.Actions).Concat(squad.Tank.Actions).Concat(squad.Paradigm.Actions).Count(a => a.ExtraCinematic) == 3 && A(U(squad.Melee, "m2", Team.Player, 0, 0), "fatebreak").ExtraCinematic, "Fatebreak is too; no other ability is extra cinematic");
        }

        // --- Dodging mid-windup: the windup goes on through the dash, on its own clock, and lands when it would have.
        {
            var p = U(squad.Sharpshooter, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var e = U(gunner, "e", Team.Enemy, 0, 10); e.BaseDodge = 0f;
            foreach (var ga in e.Actions) e.GrowthActionModifiers.Add(new ActionModifier(ga.Id, ActionStat.StunDuration, ModOp.Multiply, 0f));   // a dodged shot lands anyway now: no stun to cut the snipe
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 12, enemyAI: new BasicEnemyAI());
            var snipe = A(p, "snipe");
            string why;
            Run(sim, u => sim.CanUse(u, snipe, sim.GetUnit("e"), out why) ? UnitCommand.UseAction(u.Id, snipe, "e") : null, 60);
            var mine = sim.Timeline.Events.Where(x => x.ActorId == "p").ToList();
            var starts = mine.Where(x => x.Type == EventType.ActionStarted && ((ActionStartedInfo)x.Payload).ActionId == "snipe").ToList();
            var resolves = mine.Where(x => x.Type == EventType.ActionResolved && ((ActionResolvedInfo)x.Payload).ActionId == "snipe").ToList();
            int dodgesInWindup = sim.Timeline.Events.Count(d => d.Type == EventType.Dodge && d.TargetId == "p"
                && starts.Any(st0 => d.SimTime > st0.SimTime && d.SimTime < st0.SimTime + ((ActionStartedInfo)st0.Payload).Windup - 1e-3f));
            bool cut = mine.Any(x => x.Type == EventType.ActionInterrupted && ((InterruptInfo)x.Payload).Reason == "dodge");
            bool onTime = resolves.Count > 0 && resolves.All(r => starts.Any(st0 => Math.Abs(st0.SimTime + ((ActionStartedInfo)st0.Payload).Windup - r.SimTime) < 0.02f));
            Check(dodgesInWindup >= 1 && !cut, "dodges mid-windup (" + dodgesInWindup + ") don't interrupt the snipe");
            Check(onTime && starts.Count == resolves.Count, "every snipe lands a full windup after it started (" + resolves.Count + " of " + starts.Count + "), none restarted");
        }

        // --- A melee swing whose user dodges out of reach mid-windup still lands on time, as a whiff; then new orders.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 1f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.4f); b.BaseDodge = 0f; b.Block = 0f;
            var g = U(gunner, "g", Team.Enemy, 6, 0);
            foreach (var ga in g.Actions) g.GrowthActionModifiers.Add(new ActionModifier(ga.Id, ActionStat.StunDuration, ModOp.Multiply, 0f));   // its dodged shots land anyway now: no stun to cut the swing
            var st = new BattleState(); st.Units.AddRange(new[] { f, b, g });
            var sim = new BattleSimulation(st, 13, enemyAI: new BasicEnemyAI());
            var slash = A(f, "slash");
            int orders = 0; bool landedAfterDodge = false;
            for (int i = 0; i < 40 && !landedAfterDodge; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End == SegmentEnd.BattleOver) break;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                    var u = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDashTo(u.Id, u.Position + new Vector3(-100f, 0, 0)); continue; }
                    string why; orders++;
                    sim.SubmitCommand(sim.CanUse(u, slash, sim.GetUnit("b"), out why) ? UnitCommand.UseAction(u.Id, slash, "b") : UnitCommand.Wait(u.Id, 0.3f));
                }
                var ev = sim.Timeline.Events;
                var swings = ev.Where(x => x.ActorId == "f" && x.Type == EventType.ActionStarted && ((ActionStartedInfo)x.Payload).ActionId == "slash").ToList();
                landedAfterDodge = swings.Any(s0 => ev.Any(d => d.Type == EventType.Dodge && d.TargetId == "f" && d.SimTime > s0.SimTime && d.SimTime < s0.SimTime + ((ActionStartedInfo)s0.Payload).Windup)
                                                 && ev.Any(r => r.ActorId == "f" && r.Type == EventType.ActionResolved && Math.Abs(r.SimTime - (s0.SimTime + ((ActionStartedInfo)s0.Payload).Windup)) < 0.02f));
            }
            Check(landedAfterDodge && !sim.Timeline.Events.Any(x => x.ActorId == "f" && x.Type == EventType.ActionInterrupted && ((InterruptInfo)x.Payload).Reason == "dodge"),
                  "a slash whose user dodges mid-windup still lands on time, uninterrupted");
            Check(orders >= 2, "and the unit got new orders afterwards");
        }

        // --- Moves step around a unit standing in the way instead of walking through it.
        {
            var m = U(brawler, "m", Team.Player, 0, 0);
            var block = U(brawler, "x", Team.Player, 0.2f, 5);
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { m, block, e });
            var sim = new BattleSimulation(st, 21, enemyAI: new WaitAI());
            float closest = float.MaxValue; bool ordered = false;
            for (int i = 0; i < 400; i++)
            {
                var seg = sim.RunUntilDecision(0.05f);
                foreach (var d in seg.Decisions)
                    sim.SubmitCommand(d.UnitId == "m" && !ordered ? UnitCommand.MoveTo("m", new Vector3(0, 0, 10)) : UnitCommand.Wait(d.UnitId, 5f));
                if (seg.Decisions.Any(d => d.UnitId == "m")) ordered = true;
                var a = sim.GetUnit("m").Position - sim.GetUnit("x").Position; a.y = 0f;
                closest = Math.Min(closest, a.magnitude);
                if (ordered && sim.GetUnit("m").Phase != UnitPhase.Moving && sim.GetUnit("m").Position.z > 9f) break;
            }
            Check(sim.GetUnit("m").Position.z > 9f, "walker reached the far side");
            Check(closest >= m.BodyRadius + block.BodyRadius, "walker never passed through the unit in the way (closest " + closest.ToString("0.00") + "m)");
        }

        // --- Melee out of range: the unit chases the target and strikes the moment it is in reach.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var b = U(brawler, "b", Team.Enemy, 3, 9); b.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            var sim = new BattleSimulation(st, 22, enemyAI: new WaitAI());
            var slash = A(f, "slash");
            int orders = 0;
            float slashDist = -1f;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                if (ctx.Subject.Id == "f" && ctx.Action != null && ctx.Action.Id == "slash" && slashDist < 0f)
                    slashDist = Vector3.Distance(ctx.Subject.Position, sim.GetUnit("b").Position);
            });
            Run(sim, u => orders++ == 0 ? UnitCommand.UseActionWhenInRange(u.Id, slash, "b") : null, 10);
            var chase = sim.Timeline.Events.FirstOrDefault(x => x.ActorId == "f" && x.Type == EventType.QueuedActionChanged && x.TargetId == "b");
            Check(chase.ActorId == "f", "out-of-range Slash became a chase");
            Check(slashDist > 0f && slashDist <= slash.Range + 0.01f && slashDist > slash.Range - 0.5f, "struck as soon as it was in reach (" + slashDist.ToString("0.00") + "m, range " + slash.Range + ")");
        }

        // --- Ranged out of range: a chase too. It walks at the target and fires the moment it is in range.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var g = U(gunner, "g", Team.Enemy, 0, 26);
            var st = new BattleState(); st.Units.AddRange(new[] { s, g });
            var sim = new BattleSimulation(st, 23, enemyAI: new WaitAI());
            var snap = A(s, "snapshot");
            int orders = 0;
            float firedZ = -1f;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                if (ctx.Subject.Id == "s" && ctx.Action != null && ctx.Action.Id == "snapshot" && firedZ < 0f) firedZ = ctx.Subject.Position.z;
            });
            Run(sim, u => orders++ == 0 ? UnitCommand.UseActionWhenInRange(u.Id, snap, "g") : UnitCommand.Wait(u.Id, 5f), 8);
            Check(firedZ > 0f && Math.Abs(26f - firedZ - snap.Range) < 0.3f, "an out-of-range shot chases and fires the moment the gunner is in range (z=" + firedZ.ToString("0.0") + ")");
        }

        // --- Dodging: no new orders until the dash lands; dodging again mid-dash re-aims it from where the unit is.
        {
            var p = U(gunner, "p", Team.Player, 0, 0); p.BaseDodge = 1f;
            var a = U(gunner, "a", Team.Enemy, 0, 8);
            var b = U(gunner, "b", Team.Enemy, 0.5f, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { p, a, b });
            int bTurns = 0;
            var sim = new BattleSimulation(st, 25, enemyAI: new FuncAI((s2, u) =>
            {
                if (u.Id == "b" && bTurns++ == 0) return UnitCommand.Wait(u.Id, 0.05f);   // b fires 0.05s after a (within a dodge's 0.1s dash)
                return UnitCommand.UseAction(u.Id, u.Actions[0], "p");
            }));
            var dodges = new List<float>();
            for (int i = 0; i < 60 && sim.Now < 1.5f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                    var u = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash)
                    {
                        dodges.Add(sim.Now);
                        sim.SubmitDodgeDashTo(u.Id, u.Position + (dodges.Count == 1 ? new Vector3(10, 0, 0) : new Vector3(0, 0, -10)));
                        continue;
                    }
                    sim.SubmitCommand(UnitCommand.Wait(u.Id, 0.05f));
                }
            }
            // First action p started after its first dodge (orders given meanwhile wait in its queue until the dash lands).
            var nextStart = sim.Timeline.Events.FirstOrDefault(x => x.ActorId == "p" && x.Type == EventType.ActionStarted && dodges.Count > 0 && x.SimTime > dodges[0] + 1e-4f);
            float firstOrderAfterDodge = nextStart.ActorId == "p" ? nextStart.SimTime : -1f;
            var pu = sim.GetUnit("p");
            Check(dodges.Count >= 2 && dodges[1] - dodges[0] < BattleSimulation.DodgeDuration, "a second dodge came mid-dash (" + string.Join(", ", dodges.Take(2).Select(t => t.ToString("0.00"))) + ")");
            Check(firstOrderAfterDodge >= dodges.Last() + BattleSimulation.DodgeDuration - 0.01f, "no new action until the last dash landed (started at " + firstOrderAfterDodge.ToString("0.00") + "s)");
            Check(pu.Position.x > 0.3f && pu.Position.x < 2.5f && pu.Position.z < -2.5f, "the second dodge re-aimed the first from mid-dash (ended at " + pu.Position.ToString("F1") + ")");
        }

        // --- Block: +50% block and stuns halved while guarding; a hit hands the turn back (after the halved stun); costs 20 strain.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.3f);
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            var sim = new BattleSimulation(st, 31, enemyAI: new BasicEnemyAI());
            var block = A(f, "block");
            int orders = 0;
            float blockedAt = -1f, readyAfterHit = -1f;
            for (int i = 0; i < 20 && readyAfterHit < 0f; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End == SegmentEnd.BattleOver) break;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDashTo(d.UnitId, sim.GetUnit(d.UnitId).Position); continue; }
                    if (blockedAt >= 0f) { readyAfterHit = sim.Now; sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 5f)); continue; }
                    // Guard just before the brawler's first heavy strike lands (its windup started at 0).
                    if (orders++ == 0) sim.SubmitCommand(UnitCommand.Wait(d.UnitId, 0.75f));
                    else { blockedAt = sim.Now; sim.SubmitCommand(UnitCommand.UseAction(d.UnitId, block, d.UnitId)); }
                }
            }
            var hit = sim.Timeline.Events.FirstOrDefault(x => x.Type == EventType.Damage && x.TargetId == "f");
            var dmg = hit.Payload is DamageInfo di ? di : default(DamageInfo);
            Check(hit.TargetId == "f" && dmg.BlockedAmount >= 0.49f * (dmg.Amount + dmg.BlockedAmount), "guard blocked half the heavy strike (" + dmg.BlockedAmount.ToString("0.0") + " of " + (dmg.Amount + dmg.BlockedAmount).ToString("0.0") + ")");
            float halfStun = 0.5f * b.Actions.First(a => a.Id == dmg.ActionId).StunDuration;   // Block halves stuns (Round V)
            var guardStun = sim.Timeline.Events.FirstOrDefault(x => x.Type == EventType.Stun && x.TargetId == "f" && x.SimTime <= hit.SimTime + 0.01f);
            Check(guardStun.Type == EventType.Stun && Math.Abs(((StunInfo)guardStun.Payload).Duration - halfStun) < 0.02f, "guard halves the strike's stun (" + halfStun.ToString("0.00") + "s)");
            Check(readyAfterHit >= 0f && Math.Abs(readyAfterHit - (hit.SimTime + halfStun)) < 0.05f, "the hit handed the turn back once the halved stun ended (hit " + hit.SimTime.ToString("0.00") + "s, ready " + readyAfterHit.ToString("0.00") + "s)");
            float selfStrain = sim.Timeline.Events.Where(x => x.Type == EventType.StrainChanged && x.ActorId == "f" && x.SimTime < hit.SimTime - 0.001f).Sum(x => ((StrainInfo)x.Payload).Amount);
            Check(Math.Abs(selfStrain - 20f) < 0.01f, "Block cost 20 strain (" + selfStrain + ")");
            Check(sim.GetUnit("f").LastActionId == "block", "Block is the last ability (follow-up)");
            var fu = sim.GetUnit("f"); fu.Strain = 90f; string why;
            fu.CooldownReadyAt.Remove("block");   // the heavy hit put it on cooldown (HeavyBlockCooldown)
            Check(sim.CanAfford(fu, block, out why), "Block is allowed past max strain (" + why + ")");
            Check(!sim.CanAfford(fu, A(fu, "rapid_slices"), out why) && why == "too much strain", "other strain abilities still are not (" + why + ")");
        }

        // --- Fighter on strain: Focused Strike+ costs strain, dodging sheds strain.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 1f; f.Strain = 50f;
            var g = U(gunner, "g", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { f, g });
            var sim = new BattleSimulation(st, 32, enemyAI: new BasicEnemyAI());
            var fu = sim.GetUnit("f"); string why;
            Check(sim.CanAfford(fu, A(fu, "steady_strikes"), out why), "Fighter can afford Steady Strikes");
            Run(sim, u => UnitCommand.Wait(u.Id, 0.5f), 8);
            Check(Ev(sim, EventType.Dodge).Any(e => e.TargetId == "f") && Ev(sim, EventType.StrainChanged).Any(e => e.ActorId == "f" && Math.Abs(((StrainInfo)e.Payload).Amount + 15f) < 0.01f), "a dodge shed 15 strain");
        }

        // --- Every offensive ability builds strain on its target.
        {
            var all = squad.Sharpshooter.Actions.Concat(squad.Melee.Actions).Concat(squad.Tank.Actions).Concat(squad.Paradigm.Actions)
                .Concat(new[] { squad.Sharpshooter.BasicAttack, squad.Melee.BasicAttack, squad.Tank.BasicAttack, squad.Paradigm.BasicAttack, rifle, heavy });
            var missing = all.Where(a => a.Damage > 0f && a.StrainOnTarget <= 0f).Select(a => a.Id).Distinct().ToList();
            Check(missing.Count == 0, "every damaging ability adds target strain" + (missing.Count > 0 ? " (missing: " + string.Join(", ", missing) + ")" : ""));
            Check(new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm }.All(d => d.Universal.Id == "block" && d.Dash.Id == "dash"),
                "every class gets Block (Universal) and Dash");
            Check(new[] { squad.Sharpshooter, squad.Melee, squad.Tank, squad.Paradigm }.All(d => { var un = U(d, "x", Team.Player, 0, 0); return un.Actions.Count(a => a.Id == "block") == 1 && un.Actions.Count(a => a.Id == "dash") == 1; }), "each unit has one Block and one Dash");
        }

        // --- Strain recovers on its own, but only after a pause with no new strain.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.Strain = 60f;
            var e = U(gunner, "e", Team.Enemy, 0, 40);
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 41, enemyAI: new WaitAI());
            sim.Rules.FocusStrainPerSecond = 0f;   // plain recovery only: these waits would otherwise Focus
            Run(sim, u => UnitCommand.Wait(u.Id, 1f), 4);   // ~4s of waiting
            float t = sim.Now, strain = sim.GetUnit("f").Strain;
            float expected = 60f - f.StrainRecoveryPerSecond * t;
            Check(Math.Abs(strain - expected) < f.StrainRecoveryPerSecond * 0.3f, "strain drained to " + strain.ToString("0.0") + " after " + t.ToString("0.0") + "s (expected ~" + expected.ToString("0.0") + ")");
            var fu = sim.GetUnit("f");
            sim.AddStrain(fu, 10f);
            float after = fu.Strain;
            Run(sim, u => UnitCommand.Wait(u.Id, 1f), 1);
            Check(fu.Strain >= after - 0.01f, "no recovery within the delay after new strain (" + after.ToString("0.0") + " -> " + fu.Strain.ToString("0.0") + ")");
        }

        // --- Blocking past max strain caps it at max; Unravel then pierces the guard.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.BaseDodge = 0f; f.Strain = 95f; f.StrainRecoveryPerSecond = 0f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.3f);
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            var sim = new BattleSimulation(st, 33, enemyAI: new BasicEnemyAI());
            var block = A(f, "block");
            int orders = 0;
            Run(sim, u => orders++ == 0 ? UnitCommand.Wait(u.Id, 0.75f) : orders == 2 ? UnitCommand.UseAction(u.Id, block, u.Id) : UnitCommand.Wait(u.Id, 5f), 6);
            var blockStart = sim.Timeline.Events.First(x => x.Type == EventType.ActionStarted && x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "block");
            var strainAfterBlock = sim.Timeline.Events.Where(x => x.Type == EventType.StrainChanged && x.ActorId == "f" && x.SimTime <= blockStart.SimTime + 0.001f).Select(x => ((StrainInfo)x.Payload).Total).LastOrDefault();
            Check(Math.Abs(strainAfterBlock - f.MaxStrain) < 0.01f, "Block from 95 strain leaves the unit at max (" + strainAfterBlock + ")");
            Check(Ev(sim, EventType.Unravel).Any(e => e.TargetId == "f"), "a heavy hit at max strain Unravels the blocker");
            Check(Ev(sim, EventType.Stun).Any(e => e.TargetId == "f" && ((StunInfo)e.Payload).Duration > 3f), "and the Unravel stun lands through Block");
        }

        // --- Steady Strikes: no longer a follow-up; Transcended it is the empowered blow (20 strain, sure hit, pierces 25%).
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.StrainRecoveryPerSecond = 0f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.3f); b.BaseDodge = 0f; b.Block = 0.4f; b.MaxHealth = b.Health = 9999f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            var sim = new BattleSimulation(st, 61, enemyAI: new WaitAI());
            var steady = A(f, "steady_strikes");
            Check(!steady.IsFollowup && steady.CanTranscend, "Steady Strikes is not a follow-up, and can be Transcended");
            int n = 0;
            Run(sim, u => UnitCommand.UseAction(u.Id, steady, "b").Transcended(n++ % 2 == 1), 4);
            var starts = Ev(sim, EventType.ActionStarted).Where(e => e.ActorId == "f" && ((ActionStartedInfo)e.Payload).ActionId == "steady_strikes").ToList();
            var costs = Ev(sim, EventType.StrainChanged).Where(e => e.ActorId == "f" && ((StrainInfo)e.Payload).Amount > 0).Select(e => ((StrainInfo)e.Payload).Amount).ToList();
            int transcended = starts.Count(x => ((ActionStartedInfo)x.Payload).Transcended);
            Check(starts.Count >= 3 && transcended >= 1 && costs.Count == transcended && costs.All(c => c == 20f),
                "plain strikes cost no strain, Transcended ones 20 (" + starts.Count + " strikes, costs " + string.Join(",", costs) + ")");
            var fu = sim.GetUnit("f"); fu.Strain = 0f;
            Check(sim.StrainCostOf(fu, steady) == 0f && sim.StrainCostOf(fu, steady, null, true) == 20f, "StrainCostOf adds TranscendStrain");
            var hits = Ev(sim, EventType.Damage).Where(e => e.TargetId == "b").Select(e => (DamageInfo)e.Payload).ToList();
            Check(hits.Count >= 2 && hits.Any(h => h.BlockedAmount < 16f * 0.4f - 0.01f), "a Transcended strike pierces some block");
        }


        // --- Rapid Slices: the half-price chain only holds on the same target; switching targets pays full price.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.StrainRecoveryPerSecond = 0f;
            var b1 = U(brawler, "b1", Team.Enemy, -0.6f, 1.3f); b1.BaseDodge = 0f; b1.MaxHealth = b1.Health = 9999f;
            var b2 = U(brawler, "b2", Team.Enemy, 0.6f, 1.3f); b2.BaseDodge = 0f; b2.MaxHealth = b2.Health = 9999f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, b1, b2 });
            var sim = new BattleSimulation(st, 62, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => UnitCommand.UseAction(u.Id, A(u, "rapid_slices"), n++ % 2 == 0 ? "b1" : "b2"), 12);
            var costs = Ev(sim, EventType.StrainChanged).Where(e => e.ActorId == "f").Select(e => ((StrainInfo)e.Payload).Amount).Where(a => a > 0).ToList();
            Check(costs.Count >= 4 && costs.All(c => c == 12f), "alternating targets: every slice full price (" + string.Join(",", costs) + ")");
        }

        // --- Take Aim: lasts 3s and isn't cancelled by the aimer's own actions.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 60);   // out of snipe range: nothing triggers the stance
            var st = new BattleState(); st.Units.AddRange(new[] { s, e });
            var sim = new BattleSimulation(st, 63, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => ++n == 1 ? UnitCommand.UseAction(u.Id, A(u, "take_aim"), u.Id) : n == 2 ? UnitCommand.UseActionAt(u.Id, A(u, "dash"), u.Position + new Vector3(2, 0, 0)) : UnitCommand.Wait(u.Id, 0.5f), 12);
            var on = Ev(sim, EventType.StatusApplied).First(x => x.TargetId == "s" && (string)x.Payload == StatusIds.TakeAim);
            var off = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "s" && (string)x.Payload == StatusIds.TakeAim);
            Check(off.ActorId == "s" && Math.Abs(off.SimTime - on.SimTime - 3f) < 0.05f, "the stance ran its full 3s despite a Dash in between (" + (off.SimTime - on.SimTime).ToString("0.00") + "s)");
        }

        // --- Brace's block isn't worn down by hits; Block's guard lasts 1s.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0); t.BaseDodge = 0f;
            var b = U(brawler, "b", Team.Enemy, 0, 1.4f);
            var st = new BattleState(); st.Units.AddRange(new[] { t, b });
            var sim = new BattleSimulation(st, 64, enemyAI: new BasicEnemyAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "brace"), u.Id) : UnitCommand.Wait(u.Id, 0.5f), 6);
            var tu = sim.GetUnit("t");
            var braced = tu.GetStatus(StatusIds.Braced);
            bool hit = Ev(sim, EventType.Damage).Any(x => x.TargetId == "t");
            Check(hit && braced != null && Math.Abs(braced.Modifiers.Where(m => m.Stat == StatId.Block).Sum(m => m.Value) - 0.5f) < 1e-4f, "Brace still gives +50% block after being hit");
            var blockDef = A(tu, "block");
            Check(Math.Abs(blockDef.Recovery - 1f) < 1e-4f && blockDef.SelfStatuses[0].Duration >= 1f, "Block guards for 1s");
        }

        // --- Final Cut has a 4s cooldown now that it keeps the trance.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var cut = A(f, "final_cut");
            Check(Math.Abs(cut.Cooldown - 4f) < 1e-4f, "Final Cut cooldown is 4s");
            var e = U(brawler, "e", Team.Enemy, 0, 1.2f); e.MaxHealth = e.Health = 9999f; e.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 71, enemyAI: new WaitAI());
            string why;
            int n = 0;
            Run(sim, u => ++n == 1 ? UnitCommand.UseAction(u.Id, A(u, "battle_trance"), u.Id)
                         : sim.CanUse(u, cut, sim.GetUnit("e"), out why) ? UnitCommand.UseAction(u.Id, cut, "e") : UnitCommand.Wait(u.Id, 0.2f), 30);
            var cuts = Ev(sim, EventType.ActionStarted).Where(x => x.ActorId == "f" && ((ActionStartedInfo)x.Payload).ActionId == "final_cut").Select(x => x.SimTime).ToList();
            Check(cuts.Count >= 2 && cuts.Zip(cuts.Skip(1), (a, b) => b - a).All(d => d >= 4f - 1e-3f), "Final Cuts are at least 4s apart (" + string.Join(", ", cuts.Select(t => t.ToString("0.00"))) + ")");
        }

        // --- Dash: slides toward the point at dodge speed, as far as the dash distance, for 20 strain; no orders mid-dash.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0); s.StrainRecoveryPerSecond = 0f;
            var e = U(gunner, "e", Team.Enemy, 0, 60);
            var st = new BattleState(); st.Units.AddRange(new[] { s, e });
            var sim = new BattleSimulation(st, 81, enemyAI: new WaitAI());
            sim.Rules.FocusStrainPerSecond = 0f;   // the waits after it would Focus the strain away
            var dash = A(s, "dash");
            var decisions = new List<float>();
            Run(sim, u => { decisions.Add(sim.Now); return decisions.Count == 1 ? UnitCommand.UseActionAt(u.Id, dash, new Vector3(100, 0, 0)) : UnitCommand.Wait(u.Id, 1f); }, 3);
            var su = sim.GetUnit("s");
            var d = Ev(sim, EventType.Dash).FirstOrDefault(x => x.ActorId == "s");
            var info = d.ActorId == "s" ? (DashInfo)d.Payload : default(DashInfo);
            Check(d.ActorId == "s" && Math.Abs(info.To.x - su.DashDistanceNow()) < 0.01f && Math.Abs(info.Duration - BattleSimulation.DashDuration) < 1e-4f && !info.Forced,
                "dashed its dash distance at dodge speed (to x=" + info.To.x.ToString("0.00") + ")");
            Check(Math.Abs(su.Strain - 20f) < 0.01f, "Dash cost 20 strain (" + su.Strain + ")");
            Check(decisions.Count >= 2 && decisions[1] >= d.SimTime + BattleSimulation.DashDuration - 0.01f, "no new orders until it landed (" + (decisions.Count >= 2 ? decisions[1].ToString("0.00") : "-") + "s)");
        }

        // --- Charge: Lance builds strain while charging, can't be cancelled, aims at release and scales with charge time.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f;
            var e = U(gunner, "e", Team.Enemy, 0, 10); e.MaxHealth = e.Health = 9999f; e.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, e });
            var sim = new BattleSimulation(st, 91, enemyAI: new WaitAI());
            var lance = A(p, "lance_of_destiny");
            var kinds = new List<DecisionKind>();
            string rejected = null;
            int n = 0;
            for (int i = 0; i < 80; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                if (seg.End == SegmentEnd.BattleOver) break;
                var d = seg.Decisions.First(x => x.UnitId == "p");
                kinds.Add(d.Kind);
                var pu = sim.GetUnit("p");
                if (n == 0) sim.SubmitCommand(UnitCommand.UseAction("p", lance));
                else if (pu.Phase == UnitPhase.Charging && sim.Now < 2.6f)
                {
                    if (n == 1) { sim.SubmitCommand(UnitCommand.Wait("p", 1f)); }   // not allowed while charging
                    else sim.SubmitCommand(UnitCommand.ContinueCharge("p", 0.1f));
                }
                else if (pu.Phase == UnitPhase.Charging) sim.SubmitCommand(UnitCommand.ReleaseCharge("p", null, new Vector3(0, 0, 10)));
                else sim.SubmitCommand(UnitCommand.Wait("p", 5f));
                if (n == 1 && d.Reason != null) rejected = d.Reason;
                n++;
                if (Ev(sim, EventType.Damage).Any(x => x.TargetId == "e")) break;
            }
            var hit = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "e");
            var dmg = hit.TargetId == "e" ? (DamageInfo)hit.Payload : default(DamageInfo);
            var stun = Ev(sim, EventType.Stun).FirstOrDefault(x => x.TargetId == "e");
            Check(kinds.Contains(DecisionKind.Charge), "charging asks Charge decisions");
            Check(sim.Timeline.Events.Any(x => x.ActorId == "p" && x.Type == EventType.ActionStarted && ((ActionStartedInfo)x.Payload).ActionId == "lance_of_destiny"), "released after charging");
            Check(Math.Abs(dmg.Amount - 40f) < 0.5f, "a full charge hits for 4x (" + dmg.Amount.ToString("0.0") + ")");
            Check(stun.TargetId == "e" && Math.Abs(((StunInfo)stun.Payload).Duration - 1.5f) < 0.05f, "and stuns for 6x");
            float strain = sim.Timeline.Events.Where(x => x.Type == EventType.StrainChanged && x.ActorId == "p").Sum(x => ((StrainInfo)x.Payload).Amount);
            Check(strain > 40f, "charging built strain (" + strain.ToString("0") + ")");
        }

        // --- Any damage breaks a charge.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0); p.BaseDodge = 0f;
            var g = U(gunner, "g", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { p, g });
            var sim = new BattleSimulation(st, 92, enemyAI: new BasicEnemyAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "lance_of_destiny")) : u.Phase == UnitPhase.Charging ? UnitCommand.ContinueCharge(u.Id, 0.1f) : UnitCommand.Wait(u.Id, 5f), 60);
            bool broken = Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "p" && ((InterruptInfo)x.Payload).Reason == "charge broken");
            bool hitFirst = Ev(sim, EventType.Damage).Any(x => x.TargetId == "p");
            Check(hitFirst && broken, "a hit broke the charge");
        }

        // --- Bash: shoves enemies in front back; one driven into a wall takes double damage and stun.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var b1 = U(brawler, "b1", Team.Enemy, 0, 1.6f); b1.BaseDodge = 0f; b1.Block = 0f; b1.MaxHealth = b1.Health = 999f;
            var st = new BattleState(); st.Units.AddRange(new[] { t, b1 });
            var sim = new BattleSimulation(st, 93, null, new WallPaths(99f), enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "bash"), new Vector3(0, 0, 3)) : UnitCommand.Wait(u.Id, 5f), 4);
            var open = Ev(sim, EventType.Damage).First(x => x.TargetId == "b1");
            float openDmg = ((DamageInfo)open.Payload).Amount;
            Check(Math.Abs(sim.GetUnit("b1").Position.z - 4.6f) < 0.05f, "pushed 3m back (z=" + sim.GetUnit("b1").Position.z.ToString("0.00") + ")");

            var t2 = U(squad.Tank, "t", Team.Player, 0, 0);
            var b2 = U(brawler, "b1", Team.Enemy, 0, 1.6f); b2.BaseDodge = 0f; b2.Block = 0f; b2.MaxHealth = b2.Health = 999f;
            var st2 = new BattleState(); st2.Units.AddRange(new[] { t2, b2 });
            var sim2 = new BattleSimulation(st2, 93, null, new WallPaths(2.5f), enemyAI: new WaitAI());
            n = 0;
            Run(sim2, u => n++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "bash"), new Vector3(0, 0, 3)) : UnitCommand.Wait(u.Id, 5f), 4);
            var walled = Ev(sim2, EventType.Damage).First(x => x.TargetId == "b1");
            var stunW = Ev(sim2, EventType.Stun).First(x => x.TargetId == "b1");
            Check(Math.Abs(((DamageInfo)walled.Payload).Amount - 2f * openDmg) < 0.01f, "into a wall: double damage (" + openDmg.ToString("0.0") + " -> " + ((DamageInfo)walled.Payload).Amount.ToString("0.0") + ")");
            Check(Math.Abs(((StunInfo)stunW.Payload).Duration - 1.2f) < 0.01f, "and double stun");
        }

        // --- Phantom Strike: dashes to the target, slashes and marks it.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 6); e.BaseDodge = 0f; e.MaxHealth = e.Health = 999f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, e });
            var sim = new BattleSimulation(st, 94, enemyAI: new WaitAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "phantom_strike"), "e") : UnitCommand.Wait(u.Id, 5f), 4);
            Check(Vector3.Distance(sim.GetUnit("f").Position, sim.GetUnit("e").Position) < 1.3f, "dashed next to the target");
            Check(Ev(sim, EventType.Damage).Any(x => x.TargetId == "e") && Ev(sim, EventType.StatusApplied).Any(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Marked), "slashed and marked it");
        }

        // --- Mesmerize: the first dodge blinks the Fighter to the attacker (no dash) for 4 rapid strikes; the player may stop early.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var g = U(gunner, "g", Team.Enemy, 0, 8); g.BaseDodge = 0f; g.MaxHealth = g.Health = 999f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, g });
            var sim = new BattleSimulation(st, 95, enemyAI: new BasicEnemyAI());
            sim.GetUnit("f").BaseDodge = 1f;
            int n = 0, strikes = 0;
            bool dashAsked = false;
            for (int i = 0; i < 60 && strikes < 2; i++)
            {
                var seg = sim.RunUntilDecision(30f);
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }   // Soulseeker's bullet: on to the nearest
                    var u = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash) { dashAsked = true; sim.SubmitDodgeDashTo(u.Id, u.Position); continue; }
                    if (n++ == 0) { sim.SubmitCommand(UnitCommand.UseAction(u.Id, A(u, "mesmerize"), u.Id)); continue; }
                    if (u.MesmerStrikesLeft > 0) { strikes++; sim.SubmitCommand(UnitCommand.UseAction(u.Id, u.MesmerStrike, u.MesmerTargetId)); continue; }
                    sim.SubmitCommand(UnitCommand.Wait(u.Id, 0.2f));
                }
            }
            sim.RunUntilDecision(30f);   // run the second strike that was just ordered
            var fu = sim.GetUnit("f");
            Check(!dashAsked, "the dodge blinked instead of asking for a dash");
            Check(Vector3.Distance(fu.Position, sim.GetUnit("g").Position) < 1.6f, "blinked next to the attacker");
            Check(strikes == 2 && fu.MesmerStrikesLeft == 2, "two strikes in, two left (" + fu.MesmerStrikesLeft + ")");
            sim.SubmitCommand(UnitCommand.Wait("f", 0.2f));   // any other order stops the counter
            sim.RunUntilDecision(1f);
            Check(sim.GetUnit("f").MesmerStrikesLeft == 0, "another order stopped the counter");
        }

        // --- Stutter: interrupts the target's windup, no damage, costs the user strain.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0); p.StrainRecoveryPerSecond = 0f;
            var g = U(gunner, "g", Team.Enemy, 0, 8);
            var st = new BattleState(); st.Units.AddRange(new[] { p, g });
            var sim = new BattleSimulation(st, 96, enemyAI: new BasicEnemyAI());
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "stutter"), "g") : UnitCommand.Wait(u.Id, 5f), 3);
            Check(Ev(sim, EventType.ActionInterrupted).Any(x => x.ActorId == "g" && ((InterruptInfo)x.Payload).Reason == "stutter"), "stuttered the gunner's windup");
            Check(!Ev(sim, EventType.Damage).Any(x => x.TargetId == "g"), "without damage");
            var cost = Ev(sim, EventType.StrainChanged).First(x => x.ActorId == "p");
            Check(Math.Abs(((StrainInfo)cost.Payload).Amount - 15f) < 0.01f, "and it cost 15 strain");
        }

        // --- Two units ordered onto the same spot end up side by side, not stacked.
        {
            var a = U(brawler, "a", Team.Player, -3, 0); var b = U(brawler, "b", Team.Player, 3, 0);
            var e = U(gunner, "e", Team.Enemy, 0, 30);
            var st = new BattleState(); st.Units.AddRange(new[] { a, b, e });
            var sim = new BattleSimulation(st, 9, enemyAI: new WaitAI());
            Run(sim, u => u.Id == "e" ? null : (u.Position.z < 4f && Math.Abs(u.Position.x) > 2f ? UnitCommand.MoveTo(u.Id, new Vector3(0, 0, 5)) : null), 20);
            var gap = Vector3.Distance(sim.GetUnit("a").Position, sim.GetUnit("b").Position);
            Check(gap >= a.BodyRadius + b.BodyRadius, "same-spot move orders fan out (gap " + gap.ToString("0.00") + ")");
        }

        // --- Final Cut: needs trance and keeps it; execute bonus; a kill extends the trance (no chain strike any more).
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0); f.Strain = 50f;
            var e1 = U(brawler, "e1", Team.Enemy, 0, 1.2f); e1.Health = 5f; e1.BaseDodge = 0f; e1.Block = 0f;
            var e2 = U(brawler, "e2", Team.Enemy, 1.2f, 0.5f); e2.BaseDodge = 0f; e2.Block = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, e1, e2 });
            var sim = new BattleSimulation(st, 1, enemyAI: new WaitAI());
            var fu = sim.GetUnit("f");
            string why;
            Check(!sim.CanUse(fu, A(fu, "final_cut"), sim.GetUnit("e1"), out why) && why.Contains("trance"), "Final Cut locked without trance (" + why + ")");
            int step = 0;
            Run(sim, u => step++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "battle_trance"), u.Id)
                        : step == 2 ? UnitCommand.UseAction(u.Id, A(u, "final_cut"), "e1") : null, 6);
            var cuts = Ev(sim, EventType.Damage).Where(e => ((DamageInfo)e.Payload).ActionId == "final_cut").ToList();
            var trances = Ev(sim, EventType.StatusApplied).Where(e => e.TargetId == "f" && (string)e.Payload == StatusIds.Trance).ToList();
            Check(Ev(sim, EventType.Death).Any(e => e.TargetId == "e1"), "Final Cut kills the low-health target");
            Check(!cuts.Any(e => e.TargetId == "e2"), "no chain strike at the second enemy");
            Check(trances.Count >= 2, "the kill re-applied (extended) the trance");
            var tr = sim.GetUnit("f").GetStatus(StatusIds.Trance);
            Check(tr != null && tr.ExpiresAt > trances[0].SimTime + 6f + 2.9f, "trance now ends ~3s later than it would have (" + (tr != null ? tr.ExpiresAt.ToString("0.00") : "gone") + ")");
            Check(Ev(sim, EventType.StrainChanged).Any(e => e.ActorId == "f" && ((StrainInfo)e.Payload).Amount < -30f), "Battle Trance shed strain");
        }

        // --- Take Aim: stance snipes the first enemy that starts an action in sight.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var g = U(gunner, "g", Team.Enemy, 0, 12);
            var st = new BattleState(); st.Units.AddRange(new[] { s, g });
            var sim = new BattleSimulation(st, 2, enemyAI: new BasicEnemyAI());
            int step = 0;
            Run(sim, u => step++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "take_aim"), u.Id) : UnitCommand.Wait(u.Id, 0.5f), 8);
            Check(Ev(sim, EventType.StatusApplied).Any(e => (string)e.Payload == StatusIds.TakeAim), "Take Aim enters the stance");
            Check(Ev(sim, EventType.ActionStarted).Any(e => e.ActorId == "s" && ((ActionStartedInfo)e.Payload).ActionId == "snipe"), "Take Aim fires a reaction Snipe");
        }

        // --- Trap: arms, roots and marks the enemy that walks in; rooted units can't move.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var b = U(brawler, "b", Team.Enemy, 0, 16);   // far enough that it reaches the trap after it arms
            var st = new BattleState(); st.Units.AddRange(new[] { s, b });
            var sim = new BattleSimulation(st, 3, enemyAI: new BasicEnemyAI());
            int step = 0;
            Run(sim, u => step++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "trap"), new Vector3(0, 0, 4)) : UnitCommand.Wait(u.Id, 0.3f), 30);
            Check(Ev(sim, EventType.TrapPlaced).Any(), "Trap placed");
            var sprung = Ev(sim, EventType.TrapTriggered).FirstOrDefault();
            Check(sprung.TargetId == "b", "Trap sprung by the advancing enemy");
            Check(Ev(sim, EventType.StatusApplied).Any(e => e.TargetId == "b" && (string)e.Payload == StatusIds.Rooted), "Trap roots");
            Check(Ev(sim, EventType.StatusApplied).Any(e => e.TargetId == "b" && (string)e.Payload == StatusIds.Marked), "Trap marks");
        }

        // --- Marking Shot: hidden shooter can't be targeted.
        {
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var g = U(gunner, "g", Team.Enemy, 0, 10); g.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { s, g });
            var sim = new BattleSimulation(st, 4, enemyAI: new WaitAI());
            int step = 0;
            Run(sim, u => step++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "marking_shot"), "g") : null, 3);
            var su = sim.GetUnit("s");
            string why;
            Check(su.IsHidden, "Marking Shot hides the shooter");
            Check(!sim.CanUse(sim.GetUnit("g"), rifle, su, out why) && why == "target hidden", "enemies can't target a hidden unit");
        }

        // --- Chain Hook pulls; Reconstruct heals and shoves away; Shockwave hits everyone around the Tank.
        {
            var t = U(squad.Tank, "t", Team.Player, 0, 0);
            var p = U(squad.Paradigm, "p", Team.Player, -3, 0); p.Health = 30f;
            var g = U(gunner, "g", Team.Enemy, 0, 8); g.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { t, p, g });
            var sim = new BattleSimulation(st, 5, enemyAI: new WaitAI());
            int ts = 0, ps = 0;
            Run(sim, u => u.Id == "t" ? (ts++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "chain_hook"), "g") : null)
                                      : (ps++ == 0 ? UnitCommand.UseAction(u.Id, A(u, "reconstruct"), "p") : null), 4);
            var gz = sim.GetUnit("g").Position.z;
            Check(Ev(sim, EventType.Damage).Any(e => ((DamageInfo)e.Payload).ActionId != "chain_hook") || gz < 3f, "Chain Hook pulled the gunner in (z=" + gz.ToString("0.0") + ")");
            Check(sim.GetUnit("p").Health > 30f, "Reconstruct healed");
            Check(Ev(sim, EventType.Dash).Any(e => e.ActorId == "p" && ((DashInfo)e.Payload).Forced), "Reconstruct relocated the ally");
        }

        // --- Rapid Slices: follow-ups cost half, chain caps at 4 follow-ups.
        {
            var f = U(squad.Melee, "f", Team.Player, 0, 0);
            var b = U(brawler, "b", Team.Enemy, 0, 1.2f); b.MaxHealth = b.Health = 9999f; b.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { f, b });
            var sim = new BattleSimulation(st, 6, enemyAI: new WaitAI());
            Run(sim, u => UnitCommand.UseAction(u.Id, A(u, "rapid_slices"), "b"), 7);
            var costs = Ev(sim, EventType.StrainChanged).Where(e => e.ActorId == "f").Select(e => ((StrainInfo)e.Payload).Amount).Where(a => a > 0).Take(6).ToList();
            Console.WriteLine("    rapid slices strain costs: " + string.Join(", ", costs));
            Check(costs.Count >= 6 && costs[0] == 12f && costs.Skip(1).Take(4).All(c => c == 6f) && costs[5] == 12f, "Rapid Slices: 12 strain, then 4 follow-ups at 6, then full price again");
            Check(sim.GetUnit("f").LastActionId == "rapid_slices", "Rapid Slices is the last ability (follow-up)");
        }

        // --- Rift Line pierces terrain; Cataclysm hits an area and stuns.
        {
            var p = U(squad.Paradigm, "p", Team.Player, 0, 0);
            var e1 = U(gunner, "e1", Team.Enemy, 0, 6); e1.BaseDodge = 0f;
            var e2 = U(gunner, "e2", Team.Enemy, 0.3f, 10); e2.BaseDodge = 0f;
            var e3 = U(gunner, "e3", Team.Enemy, 5, 5); e3.BaseDodge = 0f;
            var st = new BattleState(); st.Units.AddRange(new[] { p, e1, e2, e3 });
            var sim = new BattleSimulation(st, 7, enemyAI: new WaitAI());
            int step = 0;
            Run(sim, u => step++ == 0 ? UnitCommand.UseActionAt(u.Id, A(u, "rift_line"), new Vector3(0, 0, 5))
                        : step == 2 ? UnitCommand.UseActionAt(u.Id, A(u, "cataclysm"), new Vector3(2, 0, 7)) : null, 8);
            var line = Ev(sim, EventType.Damage).Where(e => ((DamageInfo)e.Payload).ActionId == "rift_line").Select(e => e.TargetId).ToList();
            var cata = Ev(sim, EventType.Damage).Where(e => ((DamageInfo)e.Payload).ActionId == "cataclysm").Select(e => e.TargetId).ToList();
            Check(line.Contains("e1") && line.Contains("e2") && !line.Contains("e3"), "Rift Line hits the two units in the line (through e1) only: " + string.Join(",", line));
            Check(cata.Count >= 2, "Cataclysm hits several units: " + string.Join(",", cata));
        }
    }

    static void RandomBattles(int count)
    {
        Console.WriteLine("\nRandom battles (" + count + "): both teams pick random usable abilities");
        var actionsUsed = new Dictionary<string, int>();
        var outcomes = new Dictionary<BattleOutcome, int>();
        int exceptions = 0, unfinished = 0, invariantBreaks = 0, jumpCount = 0, fallCount = 0, jumpFalls = 0;
        double totalTime = 0;
        for (int seed = 0; seed < count; seed++)
        {
            try
            {
                var st = new BattleState();
                st.Units.Add(U(squad.Sharpshooter, "P_ss", Team.Player, -6, -11));
                st.Units.Add(U(squad.Paradigm, "P_pu", Team.Player, -1.5f, -11.5f));
                st.Units.Add(U(squad.Tank, "P_tk", Team.Player, 2, -8));
                st.Units.Add(U(squad.Melee, "P_mf", Team.Player, 6, -8.5f));
                st.Units.Add(U(gunner, "E_g1", Team.Enemy, -5, 10));
                st.Units.Add(U(gunner, "E_g2", Team.Enemy, 5, 10));
                st.Units.Add(U(brawler, "E_b1", Team.Enemy, -2, 8));
                st.Units.Add(U(brawler, "E_b2", Team.Enemy, 2, 8));
                if (seed % 2 == 0) st.Terrain = ArenaTerrain();   // half the battles on the raised-ground arena
                var playerAI = new RandomAI(seed * 7 + 1);
                var sim = new BattleSimulation(st, seed, diag ? new BoxOcclusion() : null, enemyAI: new RandomAI(seed * 13 + 5));
                Run(sim, u => playerAI.Decide(sim, u), 2000);
                if (sim.Outcome == BattleOutcome.InProgress) unfinished++;
                outcomes[sim.Outcome] = outcomes.TryGetValue(sim.Outcome, out var n) ? n + 1 : 1;
                totalTime += sim.Now;

                var dead = new HashSet<string>();
                foreach (var e in sim.Timeline.Events)
                {
                    if (e.Type == EventType.Death) dead.Add(e.TargetId);
                    if (e.Type == EventType.Jump) jumpCount++;
                    if (e.Type == EventType.Fall) { fallCount++; if (((FallInfo)e.Payload).FromJump) jumpFalls++; }
                    if (e.Type == EventType.ActionStarted && e.ActorId != null && dead.Contains(e.ActorId)) invariantBreaks++;
                    if (e.Type == EventType.ActionStarted)
                    {
                        var id = ((ActionStartedInfo)e.Payload).ActionId;
                        actionsUsed[id] = actionsUsed.TryGetValue(id, out var c) ? c + 1 : 1;
                    }
                }
                foreach (var u in sim.State.Units)
                    if (u.Health > u.MaxHealth + 1e-3f) invariantBreaks++;
            }
            catch (Exception ex)
            {
                exceptions++;
                if (exceptions <= 3) Console.WriteLine("  seed " + seed + ": " + ex);
            }
        }
        Console.WriteLine("  outcomes: " + string.Join(", ", outcomes.Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine("  jumps: " + jumpCount + ", falls: " + fallCount + " (" + jumpFalls + " knocked out of a jump)");
        Console.WriteLine("  avg battle length: " + (totalTime / count).ToString("0.0") + "s sim time");
        Console.WriteLine("  actions started: " + string.Join(", ", actionsUsed.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + "=" + kv.Value)));
        Console.WriteLine("  standing pairs overlapping: " + overlaps + " of " + overlapSamples + " samples");
        Check(overlaps * 10000 < overlapSamples, "standing units almost never overlap (< 0.01%)");
        Check(exceptions == 0, "no exceptions");
        Check(unfinished == 0, "every battle finished (" + unfinished + " unfinished)");
        Check(invariantBreaks == 0, "invariants hold (dead units never act, health in bounds)");
        string[] all = { "snipe", "snapshot", "take_aim", "marking_shot", "tracking_shot", "retaliate", "trap", "rifle_shot",
                         "slash", "rapid_slices", "steady_strikes", "evasive_strike", "battle_trance", "final_cut",
                         "mace_strike", "shield_slam", "chain_hook", "shockwave", "brace", "block", "dash", "bash", "phantom_strike", "mesmerize", "stutter", "lance_of_destiny", "spark", "reconstruct", "rift_line", "cataclysm",
                         "subjugate", "subjugate_headbutt", "torrent_of_strife", "wrath", "fatebreak", "amblivate" };   // Wrinkles Of Reality and Second Mind are the Strategist's now (RoundAPTests, RoundAQTests)
        var never = all.Where(a => !actionsUsed.ContainsKey(a)).ToList();
        Check(never.Count == 0, "every ability got used at least once" + (never.Count > 0 ? " (never: " + string.Join(", ", never) + ")" : ""));
    }
}


