using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// AI tactics against area attacks (ONLY=aoe): the same small battles played with the enemies' AI Tactics tier at 0 (the AI as
/// it always was), the middle and 1, measured over several seeds. The numbers are printed for tuning; the checks only ask that
/// a sharper tier does better than a blunt one, and that it still fights.
///   Blasts:  a player caster drops a 3m blast where it catches the most enemies, again and again, behind a decoy they go for.
///            Measured: enemies caught per blast, how bunched they stand, damage they still deal.
///   Zone:    the caster keeps a damaging zone down on the decoy. Measured: zone damage the enemies take.
///   Chip:    small blasts (2% of their health). Measured: what their evasion does (walks, dashes, guards) and its strain.
///   Punish:  the caster's blasts wind up for 2s and break on any hit; brawlers and shooters come at the decoy beside it.
///            Measured: blasts broken, the share of their damage that goes to the caster (Opportunism).
///   Shooters: four gunners against the blasts. Measured: caught per blast, how bunched, hits taken while busy (Caution).
///   Crowd:   six brawlers, a blast caster and a decoy. Measured: the most brawlers on one target, caught per blast (Coordination).
///   Cost:    AI time per decision in a battle with cover (real sight lines), tier 0 against tier 1.
/// </summary>
static partial class Program
{
    /// <summary>The battle's own AI (AIRouter), counting what its evasion answers (IHazardEvader): dashes and blinks, guards,
    /// walks out, and the strain the dashes and guards cost.</summary>
    class EvasionCounter : IUnitAI, IHazardEvader
    {
        readonly AIRouter ai = new AIRouter();
        public int Dashes, Blocks, Walks; public float Strain;
        public UnitCommand Decide(BattleSimulation sim, Unit unit) { return ai.Decide(sim, unit); }
        public UnitCommand Evade(BattleSimulation sim, Unit unit)
        {
            var cmd = ai.Evade(sim, unit);
            if (cmd == null) return null;
            if (cmd.Type == CommandType.Move) { Walks++; return cmd; }
            var def = cmd.Type == CommandType.Action ? cmd.Action : null;   // a Wait is a guard being timed: counted when it goes up
            if (def == null) return cmd;
            if (AbilityRoles.Of(def).HasFlag(AbilityRole.Guard)) Blocks++; else Dashes++;
            Strain += sim.StrainCostOf(unit, def, null, cmd.Transcend);
            return cmd;
        }
    }

    class AoeResult
    {
        public int Casts, Caught, Dashes, Blocks, Walks;
        public float CrowdSum; public int CrowdSamples;
        public float DamageDealt, ZoneDamage, StrainSpent;
        public float CaughtPerCast { get { return Casts > 0 ? (float)Caught / Casts : 0f; } }
        public float Crowd { get { return CrowdSamples > 0 ? CrowdSum / CrowdSamples : 0f; } }
        public void Add(AoeResult o)
        {
            Casts += o.Casts; Caught += o.Caught; Dashes += o.Dashes; Blocks += o.Blocks; Walks += o.Walks; CrowdSum += o.CrowdSum; CrowdSamples += o.CrowdSamples;
            DamageDealt += o.DamageDealt; ZoneDamage += o.ZoneDamage; StrainSpent += o.StrainSpent;
        }
    }

    static AITacticsDefinition Tier(float level)
    {
        var t = Fake.Make<AITacticsDefinition>();

        t.HazardAwareness = t.Spacing = t.EvasionJudgment = t.Caution = t.Opportunism = t.Coordination = level;
        return t;
    }

    static ActionDefinition TestBlast(float damage)
    {
        var a = Fake.Make<ActionDefinition>();
        a.Id = "test_blast"; a.DisplayName = "Test Blast"; a.BehaviorId = "area_attack";
        a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.AreaRadius = 3f; a.Range = 30f; a.IsRanged = true;
        a.Windup = 1f; a.Recovery = 0.4f; a.Cooldown = 0f; a.StrainOnSelf = 0f;
        a.Impact = ImpactType.Light; a.Damage = damage; a.BaseAccuracy = 1f; a.StunDuration = 0f;
        return a;
    }

