using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    // ------------------------------------------------------------------ encounters

    /// <summary>What wins an encounter. New values go at the end: assets store the number.</summary>
    public enum EncounterObjective { DefeatAllEnemies }

    /// <summary>Some enemies of one kind in an encounter.</summary>
    [System.Serializable]
    public class EnemyEntry
    {
        public UnitDefinition Unit;
        [Min(1)] public int Count = 1;
        [Tooltip("Seconds into the battle these arrive, dropped from the sky (0: with the first wave, on the map's spawns). Melee units land near one of your units; ranged ones at an open spot away from everyone.")]
        [Min(0f)] public float ArriveAfter = 0f;
        [Tooltip("Their side. Rogue: a third side, hostile to the squad and the other enemies alike (Deliverance).")]
        public Team Side = Team.Enemy;
    }

    /// <summary>Reinforcements that never stop (the final encounter): units dropped in at random spots, wave after wave.</summary>
    [System.Serializable]
    public class ReinforcementWaves
    {
        [Tooltip("Who comes, in turn. Empty: no waves.")]
        public List<UnitDefinition> Pool = new List<UnitDefinition>();
        [Min(0f)] public float FirstAfter = 8f;
        [Tooltip("Seconds between waves.")]
        [Min(0.5f)] public float Every = 12f;
        [Min(1)] public int PerWave = 2;
        [Tooltip("No new wave while this many of them are up (0: no limit).")]
        [Min(0)] public int MaxUp = 6;
    }

    /// <summary>A map objective in an encounter, at one of its map's objective spawn points (MapTemplate.ObjectiveSpawns).</summary>
    [System.Serializable]
    public class ObjectiveEntry
    {
        public UnitDefinition Unit;
        [Tooltip("Which of the map's objective spawn points it stands on.")]
        [Min(0)] public int SpawnPoint;
        [Tooltip("An objective one of the mission's enemies carries (Fifth Notion): that enemy's kind.")]
        public UnitDefinition Carrier;

        /// <summary>The side it stands on: neutral (Team.Rogue) for one whose definition says so (Convergence), else the enemies'.</summary>
        public Team Side { get { return Unit != null && Unit.NeutralObjective ? Team.Rogue : Team.Enemy; } }
    }

    /// <summary>What winning an encounter earns.</summary>
    [System.Serializable]
    public class EncounterRewards
    {
        [Tooltip("Max Grasp every squad member gains (spent in the upgrade phase: Progression).")]
        [Min(0)] public int Grasp = 100;
        [Tooltip("Experience every squad member gains (nothing spends it for now).")]
        public int Experience = 30;
    }

    /// <summary>A battle to fight, without the scene parts (the map lives on EncounterDefinition): who the enemies are, what
    /// wins it, what it pays, and whether wounds carry over to the squad afterwards.</summary>
    [System.Serializable]
    public class EncounterSpec
    {
        [Tooltip("Stable id for saves (completed encounters). Empty: the encounter asset's name.")]
        public string Id = "";
        public List<EnemyEntry> Enemies = new List<EnemyEntry>();
        [Tooltip("Map objectives (the Omen), each on one of the map's objective spawn points. They don't count toward winning.")]
        public List<ObjectiveEntry> Objectives = new List<ObjectiveEntry>();
        [Tooltip("Conditions on the battle (MissionRules), such as an objective's reinforcements.")]
        public List<MissionRule> Rules = new List<MissionRule>();
        public EncounterObjective Objective = EncounterObjective.DefeatAllEnemies;
        [Tooltip("Endless reinforcements on the enemy side, dropped in at random spots (pair it with a boss: beating the bosses wins).")]
        public ReinforcementWaves Waves = new ReinforcementWaves();
        public EncounterRewards Rewards = new EncounterRewards();
        [Tooltip("The squad keeps its wounds afterwards (members brought to 0 health are down until they rest). Campaign missions don't.")]
        public bool CarryOverWounds = false;
        [Tooltip("The battle is only won once every reinforcement (Enemies with Arrive After) has arrived and fallen; off: beating everyone on the field wins, whatever is still to come.")]
        public bool AwaitReinforcements = false;
        [Tooltip("Temperance, the ship that comes over the map: whether it comes, and when (TemperanceSystem).")]
        public TemperanceSettings Temperance = new TemperanceSettings();

        /// <summary>The objective assigned to one of the enemies (ObjectiveEntry.Carrier) whose first ability has this behavior
        /// (null: none), for its mission rule.</summary>
        public ObjectiveEntry CarriedObjective(string behaviorId)
        {
            return Objectives.Find(o => o != null && o.Unit != null && o.Carrier != null && o.Unit.Actions != null && o.Unit.Actions.Count > 0
                                        && o.Unit.Actions[0] != null && o.Unit.Actions[0].BehaviorId == behaviorId);
        }
    }

    /// <summary>Whether Temperance comes in an encounter, and how many seconds in it arrives (Omens bring it sooner).</summary>
    [System.Serializable]
    public class TemperanceSettings
    {
        public bool Enabled = true;
        [Min(0f)] public float ArriveAfter = 60f;
    }

    // ------------------------------------------------------------------ the squad between battles

    /// <summary>One squad member between battles, by ids (so a roster saves as plain data): its class, the class abilities it
    /// brings, its growth, and how hurt it is.</summary>
    [System.Serializable]
    public class RosterMember
    {
        public string Id;                 // stable within the roster ("m1")
        public string Class;              // the UnitDefinition's id (ContentCatalog)
        public string Name;               // shown name; empty = the class's
        public bool HasLoadout;           // false: brings all its class abilities
        public List<string> Loadout = new List<string>();     // ActionDefinition ids
        [Range(0f, 1f)] public float Wounds;                  // share of max health missing; 1 = down (can't deploy until it rests)
        // Progression (Progression): a progressing member brings exactly its unlocked abilities, and its Etchings.
        public bool Progressing;
        public int Experience;
        public List<string> Unlocked = new List<string>();    // ActionDefinition ids
        public List<EtchingPick> Etchings = new List<EtchingPick>();   // each holds the Grasp it uses
        // Grasp: how much the member can hold (Progression.MaxGrasp: earned, plus Amputations, less what destroying took)
        // and what holds it (Progression.UsedGrasp: learned abilities, Etchings, rituals).
        public int GraspEarned, GraspLost;
        public List<GraspUse> AbilityGrasp = new List<GraspUse>();   // abilities learned in Knowledge, at the price paid (starters: none)
        public List<RitualPick> Rituals = new List<RitualPick>();    // Form: stat rituals, in the order done
        // The upgrade phase under way: the Etchings offered (ids; rerolled each time one is taken) and the abilities offered.
        public List<string> Offer = new List<string>();
        public int EtchingDraws;                                     // offers drawn this phase (seeds the next draw)
        public List<string> AbilityOffer = new List<string>();   // locked class abilities it may learn this phase (ids)
        public int UpgradeTab;   // the upgrade menu's tab it was last left on (CampaignScreens.UpgradeTab; 0: Knowledge)
        public List<string> PhaseRituals = new List<string>();   // rituals done this phase, by id, one per use (Amass grows with them)

        public bool Down { get { return Wounds >= 1f - 1e-4f; } }
    }

    /// <summary>The Grasp a learned ability uses (the price it was learned at).</summary>
    [System.Serializable]
    public class GraspUse
    {
        public string Id;
        public int Grasp;
    }

    /// <summary>A Form ritual done on one of a member's stats (ProgressionConfig.Rituals): how far it moved the stat (a share of
    /// its base, signed), the Grasp it uses, the max Grasp it gave.</summary>
    [System.Serializable]
    public class RitualPick
    {
        public string Ritual;
        public StatId Stat;
        public float Share;
        public int Grasp, GraspBonus;
        public bool Locks;   // Perpetuate: the stat stays at its base, whatever else would change it
        public int BattlesLeft;   // Bind: battles still to fight with FirstShare in place of Share (RitualDefinition.FirstBattles)
        public float FirstShare;  // the share (signed) for those battles

        /// <summary>The share it moves its stat by now: FirstShare while battles are left, else Share.</summary>
        public float ShareNow { get { return BattlesLeft > 0 ? FirstShare : Share; } }
    }

    /// <summary>Where a campaign is between battles. New values go at the end.</summary>
    public enum CampaignStage { Preparation, Upgrading, Finished, Lost }

    /// <summary>The player's squad between battles: members, where the campaign stands, encounters won.</summary>
    [System.Serializable]
    public class SquadRoster
    {
        /// <summary>The save format this build writes. Bump it when a change to the roster's data needs old saves converted,
        /// and convert them on load (RosterSave). A save from a newer build is never overwritten.</summary>
        public const int CurrentSaveVersion = 2;
        /// <summary>The format this roster was saved in: 0 for saves made before versions were recorded.</summary>
        public int SaveVersion;

        public List<RosterMember> Members = new List<RosterMember>();
        public List<string> CompletedEncounters = new List<string>();
        public int NextMemberNumber = 1;
        // Where a campaign stands (CampaignDefinition): the next mission, and which screen comes up.
        public int MissionIndex;
        public CampaignStage Stage = CampaignStage.Preparation;
        public int Seed;   // the campaign's draws (Etching offers, built missions) come from it
        public MissionRunState Run = new MissionRunState();   // the mission builder's maps, cooldowns and current mission

        /// <summary>
        /// Bring a roster an older build saved up to CurrentSaveVersion:
        ///   2: Form rituals on Compute (action speed) are on Cooldown Reduction, which took its place.
        /// </summary>
        public void Upgrade()
        {
            if (SaveVersion < 2)
                foreach (var m in Members) foreach (var r in m.Rituals) if (r.Stat == StatId.ActionSpeed) r.Stat = StatId.CooldownReduction;
            SaveVersion = CurrentSaveVersion;
        }

        public RosterMember Find(string memberId) { return Members.Find(m => m.Id == memberId); }

        /// <summary>A new member of class 'unit' (bringing all its abilities, unhurt).</summary>
        public RosterMember Add(UnitDefinition unit)
        {
            var m = new RosterMember { Id = "m" + (NextMemberNumber++), Class = ContentCatalog.IdOf(unit) };
            Members.Add(m);
            return m;
        }

        /// <summary>A fresh squad of these classes.</summary>
        public static SquadRoster New(IEnumerable<UnitDefinition> classes)
        {
            var r = new SquadRoster();
            foreach (var c in classes) if (c != null) r.Add(c);
            return r;
        }

        /// <summary>Rest: every member's wounds heal by 'share' of max health (1 = fully; the down get back up).</summary>
        public void Rest(float share = 1f)
        {
            foreach (var m in Members) m.Wounds = Mathf.Clamp01(m.Wounds - share);
        }

    }

    // ------------------------------------------------------------------ between the roster and a battle

    /// <summary>A squad member ready to deploy: its class, the abilities it brings (null = all) and its growth.</summary>
    public class SquadSlot
    {
        public RosterMember Member;
        public UnitDefinition Definition;
        public List<ActionDefinition> Loadout;
        public UnitGrowth Growth = new UnitGrowth();   // its Etchings (Progression.Growth)
    }

    /// <summary>One enemy to deploy.</summary>
    public class EnemySlot
    {
        public UnitDefinition Definition;
        public float ArriveAfter;   // 0: on the field at the start; otherwise dropped in then (ReinforcementSystem.ScheduleDrop)
        public Team Side = Team.Enemy;   // EnemyEntry.Side
    }

    /// <summary>How an encounter went, for the results screen.</summary>
    public class EncounterResult
    {
        public BattleOutcome Outcome;
        public bool Won { get { return Outcome == BattleOutcome.PlayerVictory; } }
        public int ExperienceEarned, GraspEarned;   // each member
        public List<string> MembersDown = new List<string>();
    }

    /// <summary>Turning a roster and an encounter into a battle's units, and a finished battle back into the roster.</summary>
    public static class Campaign
    {
        /// <summary>The members who can deploy (not down, class known), with their loadouts and Etchings
        /// ('progression': the config they are defined in) resolved. A progressing member brings its unlocked abilities.</summary>
        public static List<SquadSlot> Squad(SquadRoster roster, ContentCatalog catalog, ProgressionConfig progression = null)
        {
            var slots = new List<SquadSlot>();
            foreach (var m in roster.Members)
            {
                var def = catalog.Unit(m.Class);
                if (def == null || m.Down) continue;
                var slot = new SquadSlot { Member = m, Definition = def };
                if (m.Progressing) slot.Loadout = def.Actions.FindAll(a => a != null && a != def.BasicAttack && m.Unlocked.Contains(a.Id) && (!m.HasLoadout || m.Loadout.Contains(a.Id)));
                else if (m.HasLoadout) slot.Loadout = def.Actions.FindAll(a => a != null && m.Loadout.Contains(a.Id));
                slot.Growth = Progression.Growth(m, progression, def);
                slots.Add(slot);
            }
            return slots;
        }

        /// <summary>The encounter's enemies, one slot each (Count expanded).</summary>
        public static List<EnemySlot> Enemies(EncounterSpec spec)
        {
            var slots = new List<EnemySlot>();
            foreach (var e in spec.Enemies)
            {
                if (e == null || e.Unit == null) continue;
                for (int i = 0; i < Mathf.Max(1, e.Count); i++) slots.Add(new EnemySlot { Definition = e.Unit, ArriveAfter = Mathf.Max(0f, e.ArriveAfter), Side = e.Side == Team.Player ? Team.Enemy : e.Side });
            }
            return slots;
        }

        /// <summary>A squad member's unit for the battle: built from its class with its loadout and growth, carrying its wounds.</summary>
        public static Unit MakeUnit(SquadSlot slot, string id, Vector3 position)
        {
            var u = Unit.FromDefinition(slot.Definition, id, Team.Player, position, slot.Loadout, slot.Growth);
            ApplyWounds(u, slot.Member != null ? slot.Member.Wounds : 0f);
            return u;
        }

        /// <summary>Start a unit 'wounds' (share of max health) down. Never kills: a member that deploys has some health.</summary>
        public static void ApplyWounds(Unit u, float wounds)
        {
            if (wounds <= 0f) return;
            u.Health = Mathf.Max(1f, u.MaxHealth * (1f - Mathf.Clamp01(wounds)));
        }

        /// <summary>
        /// The battle is over: write it back into the roster. Each deployed member ('unitOf': member id -> its unit id in the
        /// battle) keeps its wounds (if the encounter carries them over; downed if killed), and a win pays the rewards and
        /// marks the encounter done. Members who sat it out are untouched.
        /// </summary>
        public static EncounterResult Finish(SquadRoster roster, EncounterSpec spec, string encounterId, BattleSimulation sim, IDictionary<string, string> unitOf)
        {
            var result = new EncounterResult { Outcome = sim.Outcome };
            foreach (var kv in unitOf)
            {
                var m = roster.Find(kv.Key);
                var u = sim.GetUnit(kv.Value);
                if (m == null || u == null) continue;
                if (spec.CarryOverWounds) m.Wounds = u.IsAlive ? Mathf.Clamp01(1f - u.Health / Mathf.Max(1f, u.MaxHealth)) : 1f;
                if (m.Down) result.MembersDown.Add(m.Id);
                Progression.BattleFought(m);   // Bind: one of its first battles is over
            }
            foreach (var m in roster.Members) m.PhaseRituals.Clear();   // a new upgrade phase comes next (Amass starts over)
            if (!result.Won) return result;
            var rewards = spec.Rewards ?? new EncounterRewards();
            foreach (var m in roster.Members) m.Experience += rewards.Experience;
            result.ExperienceEarned = rewards.Experience;
            result.GraspEarned = Progression.AwardGrasp(roster, rewards.Grasp);
            foreach (var kv in unitOf)   // what a member's own kills gave it (Execution)
            {
                var m = roster.Find(kv.Key);
                var u = sim.GetUnit(kv.Value);
                var gain = u != null ? u.GetState<GraspGainState>() : null;
                if (m != null && gain != null) m.GraspEarned += gain.Amount;
            }
            if (!string.IsNullOrEmpty(encounterId) && !roster.CompletedEncounters.Contains(encounterId)) roster.CompletedEncounters.Add(encounterId);
            return result;
        }
    }
}
