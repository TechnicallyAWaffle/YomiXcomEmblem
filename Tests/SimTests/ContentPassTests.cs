using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

/// <summary>
/// The Fighter / Paradigm Caster content pass: Ruin's follow-ups and FRACTURE, Mindscorching Kinesion, Sparks, Peer Across
/// The Cosmos's lock and Unleashed Impact's charge. The abilities are made here with the assets' numbers (the assets
/// themselves are checked in the Editor's content tests). ONLY=cp runs this round alone.
/// </summary>
static partial class Program
{
    static ActionDefinition PassAbility(string id, string behavior, float range, float windup, float recovery, float damage, float stun = 0f, bool heavy = false)
    {
        var d = Fake.Make<ActionDefinition>();
        d.Id = id; d.DisplayName = id; d.BehaviorId = behavior; d.Range = range; d.Windup = windup; d.Recovery = recovery;
        d.Damage = damage; d.StunDuration = stun; d.BaseAccuracy = 1f; d.Impact = heavy ? ImpactType.Heavy : ImpactType.Light;
        return d;
    }

    /// <summary>A battle: 'f' (a Fighter given 'abilities' too) at the origin, a dodge-less dummy 'e' 'at' metres in front.</summary>
    static BattleSimulation PassBattle(int seed, float at, float hp, IUnitAI enemyAI, params ActionDefinition[] abilities)
    {
        var f = U(squad.Melee, "f", Team.Player, 0, 0);
        f.BaseDodge = 0f;
        foreach (var a in abilities) f.Actions.Add(a);
        var e = Dummy("e", Team.Enemy, 0, at, hp);
        var st = new BattleState(); st.Units.AddRange(new[] { f, e });
        return new BattleSimulation(st, seed, enemyAI: enemyAI ?? new WaitAI());
    }

    static List<DamageInfo> Hits(BattleSimulation sim, string actionId)
    {
        return Ev(sim, EventType.Damage).Select(x => (DamageInfo)x.Payload).Where(d => d.ActionId == actionId).ToList();
    }