    static ActionDefinition TestZone()
    {
        var a = Fake.Make<ActionDefinition>();
        a.Id = "test_zone"; a.DisplayName = "Test Zone"; a.BehaviorId = "aura";
        a.Targeting = TargetType.Position; a.Shape = AreaShape.Circle; a.AreaRadius = 3.5f; a.AreaHeight = 0f; a.Range = 30f; a.IsRanged = true;
        a.AuraAtTarget = true; a.AuraSeconds = 4f; a.AuraDamagePerSecond = 8f;
        a.Windup = 0.5f; a.Recovery = 0.3f; a.Cooldown = 4f; a.StrainOnSelf = 0f;
        a.Damage = 0f; a.StunDuration = 0f;
        return a;
    }

    /// <summary>The point (an enemy's position) whose 'radius' circle holds the most enemies of 'caster'.</summary>
    static Vector3 BestCircle(BattleSimulation sim, Unit caster, float radius)
    {
        var foes = sim.State.Units.Where(u => u.IsAlive && u.Team != caster.Team && u.Team != Team.Player).ToList();
        Vector3 best = foes.Count > 0 ? foes[0].Position : caster.Position; int most = -1;
        foreach (var f in foes)
        {
            int n = foes.Count(o => Flat2(o.Position, f.Position) <= radius + o.BodyRadius * 0.5f);
            if (n > most) { most = n; best = f.Position; }
        }
        return best;
    }

    /// <summary>
    /// One battle: a player caster at (0,-6) using 'ability' (aimed by 'aim'), a sturdy decoy at (0,0) that only waits, and four
    /// Fighters (enemy, 'hp' each) coming from z = 12, played at 'tier'. Runs 'seconds' and measures.
    /// </summary>
    static AoeResult AoeBattle(int seed, AITacticsDefinition tier, ActionDefinition ability, float hp, float seconds, bool zone)
    {
        var casterDef = Fake.Make<UnitDefinition>(); casterDef.DisplayName = "Test Caster"; casterDef.Actions.Add(ability); casterDef.CannotMove = true;
        var keep = squad.Melee.Tactics;
        squad.Melee.Tactics = tier;
        try
        {
            var caster = U(casterDef, "caster", Team.Player, 0, -6); caster.MaxHealth = caster.Health = 5000f; caster.BaseDodge = 0f;
            var decoy = Dummy("decoy", Team.Player, 0, 0, 5000f);
            var units = new List<Unit> { caster, decoy };
            float[] xs = { -3f, -1f, 1f, 3f };
            for (int i = 0; i < 4; i++) { var e = U(squad.Melee, "e" + i, Team.Enemy, xs[i], 12f); e.MaxHealth = e.Health = hp; units.Add(e); }
            var counter = new EvasionCounter();
            var st = new BattleState(); st.Units.AddRange(units);
            var sim = new BattleSimulation(st, seed, enemyAI: counter) { HoldVictory = true };

            var r = new AoeResult();
            for (int i = 0; i < 40000 && sim.Now < seconds && sim.Outcome == BattleOutcome.InProgress; i++)
            {
                var seg = sim.RunUntilDecision(Mathf.Min(0.05f, seconds - sim.Now + 0.001f));
                var foes = sim.State.Units.Where(u => u.IsAlive && u.Team == Team.Enemy).ToList();
                foreach (var f in foes) { r.CrowdSum += foes.Count(o => o != f && Flat2(o.Position, f.Position) < 3f); r.CrowdSamples++; }
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }
                    var u = sim.GetUnit(d.UnitId);
                    string why;
                    if (u.Id == "caster" && sim.CanAfford(u, ability, out why))
                    {
                        Vector3 at = zone ? sim.GetUnit("decoy").Position : BestCircle(sim, u, ability.AreaRadius);
                        sim.SubmitCommand(UnitCommand.UseActionAt(u.Id, ability, at));
                    }
                    else sim.SubmitCommand(UnitCommand.Wait(u.Id, 0.2f));
                }
            }

