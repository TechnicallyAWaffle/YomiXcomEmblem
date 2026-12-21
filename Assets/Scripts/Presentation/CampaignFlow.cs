using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>The campaign's screens (CampaignFlow.Screen).</summary>
    public enum CampaignScreen { NewCampaign, Preparation, Battle, Results, Upgrades, Finished, Tutorial, ClassSelect }

    /// <summary>
    /// A campaign (CampaignDefinition) as state and rules, with no drawing: the squad roster (saved between sessions), which
    /// screen is up, the mission being prepared, the battle's result, the class picks of a new campaign, the member being
    /// upgraded, and every move between them (new campaign, start a mission, its result, finish the upgrades), plus the dev
    /// menu's shortcuts. The view (CampaignScreens) draws the screen and calls in here; the launcher shows and fights the
    /// missions (PreviewMission, LaunchMission).
    /// </summary>
    public class CampaignFlow
    {
        public const string SaveFile = "campaign.json";

        public CampaignDefinition Campaign;
        /// <summary>Resolves the roster's classes (set by the view before Load).</summary>
        public ContentCatalog Catalog;

        public SquadRoster Roster;
        public CampaignScreen Screen;
        /// <summary>The last battle's result (the Results screen).</summary>
        public EncounterResult Result;
        /// <summary>The upgrade screen: the member whose tab is open, a One Ability Etching clicked (its ability is being
        /// picked), and a Two Abilities Etching's first pick (the second is being picked).</summary>
        public int MemberIndex;
        public string EtchingId;
        public string FirstAbilityId;
        /// <summary>The notice on the current screen (null: none).</summary>
        public string Message;

        /// <summary>A screen came up (the view resets its scrolling and held controls).</summary>
        public event System.Action ScreenShown;
        /// <summary>Set the mission out behind the preparation panel (BattleLauncher.Preview).</summary>
        public System.Action<EncounterDefinition> PreviewMission;
        /// <summary>Fight the mission (BattleLauncher.Launch).</summary>
        public System.Action<EncounterDefinition> LaunchMission;

        /// <summary>Load the saved campaign and show its screen (a new campaign without one).</summary>
        public void Load()
        {
            var loaded = RosterSave.Load(SaveFile);
            Roster = loaded.Roster;
            if (loaded.Status == SaveLoadStatus.Unreadable)   // a new campaign will overwrite it: say so, and where its copy is
                SaveNotice = loaded.BackupPath != null
                    ? GameText.Format("campaign.save_unreadable", "Your saved campaign couldn't be read ({0}). A copy was kept at {1}.", loaded.Error, loaded.BackupPath)
                    : GameText.Format("campaign.save_unreadable_nocopy", "Your saved campaign couldn't be read ({0}), and copying it aside failed: back up {1} before starting a new campaign.", loaded.Error, RosterSave.PathOf(SaveFile));
            if (Roster == null || Roster.Members.Count == 0) { Screen = CampaignScreen.NewCampaign; return; }
            if (Roster.Run == null) Roster.Run = new MissionRunState();
            Show(Roster.Stage == CampaignStage.Upgrading ? CampaignScreen.Upgrades : Roster.Stage == CampaignStage.Finished || Roster.Stage == CampaignStage.Lost ? CampaignScreen.Finished : CampaignScreen.Preparation);
        }

        /// <summary>The tutorial's battle is starting (nothing it does goes into the campaign).</summary>
        public void EnterTutorial()
        {
            Message = null;
            Screen = CampaignScreen.Tutorial;
        }

        public ProgressionConfig Config { get { return Campaign != null ? Campaign.Progression : null; } }
        // The mission being prepared or fought, made once per mission (a built one is a new EncounterDefinition each time it is made).
        private EncounterDefinition missionCache;
        private int missionCacheIndex = -1;
        private MissionPlan missionCachePlan;

        public EncounterDefinition Mission
        {
            get
            {
                if (Campaign == null || Roster == null) return null;
                int i = Roster.MissionIndex;
                var plan = Roster.Run != null ? Roster.Run.Plan : null;
                if (missionCacheIndex != i || (Campaign.IsBuilt(i) && (plan == null || plan != missionCachePlan || missionCache == null)))
                {
                    missionCache = Campaign.Mission(i, Roster, Catalog);
                    missionCacheIndex = i;
                    missionCachePlan = Roster.Run != null ? Roster.Run.Plan : null;
                }
                return missionCache;
            }
        }

        /// <summary>A catalog of the campaign's own squad and classes, when there is no ContentCatalog.</summary>
        public static ContentCatalog FallbackCatalog(CampaignDefinition campaign)
        {
            var c = ScriptableObject.CreateInstance<ContentCatalog>();
            foreach (var u in campaign.Squad) if (u != null && !c.Units.Contains(u)) c.Units.Add(u);
            if (campaign.Classes != null) foreach (var u in campaign.Classes) if (u != null && !c.Units.Contains(u)) c.Units.Add(u);
            return c;
        }

        /// <summary>Goes up whenever the roster is saved or a screen comes up: the view rebuilds what it shows.</summary>
        public int Version { get; private set; }

        public void Save()
        {
            Version++;
            if (RosterSave.Save(Roster, SaveFile)) return;
            SaveNotice = GameText.Format("campaign.save_failed", "The campaign couldn't be saved to {0}. Your last save is untouched.", RosterSave.PathOf(SaveFile));
        }

        /// <summary>A problem with the save file the player must know about (couldn't read it, couldn't write it), shown over
        /// every screen until dismissed. Null: none.</summary>
        public string SaveNotice;

        public bool DevInBattle { get { return Screen == CampaignScreen.Battle; } }
        public bool DevUpgrading { get { return Screen == CampaignScreen.Upgrades; } }
        public bool DevPreparing { get { return Screen == CampaignScreen.Preparation; } }
        public string DevScreenName { get { return Screen.ToString(); } }

        /// <summary>Every member's max Grasp grows by 'grasp'.</summary>
        public void DevGrantGrasp(int grasp)
        {
            if (Roster == null) return;
            foreach (var m in Roster.Members) m.GraspEarned += grasp;
            Save();
        }

        /// <summary>A fresh draw of every member's Etching offer.</summary>
        public void DevRerollOffers()
        {
            if (Roster == null || Screen != CampaignScreen.Upgrades) return;
            foreach (var m in Roster.Members) Progression.RedrawEtchings(Roster, m, Config, Catalog != null ? Catalog.Unit(m.Class) : null);
            EtchingId = null;
            Save();
        }

        /// <summary>The member being upgraded now, and its class (null off the upgrade screen).</summary>
        public RosterMember DevMember(out UnitDefinition def)
        {
            def = null;
            if (Roster == null || Screen != CampaignScreen.Upgrades || MemberIndex < 0 || MemberIndex >= Roster.Members.Count) return null;
            var m = Roster.Members[MemberIndex];
            def = Catalog != null ? Catalog.Unit(m.Class) : null;
            return def != null ? m : null;
        }

        public string DevMemberName { get { UnitDefinition def; var m = DevMember(out def); return m != null ? UnitName(m) : null; } }

        /// <summary>A fresh random draw of the member's abilities to learn (not the seeded one).</summary>
        public void DevRerollAbilities()
        {
            UnitDefinition def;
            var m = DevMember(out def);
            if (m == null || Config == null) return;
            Progression.DrawAbilityOffer(m, def, Config, new System.Random(System.Environment.TickCount));
            Save();
        }

        /// <summary>The member learns every ability of its class, free.</summary>
        public void DevUnlockAllAbilities()
        {
            UnitDefinition def;
            var m = DevMember(out def);
            if (m == null) return;
            foreach (var a in Progression.Locked(m, def)) m.Unlocked.Add(a.Id);
            m.AbilityOffer.Clear();
            Message = GameText.Format("dev.member_unlocked", "{0} knows every ability.", UnitName(m));
            Save();
        }

        /// <summary>How many missions the campaign has, and each one's name, for the dev menu's list.</summary>
        public int DevMissionCount { get { return Campaign != null ? Campaign.MissionCount : 0; } }
        public string DevMissionTitle(int index) { return Campaign != null ? Campaign.MissionTitle(index) : ""; }

        /// <summary>The screens a jump to another mission can be made from.</summary>
        public bool DevCanJump { get { return Screen == CampaignScreen.Preparation || Screen == CampaignScreen.Upgrades; } }

        /// <summary>Straight to the preparation of mission 'index' (a built one is built afresh). Open offers are dropped; nothing is earned.</summary>
        public void DevJumpToMission(int index)
        {
            if (Roster == null || !DevCanJump || index < 0 || index >= Campaign.MissionCount) return;
            Roster.MissionIndex = index;
            Roster.Stage = CampaignStage.Preparation;
            if (Roster.Run != null) Roster.Run.Plan = null;
            Progression.EndUpgrades(Roster);
            Save();
            Show(CampaignScreen.Preparation);
        }

        /// <summary>Every squad member learns every ability of its class, free (from preparation).</summary>
        public void DevUnlockSquadAbilities()
        {
            if (Roster == null || Screen != CampaignScreen.Preparation) return;
            foreach (var m in Roster.Members)
            {
                var def = Catalog != null ? Catalog.Unit(m.Class) : null;
                if (def == null) continue;
                foreach (var a in Progression.Locked(m, def)) m.Unlocked.Add(a.Id);
            }
            Save();
            Show(CampaignScreen.Preparation);
            Message = GameText.Get("dev.squad_unlocked", "The squad knows every ability.");
        }

        /// <summary>
        /// Bring the squad up to the mission it is about to fight (from preparation): the Grasp a member would have by now,
        /// had it won every mission before this one, spent at random on abilities and Etchings (Progression.CatchUp).
        /// </summary>
        public void DevScaleSquadToMission()
        {
            if (Roster == null || Screen != CampaignScreen.Preparation || Config == null) return;
            int grasp = Campaign.GraspBefore(Roster.MissionIndex);
            var rng = new System.Random(System.Environment.TickCount);
            int learned = 0, etched = 0;
            foreach (var m in Roster.Members)
            {
                var def = Catalog != null ? Catalog.Unit(m.Class) : null;
                if (def == null) continue;
                var got = Progression.CatchUp(m, def, Config, grasp, rng);
                learned += got.Key; etched += got.Value;
            }
            Save();
            Show(CampaignScreen.Preparation);
            Message = GameText.Format("dev.squad_scaled", "Scaled to mission {0}: {1} Grasp each, spent on +{2} Etchings and +{3} abilities across the squad.", Roster.MissionIndex + 1, grasp, etched, learned);
        }

        /// <summary>Counts the coming mission as won without fighting it (from preparation): its Grasp, then its upgrades.</summary>
        public void DevSkipMission()
        {
            if (Roster == null || Screen != CampaignScreen.Preparation || Mission == null) return;
            Progression.AwardGrasp(Roster, Mission.Spec.Rewards != null ? Mission.Spec.Rewards.Grasp : 0);
            Roster.MissionIndex++;
            Roster.Stage = Roster.MissionIndex >= Campaign.MissionCount ? CampaignStage.Finished : CampaignStage.Upgrading;
            if (Roster.Stage == CampaignStage.Upgrading) Progression.BeginUpgrades(Roster, Config, Catalog);
            Save();
            Show(Roster.Stage == CampaignStage.Upgrading ? CampaignScreen.Upgrades : CampaignScreen.Finished);
        }

        // ---- the next mission's map

        /// <summary>The maps a built mission can be on (the builder's pool), by id. Empty without a builder.</summary>
        public List<string> DevMapIds
        {
            get
            {
                var ids = new List<string>();
                if (Campaign != null && Campaign.Builder != null) foreach (var m in Campaign.Builder.Maps) if (m != null) ids.Add(m.name);
                return ids;
            }
        }

        public string DevMapName(string id)
        {
            var map = Campaign != null && Campaign.Builder != null ? Campaign.Builder.Map(id) : null;
            return map != null && !string.IsNullOrEmpty(map.DisplayName) ? map.DisplayName : id;
        }

        /// <summary>The mission about to be fought was already built (preparation or upgrades): an override moves it at once.</summary>
        private bool PlannedAhead
        {
            get
            {
                var plan = Roster != null && Roster.Run != null ? Roster.Run.Plan : null;
                return plan != null && plan.MissionIndex == Roster.MissionIndex && Screen != CampaignScreen.Battle && Campaign.IsBuilt(Roster.MissionIndex);
            }
        }

        /// <summary>The map of the mission about to be fought, if it is built already; else the override waiting for the next one built. Null: neither.</summary>
        public string DevNextMapId
        {
            get
            {
                if (Roster == null || Roster.Run == null) return null;
                if (!string.IsNullOrEmpty(Roster.Run.MapOverride)) return Roster.Run.MapOverride;
                return PlannedAhead ? Roster.Run.Plan.MapId : null;
            }
        }

        /// <summary>An override is waiting for the next mission built (not yet applied to a plan).</summary>
        public bool DevMapOverridePending { get { return Roster != null && Roster.Run != null && !string.IsNullOrEmpty(Roster.Run.MapOverride); } }

        /// <summary>
        /// Put the next mission on map 'id' (one of DevMapIds). Already built (preparation, upgrades): it moves there now,
        /// keeping its enemies and objectives (MissionBuilder.Remap). Otherwise (in battle: the one after it; or not built yet)
        /// the run keeps it for the next mission the builder makes. Null clears a waiting override.
        /// </summary>
        public void DevOverrideMap(string id)
        {
            if (Roster == null || Campaign == null || Campaign.Builder == null) return;
            if (Roster.Run == null) Roster.Run = new MissionRunState();
            var map = id != null ? Campaign.Builder.Map(id) : null;
            if (id != null && map == null) return;
            if (map != null && PlannedAhead)
            {
                Roster.Run.MapOverride = null;
                var plan = Roster.Run.Plan;
                MissionBuilder.Remap(plan, id, map.ObjectiveSpawns.Count, new System.Random(System.Environment.TickCount));
                missionCache = null;   // rebuilt on the new map
                Save();
                Show(Screen);   // the preview stands the squad on the new map
                Message = GameText.Format("dev.map_moved", "Mission {0} moved to {1}.", Roster.MissionIndex + 1, DevMapName(id));
                return;
            }
            Roster.Run.MapOverride = id;
            Save();
            Message = id != null ? GameText.Format("dev.map_next", "The next mission built will be on {0}.", DevMapName(id))
                                 : GameText.Get("dev.map_cleared", "The next mission's map is drawn as usual.");
        }

        /// <summary>Back to the new-campaign screen (the old save is replaced once a new campaign starts).</summary>
        public void DevRestartCampaign()
        {
            if (Screen == CampaignScreen.Battle) return;
            Screen = CampaignScreen.NewCampaign;
        }

        public void Show(CampaignScreen s)
        {
            Screen = s;
            Message = null;
            Version++;
            if (ScreenShown != null) ScreenShown();
            if (s == CampaignScreen.Preparation && Mission != null)
            {
                Save();   // a mission just built is kept, so a reload fights the same one
                if (PreviewMission != null) PreviewMission(Mission);   // the map and who is on it
            }
            if (s == CampaignScreen.Upgrades)
            {
                // A save cut off before the draw has nothing offered yet: draw now.
                if (Roster.Members.TrueForAll(m => m.Offer.Count == 0 && m.AbilityOffer.Count == 0)) { Progression.BeginUpgrades(Roster, Config, Catalog); Save(); }
                MemberIndex = Mathf.Clamp(MemberIndex, 0, Mathf.Max(0, Roster.Members.Count - 1));
                EtchingId = null;
            }
        }

        public void NewCampaign(LoadoutStart start, List<UnitDefinition> classes = null)
        {
            Roster = Progression.NewCampaign(classes ?? Campaign.Squad, Config, start, System.Environment.TickCount);
            missionCacheIndex = -1;
            // An upgrade phase before the first mission only if the squad starts with Grasp to spend.
            bool upgradeFirst = Config != null && Config.StartingGrasp > 0;
            Roster.Stage = upgradeFirst ? CampaignStage.Upgrading : CampaignStage.Preparation;
            if (upgradeFirst) Progression.BeginUpgrades(Roster, Config, Catalog);
            Save();
            Show(upgradeFirst ? CampaignScreen.Upgrades : CampaignScreen.Preparation);
        }

        public void StartMission()
        {
            var mission = Mission;
            if (mission == null) return;
            foreach (var m in Roster.Members) m.Wounds = 0f;   // health and strain never carry over in a campaign
            Save();
            Screen = CampaignScreen.Battle;
            if (LaunchMission != null) LaunchMission(mission);
        }

        public void Finished(EncounterResult r)
        {
            if (Screen == CampaignScreen.Tutorial) return;   // the tutorial's battle: nothing goes into the campaign (TutorialExited reloads)
            Result = r;
            foreach (var m in Roster.Members) m.Wounds = 0f;
            if (r.Won)
            {
                Roster.MissionIndex++;   // its Grasp came with the result (Campaign.Finish)
                Roster.Stage = Roster.MissionIndex >= Campaign.MissionCount ? CampaignStage.Finished : CampaignStage.Upgrading;
                if (Roster.Stage == CampaignStage.Upgrading) Progression.BeginUpgrades(Roster, Config, Catalog);
            }
            else Roster.Stage = Campaign.LossEndsRun ? CampaignStage.Lost : CampaignStage.Preparation;   // the run is over, or try again
            Save();
            Screen = CampaignScreen.Results;
        }

        public LoadoutStart PendingStart;
        public readonly List<UnitDefinition> PickedClasses = new List<UnitDefinition>();
        public UnitDefinition InspectedClass;

        /// <summary>The classes a squad can be picked from: the campaign's pool, or its fixed squad without one.</summary>
        public List<UnitDefinition> ClassPool()
        {
            var pool = new List<UnitDefinition>();
            if (Campaign.Classes != null) foreach (var u in Campaign.Classes) if (u != null && !pool.Contains(u)) pool.Add(u);
            if (pool.Count == 0) foreach (var u in Campaign.Squad) if (u != null && !pool.Contains(u)) pool.Add(u);
            return pool;
        }

        /// <summary>The loadout start is chosen: on to picking classes if there are more than a squad's worth, else straight in.</summary>
        public void ChooseStart(LoadoutStart start)
        {
            var pool = ClassPool();
            int size = Mathf.Max(1, Campaign.SquadSize);
            if (pool.Count <= size) { NewCampaign(start); return; }
            PendingStart = start;
            PickedClasses.Clear();
            foreach (var u in Campaign.Squad) if (u != null && pool.Contains(u) && PickedClasses.Count < size && !PickedClasses.Contains(u)) PickedClasses.Add(u);   // the usual squad, to start from
            InspectedClass = pool[0];
            Show(CampaignScreen.ClassSelect);
        }

        public string UnitName(RosterMember m) { var d = Catalog.Unit(m.Class); return d != null ? d.DisplayName : m.Class; }

        /// <summary>The upgrade phase is over: on to the next mission's preparation (or the end).</summary>
        public void FinishUpgrades()
        {
            Message = null; EtchingId = null;
            Progression.EndUpgrades(Roster);
            Roster.Stage = Mission != null ? CampaignStage.Preparation : CampaignStage.Finished;
            Save();
            Show(Mission != null ? CampaignScreen.Preparation : CampaignScreen.Finished);
        }
    }
}
