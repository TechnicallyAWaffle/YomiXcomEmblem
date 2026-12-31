using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// AI styles by id. A style is a BasicEnemyAI subclass that keeps the shared tactics (reacting to incoming attacks,
    /// resting off strain, picking safe spots) and changes what the unit goes for, finding its abilities by role
    /// (AbilityRole), so it plays any kit that has them. A unit picks its style by its AIProfile string. "auto" picks the
    /// style from the unit's abilities (StyleFor), so a
    /// new enemy needs no AI code. Styles keep no memory between decisions, so one instance serves every unit using it.
    /// </summary>
    public static class UnitAIs
    {
        /// <summary>The style that picks a style from the unit's abilities.</summary>
        public const string Auto = "auto";

        private static readonly Dictionary<string, System.Func<IUnitAI>> styles = new Dictionary<string, System.Func<IUnitAI>>
        {
            { "", () => new BasicEnemyAI() },
            { "sniper", () => new SniperAI() },
            { "assassin", () => new AssassinAI() },
            { "skirmisher", () => new SkirmisherAI() },
            { "healer", () => new HealerAI() },
            { "caster", () => new CasterAI() },
            { "brutebeast", () => new BrutebeastAI() },
            { "wraith", () => new WraithAI() },
            { "monarch", () => new MonarchAI() },
            { ObjectiveAI.Style, () => new ObjectiveAI() },
            { StormAI.Style, () => new StormAI() },
            { "zola", () => new ZolaAI() },
            { "primavaeran", () => new PrimavaeranAI() },
            { IdleAI.Style, () => new IdleAI() },
            { "exemplar", () => new ExemplarAI() },
            { SeekStrikeAI.Style, () => new SeekStrikeAI() },
            { "deliverance", () => new DeliveranceAI() },
            { SyneAI.Style, () => new SyneAI() },
            { AlioAI.Style, () => new AlioAI() },
            { RevlAI.Style, () => new RevlAI() },
            { WexAI.Style, () => new WexAI() },
            { HowlerAI.Style, () => new HowlerAI() },
            { MatriarchAI.Style, () => new MatriarchAI() },
            { CommuneAI.Style, () => new CommuneAI() },
            { SapentiaAI.Style, () => new SapentiaAI() },
            { GuardianAI.Style, () => new GuardianAI() },
        };

        /// <summary>The style ids there are (for editors), "" being the basic AI.</summary>
        public static IEnumerable<string> Styles { get { return styles.Keys; } }

        /// <summary>Add a style: 'make' builds one (each battle makes its own: AIRouter).</summary>
        public static void Register(string id, System.Func<IUnitAI> make) { styles[id] = make; }
        public static void Register(string id, IUnitAI ai) { Register(id, () => ai); }

        /// <summary>A new instance of a style (null for an unknown one).</summary>
        public static IUnitAI Create(string id)
        {
            System.Func<IUnitAI> make;
            return styles.TryGetValue(id ?? "", out make) ? make() : null;
        }

        /// <summary>Is 'id' a style ("" and "auto" included)?</summary>
        public static bool Has(string id) { return id == Auto || styles.ContainsKey(id ?? ""); }

        /// <summary>An AI style id no style has (a typo in AIProfile, an AI asset's Style, or SummonAIStyle): reported once; the
        /// unit is played by the basic AI.</summary>
        public static void ReportUnknown(string id)
        {
            CoreLog.ErrorOnce("ai:" + id, "Unknown AI style '" + id + "': played by the basic AI. Check the unit's AIProfile / AI asset, or the summon's SummonAIStyle (Tools > Combat Test > Validate Content).");
        }

        /// <summary>
        /// The style for a unit's kit (style "auto"), from its abilities' roles: a leader's call (Signal) plays the pack (howler); projectile volleys or a reel the matriarch; a charged or channeled heal plays the healer; a snipe
        /// and a mark the sniper; a rush the brutebeast; a chain attack the skirmisher; an opener or a blink with a melee
        /// strike the assassin; a ranged unit with an area blast the caster; anything else the basic AI ("").
        /// </summary>
        public static string StyleFor(Unit unit)
        {
            if (AbilityRoles.Any(unit, AbilityRole.Signal)) return HowlerAI.Style;   // a pack with a leader's call
            if (AbilityRoles.Any(unit, AbilityRole.Volley) || AbilityRoles.Any(unit, AbilityRole.Reel)) return MatriarchAI.Style;
            if (AbilityRoles.Any(unit, AbilityRole.Heal, a => a.IsCharge || a.BehaviorId == "soul_link_heal")) return "healer";
            if (AbilityRoles.Any(unit, AbilityRole.Snipe) && AbilityRoles.Any(unit, AbilityRole.Mark)) return "sniper";
            if (AbilityRoles.Any(unit, AbilityRole.Rush)) return "brutebeast";
            if (AbilityRoles.Any(unit, AbilityRole.Chain, a => !a.IsRanged)) return "skirmisher";
            bool melee = AbilityRoles.Any(unit, AbilityRole.Strike, a => !a.IsRanged);
            if (AbilityRoles.Any(unit, AbilityRole.Opener) || (melee && AbilityRoles.Any(unit, AbilityRole.Gapcloser))) return "assassin";
            if (AbilityRoles.Any(unit, AbilityRole.AreaBlast) && unit.Actions.Exists(a => a != null && a.Targeting == TargetType.Enemy && a.IsRanged)) return "caster";
            return "";
        }
    }

    /// <summary>
    /// The default enemy AI: each unit is played by its AIProfile style ("auto" picks one from its abilities), else
    /// BasicEnemyAI. Each router (one per battle: a fork makes a fresh one) makes its own instance of each style, so no
    /// battle shares an AI with another; AIs keep their state in the battle (BattleSimulation.Memory).
    /// </summary>
    public class AIRouter : IUnitAI, IDropPreference, IHazardEvader
    {
        public UnitCommand Evade(BattleSimulation sim, Unit unit)
        {
            var evader = For(unit) as IHazardEvader;
            return evader != null ? evader.Evade(sim, unit) : null;
        }

        public Unit DropNear(BattleSimulation sim, Unit unit)
        {
            var pref = For(unit) as IDropPreference;
            return pref != null ? pref.DropNear(sim, unit) : sim.Reinforcements.DefaultDropTarget(unit);
        }

        private readonly BasicEnemyAI fallback = new BasicEnemyAI();
        private readonly Dictionary<string, IUnitAI> byStyle = new Dictionary<string, IUnitAI>();   // this battle's instances

        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            return For(unit).Decide(sim, unit);
        }

        /// <summary>The AI playing 'unit'.</summary>
        public IUnitAI For(Unit unit)
        {
            string id = unit.AIProfile == UnitAIs.Auto ? UnitAIs.StyleFor(unit) : unit.AIProfile;
            if (string.IsNullOrEmpty(id)) return fallback;
            IUnitAI ai;
            if (!byStyle.TryGetValue(id, out ai))
            {
                ai = UnitAIs.Create(id);
                if (ai == null) UnitAIs.ReportUnknown(id);
                var styled = ai as BasicEnemyAI;
                if (styled != null) styled.StyleId = id;   // whose AI Style assets apply to it (BasicEnemyAI.W)
                byStyle[id] = ai;
            }
            return ai ?? fallback;
        }
    }

    /// <summary>The base the hand-scripted styles (bosses and kits) build on: BasicEnemyAI's options and helpers, plus Basic.</summary>
    public abstract class ProfileAI : BasicEnemyAI
    {
        /// <summary>The cases every profile hands to BasicEnemyAI: charging, holding someone, up in the air, no one to fight.</summary>
        protected bool Basic(BattleSimulation sim, Unit unit)
        {
            return unit.Phase == UnitPhase.Charging || unit.Grapple != null || unit.IsHeldAloft || sim.NearestEnemy(unit) == null;
        }
    }

    // The generic styles: BasicEnemyAI played by a set of weights (AIWeights), its role switches on. An AI Style asset for the
    // style replaces these numbers for the units that pick it; "Reset To Style Defaults" on the asset copies them.

    /// <summary>
    /// Sniper: keeps its distance (KeepDistance 9: backs off brawlers by its quickest shot to a spot that still has a shot),
    /// marks a target with its Mark ability, then Snipes marked targets; never an unmarked one (MarkThenSnipe). With no mark up
    /// it takes plain shots.
    /// </summary>
    public class SniperAI : BasicEnemyAI
    {
        public SniperAI() { Defaults.KeepDistance = 9f; Defaults.ApproachShare = 0.6f; Defaults.MarkThenSnipe = true; }
    }

    /// <summary>
    /// Assassin: hunts, going for ranged units first (RangedTargetBonus 12). It walks in, saving its strain for the fight: it
    /// only Dashes once one dash puts its prey in Strike reach, and never past DashStrainCeiling; its Gapcloser takes it
    /// beside a prey beyond a dash. It opens with its Opener when it can, then Strikes. At high strain it breaks off: its
    /// Escape to the safest spot it can reach if it is threatened, then rests (Focus) like everyone (Hunts).
    /// </summary>
    public class AssassinAI : BasicEnemyAI
    {
        public AssassinAI() { Defaults.Hunts = true; Defaults.RangedTargetBonus = 12f; Defaults.HurtTargetWeight = 4f; Defaults.DashStrainCeiling = 0.35f; }
    }

    /// <summary>
    /// Skirmisher: dives straight at the nearest enemy and keeps its Chain ability going, with Strike as the fallback
    /// (DivesIn). An attack winding up on it is met with its Dodge Buff (timed so the dodge is up when it lands), or
    /// Block/Dash as usual. At high strain it backs off to rest.
    /// </summary>
    public class SkirmisherAI : BasicEnemyAI
    {
        public SkirmisherAI() { Defaults.DivesIn = true; Defaults.DodgeBuffReactions = true; Defaults.HurtTargetWeight = 0f; Defaults.ComboBonus = 0f; }
    }

    /// <summary>
    /// Healer: keeps near its allies and away from enemies (KeepDistance 7). Someone hurt in reach: it charges its charged Heal
    /// to full and heals whoever is worst off, releasing early only in danger. Pressed, it Peels the nearest enemy or runs; a
    /// channeled Heal goes to hurt allies, those it hasn't linked first (Supports).
    /// </summary>
    public class HealerAI : BasicEnemyAI
    {
        public HealerAI() { Defaults.KeepDistance = 7f; Defaults.Supports = true; }
    }

    /// <summary>
    /// Caster: a shooter that drops its Area Blast where it will catch the most enemies: someone who can't step out before it
    /// lands counts in full, anyone else for half; it casts for one such target or two of the others (AreaBlasts).
    /// </summary>
    public class CasterAI : BasicEnemyAI
    {
        public CasterAI() { Defaults.AreaBlasts = true; }
    }

    /// <summary>
    /// Brutebeast: a brawler that Rushes when the rush would pin someone against a wall (PinCharges), and takes its Combo
    /// follow-up only inside the stun of the target it just hit (ComboFollowUps); otherwise the follow-up is left alone.
    /// </summary>
    public class BrutebeastAI : BasicEnemyAI
    {
        public BrutebeastAI() { Defaults.ComboFollowUps = true; Defaults.PinCharges = true; }
    }

    /// <summary>
    /// The simplest fighter (AIProfile "seek_strike"): it goes for the nearest enemy and uses its basic attack on it, walking
    /// in while out of reach. No guarding, dodging or resting. Recollections of Self's Wraiths play this way on the squad's side.
    /// </summary>
    public class SeekStrikeAI : IUnitAI
    {
        public const string Style = "seek_strike";

        public UnitCommand Decide(BattleSimulation sim, Unit unit) { return DecideWith(sim, unit, unit.Actions.Find(a => a != null && a.Id == unit.BasicAttackId)); }

        /// <summary>The same, with 'strike' as its basic attack (null: it stands idle).</summary>
        public UnitCommand DecideWith(BattleSimulation sim, Unit unit, ActionDefinition strike)
        {
            if (unit.Phase == UnitPhase.Charging) return UnitCommand.ReleaseCharge(unit.Id, null, unit.Position);
            if (unit.Grapple != null) return UnitCommand.ReleaseGrapple(unit.Id);
            var target = sim.NearestEnemy(unit);
            if (target == null || strike == null) return UnitCommand.Idle(unit.Id, 0.5f);
            string why;
            if (sim.CanUse(unit, strike, target, out why)) return UnitCommand.UseAction(unit.Id, strike, target.Id);
            if (!sim.CanAfford(unit, strike, out why)) return UnitCommand.Idle(unit.Id, 0.25f);
            return UnitCommand.UseActionWhenInRange(unit.Id, strike, target.Id);   // walks in and strikes
        }
    }

    /// <summary>
    /// MADNESS (StatusFlags.Maddened), on any unit of any side: its basic attack, again and again, at the nearest enemy
    /// (SeekStrikeAI's way: in reach it strikes, otherwise it walks in). A unit with no basic attack of its own uses the one
    /// the status lends it while it lasts (the Madness ability's LinkedAction: Wild Swing), which never joins its loadout.
    /// </summary>
    public class MaddenedAI : IUnitAI
    {
        private readonly SeekStrikeAI strike = new SeekStrikeAI();

        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (unit.IsMakina) return DecideMakina(sim, unit);
            var basic = unit.Actions.Find(a => a != null && a.Id == unit.BasicAttackId);
            if (basic == null)
            {
                var madness = unit.Statuses.Find(s => s.Has(StatusFlags.Maddened));
                basic = madness != null ? madness.LinkedAction : null;
            }
            return strike.DecideWith(sim, unit, basic);
        }

        /// <summary>
        /// A Maddened Makina: it has no basic attack and can't walk, so its main ability stands in for one (MainAbility):
        /// used again and again at the nearest enemy when it can (a point-aimed one at that enemy, or as far toward it as its
        /// range reaches), else it waits for it.
        /// </summary>
        private static UnitCommand DecideMakina(BattleSimulation sim, Unit unit)
        {
            var main = MainAbility(unit);
            var target = sim.NearestEnemy(unit);
            if (main == null || target == null) return UnitCommand.Idle(unit.Id, 0.5f);
            string why;
            if (!sim.CanAfford(unit, main, out why)) return UnitCommand.Idle(unit.Id, 0.25f);
            if (main.Targeting == TargetType.Position)
            {
                Vector3 d = target.Position - unit.Position; d.y = 0f;
                float range = unit.RangeOf(main);
                Vector3 aim = main.Shape == AreaShape.Line || d.magnitude <= range ? target.Position : unit.Position + d.normalized * range;
                return UnitCommand.UseActionAt(unit.Id, main, aim);
            }
            if (main.Targeting == TargetType.Self || main.Targeting == TargetType.None) return UnitCommand.UseAction(unit.Id, main, unit.Id);
            return sim.CanUse(unit, main, target, out why) ? UnitCommand.UseAction(unit.Id, main, target.Id) : UnitCommand.Idle(unit.Id, 0.25f);
        }

        /// <summary>A Makina's main ability: the one of its abilities (always-on ones aside) that deals the most damage, or
        /// its only one if none does.</summary>
        public static ActionDefinition MainAbility(Unit unit)
        {
            ActionDefinition best = null, any = null;
            foreach (var a in unit.Actions)
            {
                if (a == null || a.InnatePassive) continue;
                if (any == null) any = a;
                if (unit.ActionStat(a, ActionStat.Damage) > 0f && (best == null || unit.ActionStat(a, ActionStat.Damage) > unit.ActionStat(best, ActionStat.Damage))) best = a;
            }
            return best ?? any;
        }
    }

    /// <summary>
    /// Does nothing: stands where it is (a training dummy, AIProfile "idle"). Also what a scripted battle hands its enemies while
    /// they are held back (TutorialRunner).
    /// </summary>
    public class IdleAI : IUnitAI
    {
        public const string Style = "idle";
        public float Seconds = 0.5f;

        public UnitCommand Decide(BattleSimulation sim, Unit unit)
        {
            if (unit.Phase == UnitPhase.Charging) return UnitCommand.ReleaseCharge(unit.Id, null, unit.Position);
            if (unit.Grapple != null) return UnitCommand.ReleaseGrapple(unit.Id);
            return UnitCommand.Idle(unit.Id, Seconds);
        }
    }
}
