using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>The Healers a unit is linked to (SOUL LINK): it regenerates HealPerSecond for each, as long as they live.</summary>
    public class SoulLinkState : ControlState
    {
        public readonly List<string> Healers = new List<string>();
        public float HealPerSecond;
    }

    /// <summary>
    /// Deluge of Creation (soul_link_heal): a channel on an ally that heals it Heal a second, wherever it goes. Run to its end, the
    /// ally is linked to the user: SOUL LINK, link_heal health a second for as long as the user lives. One link per Healer and ally;
    /// links from several Healers add up (the status's stacks).
    /// </summary>
    public class SoulLinkHealBehavior : ActionBehavior
    {
        /// <summary>Seconds between the channel's heals.</summary>
        private const float HealEvery = 0.25f;
        /// <summary>The looks of a link going up and coming down (AbilityFx: from the Healer to the ally).</summary>
        public const string LinkOn = "link_on", LinkOff = "link_off";

        public override ActionSection Sections { get { return base.Sections | ActionSection.Channel | ActionSection.Support; } }
        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("link_heal", 5f); } }
        public override IEnumerable<string> StatusesApplied(ActionDefinition def) { yield return StatusIds.SoulLink; }
        public override AbilityRole DefaultRoles(ActionDefinition def) { return base.DefaultRoles(def) | AbilityRole.Heal; }
        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override void Describe(AbilityTip tip)
        {
            tip.StatOf("heal_per_second", ActionStat.Heal);
            tip.Stat("link_heal", Param(tip.Def, "link_heal"));
        }

        /// <summary>Is 'ally' linked to 'healer'?</summary>
        public static bool Linked(Unit ally, Unit healer)
        {
            var link = ally != null && healer != null ? ally.GetState<SoulLinkState>() : null;
            return link != null && link.Healers.Contains(healer.Id);
        }

        public override void Attach(BattleSimulation sim)
        {
            sim.Hooks.Tick.Add((s, _) =>
            {
                foreach (var u in s.State.Units)
                {
                    var link = u.GetState<SoulLinkState>();
                    if (link == null) continue;
                    bool ended = !u.IsAlive || !u.HasStatus(StatusIds.SoulLink);
                    int before = link.Healers.Count;
                    for (int i = before - 1; i >= 0; i--)
                    {
                        var healer = s.GetUnit(link.Healers[i]);
                        if (!ended && healer != null && healer.IsAlive) continue;
                        link.Healers.RemoveAt(i);
                        s.EmitFx(healer, u, LinkOff, null, u.Position);
                    }
                    if (link.Healers.Count != before) Refresh(s, u, link);
                }
            });
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            a.Steps = target != null && target.IsAlive && sim.InReach(a.Actor, a.Definition, target) ? 1 : 0;
            a.NextStepAt = sim.Now + HealEvery;
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (a.Steps == 0 || target == null || !target.IsAlive) return false;
            while (sim.Now + 1e-4f >= a.NextStepAt)
            {
                sim.HealUnit(target, a.Stat(ActionStat.Heal) * HealEvery, a.Actor);
                a.NextStepAt += HealEvery;
            }
            return true;
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (broken || !a.Actor.IsAlive || target == null || !target.IsAlive || Linked(target, a.Actor)) return;
            var link = target.GetState<SoulLinkState>() ?? target.AddState(new SoulLinkState());
            link.Healers.Add(a.Actor.Id);
            link.HealPerSecond = Param(a.Definition, "link_heal");
            if (!target.HasStatus(StatusIds.SoulLink))
                sim.ApplyStatus(target, new StatusEffect { Id = StatusIds.SoulLink, SourceId = a.Actor.Id, ExpiresAt = float.MaxValue }, a.Actor);
            Refresh(sim, target, link);
            sim.EmitFx(a.Actor, target, LinkOn, a.Definition, target.Position);
        }

        private static void Refresh(BattleSimulation sim, Unit u, SoulLinkState link)
        {
            var status = u.GetStatus(StatusIds.SoulLink);
            if (link.Healers.Count == 0)
            {
                u.RemoveState(link);
                if (status != null) sim.RemoveStatus(u, StatusIds.SoulLink);
                return;
            }
            if (status == null) return;
            status.HealPerSecond = link.HealPerSecond * link.Healers.Count;
            sim.SetStacks(u, status, link.Healers.Count);
        }
    }
}
