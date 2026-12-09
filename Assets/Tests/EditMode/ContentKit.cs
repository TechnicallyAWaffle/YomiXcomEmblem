using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;

namespace TacticsGame.ContentTests
{
    /// <summary>
    /// What the content tests share: the real assets (loaded from the project, never made in code) and short battles run
    /// on them without a scene (flat ground, straight-line paths, the project's BattleTuning rules).
    /// </summary>
    public static class ContentKit
    {
        /// <summary>Every asset of type T in the project, by path (a stable order for test names).</summary>
        public static List<T> All<T>() where T : UnityEngine.Object
        {
            return AssetDatabase.FindAssets("t:" + typeof(T).Name)
                .Select(AssetDatabase.GUIDToAssetPath).OrderBy(p => p, StringComparer.Ordinal)
                .Select(AssetDatabase.LoadAssetAtPath<T>).Where(x => x != null).Distinct().ToList();
        }

        public static string Describe(UnityEngine.Object o) { return o == null ? "(none)" : o.name + " (" + AssetDatabase.GetAssetPath(o) + ")"; }

        public static ContentCatalog Catalog { get { return Resources.Load<ContentCatalog>(ContentCatalog.ResourceName); } }

        /// <summary>The player classes the campaigns offer, each once.</summary>
        public static List<UnitDefinition> Classes()
        {
            return All<CampaignDefinition>().SelectMany(c => c.Classes).Where(u => u != null).Distinct().ToList();
        }

        /// <summary>The progression config the campaigns use (the first that has one).</summary>
        public static ProgressionConfig Progression()
        {
            return All<CampaignDefinition>().Select(c => c.Progression).FirstOrDefault(p => p != null);
        }

        /// <summary>Everything a class fights with: its abilities, then its basic attack, Block and Dash.</summary>
        public static List<ActionDefinition> Kit(UnitDefinition def)
        {
            var list = def.Actions.Where(a => a != null).ToList();
            foreach (var a in new[] { def.BasicAttack, def.Universal, def.Dash, def.Vault }) if (a != null && !list.Contains(a)) list.Add(a);
            return list;
        }

        public static BattleSimulation NewBattle(BattleState state, int seed, IUnitAI enemyAI = null)
        {
            var tuning = Resources.Load<BattleTuning>(BattleTuning.ResourceName);
            return new BattleSimulation(state, seed, enemyAI: enemyAI, rules: tuning != null ? tuning.Rules : null);
        }

        /// <summary>Plays the enemy side by waiting: a target that stands still.</summary>
        public class Idle : IUnitAI
        {
            public UnitCommand Decide(BattleSimulation sim, Unit unit) { return UnitCommand.Wait(unit.Id, 0.5f); }
        }

        /// <summary>A unit of 'def' with its health raised so a battle doesn't end on it (with Idle playing the enemies, a
        /// target that only stands there).</summary>
        public static Unit Dummy(UnitDefinition def, string id, Team team, Vector3 at)
        {
            var u = Unit.FromDefinition(def, id, team, at);
            u.MaxHealth = u.Health = 100000f;
            return u;
        }

        /// <summary>
        /// How a player unit uses 'a' now, by its targeting: on 'foe', on itself, on 'ally', or at the foe's position.
        /// </summary>
        public static UnitCommand Use(Unit u, ActionDefinition a, Unit foe, Unit ally)
        {
            var first = TargetOf(u, a, foe, ally);
            if (first != null && ActionBehaviors.Get(a.BehaviorId).PicksSecondUnit(a))   // Supersede, Theory Of Displacement: the other of the two
                return UnitCommand.UseActionOnTwo(u.Id, a, first.Id, (first == foe ? ally : foe).Id);
            switch (a.Targeting)
            {
                case TargetType.Enemy: return UnitCommand.UseActionWhenInRange(u.Id, a, foe.Id);
                case TargetType.Ally:
                case TargetType.AnyUnit: return UnitCommand.UseAction(u.Id, a, first.Id);
                case TargetType.Position:
                {
                    // Toward the foe, as far as it reaches.
                    float range = u.ActionStat(a, ActionStat.Range);
                    var to = foe.Position - u.Position; to.y = 0f;
                    var at = range > 0f && to.magnitude > range * 0.9f ? u.Position + to.normalized * range * 0.9f : foe.Position;
                    return UnitCommand.UseActionAt(u.Id, a, at);
                }
                default: return UnitCommand.UseAction(u.Id, a, u.Id);
            }
        }

