using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>How a new member's class abilities are chosen: the tuned starting set, or a random handful.</summary>
    public enum LoadoutStart { Default, Random }

    /// <summary>A class's starting abilities (Default) and how many a Random start gets.</summary>
    [System.Serializable]
    public class ClassStart
    {
        public UnitDefinition Class;
        public List<ActionDefinition> DefaultAbilities = new List<ActionDefinition>();
        [Min(0)] public int RandomCount = 3;
    }

    /// <summary>What a Form ritual does to a stat (ProgressionConfig.Rituals).</summary>
    public enum RitualKind { Raise, Lower, Perpetuate }

    /// <summary>
    /// A Form ritual: Raise or Lower a stat by a share of its base (rolled between MinShare and MaxShare), or Perpetuate it
    /// (back to its base and locked there: no ritual, Etching or upgrade changes it again). It uses GraspCost and raises the
    /// member's max Grasp by GraspBonus.
    /// GrowthPerUse: each earlier use of it in the same upgrade phase adds this much to the share (Amass: +5% more each time).
    /// FirstBattles: for the member's next this-many battles the stat is moved by FirstBattlesShare instead (signed), then by
    /// its share for good (Bind: -25% for the next battle, then +50%).
    /// </summary>
    [System.Serializable]
    public class RitualDefinition
    {
        public string Id = "";
        public string Name = "";
        [Tooltip("{min} and {max}: its smallest and largest change, as a percent of the stat's base (the stat's Effectiveness " +
                 "in); {bonus}: the max Grasp it gives; {cost}: the Grasp it uses; {growth}: GrowthPerUse as a percent; " +
                 "{first}: FirstBattlesShare as a percent (signed); {battles}: FirstBattles.")]
        [TextArea] public string Description = "";
        public RitualKind Kind = RitualKind.Raise;
        [Min(0f)] public float MinShare = 0.1f, MaxShare = 0.3f;
        [Min(0)] public int GraspCost = 20;
        [Min(0)] public int GraspBonus = 0;
        [Tooltip("Raise/Lower: added to the share for each time this ritual was already done in the same upgrade phase (Amass: 0.05).")]
        [Min(0f)] public float GrowthPerUse = 0f;
        [Tooltip("Raise/Lower: for this many of the member's next battles the stat moves by First Battles Share instead (Bind: 1).")]
        [Min(0)] public int FirstBattles = 0;
        [Tooltip("The share (signed: -0.25 lowers it by 25%) the stat moves by during First Battles.")]
        public float FirstBattlesShare = 0f;

        /// <summary>Its Description with the numbers filled in for a stat of 'effectiveness' (FormStat.Effectiveness).</summary>
        public string DescriptionFor(float effectiveness)
        {
            if (string.IsNullOrEmpty(Description)) return "";
            return Description.Replace("{min}", Percent(Mathf.Min(MinShare, MaxShare) * effectiveness))
                              .Replace("{max}", Percent(Mathf.Max(MinShare, MaxShare) * effectiveness))
                              .Replace("{bonus}", GraspBonus.ToString())
                              .Replace("{cost}", GraspCost.ToString())
                              .Replace("{growth}", Percent(GrowthPerUse * effectiveness))
                              .Replace("{first}", (FirstBattlesShare >= 0f ? "+" : "-") + Percent(Mathf.Abs(FirstBattlesShare) * effectiveness))
                              .Replace("{battles}", FirstBattles.ToString());
        }

        private static string Percent(float share) { return (Mathf.Round(share * 1000f) / 10f).ToString("0.#"); }
    }

    /// <summary>A stat Form rituals work on, by name. BaseFloor: the base a share is taken of is at least this (for a stat some
    /// units have none of; 1 for Cooldown Reduction, so a share is that much of every cooldown). Effectiveness: how much of what a ritual rolls this stat really gets.</summary>
    [System.Serializable]
    public class FormStat
    {
        public StatId Stat;
        public string Name = "";
        [Min(0f)] public float BaseFloor = 0f;
        [Tooltip("Multiplies how far each Raise or Lower ritual moves this stat (1 = the share it rolled, 0.5 = half of it). " +
                 "Applies to rituals already done too.")]
        [Min(0f)] public float Effectiveness = 1f;
    }

    /// <summary>
    /// The progression's numbers (edit the asset in the Inspector: Assets/Campaign/Progression): what each class starts
    /// with, and the Grasp economy between missions: Form (stat rituals), Cognition (Etchings), Knowledge (abilities).
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Progression Config")]
    public class ProgressionConfig : ScriptableObject
    {
        [Tooltip("How a new campaign's squad starts unless the player picks otherwise.")]
        public LoadoutStart DefaultStart = LoadoutStart.Default;
        public List<ClassStart> Classes = new List<ClassStart>();

        [Header("Grasp")]
        [Tooltip("Max Grasp a member starts the campaign with.")]
        [Min(0)] public int StartingGrasp = 0;
        [Tooltip("Overburdened (using more Grasp than its max): strain per second in battle, as a share of the Grasp over.")]
        [Min(0f)] public float OverburdenStrainShare = 0.1f;
        [Tooltip("Holding the mouse on an ability or Etching this long destroys it...")]
        [Min(0.1f)] public float DestroyHoldSeconds = 2f;
        [Tooltip("... and lowers max Grasp by this much (the Grasp it used is freed).")]
        [Min(0)] public int DestroyGraspLoss = 10;

        [Header("Knowledge (abilities)")]
        [Tooltip("Abilities offered to learn per upgrade phase, drawn at random from the class's locked ones (0 = all of them).")]
        [Min(0)] public int AbilitiesOffered = 6;
        [Tooltip("Grasp to learn the first ability.")]
        [Min(0)] public int AbilityGrasp = 10;
        [Tooltip("Grasp added to an ability's price for each one the member has learned.")]
        [Min(0)] public int AbilityGraspStep = 10;
        [Tooltip("The abilities a member started with count as learned for the price (off: only ones learned in Knowledge).")]
        public bool StartersRaisePrice = false;

        [Header("Cognition (Etchings)")]
        [Tooltip("The pool the offers are drawn from: Etching assets (Assets/Etchings). Drag one out to retire it, in to add it.")]
        public List<EtchingDefinition> Etchings = new List<EtchingDefinition>();
        [Tooltip("Etchings offered at a time (all different); taking one draws a fresh set.")]
        [Min(1)] public int EtchingsOffered = 3;
        [Tooltip("Grasp the first Etching uses.")]
        [Min(0)] public int EtchingGrasp = 20;
        [Tooltip("Grasp added to an Etching's price for each Etching the member already has.")]
        [Min(0)] public int EtchingGraspStep = 10;

        [Header("Form (stats)")]
        public List<FormStat> FormStats = DefaultFormStats();
        public List<RitualDefinition> Rituals = DefaultRituals();

        public ClassStart StartFor(UnitDefinition c) { return Classes.Find(s => s != null && s.Class == c); }

        public RitualDefinition Ritual(string id) { return Rituals.Find(r => r != null && r.Id == id); }

        public FormStat Form(StatId stat) { return FormStats.Find(f => f != null && f.Stat == stat); }

        public static List<FormStat> DefaultFormStats()
        {
            return new List<FormStat>
            {
                new FormStat { Stat = StatId.MaxHealth, Name = "Health" },
                new FormStat { Stat = StatId.MaxStrain, Name = "Max Strain" },
                new FormStat { Stat = StatId.StrainRecovery, Name = "Strain Recovery" },
                new FormStat { Stat = StatId.MoveSpeed, Name = "Movement Speed" },
                new FormStat { Stat = StatId.DashDistance, Name = "Dash Distance" },
                new FormStat { Stat = StatId.CooldownReduction, Name = "Cooldown Reduction", BaseFloor = 1f, Effectiveness = 0.6f },
            };
        }

        public static List<RitualDefinition> DefaultRituals()
        {
            return new List<RitualDefinition>
            {
                new RitualDefinition { Id = "graft", Name = "Graft", Kind = RitualKind.Raise, MinShare = 0.1f, MaxShare = 0.3f, GraspCost = 20,
                                       Description = "Raises the stat by a random {min}-{max}% of its base value." },
                new RitualDefinition { Id = "weave", Name = "Weave", Kind = RitualKind.Raise, MinShare = 0.5f, MaxShare = 0.5f, GraspCost = 50,
                                       Description = "Raises the stat by {min}% of its base value." },
                new RitualDefinition { Id = "amputate", Name = "Amputate", Kind = RitualKind.Lower, MinShare = 0.3f, MaxShare = 0.3f, GraspCost = 0, GraspBonus = 20,
                                       Description = "Lowers the stat by {min}% of its base value. Raises maximum Grasp by {bonus}." },
                new RitualDefinition { Id = "perpetuate", Name = "Perpetuate", Kind = RitualKind.Perpetuate, GraspCost = 100,
                                       Description = "Resets the stat to its base value and locks it there permanently. No other effect can override this." },
                new RitualDefinition { Id = "bind", Name = "Bind", Kind = RitualKind.Raise, MinShare = 0.5f, MaxShare = 0.5f, GraspCost = 50,
                                       FirstBattles = 1, FirstBattlesShare = -0.25f,
                                       Description = "Changes the stat by {first}% of its base value for the next combat, then raises it by {min}%." },
                new RitualDefinition { Id = "amass", Name = "Amass", Kind = RitualKind.Raise, MinShare = 0.05f, MaxShare = 0.05f, GraspCost = 25,
                                       GrowthPerUse = 0.05f,
                                       Description = "Raises the stat by {min}% of its base value. Grows {growth}% stronger each time it is used in the same upgrade phase." },
            };
        }

        public EtchingDefinition Etching(string id) { return Etchings.Find(e => e != null && e.Id == id); }
    }
}
