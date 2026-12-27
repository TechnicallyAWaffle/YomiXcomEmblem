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
    /// its user is an enemy; the enemies once it has gone over; never neutral ones) is stunned for its StunDuration, wherever
    /// it stands.
    /// </summary>
    public class PurgeMindsBehavior : ActionBehavior
    {
        public const string Id = "purge_minds";

        public override bool RollsToHit(ActionDefinition def) { return false; }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var actor = a.Actor;
            sim.EmitFx(actor, null, Id, a.Definition, actor.Position, (sim.Terrain.AreaMax - sim.Terrain.AreaMin).magnitude * 0.5f);
            float stun = a.Stat(ActionStat.StunDuration);
            foreach (var o in sim.State.Units.ToArray())
                if (o.IsAlive && o != actor && o.Team != actor.Team && o.Team != Team.Rogue) sim.StunUnit(o, stun, actor);
        }
    }

    /// <summary>
    /// Totality (totality): the Totalizer's always-on tether (InnatePassive). Once there is one on the field, it ties itself to an
    /// ally costing at least 'min_cost' points (UnitDefinition.PointCost), at random, for good: the first of its
    /// TargetStatusesOnHit goes on that ally for as long as the Totalizer lives (the status's catalog entry draws the tether).
    /// As the Totalizer falls it comes off, and the others go on in its place (MADNESS, lending the LinkedAction).
    /// </summary>
    public class TotalityBehavior : ActionBehavior
    {
        private const string Tied = "totality";

        public override bool RollsToHit(ActionDefinition def) { return false; }

        public override IEnumerable<BehaviorParam> Parameters { get { yield return new BehaviorParam("min_cost", 4f); } }

        public override void Attach(BattleSimulation sim)
        {
            sim.Triggers.Subscribe(TriggerType.Killed, ctx =>
            {
                var def = ctx.Subject.Actions.Find(a => a != null && ActionBehaviors.Get(a.BehaviorId) == this);
                if (def != null) Sever(sim, ctx.Subject, def);
            });
        }

        public override void OnInnateTick(BattleSimulation sim, Unit owner, ActionDefinition def)
        {
            if (owner.SpentOnce.Contains(Tied) || def.TargetStatusesOnHit.Count == 0) return;
            var picks = sim.State.Units.Where(u => u.IsAlive && u != owner && u.Team == owner.Team && !u.IsMapObjective && u.Definition != null
                                                   && u.Definition.PointCost >= Param(def, "min_cost") && u.GetState<DropState>() == null).ToList();
            if (picks.Count == 0) return;   // none on the field yet: the first that lands
            owner.SpentOnce.Add(Tied);
            var status = def.TargetStatusesOnHit[0].Create(sim.Now, owner.Id);
            status.ExpiresAt = float.MaxValue;
            sim.ApplyStatus(picks[Mathf.Min(picks.Count - 1, (int)(sim.RandomValue() * picks.Count))], status, owner);
        }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects) { }   // never used: always on

        private static void Sever(BattleSimulation sim, Unit owner, ActionDefinition def)
        {
            if (def.TargetStatusesOnHit.Count == 0) return;
            foreach (var u in sim.State.Units.ToArray())
            {
                var tie = u.IsAlive ? u.Statuses.Find(s => s.Id == def.TargetStatusesOnHit[0].Id && s.SourceId == owner.Id) : null;
                if (tie == null) continue;
                sim.RemoveStatus(u, tie);
                for (int i = 1; i < def.TargetStatusesOnHit.Count; i++)
                    sim.ApplyStatus(u, def.TargetStatusesOnHit[i].Create(sim.Now, owner.Id, def.LinkedAction), owner);
            }
        }
    }

    /// <summary>
    /// PURPOSE (purpose): the Martyr's end, cast for it (MartyrRules), UNKILLABLE and UNSTOPPABLE through the windup
    /// (SelfStatusesDuringWindup). It hits every enemy within its AreaRadius, leaves its zone where it stood (the Aura fields,
    /// AuraOutlivesUser) as wide as the blast, and kills its user.
    /// </summary>
    public class PurposeBehavior : AreaAttackBehavior
    {
        public const string Id = "purpose";

        public override ActionSection Sections { get { return base.Sections | ActionSection.Aura; } }
        public override bool ApproachesTarget(ActionDefinition def) { return false; }

        public override void OnResolve(BattleSimulation sim, ActionInstance a, List<SimEffect> effects)
        {
            var def = a.Definition;
            sim.EmitFx(a.Actor, null, Id, def, a.Actor.Position, a.Stat(ActionStat.AreaRadius));
            base.OnResolve(sim, a, effects);
            sim.StartAura(a.Actor, def, def.AuraSeconds * a.Actor.DurationScale(def), false, a.Actor.Position);
            MartyrRules.Spend(sim, a.Actor);
        }
    }

    /// <summary>
    /// The Martyr: one of the enemies, nobody knows which. Killed, it holds at 1 health instead and casts PURPOSE, which
    /// kills it. Left alone it gives itself away RevealAfter seconds in, and CastAfter seconds later casts PURPOSE itself,
    /// RadiusScale times as wide. The views hear of both from the StatusId status (on it from then until it dies) and an
    /// AbilityFx (RevealFx, CollapseFx). MartyrModule attaches it; Start begins it (the mission's MartyrRule).
    /// </summary>
    public static class MartyrRules
    {
        /// <summary>On the Martyr once it is known (hidden from the HUD; it carries PURPOSE's wider radius).</summary>
        public const string StatusId = "martyr";
        public const string RevealFx = "martyr_reveal", CollapseFx = "martyr_collapse";

        private class Book
        {
            public UnitDefinition Kind;
            public ActionDefinition Purpose;
            public float RevealAt, CastAfter, RadiusScale, CastAt = -1f;
            public string UnitId;          // who it is (null: none of its kind on the field yet)
            public bool Casting, Spent;    // PURPOSE has begun; it has landed: nothing holds the Martyr up any more
        }

        /// <summary>One of the enemies of 'kind' (the first on the field, if none is yet) is the Martyr of this battle.</summary>
        public static void Start(BattleSimulation sim, UnitDefinition kind, ActionDefinition purpose, float revealAfter, float castAfter, float radiusScale)
        {
            sim.Recording(BattleCall.Martyr(kind, purpose, revealAfter, castAfter, radiusScale));
            try
            {
                if (kind == null || purpose == null) return;
                var book = sim.Memory<Book>();
                book.Kind = kind; book.Purpose = purpose;
                book.RevealAt = sim.Now + Mathf.Max(0f, revealAfter);
                book.CastAfter = Mathf.Max(0f, castAfter);
                book.RadiusScale = radiusScale;
                if (!sim.State.ExtraActions.Contains(purpose)) sim.State.ExtraActions.Add(purpose);   // for the views
                Pick(sim, book);
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>Is 'u' the Martyr, PURPOSE still to land?</summary>
        public static bool IsMartyr(BattleSimulation sim, Unit u)
        {
            var book = sim.Memory<Book>();
            return u != null && book.UnitId == u.Id && !book.Spent;
        }

        /// <summary>Is 'u' the Martyr, winding PURPOSE up?</summary>
        public static bool IsCasting(BattleSimulation sim, Unit u) { return IsMartyr(sim, u) && sim.Memory<Book>().Casting; }

        /// <summary>PURPOSE is behind 'u' (it landed, or never will): it can die.</summary>
        public static void Spend(BattleSimulation sim, Unit u) { if (IsMartyr(sim, u)) sim.Memory<Book>().Spent = true; }

        /// <summary>A killing blow on 'u': if it is the Martyr, it holds at 1 health and casts PURPOSE.</summary>
        internal static bool Collapse(BattleSimulation sim, Unit u)
        {
            if (!IsMartyr(sim, u)) return false;
            var book = sim.Memory<Book>();
            if (Untold(sim, book)) return false;
            sim.BackToOne(u);
            if (book.Casting) return true;
            Reveal(sim, book, u, CollapseFx, 1f);
            Cast(sim, book, u);
            return true;
        }

        internal static void Tick(BattleSimulation sim)
        {
            var book = sim.Memory<Book>();
            if (book.Kind == null) return;
            if (book.UnitId == null) Pick(sim, book);
            var u = sim.GetUnit(book.UnitId);
            if (u == null || !u.IsAlive) return;
            if (book.Spent) { sim.EndLastStand(u); return; }
            if (sim.IsVoided(u)) return;
            if (book.Casting)
            {
                if (u.ActiveAction == null || u.ActiveAction.Definition != book.Purpose) Cast(sim, book, u);   // whatever broke it off, it casts it again
            }
            else if (book.CastAt < 0f)
            {
                if (sim.Now + 1e-4f < book.RevealAt || Untold(sim, book)) return;
                book.CastAt = sim.Now + book.CastAfter;
                Reveal(sim, book, u, RevealFx, 1f);
            }
            else if (sim.Now + 1e-4f >= book.CastAt)
            {
                Mark(sim, book, u, book.RadiusScale);
                Cast(sim, book, u);
            }
        }

        /// <summary>In a prediction, one that hasn't given itself away yet is an enemy like any other: it isn't told on.</summary>
        private static bool Untold(BattleSimulation sim, Book book) { return sim.NoExecutions && !book.Casting && book.CastAt < 0f; }

        private static void Pick(BattleSimulation sim, Book book)
        {
            var picks = sim.State.Units.Where(u => u.IsAlive && u.Team == Team.Enemy && u.Definition == book.Kind && u.GetState<DropState>() == null).ToList();
            if (picks.Count > 0) book.UnitId = picks[Mathf.Min(picks.Count - 1, (int)(sim.RandomValue() * picks.Count))].Id;
        }

        private static void Reveal(BattleSimulation sim, Book book, Unit u, string fx, float radiusScale)
        {
            Mark(sim, book, u, radiusScale);
            sim.EmitFx(u, null, fx, book.Purpose, u.Position, u.ActionStat(book.Purpose, ActionStat.AreaRadius));
        }

        private static void Mark(BattleSimulation sim, Book book, Unit u, float radiusScale)
        {
            sim.ApplyStatus(u, new StatusEffect
            {
                Id = StatusId, SourceId = u.Id, ExpiresAt = float.MaxValue,
                ActionModifiers = new List<ActionModifier> { new ActionModifier(book.Purpose.Id, ActionStat.AreaRadius, ModOp.Multiply, radiusScale) },
            }, u);
        }

        private static void Cast(BattleSimulation sim, Book book, Unit u)
        {
            book.Casting = true;
            sim.ForceAction(u, book.Purpose, u.Id);
        }
    }

    /// <summary>
    /// The Martyr objective's condition ("martyr"): one of the mission's enemies of the carrier's kind (its
    /// ObjectiveEntry.Carrier) is the Martyr, with PURPOSE (the objective's first ability). It gives itself away
    /// 'reveal_after' (15) seconds in, and 'cast_after' (5) later casts it 'radius_mult' (2) times as wide (MartyrRules).
    /// </summary>
    public class MartyrRule : IMissionRule
    {
        public const string Id = "martyr";

        public void Begin(BattleSimulation sim, EncounterSpec spec, MissionRule rule)
        {
            var o = spec.CarriedObjective(PurposeBehavior.Id);
            if (o != null) MartyrRules.Start(sim, o.Carrier, o.Unit.Actions[0], rule.Param("reveal_after", 15f), rule.Param("cast_after", 5f), rule.Param("radius_mult", 2f));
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
    /// The storm AI ("storm": Convergence): it goes where its storm takes in the most units, of any side (map objectives aside),
    /// within its UnitDefinition.WanderRadius of the map's centre: of the spots that take in as many, the nearest. It looks
    /// again every StepMetres of the way, and stays put where nowhere is better.
    /// </summary>
    public class StormAI : IUnitAI
    {
        public const string Style = "storm";
        private const float StepMetres = 4f, Look = 0.5f;
        private const float Hold = 0.9f;   // it aims to have them this share of the storm's radius in, not on its very edge

        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (unit.Definition == null) return UnitCommand.Idle(unit.Id, Look);
            float leash = unit.Definition.WanderRadius, storm = unit.Definition.StormRadius;
            Vector3 centre = sim.MapCentre, here = unit.Position;
            bool strayed = BattleSimulation.FlatDistance(here, centre) > leash + 0.1f;
            var others = sim.State.Units.Where(u => u != unit && u.IsAlive && !u.IsMapObjective).Select(u => u.Position).ToList();

            int most = strayed ? -1 : Caught(others, here, storm);
            float nearest = 0f;
            Vector3 best = here;
            foreach (var p in Spots(others, storm * Hold, centre, leash))
            {
                int n = Caught(others, p, storm * Hold + 0.01f);
                float d = BattleSimulation.FlatDistance(here, p);
                if (n < most || (n == most && (best == here || d >= nearest))) continue;
                most = n; nearest = d; best = p;
            }
            if (best == here) return UnitCommand.Idle(unit.Id, Look);
            Vector3 way = best - here; way.y = 0f;
            if (way.magnitude > StepMetres) best = here + way.normalized * StepMetres;
            return UnitCommand.MoveTo(unit.Id, sim.Terrain.OnGround(best));
        }

        private static int Caught(List<Vector3> units, Vector3 p, float radius)
        {
            int n = 0;
            foreach (var u in units) if (BattleSimulation.FlatDistance(u, p) <= radius) n++;
            return n;
        }

        /// <summary>Every spot that could take in the most: on each unit, where two of them are both just in reach, and as near to
        /// each as the leash allows. The middle too, for one that strayed.</summary>
        private static IEnumerable<Vector3> Spots(List<Vector3> units, float reach, Vector3 centre, float leash)
        {
            yield return centre;
            for (int i = 0; i < units.Count; i++)
            {
                Vector3 off = units[i] - centre; off.y = 0f;
                yield return off.magnitude <= leash ? units[i] : centre + off.normalized * leash;
                for (int j = i + 1; j < units.Count; j++)
                {
                    Vector3 d = units[j] - units[i]; d.y = 0f;
                    float half = d.magnitude * 0.5f;
                    if (half < 1e-3f || half > reach) continue;
                    Vector3 mid = units[i] + d * 0.5f, side = new Vector3(-d.z, 0f, d.x).normalized * Mathf.Sqrt(reach * reach - half * half);
                    if (BattleSimulation.FlatDistance(mid + side, centre) <= leash) yield return mid + side;
                    if (BattleSimulation.FlatDistance(mid - side, centre) <= leash) yield return mid - side;
                }
            }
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
            var o = spec.CarriedObjective("broken_ascension");
            if (o != null) sim.StartFifthNotion(o.Carrier, o.Unit.Actions[0], rule.Param("strike_after", 3f), rule.Param("hasten", 15f));
        }
    }
}