        /// <summary>
        /// What 'a' needs before 'u' can use it, applied in the new battle before it runs: its required status (on the
        /// target when it must be there), and the Diverged form for a Diverged-only ability.
        /// </summary>
        public static void Prepare(BattleSimulation sim, Unit u, ActionDefinition a, Unit foe, Unit ally)
        {
            var needs = a.RequiredStatuses();
            if (needs.Length > 0)
            {
                var on = a.RequiredStatusOnTarget ? (TargetOf(u, a, foe, ally) ?? foe) : u;
                sim.ApplyStatus(on, new StatusEffect { Id = needs[0], ExpiresAt = 1000f }, u);
            }
            if (a.Form == FormLock.Diverged && !u.HasStatus(StatusIds.Diverged))
            {
                // As NEUROSIS leaves it: the Diverged status and abilities, with Strain for the form to drain (at none it regresses).
                sim.ApplyStatus(u, new StatusEffect { Id = StatusIds.Diverged, ExpiresAt = 1000f }, u);
                ForsakenRules.SetForm(sim, u, true);
                u.Strain = u.MaxStrain * 0.6f;
            }
            System.Action<BattleSimulation, Unit, Unit, Unit> setUp;
            if (SetUps.TryGetValue(a.BehaviorId, out setUp)) setUp(sim, u, foe, ally);
        }

        /// <summary>What an ability with this behavior needs that its definition doesn't say (BehaviorId -> set-up on the
        /// user, the foe and the ally): the rule its behavior's Unusable checks.</summary>
        private static readonly Dictionary<string, System.Action<BattleSimulation, Unit, Unit, Unit>> SetUps = new Dictionary<string, System.Action<BattleSimulation, Unit, Unit, Unit>>
        {
            { "carved_into_memory", (sim, u, foe, ally) => Passives.MarkNemesis(sim, u, foe) },   // strikes the NEMESIS
            { "dictation", (sim, u, foe, ally) => ally.IsMakina = true },                          // only on the squad's own Makina
        };

        /// <summary>The unit 'a' is aimed at by Use (null: itself or a point).</summary>
        public static Unit TargetOf(Unit u, ActionDefinition a, Unit foe, Unit ally)
        {
            switch (a.Targeting)
            {
                case TargetType.Enemy: return foe;
                case TargetType.Ally: return ally ?? u;
                case TargetType.AnyUnit: return ally ?? foe;
                case TargetType.Self:
                case TargetType.None: return u;
                default: return null;
            }
        }

        /// <summary>How many times 'actorId' started ability 'actionId' in the battle so far.</summary>
        public static int Starts(BattleSimulation sim, string actorId, string actionId)
        {
            return sim.Timeline.Events.Count(e => e.Type == TacticsGame.Core.EventType.ActionStarted && e.ActorId == actorId
                                                  && e.Payload is ActionStartedInfo && ((ActionStartedInfo)e.Payload).ActionId == actionId);
        }

        /// <summary>
        /// Run the battle until 'until' seconds or its end. Each player decision goes to 'decide' (null, or it returns null:
        /// the unit is played by an AIRouter, as the enemies are); dodges, redirects and charges get the default answer.
        /// Fails the test if the battle stops moving: many decisions in a row with no time passing.
        /// </summary>
        public static void Run(BattleSimulation sim, float until, Func<Unit, DecisionRequest, UnitCommand> decide = null)
        {
            var playerAI = new AIRouter();
            float lastNow = -1f; int still = 0;
            for (int i = 0; i < 100000 && sim.Now < until && sim.Outcome == BattleOutcome.InProgress; i++)
            {
                var seg = sim.RunUntilDecision(Mathf.Max(0.01f, until - sim.Now));
                if (seg.End != SegmentEnd.DecisionNeeded) continue;
                if (sim.Now > lastNow + 1e-4f) { lastNow = sim.Now; still = 0; }
                else if (++still > 500) Assert.Fail("The battle is stuck at " + sim.Now.ToString("0.00") + "s: " + seg.Decisions.Count + " decision(s) asked again and again ("
                                                    + string.Join(", ", seg.Decisions.Select(d => d.Kind + " " + d.UnitId + (d.Reason != null ? ": " + d.Reason : ""))) + ").");
                foreach (var d in seg.Decisions)
                {
                    var unit = sim.GetUnit(d.UnitId);
                    if (d.Kind == DecisionKind.DodgeDash) { sim.SubmitDodgeDash(d.UnitId, 0); continue; }
                    if (d.Kind == DecisionKind.Redirect) { sim.SubmitCommand(sim.AutoRedirect(unit)); continue; }
                    UnitCommand cmd = null;
                    if (decide != null && d.Kind == DecisionKind.Action) cmd = decide(unit, d);
                    if (cmd == null && still < 50) cmd = playerAI.Decide(sim, unit);   // an AI asked again and again without time passing: wait instead
                    if (cmd == null && d.Kind == DecisionKind.Charge)
                    {
                        var foe = sim.NearestEnemy(unit);
                        cmd = UnitCommand.ReleaseCharge(unit.Id, foe != null ? foe.Id : null, foe != null ? foe.Position : unit.Position);
                    }
                    sim.SubmitCommand(cmd ?? UnitCommand.Wait(unit.Id, 0.3f));
                }
            }
        }
    }
}
