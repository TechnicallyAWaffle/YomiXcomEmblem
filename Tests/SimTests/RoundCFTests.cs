using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

static partial class Program
{
    static SchemaDefinition Schema(string id, Action<SchemaDefinition> set = null)
    {
        var s = Fake.Make<SchemaDefinition>();
        s.Id = s.DisplayName = id; s.Description = ""; s.TargetStatusesOnHit = new List<StatusSpec>();
        if (set != null) set(s);
        return s;
    }

    static ActionDefinition Shot(string id, float damage, Action<ActionDefinition> set = null)
    {
        var a = Fake.Make<ActionDefinition>();
        a.Id = id; a.DisplayName = id; a.Range = 20f; a.Windup = 0.1f; a.Recovery = 0.1f; a.Damage = damage; a.StunDuration = 0f; a.BaseAccuracy = 5f;
        if (set != null) set(a);
        return a;
    }

    static BattleSimulation Range(ActionDefinition[] kit, params Unit[] others)
    {
        var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
        s.Actions.AddRange(kit);
        var sim = DSim(new[] { s }.Concat(others).ToArray());
        return sim;
    }

    static List<float> HitsOn(BattleSimulation sim, string id, string action = null)
    {
        return Ev(sim, EventType.Damage).Where(x => x.TargetId == id && (action == null || ((DamageInfo)x.Payload).ActionId == action)).Select(x => ((DamageInfo)x.Payload).Amount).ToList();
    }

    static string HeldBy(BattleSimulation sim) { return string.Join(",", sim.Schemas.HeldBy(sim.GetUnit("s")).Select(x => x.Id)); }
    static bool Near(float a, float b, float within = 0.05f) { return Math.Abs(a - b) <= within; }