            float end = sim.Now;
            r.Casts = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "caster" && ((ActionStartedInfo)x.Payload).ActionId == ability.Id && x.SimTime + ability.Windup <= end);
            r.Caught = Ev(sim, EventType.Damage).Count(x => x.ActorId == "caster" && ((DamageInfo)x.Payload).ActionId == ability.Id)
                     + Ev(sim, EventType.Miss).Count(x => x.ActorId == "caster" && ((MissInfo)x.Payload).ActionId == ability.Id);
            if (zone) r.ZoneDamage = Ev(sim, EventType.Damage).Where(x => x.ActorId == "caster").Sum(x => ((DamageInfo)x.Payload).Amount);
            var enemyIds = new HashSet<string> { "e0", "e1", "e2", "e3" };
            r.DamageDealt = Ev(sim, EventType.Damage).Where(x => enemyIds.Contains(x.ActorId) && (x.TargetId == "decoy" || x.TargetId == "caster")).Sum(x => ((DamageInfo)x.Payload).Amount);
            r.Dashes = counter.Dashes; r.Blocks = counter.Blocks; r.Walks = counter.Walks; r.StrainSpent = counter.Strain;
            return r;
        }
        finally { squad.Melee.Tactics = keep; }
    }

    static AoeResult AoeSeries(float level, ActionDefinition ability, float hp, float seconds, bool zone, int seeds)
    {
        var tier = Tier(level);
        var total = new AoeResult();
        for (int s = 0; s < seeds; s++) total.Add(AoeBattle(700 + s, tier, ability, hp, seconds, zone));
        return total;
    }

    /// <summary>The battle's own AI (AIRouter), timing each decision and evasion.</summary>
    class TimedAI : IUnitAI, IHazardEvader
    {
        readonly AIRouter ai = new AIRouter();
        public readonly System.Diagnostics.Stopwatch Clock = new System.Diagnostics.Stopwatch();
        public int Calls;
        public UnitCommand Decide(BattleSimulation sim, Unit unit) { Calls++; Clock.Start(); try { return ai.Decide(sim, unit); } finally { Clock.Stop(); } }
        public UnitCommand Evade(BattleSimulation sim, Unit unit) { Calls++; Clock.Start(); try { return ai.Evade(sim, unit); } finally { Clock.Stop(); } }
    }

    class TacticsResult
    {
        public int Casts, Caught, Broken, BusyHits, Battles; public float CrowdSum, MostOnOneSum; public int Samples;
        public float CasterDamage, DamageDealt;
        public double Ms; public int Calls;
        public float CaughtPerCast { get { return Casts > 0 ? (float)Caught / Casts : 0f; } }
        public float Crowd { get { return Samples > 0 ? CrowdSum / Samples : 0f; } }
        public float MostOnOne { get { return Samples > 0 ? MostOnOneSum / Samples : 0f; } }
        public float CasterShare { get { return DamageDealt > 0f ? CasterDamage / DamageDealt : 0f; } }
        public void Add(TacticsResult o)
        {
            Casts += o.Casts; Caught += o.Caught; Broken += o.Broken; BusyHits += o.BusyHits; Battles += o.Battles; CrowdSum += o.CrowdSum; MostOnOneSum += o.MostOnOneSum;
            Samples += o.Samples; CasterDamage += o.CasterDamage; DamageDealt += o.DamageDealt; Ms += o.Ms; Calls += o.Calls;
        }
    }

    /// <summary>
    /// A battle for the step 4-6 measurements: the player caster at (0,-8) blasting where most enemies stand (a CannotMove
    /// caster), a sturdy decoy at (0,-3), and 'foes' (definition, count) coming from z = 12 at 'tier', 'hp' each. 'cover':
    /// pillars between them (real sight lines). Runs 'seconds'.
    /// </summary>
    static TacticsResult TacticsBattle(int seed, AITacticsDefinition tier, ActionDefinition ability, UnitDefinition foe, int count, float hp, float seconds, bool cover = false)
    {
        var casterDef = Fake.Make<UnitDefinition>(); casterDef.DisplayName = "Test Caster"; casterDef.Actions.Add(ability); casterDef.CannotMove = true;
        var keep = foe.Tactics;
        foe.Tactics = tier;
        try
        {
            var caster = U(casterDef, "caster", Team.Player, 0, -8); caster.MaxHealth = caster.Health = 5000f; caster.BaseDodge = 0f;
            var decoy = Dummy("decoy", Team.Player, 0, -3, 5000f);
            var units = new List<Unit> { caster, decoy };
            var ids = new HashSet<string>();
            for (int i = 0; i < count; i++) { var e = U(foe, "e" + i, Team.Enemy, (i - (count - 1) / 2f) * 2f, 12f); e.MaxHealth = e.Health = hp; units.Add(e); ids.Add(e.Id); }
            var ai = new TimedAI();
            var st = new BattleState(); st.Units.AddRange(units);
            if (cover)
                for (int i = 0; i < 6; i++) st.Occluders.Add(new Occluder { Id = "pillar" + i, Position = new Vector3(-7.5f + i * 3f, 0f, 4f + (i % 2) * 3f), Radius = 0.7f, Height = 3f });
            var sim = new BattleSimulation(st, seed, enemyAI: ai) { HoldVictory = true };

            var r = new TacticsResult { Battles = 1 };
            int seen = 0;
            for (int i = 0; i < 40000 && sim.Now < seconds && sim.Outcome == BattleOutcome.InProgress; i++)
            {
                var seg = sim.RunUntilDecision(Mathf.Min(0.05f, seconds - sim.Now + 0.001f));
                var foes = sim.State.Units.Where(u => u.IsAlive && ids.Contains(u.Id)).ToList();
                foreach (var f in foes) r.CrowdSum += foes.Count(o => o != f && Flat2(o.Position, f.Position) < 3f);
                int most = 0;
                foreach (var p in new[] { sim.GetUnit("caster"), sim.GetUnit("decoy") }) most = Math.Max(most, foes.Count(f => Flat2(f.Position, p.Position) < p.BodyRadius + f.BodyRadius + 1.6f));
                r.MostOnOneSum += most; r.Samples += foes.Count > 0 ? 1 : 0; if (foes.Count == 0) r.CrowdSum += 0;
                // Blast hits this step on a foe that was busy (couldn't step out): winding up, recovering, channelling, charging, focusing.
                var evs = sim.Timeline.Events;
                for (; seen < evs.Count; seen++)
                {
                    var x = evs[seen];
                    if (x.Type != EventType.Damage || x.ActorId != "caster" || !ids.Contains(x.TargetId)) continue;
                    var t = sim.GetUnit(x.TargetId);
                    if (t != null && (t.Phase == UnitPhase.Windup || t.Phase == UnitPhase.Recovery || t.Phase == UnitPhase.Channeling || t.Phase == UnitPhase.Charging || t.FocusSince >= 0f)) r.BusyHits++;
                }
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                foreach (var d in seg.Decisions)
                {
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(sim.GetUnit(d.UnitId))); continue; }
                    var u = sim.GetUnit(d.UnitId);
                    string why;
                    if (u.Id == "caster" && sim.CanAfford(u, ability, out why)) sim.SubmitCommand(UnitCommand.UseActionAt(u.Id, ability, BestCircle(sim, u, ability.AreaRadius)));
                    else sim.SubmitCommand(UnitCommand.Wait(u.Id, 0.2f));
                }
            }
            float end = sim.Now;
            r.Casts = Ev(sim, EventType.ActionStarted).Count(x => x.ActorId == "caster" && ((ActionStartedInfo)x.Payload).ActionId == ability.Id && x.SimTime + ability.Windup <= end);
            r.Caught = Ev(sim, EventType.Damage).Count(x => x.ActorId == "caster" && ((DamageInfo)x.Payload).ActionId == ability.Id)
                     + Ev(sim, EventType.Miss).Count(x => x.ActorId == "caster" && ((MissInfo)x.Payload).ActionId == ability.Id);
            r.Broken = Ev(sim, EventType.ActionInterrupted).Count(x => x.ActorId == "caster");
            r.CasterDamage = Ev(sim, EventType.Damage).Where(x => ids.Contains(x.ActorId) && x.TargetId == "caster").Sum(x => ((DamageInfo)x.Payload).Amount);
            r.DamageDealt = Ev(sim, EventType.Damage).Where(x => ids.Contains(x.ActorId) && (x.TargetId == "decoy" || x.TargetId == "caster")).Sum(x => ((DamageInfo)x.Payload).Amount);
            r.Ms = ai.Clock.Elapsed.TotalMilliseconds; r.Calls = ai.Calls;
            return r;
        }
        finally { foe.Tactics = keep; }
    }

    static TacticsResult TacticsSeries(float level, ActionDefinition ability, UnitDefinition foe, int count, float hp, float seconds, int seeds, bool cover = false)
    {
        var tier = Tier(level);
        var total = new TacticsResult();
        for (int s = 0; s < seeds; s++) total.Add(TacticsBattle(800 + s, tier, ability, foe, count, hp, seconds, cover));
        return total;
    }

    static void AoeTests()
    {
        Console.WriteLine("\nAI tactics against area attacks (AI Tactics tiers 0 / 0.5 / 1)");
        const int seeds = 6;
        float[] levels = { 0f, 0.5f, 1f };

        // --- Blasts: 30 damage (6% of 500 health), every 1.4s, where they catch the most.
        var blast = TestBlast(30f);
        var blasts = levels.Select(l => AoeSeries(l, blast, 500f, 20f, false, seeds)).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  blasts, tier " + levels[i].ToString("0.0") + ": " + blasts[i].CaughtPerCast.ToString("0.00") + " caught per blast (" + blasts[i].Casts + " blasts), "
                + blasts[i].Crowd.ToString("0.00") + " allies within 3m on average, " + blasts[i].DamageDealt.ToString("0") + " damage dealt; evading: " + blasts[i].Walks + " walks, "
                + blasts[i].Dashes + " dashes, " + blasts[i].Blocks + " guards");
        Check(blasts[2].CaughtPerCast < blasts[0].CaughtPerCast * 0.85f, "a sharp tier is caught by fewer blasts than tier 0 (" + blasts[2].CaughtPerCast.ToString("0.00") + " vs " + blasts[0].CaughtPerCast.ToString("0.00") + ")");
        Check(blasts[1].CaughtPerCast <= blasts[0].CaughtPerCast, "the middle tier no worse than tier 0 (" + blasts[1].CaughtPerCast.ToString("0.00") + " vs " + blasts[0].CaughtPerCast.ToString("0.00") + ")");
        Check(blasts[2].Crowd < blasts[0].Crowd, "a sharp tier bunches up less (" + blasts[2].Crowd.ToString("0.00") + " vs " + blasts[0].Crowd.ToString("0.00") + ")");
        Check(blasts[2].DamageDealt >= blasts[0].DamageDealt * 0.6f, "and still fights (" + blasts[2].DamageDealt.ToString("0") + " damage vs " + blasts[0].DamageDealt.ToString("0") + ")");

        // --- Zone: 8 a second on the decoy they go for.
        var zone = TestZone();
        var zones = levels.Select(l => AoeSeries(l, zone, 500f, 20f, true, seeds)).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  zone, tier " + levels[i].ToString("0.0") + ": " + zones[i].ZoneDamage.ToString("0") + " zone damage taken, " + zones[i].DamageDealt.ToString("0") + " damage dealt");
        Check(zones[2].ZoneDamage < zones[0].ZoneDamage * 0.8f, "a sharp tier stands in the zone less (" + zones[2].ZoneDamage.ToString("0") + " vs " + zones[0].ZoneDamage.ToString("0") + " damage)");

        // --- Chip: 6 damage (2% of 300 health): not worth strain.
        var chip = TestBlast(6f);
        var chips = levels.Select(l => AoeSeries(l, chip, 300f, 20f, false, seeds)).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  chip, tier " + levels[i].ToString("0.0") + ": evading: " + chips[i].Walks + " walks, " + chips[i].Dashes + " dashes, " + chips[i].Blocks + " guards, "
                + chips[i].StrainSpent.ToString("0") + " strain on them; " + chips[i].DamageDealt.ToString("0") + " damage dealt");
        Check(chips[2].StrainSpent < chips[0].StrainSpent * 0.5f, "a sharp tier spends less strain getting out of chip damage (" + chips[2].StrainSpent.ToString("0") + " vs " + chips[0].StrainSpent.ToString("0") + ")");
        Check(chips[1].StrainSpent <= chips[0].StrainSpent, "the middle tier no more than tier 0 (" + chips[1].StrainSpent.ToString("0") + " vs " + chips[0].StrainSpent.ToString("0") + ")");
        Check(chips[2].DamageDealt >= chips[0].DamageDealt, "and fights at least as much (" + chips[2].DamageDealt.ToString("0") + " vs " + chips[0].DamageDealt.ToString("0") + ")");

        // --- Punish: a 2s blast that any hit breaks, two brawlers and two gunners.
        var slow = TestBlast(30f); slow.Id = "slow_blast"; slow.Windup = 2f; slow.InterruptedByDamage = true;
        var punish = levels.Select(l =>
        {
            var r = TacticsSeries(l, slow, squad.Melee, 2, 500f, 20f, seeds);
            r.Add(TacticsSeries(l, slow, gunner, 2, 400f, 20f, seeds));
            return r;
        }).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  punish, tier " + levels[i].ToString("0.0") + ": " + punish[i].Broken + " of " + (punish[i].Casts + punish[i].Broken) + " blasts broken, "
                + (punish[i].CasterShare * 100f).ToString("0") + "% of their damage on the caster (" + punish[i].DamageDealt.ToString("0") + " in all)");
        Check(punish[2].Broken > punish[0].Broken, "a sharp tier breaks more of the caster's blasts (" + punish[2].Broken + " vs " + punish[0].Broken + ")");
        Check(punish[2].CasterShare > punish[0].CasterShare, "and puts more of its damage on the caster (" + (punish[2].CasterShare * 100f).ToString("0") + "% vs " + (punish[0].CasterShare * 100f).ToString("0") + "%)");

        // --- Shooters: four gunners against 30-damage blasts.
        var shooters = levels.Select(l => TacticsSeries(l, blast, gunner, 4, 400f, 20f, seeds)).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  shooters, tier " + levels[i].ToString("0.0") + ": " + shooters[i].CaughtPerCast.ToString("0.00") + " caught per blast (" + shooters[i].Casts + "), "
                + shooters[i].Crowd.ToString("0.00") + " allies within 3m, " + shooters[i].BusyHits + " hits taken while busy, " + shooters[i].DamageDealt.ToString("0") + " damage dealt");
        Check(shooters[2].CaughtPerCast < shooters[0].CaughtPerCast, "sharp shooters are caught by fewer blasts (" + shooters[2].CaughtPerCast.ToString("0.00") + " vs " + shooters[0].CaughtPerCast.ToString("0.00") + ")");
        Check(shooters[2].DamageDealt >= shooters[0].DamageDealt * 0.6f, "and still fight (" + shooters[2].DamageDealt.ToString("0") + " vs " + shooters[0].DamageDealt.ToString("0") + ")");

        // --- Crowd: six brawlers on a decoy and a caster.
        var crowd = levels.Select(l => TacticsSeries(l, blast, squad.Melee, 6, 500f, 20f, seeds)).ToArray();
        for (int i = 0; i < levels.Length; i++)
            Console.WriteLine("  crowd, tier " + levels[i].ToString("0.0") + ": " + crowd[i].MostOnOne.ToString("0.00") + " brawlers on one target at most (average), "
                + crowd[i].CaughtPerCast.ToString("0.00") + " caught per blast, " + crowd[i].DamageDealt.ToString("0") + " damage dealt");
        Check(crowd[2].CaughtPerCast < crowd[0].CaughtPerCast, "a sharp crowd is caught by fewer blasts (" + crowd[2].CaughtPerCast.ToString("0.00") + " vs " + crowd[0].CaughtPerCast.ToString("0.00") + ")");
        Check(crowd[2].DamageDealt >= crowd[0].DamageDealt * 0.6f, "and still fights (" + crowd[2].DamageDealt.ToString("0") + " vs " + crowd[0].DamageDealt.ToString("0") + ")");

        // --- Cost: AI time with cover (sight lines are real), tier 0 against tier 1. Printed, not checked (it depends on the machine).
        foreach (var l in new[] { 0f, 1f })
        {
            var c = TacticsSeries(l, blast, gunner, 3, 400f, 20f, 3, true);
            c.Add(TacticsSeries(l, blast, squad.Melee, 3, 500f, 20f, 3, true));
            Console.WriteLine("  cost, tier " + l.ToString("0.0") + ": " + (c.Ms / Math.Max(1, c.Calls) * 1000.0).ToString("0") + " microseconds per AI call (" + c.Calls + " calls, " + c.Ms.ToString("0") + " ms)");
        }
    }

    /// <summary>
    /// AI0=1: every test kit unit plays at AI Tactics 0 (the AI as it was before tiers), to check that tier 0 changes nothing:
    /// run the determinism round with it against the hashes blessed before tiers existed.
    /// </summary>
    static void ZeroTacticsForAll()
    {
        var zero = Tier(0f);
        var defs = new List<UnitDefinition> { gunner, brawler };
        foreach (var f in typeof(TestKits.Squad).GetFields()) defs.Add((UnitDefinition)f.GetValue(squad));
        foreach (var f in typeof(TestKits.Enemies).GetFields()) defs.Add((UnitDefinition)f.GetValue(enemies));
        foreach (var d in defs) if (d != null) d.Tactics = zero;
    }
}