    static void ContentPassTests()
    {
        Console.WriteLine("\nContent pass: Ruin, Mindscorching Kinesion, Sparks, Peer Across The Cosmos, Unleashed Impact");

        // --- Ruin: strikes again while the target is stunned at each windup's start; each hit adds FRACTURE; a Heavy hit spends them.
        {
            var ruin = PassAbility("ruin", "ruin", 1.5f, 0.1f, 0.1f, 5f);
            ruin.ChannelSeconds = 600f;
            ruin.Params.Add(new BehaviorParam("while_stunned", 1f));
            var slam = PassAbility("slam_test", "basic_attack", 1.5f, 0.1f, 0.2f, 20f, heavy: true);
            var sim = PassBattle(11, 1.2f, 5000f, null, ruin, slam);
            sim.StunUnit(sim.GetUnit("e"), 1.0f, null);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, ruin, "e") : n == 2 ? UnitCommand.UseAction(u.Id, slam, "e") : UnitCommand.Wait(u.Id, 5f), 12);
            var ruins = Hits(sim, "ruin");
            var stacks = Ev(sim, EventType.StatusStacks).Select(x => (StatusStacksInfo)x.Payload).Where(s => s.Id == StatusIds.Fracture).Select(s => s.Stacks).DefaultIfEmpty(0).Max();
            Check(ruins.Count >= 3 && ruins.Count <= 7, "Ruin: follows itself up while the target is stunned, then stops (" + ruins.Count + " hits in a 1s stun)");
            Check(stacks == ruins.Count, "Ruin: FRACTURE x" + stacks + ", one per hit");
            var slamHit = Hits(sim, "slam_test").FirstOrDefault();
            float want = 20f * (1f + 0.1f * stacks);
            Check(slamHit.ActionId != null && Math.Abs(slamHit.Amount - want) < 0.6f, "Ruin: a Heavy hit takes +10% per FRACTURE (" + slamHit.Amount.ToString("0.0") + ", want " + want.ToString("0.0") + ")");
            Check(!sim.GetUnit("e").HasStatus(StatusIds.Fracture), "Ruin: the Heavy hit spends FRACTURE");
        }

        // --- Mindscorching Kinesion: on windup start, one other ability of the user's is burned out for the battle.
        {
            var mind = PassAbility("mindscorching_kinesion", "mindscorch", 3f, 0.3f, 0.7f, 75f, 1f, heavy: true);
            var sim = PassBattle(12, 2f, 5000f, null, mind);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, mind, "e") : UnitCommand.Wait(u.Id, 3f), 4);
            var f = sim.GetUnit("f");
            var scorched = f.GetStatus(StatusIds.Mindscorched);
            string why = null;
            Check(scorched != null && scorched.ForbidsActions.Count == 1, "Mindscorch: one ability burned (" + (scorched != null ? string.Join(",", scorched.ForbidsActions) : "none") + ")");
            Check(scorched != null && !scorched.ForbidsActions.Contains("mindscorching_kinesion") && !scorched.ForbidsActions.Contains(f.BasicAttackId ?? "?"),
                "Mindscorch: never itself or the basic attack");
            var burned = scorched != null ? f.Actions.First(a => a.Id == scorched.ForbidsActions[0]) : null;
            Check(burned != null && !sim.CanAfford(f, burned, out why), "Mindscorch: the burned ability can't be used (" + why + ")");
            Check(Hits(sim, "mindscorching_kinesion").Any(d => Math.Abs(d.Amount - 75f) < 0.5f), "Mindscorch: 75 damage");
        }

        // --- Sparks: granted, then one fires per 5 damage the holder deals; a Heavy hit sends all that are left.
        {
            var orb = PassAbility("spark_orb", "basic_attack", 40f, 0f, 0f, 5f, 0.1f);
            orb.IsRanged = true; orb.Targeting = TargetType.Enemy;
            orb.ProjectileSpeed = 2f; orb.ProjectileAcceleration = 90f; orb.ProjectileMaxSpeed = 45f; orb.ProjectileLifetime = 5f;
            var scatter = PassAbility("scattersparks", "grant_sparks", 11f, 0.3f, 0.3f, 0f);
            scatter.Targeting = TargetType.Self; scatter.LinkedAction = orb;
            var jab = PassAbility("jab_test", "basic_attack", 1.5f, 0.1f, 0.1f, 10f);
            var smash = PassAbility("smash_test", "basic_attack", 1.5f, 0.1f, 0.1f, 1f, heavy: true);
            var sim = PassBattle(13, 1.2f, 5000f, null, scatter, jab, smash);
            int n = 0;
            Run(sim, u => n++ == 0 ? UnitCommand.UseAction(u.Id, scatter, u.Id) : n == 2 ? UnitCommand.UseAction(u.Id, jab, "e") : n == 3 ? UnitCommand.UseAction(u.Id, smash, "e") : UnitCommand.Wait(u.Id, 3f), 12);
            var granted = Ev(sim, EventType.StatusStacks).Select(x => (StatusStacksInfo)x.Payload).Where(s => s.Id == StatusIds.Sparks).Select(s => s.Stacks).DefaultIfEmpty(0).Max();
            var orbHits = Hits(sim, "spark_orb");
            Check(granted == 5, "Sparks: Scattersparks grants 5 (" + granted + ")");
            Check(orbHits.Count == 5 && orbHits.All(d => Math.Abs(d.Amount - 5f) < 0.01f), "Sparks: 10 damage fires two, the Heavy hit the other three; all five land for 5 (" + orbHits.Count + ")");
            Check(!sim.GetUnit("f").HasStatus(StatusIds.Sparks), "Sparks: none left");
        }

        // --- Peer Across The Cosmos: while PEERING only its own abilities (and Focus) can be used; damage ends it.
        {
            var scry = PassAbility("scry", "area_status", 30f, 0.75f, 0.75f, 0f);
            scry.RequiredStatus = StatusIds.Peering; scry.Targeting = TargetType.Position;
            var peer = PassAbility("peer_across_the_cosmos", "self_buff", 0f, 0.2f, 1f, 0f);
            peer.Targeting = TargetType.Self;
            peer.SelfStatuses = peer.SelfStatuses ?? new List<StatusSpec>();
            peer.FollowUps = peer.FollowUps ?? new List<ActionDefinition>();
            peer.SelfStatuses.Add(new StatusSpec { Id = StatusIds.Peering, Duration = 5f, Flags = StatusFlags.Rooted | StatusFlags.BreaksOnDamage | StatusFlags.OwnAbilitiesOnly });
            peer.FollowUps.Add(scry);
            var zap = PassAbility("zap_test", "basic_attack", 50f, 0.5f, 9f, 3f);
            bool shot = false;
            var sim = PassBattle(14, 8f, 5000f, new FuncAI((s, u) => s.Now > 2f && !shot ? (shot = true) ? UnitCommand.UseAction(u.Id, zap, "f") : null : UnitCommand.Wait(u.Id, 0.25f)), peer, scry);
            int n = 0;
            bool lockedSeen = false, scryOk = false;
            Run(sim, u =>
            {
                if (n++ == 0) return UnitCommand.UseAction(u.Id, peer, u.Id);
                if (u.HasStatus(StatusIds.Peering) && !lockedSeen)
                {
                    string why;
                    lockedSeen = !sim.CanAfford(u, u.Actions.First(a => a.Id == u.BasicAttackId), out why);
                    scryOk = sim.CanAfford(u, scry, out why);
                }
                return UnitCommand.Wait(u.Id, 0.25f);
            }, 40);
            Check(lockedSeen, "Peer: the basic attack is locked while peering");
            Check(scryOk, "Peer: Scry can be used while peering");
            var ended = Ev(sim, EventType.StatusExpired).FirstOrDefault(x => x.ActorId == "f" && (string)x.Payload == StatusIds.Peering);
            var zapped = Ev(sim, EventType.Damage).FirstOrDefault(x => x.TargetId == "f");
            Check(zapped.Type == EventType.Damage && ended.Type == EventType.StatusExpired && Math.Abs(ended.SimTime - zapped.SimTime) < 1e-3f, "Peer: taking damage ends it");
        }

        // --- Unleashed Impact: x1 uncharged, x4 at full charge.
        {
            float Dealt(float hold)
            {
                var ui = PassAbility("unleashed_impact", "unleashed_impact", 5f, 0f, 0f, 12f, 1.75f, heavy: true);
                ui.IsCharge = true; ui.MaxChargeSeconds = 1.5f; ui.ChargeDamageMultiplier = 4f; ui.Shape = AreaShape.Line; ui.LineWidth = 4f; ui.Targeting = TargetType.Position;
                var sim = PassBattle(15, 3f, 5000f, null, ui);
                int stage = 0; float started = 0f;
                Run(sim, u =>
                {
                    if (stage == 0) { stage = 1; started = sim.Now; return UnitCommand.UseActionAt(u.Id, ui, new Vector3(0f, 0f, 3f)); }
                    if (stage == 1 && u.Phase == UnitPhase.Charging)
                    {
                        if (sim.Now - started < hold) return UnitCommand.ContinueCharge(u.Id, 0.05f);
                        stage = 2; return UnitCommand.ReleaseCharge(u.Id, null, new Vector3(0f, 0f, 3f));
                    }
                    return UnitCommand.Wait(u.Id, 3f);
                }, 80);
                var h = Hits(sim, "unleashed_impact");
                return h.Count > 0 ? h[0].Amount : -1f;
            }
            float low = Dealt(0.05f), full = Dealt(1.6f);
            Check(low >= 12f && low < 15f && Math.Abs(full - 48f) < 1f, "Unleashed Impact: ~12 barely charged, 48 at full charge (" + low.ToString("0.0") + ", " + full.ToString("0.0") + ")");
        }
    }
}