    static void RoundCFTests()
    {
        Console.WriteLine("\nRound CF: Schemas, and the Sharpshooter's new abilities");
        var force = Schema("force", x => x.Force = 0.5f);
        var weak = Schema("weak", x => { x.Force = -0.3f; x.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Crippled, Duration = 2f, AppliesTo = StatusTarget.Enemies }); });
        var far = Schema("far", x => x.Range = 10f);
        var bounce = Schema("bounce", x => { x.RicochetEffectiveness = 0.5f; x.RicochetRange = 15f; });
        var crit = Schema("crit", x => x.CritChance = 1f);
        var pierce = Schema("pierce", x => { x.BlockPierce = 1f; x.GuardBreakSeconds = 2f; });
        var repeat = Schema("repeat", x => x.DebuffSecondsPerDamage = 0.02f);
        var shot = Shot("shot", 10f);
        Action<BattleSimulation, SchemaDefinition[]> give = (sim, list) => { foreach (var x in list) sim.Schemas.Gain(sim.GetUnit("s"), x); };

        // --- The queue: first in, first out; a basic attack has the first and keeps it; Transcended takes the lot.
        {
            var sim = Range(new[] { shot }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { force, weak });
            var rifleShot = A(sim.GetUnit("s"), "rifle_shot");
            RunTo(sim, 1.5f, Script(UnitCommand.UseAction("s", rifleShot, "e")));
            var basic = HitsOn(sim, "e", "rifle_shot");
            Check(basic.Count == 1 && Near(basic[0], rifleShot.Damage * 1.5f) && HeldBy(sim) == "force,weak", "Basic attack: has the first Schema (" + basic.FirstOrDefault() + ") and keeps it (" + HeldBy(sim) + ")");
            RunTo(sim, 2.2f, Script(UnitCommand.UseAction("s", shot, "e")));
            string after1 = HeldBy(sim);
            RunTo(sim, 2.9f, Script(UnitCommand.UseAction("s", shot, "e")));
            string after2 = HeldBy(sim);
            RunTo(sim, 3.6f, Script(UnitCommand.UseAction("s", shot, "e")));
            var hits = HitsOn(sim, "e", "shot");
            Check(hits.Count == 3 && Near(hits[0], 15f) && Near(hits[1], 7f) && Near(hits[2], 10f) && after1 == "weak" && after2 == "", "Damaging abilities use them up in order: " + string.Join(", ", hits));
            Check(Ev(sim, EventType.StatusApplied).Count(x => x.TargetId == "e" && (string)x.Payload == StatusIds.Crippled) == 1, "Only the shot with that Schema CRIPPLES");
            var all = Shot("all", 10f, a => { a.CanTranscend = true; a.TranscendStrain = 1f; });
            sim = Range(new[] { all }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { force, force, weak });
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", all, "e").Transcended(true)));
            hits = HitsOn(sim, "e", "all");
            Check(hits.Count == 1 && Near(hits[0], 10f * 1.5f * 1.5f * 0.7f) && HeldBy(sim) == "", "Transcended: every Schema at once (" + hits.FirstOrDefault() + ")");
            var events = Ev(sim, EventType.SchemasChanged).Select(x => string.Join("+", (string[])x.Payload)).ToList();
            Check(events.Last() == "" && events[events.Count - 2] == "force+force+weak", "SchemasChanged gives the whole queue: " + string.Join(" | ", events));
        }

        // --- One Schema for the whole ability: each shot of Flickershots, and each link of Destiny's chain.
        {
            var sim = Range(new ActionDefinition[0], Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { force, weak });
            var flicker = A(sim.GetUnit("s"), "flickershots");
            RunTo(sim, 4f, Script(UnitCommand.UseAction("s", flicker, "e"), UnitCommand.UseAction("s", flicker, "e"), UnitCommand.UseAction("s", flicker, "e")));
            var hits = HitsOn(sim, "e");
            Check(hits.Count > 1 && hits.All(h => Near(h, hits[0])) && HeldBy(sim) == "weak", "Flickershots: one Schema on all " + hits.Count + " shots (" + string.Join(", ", hits) + ")");
            sim = Range(new ActionDefinition[0], Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { force, weak });
            var su = sim.GetUnit("s");
            RunTo(sim, 4f, Script(UnitCommand.UseAction("s", A(su, "destiny_closes_in"), "e"), UnitCommand.UseAction("s", A(su, "fate_encumbers_its_prey"), "e")));
            float first = HitsOn(sim, "e", "destiny_closes_in").FirstOrDefault(), second = HitsOn(sim, "e", "fate_encumbers_its_prey").FirstOrDefault();
            Check(Near(first, 15f) && Near(second, 22.5f) && HeldBy(sim) == "weak", "Destiny's chain: the same Schema on its linked ability (" + first + ", " + second + ")");
        }

        // --- What each does.
        {
            var sim = Range(new[] { shot }, Dummy("e", Team.Enemy, 0, 27, 5000f));
            string why;
            bool before = sim.CanUse(sim.GetUnit("s"), shot, sim.GetUnit("e"), out why);
            give(sim, new[] { far });
            bool after = sim.CanUse(sim.GetUnit("s"), shot, sim.GetUnit("e"), out why);
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", shot, "e")));
            Check(!before && after && HitsOn(sim, "e").Count == 1 && !sim.CanUse(sim.GetUnit("s"), shot, sim.GetUnit("e"), out why), "Extension: 20m reaches 27m, for one use");

            sim = Range(new[] { shot }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { crit });
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", shot, "e")));
            Check(Near(HitsOn(sim, "e").FirstOrDefault(), 20f), "Arbitration: a critical strike for double (" + HitsOn(sim, "e").FirstOrDefault() + ")");

            var blocker = U(squad.Tank, "e", Team.Enemy, 0, 8); blocker.BaseDodge = 0f; blocker.Block = 0.8f;
            sim = Range(new[] { shot }, blocker);
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", shot, "e")));
            float blocked = HitsOn(sim, "e").FirstOrDefault();
            give(sim, new[] { pierce });
            RunTo(sim, 2f, Script(UnitCommand.UseAction("s", shot, "e")));
            var broken = sim.GetUnit("e").GetStatus(StatusIds.GuardBroken);
            Check(blocked < 9f && Near(HitsOn(sim, "e").Last(), 10f) && broken != null && broken.ExpiresAt > sim.Now + 0.5f, "Verification: " + blocked + " through its Block, then " + HitsOn(sim, "e").Last() + " and Guard Broken");

            var stunner = Shot("stunner", 20f, a => { a.StunDuration = 1f; a.TargetStatusesOnHit.Add(new StatusSpec { Id = StatusIds.Immobilized, Duration = 2f }.With(StatusFlags.Rooted)); });
            sim = Range(new[] { stunner }, Dummy("e", Team.Enemy, 0, 8, 5000f), Dummy("n", Team.Enemy, 6, 8, 5000f), Dummy("x", Team.Enemy, 0, 28, 5000f));
            give(sim, new[] { bounce });
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", stunner, "e")));
            float full = HitsOn(sim, "e").FirstOrDefault(), half = HitsOn(sim, "n").FirstOrDefault();
            Func<string, float> stunOf = id => Ev(sim, EventType.Stun).Where(x => x.TargetId == id).Select(x => ((StunInfo)x.Payload).Duration).DefaultIfEmpty(0f).First();
            var rootE = sim.GetUnit("e").GetStatus(StatusIds.Immobilized); var rootN = sim.GetUnit("n").GetStatus(StatusIds.Immobilized);
            Check(Near(full, 20f) && Near(half, 10f) && HitsOn(sim, "e").Count == 1 && HitsOn(sim, "n").Count == 1 && HitsOn(sim, "x").Count == 0, "Accrual: " + full + " to the target, " + half + " to the enemy beside it, none past 15m");
            Check(Near(stunOf("e"), 1f) && Near(stunOf("n"), 0.5f) && rootE != null && rootN != null && Near(rootE.ExpiresAt - rootN.ExpiresAt, 0.9f, 0.08f), "Accrual: half the stun (" + stunOf("n") + ") and half the status time");

            sim = Range(new[] { stunner }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { repeat });
            float at = 0f;
            RunTo(sim, 0.6f, Script(UnitCommand.UseAction("s", stunner, "e")));
            at = Ev(sim, EventType.Damage).First().SimTime;
            var root = sim.GetUnit("e").GetStatus(StatusIds.Immobilized);
            RunTo(sim, at + 1.3f, Script());
            bool longer = sim.GetUnit("e").Phase == UnitPhase.Stunned;
            RunTo(sim, at + 1.5f, Script());
            bool over = sim.GetUnit("e").Phase != UnitPhase.Stunned;
            Check(root != null && Near(root.ExpiresAt - at, 2.4f), "Repetition: 20 damage makes a 2s ROOT last " + (root != null ? (root.ExpiresAt - at).ToString("0.00") : "-") + "s");
            Check(longer && over, "Repetition: and a 1s stun 1.4s (still at 1.3s: " + longer + ", over at 1.5s: " + over + ")");
        }

        // --- Gaining them: gain_schema, random_schemas, Century Caliber's second copy.
        {
            var gain = Shot("gain", 0f, a => { a.BehaviorId = "gain_schema"; a.Targeting = TargetType.Self; a.Schemas = new List<SchemaDefinition> { force }; });
            var random = Shot("random", 0f, a => { a.BehaviorId = "random_schemas"; a.Targeting = TargetType.Self; a.CanTranscend = true; a.TranscendStrain = 1f; a.Schemas = new List<SchemaDefinition> { force, weak, far, crit }; });
            var caliber = Shot("caliber", 0f, a =>
            {
                a.BehaviorId = "self_buff"; a.Targeting = TargetType.Self; a.Recovery = 0f;
                a.SelfStatuses.Add(new StatusSpec { Id = "century_caliber", Duration = 2f }.Mult(StatId.ActionSpeed, 0.5f).WithForce(1f).With(StatusFlags.DoublesSchemas));
            });
            var sim = Range(new[] { gain, random, caliber, shot }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("s", gain, "s")));
            string one = HeldBy(sim);
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", random, "s")));
            int four = sim.Schemas.HeldBy(sim.GetUnit("s")).Count; var last = sim.Schemas.LastGainedBy(sim.GetUnit("s"));
            RunTo(sim, 1.5f, Script(UnitCommand.UseAction("s", random, "s").Transcended(true)));
            var held = sim.Schemas.HeldBy(sim.GetUnit("s"));
            Check(one == "force" && four == 4 && held.Count == 7 && held.Skip(4).All(x => x == last), "Schemas gained: one, then 3 at random, then (Transcended) 3 of the last: " + HeldBy(sim));
            sim = Range(new[] { gain, caliber, shot }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            RunTo(sim, 1.2f, Script(UnitCommand.UseAction("s", caliber, "s"), UnitCommand.UseAction("s", gain, "s"), UnitCommand.UseAction("s", shot, "e")));
            Check(HeldBy(sim) == "force" && Near(HitsOn(sim, "e").FirstOrDefault(), 30f), "Century Caliber: one Schema gained is two; with double FORCE the shot does " + HitsOn(sim, "e").FirstOrDefault());
        }

        // --- Take Aim: enemies that act in the cone are shot, Heavy, with the Schema it used up; not those outside it.
        {
            var poke = Shot("poke", 1f, a => { a.Range = 60f; a.Recovery = 5f; });
            var sim = Range(new ActionDefinition[0], Dummy("e", Team.Enemy, 0, 22, 5000f), Dummy("o", Team.Enemy, 20, 0, 5000f));
            give(sim, new[] { force });
            var aim = A(sim.GetUnit("s"), "take_aim"); var rifleShot = A(sim.GetUnit("s"), "rifle_shot");
            var cmds = Script(UnitCommand.UseActionAt("s", aim, new Vector3(0, 0, 10)), UnitCommand.Wait("e", 1.5f), UnitCommand.UseAction("e", poke, "s"), UnitCommand.Wait("o", 2.4f), UnitCommand.UseAction("o", poke, "s"));
            sim.GetUnit("s").MaxHealth = sim.GetUnit("s").Health = 5000f;
            RunTo(sim, 5f, cmds);
            var hits = Ev(sim, EventType.Damage).Where(x => x.ActorId == "s").ToList();
            var info = hits.Count > 0 ? (DamageInfo)hits[0].Payload : default(DamageInfo);
            Check(hits.Count == 1 && hits[0].TargetId == "e" && info.ActionId == "rifle_shot" && info.Impact == ImpactType.Heavy && Near(info.Amount, rifleShot.Damage * 1.5f) && HeldBy(sim) == "",
                "Take Aim: one Heavy rifle shot at the enemy that acted 22m off in the cone (" + info.Amount + " " + info.Impact + "), none at the one beside it");
        }

        // --- Elusive Redress: a dodge answers with its LinkedAction, which uses a Schema up.
        {
            var poke = Shot("poke", 10f, a => a.Recovery = 5f);
            var s = U(squad.Sharpshooter, "s", Team.Player, 0, 0);
            var e = Dummy("e", Team.Enemy, 0, 9, 5000f);
            var sim = DSim(s, e);
            sim.GetUnit("s").BaseDodge = 1f;
            var redress = A(sim.GetUnit("s"), "retaliate");
            give(sim, new[] { force, weak });
            RunTo(sim, 3f, Script(UnitCommand.UseAction("s", redress, "s"), UnitCommand.Wait("e", 1f), UnitCommand.UseAction("e", poke, "s")));
            var hits = HitsOn(sim, "e", redress.LinkedAction.Id);
            Check(Ev(sim, EventType.Dodge).Any() && hits.Count == 1 && Near(hits[0], redress.LinkedAction.Damage * 1.5f) && HeldBy(sim) == "weak", "Elusive Redress: the dodge is answered with one shot (" + string.Join(",", hits) + "), which uses a Schema up");
        }

        // --- Strain Reduction Shot: 30 off, 45 Transcended for half the damage; an ally at max strain isn't Unraveled.
        {
            var relief = Shot("relief", 35f, a => { a.BehaviorId = "relief_shot"; a.Targeting = TargetType.AnyUnit; a.Impact = ImpactType.Heavy; a.StrainOnTarget = -30f; a.CanTranscend = true; a.TranscendStrain = 1f; });
            var ally = Dummy("a", Team.Player, 0, 8, 5000f); ally.MaxStrain = 100f; ally.Strain = 100f;
            var sim = Range(new[] { relief }, ally, Dummy("e", Team.Enemy, 0, 40, 5000f));
            sim.GetUnit("a").StrainRecoveryPerSecond = 0f;
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("s", relief, "a")));
            float one = sim.GetUnit("a").Strain;
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", relief, "a").Transcended(true)));
            float two = sim.GetUnit("a").Strain;
            var hits = HitsOn(sim, "a");
            Check(Near(one, 70f, 0.5f) && Near(two, 25f, 0.5f) && hits.Count == 2 && Near(hits[0], 35f) && Near(hits[1], 17.5f) && !Ev(sim, EventType.Unravel).Any(),
                "Strain Reduction Shot on an ally: strain 100 to " + one + " to " + two + " for " + string.Join(" and ", hits) + " damage, no Unravel");
        }

        // --- Dodging Shot: the dash, then a shot from where it ends at the enemy that was closest; nothing past its reach.
        {
            var dodging = Shot("dodging", 15f, a => { a.BehaviorId = "dodging_shot"; a.Targeting = TargetType.Position; a.Range = 6f; a.IsRanged = true; a.Params = new List<BehaviorParam> { new BehaviorParam("shot_range", 10f) }; });
            var sim = Range(new[] { dodging }, Dummy("e", Team.Enemy, 0, 8, 5000f), Dummy("f", Team.Enemy, 8, 8, 5000f));
            RunTo(sim, 1f, Script(UnitCommand.UseActionAt("s", dodging, new Vector3(6, 0, 0))));
            Check(sim.GetUnit("s").Position.x > 5.5f && HitsOn(sim, "e").Count == 1 && Near(HitsOn(sim, "e")[0], 15f) && HitsOn(sim, "f").Count == 0, "Dodging Shot: dashes to x " + sim.GetUnit("s").Position.x.ToString("0.0") + " and hits the enemy that was closest");
            sim = Range(new[] { dodging }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            RunTo(sim, 1f, Script(UnitCommand.UseActionAt("s", dodging, new Vector3(0, 0, -6))));
            int none = HitsOn(sim, "e").Count;
            sim = Range(new[] { dodging }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            give(sim, new[] { far });
            RunTo(sim, 1f, Script(UnitCommand.UseActionAt("s", dodging, new Vector3(0, 0, -6))));
            Check(none == 0 && HitsOn(sim, "e").Count == 1 && sim.GetUnit("s").Position.z > -6.5f, "Dodging Shot: 14m off is out of its reach, but not with Extension (the dash is no longer for it)");
        }

        // --- Execution: kills at 30% or less after its damage, and each kill is 30 Grasp for good.
        {
            var exec = Shot("exec", 25f, a => { a.BehaviorId = "execution_shot"; a.Impact = ImpactType.Heavy; });
            var hurt = Dummy("e", Team.Enemy, 0, 8, 100f); hurt.Health = 54f;
            var fit = Dummy("f", Team.Enemy, 3, 8, 100f); fit.Health = 57f;
            var sim = Range(new[] { exec }, hurt, fit, Dummy("x", Team.Enemy, 0, 40, 100f));
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", exec, "e"), UnitCommand.UseAction("s", exec, "f")));
            var gain = sim.GetUnit("s").GetState<GraspGainState>();
            Check(!sim.GetUnit("e").IsAlive && sim.GetUnit("f").IsAlive && Near(sim.GetUnit("f").Health, 32f) && gain != null && gain.Amount == 30, "Execution: 54 - 25 is 29%: killed; 57 - 25 is 32%: not; +" + (gain != null ? gain.Amount : 0) + " Grasp");
            sim = Range(new[] { exec }, Dummy("e", Team.Enemy, 0, 8, 20f));
            sim.HoldVictory = false;
            RunTo(sim, 1f, Script(UnitCommand.UseAction("s", exec, "e")));
            var roster = new SquadRoster(); roster.Members.Add(new RosterMember { Id = "m" });
            Campaign.Finish(roster, new EncounterSpec { Rewards = new EncounterRewards { Grasp = 0 } }, "x", sim, new Dictionary<string, string> { { "m", "s" } });
            Check(sim.Outcome == BattleOutcome.PlayerVictory && roster.Members[0].GraspEarned == 30, "Execution: the Grasp is the campaign's once the mission is won (" + roster.Members[0].GraspEarned + ", " + sim.Outcome + ")");
        }

        // --- Banish: fires until its strain is at maximum, one Schema for all of it, orders waiting; a stun ends it.
        {
            var banish = Shot("banish", 11f, a => { a.BehaviorId = "banish"; a.StrainOnSelf = 15f; a.Cooldown = 12f; });
            var sim = Range(new[] { banish }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            var s = sim.GetUnit("s"); s.MaxStrain = 100f; s.StrainRecoveryPerSecond = 0f;
            give(sim, new[] { force, weak });
            RunTo(sim, 6f, Script(UnitCommand.UseAction("s", banish, "e")));
            var hits = HitsOn(sim, "e");
            Check(hits.Count == 7 && hits.All(h => Near(h, 16.5f)) && HeldBy(sim) == "weak", "Banish: " + hits.Count + " shots to max strain, all with the one Schema (" + string.Join(",", hits.Distinct()) + "); held: " + HeldBy(sim));
            sim = Range(new[] { banish }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            sim.GetUnit("s").StrainRecoveryPerSecond = 0f;
            RunTo(sim, 0.45f, Script(UnitCommand.UseAction("s", banish, "e")));
            for (int i = 0; i < 40 && sim.GetUnit("s").Phase != UnitPhase.Recovery; i++) RunTo(sim, sim.Now + 0.03f, Script());
            sim.StunUnit(sim.GetUnit("s"), 0.5f, sim.GetUnit("e"));
            int then = HitsOn(sim, "e").Count;
            RunTo(sim, 3f, Script());
            Check(then >= 1 && HitsOn(sim, "e").Count == then, "Banish: stunned after " + then + ", it stops there");
            sim = Range(new[] { banish }, Dummy("e", Team.Enemy, 0, 8, 25f), Dummy("x", Team.Enemy, 0, 40, 100f));
            RunTo(sim, 4f, Script(UnitCommand.UseAction("s", banish, "e")));
            Check(HitsOn(sim, "e").Count == 3 && !sim.GetUnit("e").IsAlive, "Banish: the target dead after " + HitsOn(sim, "e").Count + ", it stops there");
        }

        // --- A copy of the battle (predictions) plays the same out: the Schemas are in it.
        {
            var gain = Shot("gain", 0f, a => { a.BehaviorId = "gain_schema"; a.Targeting = TargetType.Self; a.Schemas = new List<SchemaDefinition> { force }; });
            var sim = Range(new[] { gain, shot }, Dummy("e", Team.Enemy, 0, 8, 5000f));
            RunTo(sim, 0.5f, Script(UnitCommand.UseAction("s", gain, "s")));
            var fork = sim.Fork();
            Check(fork.Schemas.HeldBy(fork.GetUnit("s")).Count == 1 && sim.Schemas.HeldBy(sim.GetUnit("s")).Count == 1, "Fork: the copy holds the same Schemas");
        }
    }
}
