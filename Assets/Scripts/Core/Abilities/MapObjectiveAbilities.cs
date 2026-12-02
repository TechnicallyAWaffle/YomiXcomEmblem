using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// BROKEN ASCENSION (broken_ascension): cast for the Fifth Notion's carrier (BattleSimulation.BeginBrokenAscension), UNSTOPPABLE through
    /// its windup (SelfStatusesDuringWindup). As it lands its user's maximum health rises by 'max_health' (healing that much)
    /// and its maximum strain by 'max_strain'; its SelfStatuses (the lasting speed and cooldown boons) go on for the battle.
    /// </summary>
    public class BrokenAscensionBehavior : ActionBehavior
    {
        /// <summary>The lasting status (its SelfStatuses' id), and the mark that the maxima were already raised.</summary>
        public const string StatusId = "broken_ascension";

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get { yield return new BehaviorParam("max_health", 150f); yield return new BehaviorParam("max_strain", 100f); }
        }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("max_health_bonus", Param(tip.Def, "max_health"));
            tip.Stat("max_strain_bonus", Param(tip.Def, "max_strain"));
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            if (a.Actor.SpentOnce.Contains(StatusId)) return;
            a.Actor.SpentOnce.Add(StatusId);
            sim.GrowMaxima(a.Actor, Param(a.Definition, "max_health"), Param(a.Definition, "max_strain"));
        }
    }

    /// <summary>
    /// PURGE MINDS (purge_minds): a pulse over the whole map as it lands. Every unit of the other main side (the squad while
    /// its user is an enemy; the enemies once it has gone over; never neutral ones) is stunned: 'max_stun' within 'near'
    /// metres of the user, 'min_stun' from 'far' on, and in proportion in between.
    /// </summary>
    public class PurgeMindsBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters
        {
            get
            {
                yield return new BehaviorParam("min_stun", 0.5f);
                yield return new BehaviorParam("max_stun", 2f);
                yield return new BehaviorParam("near", 5f);
                yield return new BehaviorParam("far", 20f);
            }
        }

        public override void Describe(AbilityTip tip)
        {
            tip.Stat("max_stun", Param(tip.Def, "max_stun"));
            tip.Stat("max_stun_within", Param(tip.Def, "near"));
            tip.Stat("min_stun", Param(tip.Def, "min_stun"));
            tip.Stat("min_stun_beyond", Param(tip.Def, "far"));
        }

        /// <summary>The stun 'distance' metres from the user.</summary>
        public float StunAt(ActionDefinition def, float distance)
        {
            float t = Mathf.InverseLerp(Param(def, "near"), Param(def, "far"), distance);
            return Mathf.Lerp(Param(def, "max_stun"), Param(def, "min_stun"), t);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            sim.EmitFx(actor, null, "purge_minds", a.Definition, actor.Position, Param(a.Definition, "far"));
            foreach (var o in sim.State.Units.ToArray())
            {
                if (!o.IsAlive || o == actor || o.Team == actor.Team || o.Team == Team.Rogue) continue;
                Vector3 d = o.Position - actor.Position; d.y = 0f;
                sim.StunUnit(o, StunAt(a.Definition, d.magnitude), actor);
            }
        }
    }

    /// <summary>
    /// Overwrite (overwrite): what the squad's units have near an Obliterator (its UnitDefinition.ProximityAction). Used, it
    /// goes on the nearest one in reach by itself and channels, raising that unit's strain 'strain_per_second' a second
    /// (for ChannelSeconds at most) until it goes over to the user's side (MaxStrainRule.ChangeSides) or is gone.
    /// </summary>
    public class OverwriteBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("strain_per_second", 20f); } }

        public override void Describe(AbilityTip tip) { tip.Stat("strain_per_second", Param(tip.Def, "strain_per_second")); }

        public override bool CanStart(BattleSimulation sim, Unit actor, UnitCommand cmd, out string reason)
        {
            reason = sim.ProximitySource(actor, cmd.Action) == null ? "nothing to overwrite in reach" : null;
            return reason == null;
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var target = sim.ProximitySource(a.Actor, a.Definition);
            a.TargetUnitId = target != null ? target.Id : null;   // the channel works on it (and its beam is drawn to it)
        }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            var target = sim.GetUnit(a.TargetUnitId);
            if (target == null || !target.IsAlive || target.Team == a.Actor.Team) return false;   // gone over (or gone): done
            sim.AddStrain(target, Param(a.Definition, "strain_per_second") * BattleSimulation.TickLength);
            return true;
        }
    }

    /// <summary>
    /// ANAMNESIS (anamnesis): Convergence's last stand (its UnitDefinition.LastStandAction), cast instead of dying, UNKILLABLE
    /// through the windup. Then its SelfStatuses (a shield) go on and it channels, bringing in one of its SummonUnit (a
    /// Wraith) beside it on the enemies' side every 'spawn_every' seconds. When the channel ends, however it ends, it dies.
    /// </summary>
    public class AnamnesisBehavior : ActionBehavior
    {
        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("spawn_every", 0.5f); } }

        public override void Describe(AbilityTip tip) { tip.Stat("interval", Param(tip.Def, "spawn_every")); }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { a.NextStepAt = sim.Now; }

        public override bool OnChannelTick(BattleSimulation sim, ActionInstance a)
        {
            if (a.Definition.SummonUnit == null || sim.Now + 1e-4f < a.NextStepAt) return true;
            a.NextStepAt = sim.Now + Mathf.Max(BattleSimulation.TickLength, Param(a.Definition, "spawn_every"));
            float ang = sim.RandomValue() * Mathf.PI * 2f;
            sim.SpawnUnit(a.Definition.SummonUnit, Team.Enemy, a.Actor.Position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * 2f, a.Actor);
            return true;
        }

        public override void OnChannelEnd(BattleSimulation sim, ActionInstance a, bool broken) { sim.EndLastStand(a.Actor); }
    }

    /// <summary>
    /// The wander AI ("wander": Convergence): it walks to a random spot within its UnitDefinition.WanderRadius of the map's
    /// centre, stands a random while, and goes again. Outside that circle, it heads back in first.
    /// </summary>
    public class WanderAI : IUnitAI
    {
        public const string Style = "wander";

        private class Book { public readonly HashSet<string> Walked = new HashSet<string>(); }

        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            var book = sim.Memory<Book>();
            float radius = unit.Definition != null ? unit.Definition.WanderRadius : 30f;
            Vector3 centre = sim.MapCentre;
            Vector3 off = unit.Position - centre; off.y = 0f;
            if (off.magnitude > radius)
            {
                book.Walked.Add(unit.Id);
                return UnitCommand.MoveTo(unit.Id, centre + off.normalized * (radius * 0.8f));
            }
            if (book.Walked.Remove(unit.Id)) return UnitCommand.Idle(unit.Id, 1f + sim.RandomValue() * 3f);
            float ang = sim.RandomValue() * Mathf.PI * 2f, dist = Mathf.Sqrt(sim.RandomValue()) * radius;
            book.Walked.Add(unit.Id);
            return UnitCommand.MoveTo(unit.Id, centre + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist);
        }
    }

    /// <summary>
    /// The Fifth Notion objective's condition ("fifth_notion"): 'strike_after' (3) seconds in, a beam strikes one of the
    /// mission's enemies of the carrier's kind (its ObjectiveEntry.Carrier) and BROKEN ASCENSION (the objective's first
    /// ability) is cast for it; each death of one it was cast for brings Temperance 'hasten' (15) seconds sooner and passes
    /// it to the killer (BattleSimulation.StartFifthNotion).
    /// </summary>
    public class FifthNotionRule : IMissionRule
    {
        public const string Id = "fifth_notion";

        public void Begin(BattleSimulation sim, EncounterSpec spec, MissionRule rule)
        {
            foreach (var o in spec.Objectives)
            {
                if (o == null || o.Unit == null || o.Carrier == null || o.Unit.Actions == null || o.Unit.Actions.Count == 0) continue;
                sim.StartFifthNotion(o.Carrier, o.Unit.Actions[0], rule.Param("strike_after", 3f), rule.Param("hasten", 15f));
                return;
            }
        }
    }
}
