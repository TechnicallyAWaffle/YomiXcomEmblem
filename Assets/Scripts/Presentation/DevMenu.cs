using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Developer tools (UI Toolkit: Assets/UI/Dev), shown and hidden with the Dev menu key: end the battle at once, heal or
    /// weaken a side, god mode and one-hit kills, playback speed, saved battles; in a campaign, Grasp, rerolls, jumping
    /// to or skipping missions, and the next mission's map. The cheats live in the simulation (BattleSimulation.Dev) and
    /// the campaign ones in CampaignFlow (Dev*), so the views follow them. A compact panel at the top left, with a list
    /// beside it when one is asked for (missions, maps). It steps aside while a modal screen is up (UiModal).
    /// Labels: GameText dev.menu.*.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class DevMenu : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            Director = s.Director;
            Campaign = s.Campaign;
            launcher = s.Launcher;
        }

        public BattleController Controller;
        public PlaybackDirector Director;
        public CampaignScreens Campaign;
        private BattleLauncher launcher;

        private static readonly float[] Speeds = { 0.25f, 0.5f, 1f, 2f, 4f };
        private enum Side { None, Missions, Maps }

        private UIDocument document;
        private VisualElement layer, battleButtons, speedBlock, replayList, campaignBlock, side;
        private Label battleStatus, speedLabel, replayEmpty, replayMessage, campaignStatus, abilitiesLabel, mapStatus, sideTitle, sideNote;
        private Button godButton, oneHitButton, saveReplayButton, rerollEtchingsButton, rerollAbilitiesButton, gainAllButton, jumpButton, mapButton,
                       unlockSquadButton, scaleButton, skipButton, restartButton;
        private ScrollView sideList;
        private readonly List<Button> battleOnly = new List<Button>();
        private readonly List<KeyValuePair<float, Button>> speedButtons = new List<KeyValuePair<float, Button>>();

        private bool open, registered;
        private bool godMode, oneHitKills;
        private bool confirmRestart;
        private Side showing;
        private int sideStamp = -1;   // what the side list was built for (CampaignFlow.Version): rebuilt when it changes

        private BattleSimulation Sim { get { return Controller != null ? Controller.Sim : null; } }
        private bool Fighting { get { return Sim != null && Sim.Outcome == BattleOutcome.InProgress; } }
        private CampaignFlow Flow { get { return Campaign != null && Campaign.DevRoster != null ? Campaign.Flow : null; } }

        private ContentCatalog Catalog
        {
            get { return Campaign != null && Campaign.Catalog != null ? Campaign.Catalog : Resources.Load<ContentCatalog>(ContentCatalog.ResourceName); }
        }

        private void Awake()
        {
            document = GetComponent<UIDocument>();
        }

        private void OnEnable()
        {
            var root = document.rootVisualElement;
            layer = root.Q("devLayer");
            battleButtons = root.Q("battleButtons");
            speedBlock = root.Q("speedBlock");
            replayList = root.Q("replayList");
            campaignBlock = root.Q("campaignBlock");
            side = root.Q("devSide");
            battleStatus = root.Q<Label>("battleStatus");
            speedLabel = root.Q<Label>("speedLabel");
            replayEmpty = root.Q<Label>("replayEmpty");
            replayMessage = root.Q<Label>("replayMessage");
            campaignStatus = root.Q<Label>("campaignStatus");
            abilitiesLabel = root.Q<Label>("abilitiesLabel");
            mapStatus = root.Q<Label>("mapStatus");
            sideTitle = root.Q<Label>("sideTitle");
            sideNote = root.Q<Label>("sideNote");
            sideList = root.Q<ScrollView>("sideList");

            Texts(root);
            battleOnly.Clear();
            battleOnly.Add(On(root, "winButton", () => { Sim.DevKillTeam(Team.Enemy); Sim.DevKillTeam(Team.Rogue); Flush(); }));
            battleOnly.Add(On(root, "loseButton", () => { Sim.DevKillTeam(Team.Player); Flush(); }));
            battleOnly.Add(On(root, "healSquadButton", () => { Sim.DevRestoreTeam(Team.Player); Flush(); }));
            battleOnly.Add(On(root, "healEnemiesButton", () => { Sim.DevRestoreTeam(Team.Enemy); Flush(); }));
            battleOnly.Add(On(root, "weakenButton", () => { Sim.DevWeakenTeam(Team.Enemy); Flush(); }));
            godButton = On(root, "godButton", () => godMode = !godMode);
            oneHitButton = On(root, "oneHitButton", () => oneHitKills = !oneHitKills);
            BuildSpeeds(root.Q("speedRow"));
            saveReplayButton = On(root, "saveReplayButton", SaveReplay);
            On(root, "graspButton", () => Flow.DevGrantGrasp(100));
            rerollEtchingsButton = On(root, "rerollEtchingsButton", () => Flow.DevRerollOffers());
            rerollAbilitiesButton = On(root, "rerollAbilitiesButton", () => Flow.DevRerollAbilities());
            gainAllButton = On(root, "gainAllButton", () => Flow.DevUnlockAllAbilities());
            jumpButton = On(root, "jumpButton", () => ShowSide(showing == Side.Missions ? Side.None : Side.Missions));
            mapButton = On(root, "mapButton", () => ShowSide(showing == Side.Maps ? Side.None : Side.Maps));
            unlockSquadButton = On(root, "unlockSquadButton", () => Flow.DevUnlockSquadAbilities());
            scaleButton = On(root, "scaleButton", () => Flow.DevScaleSquadToMission());
            skipButton = On(root, "skipButton", () => Flow.DevSkipMission());
            restartButton = On(root, "restartButton", Restart);
            On(root, "reloadButton", () => SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex));

            open = false;
            showing = Side.None;
            UiSpace.Show(layer, false);
            UiSpace.Show(side, false);
        }

        private static void Texts(VisualElement root)
        {
            root.Q<Label>("battleHeading").text = GameText.Get("dev.menu.battle", "Battle");
            root.Q<Button>("winButton").text = GameText.Get("dev.menu.win", "Win");
            root.Q<Button>("loseButton").text = GameText.Get("dev.menu.lose", "Lose");
            root.Q<Button>("healSquadButton").text = GameText.Get("dev.menu.heal_squad", "Heal squad");
            root.Q<Button>("healEnemiesButton").text = GameText.Get("dev.menu.heal_enemies", "Heal enemies");
            root.Q<Button>("weakenButton").text = GameText.Get("dev.menu.weaken", "Enemies to 1 health");
            root.Q<Label>("healNote").text = GameText.Get("dev.menu.heal_note", "Heal: full health, no strain, cooldowns ready.");
            root.Q<Label>("replayHeading").text = GameText.Get("dev.menu.replays", "Replays");
            root.Q<Button>("saveReplayButton").text = GameText.Get("dev.menu.save_replay", "Save this battle");
            root.Q<Label>("campaignHeading").text = GameText.Get("dev.menu.campaign", "Campaign");
            root.Q<Button>("graspButton").text = GameText.Get("dev.menu.grasp", "+100 max Grasp (everyone)");
            root.Q<Button>("rerollEtchingsButton").text = GameText.Get("dev.menu.reroll_etchings", "Reroll Etchings");
            root.Q<Button>("rerollAbilitiesButton").text = GameText.Get("dev.menu.reroll_abilities", "Reroll abilities");
            root.Q<Button>("gainAllButton").text = GameText.Get("dev.menu.gain_all", "Gain all");
            root.Q<Button>("unlockSquadButton").text = GameText.Get("dev.menu.unlock_squad", "Unlock all abilities (squad)");
            root.Q<Button>("scaleButton").text = GameText.Get("dev.menu.scale", "Scale squad to this mission");
            root.Q<Button>("skipButton").text = GameText.Get("dev.menu.skip", "Skip mission (count as won)");
            root.Q<Button>("reloadButton").text = GameText.Get("dev.menu.reload", "Reload scene");
        }

        /// <summary>The button 'name', wired to 'act'. Not focusable: the game's keys (Space, Enter) never press a dev button by accident.</summary>
        private static Button On(VisualElement root, string name, System.Action act)
        {
            var b = root.Q<Button>(name);
            b.focusable = false;
            b.clicked += act;
            return b;
        }

        private void BuildSpeeds(VisualElement row)
        {
            row.Clear();
            speedButtons.Clear();
            foreach (float s in Speeds)
            {
                float speed = s;
                var b = new Button(() => { if (Director != null) Director.SetPlaybackSpeed(speed); }) { text = speed + "x", focusable = false };
                b.AddToClassList("dev-toggle");
                row.Add(b);
                speedButtons.Add(new KeyValuePair<float, Button>(speed, b));
            }
        }

        // ------------------------------------------------------------------ each frame

        private void Update()
        {
            if (GameInput.Take(GameInput.Dev.DevMenu)) Toggle();
            // A new battle gets a new simulation: keep the toggles on it.
            if (Sim != null) { Sim.DevInvulnerablePlayers = godMode; Sim.DevOneHitKills = oneHitKills; }
            if (layer == null) return;
            if (!registered && document.rootVisualElement.panel != null) { UiPointer.Register(document.rootVisualElement.panel); registered = true; }
            bool up = open && !UiModal.Open;   // a modal screen (Controls...) is up over the battle
            UiSpace.Show(layer, up);
            if (!up) return;
            Refresh();
        }

        private void Toggle()
        {
            open = !open;
            confirmRestart = false;
            ShowSide(Side.None);
            if (open) BuildReplays();
        }

        /// <summary>Labels and what can be pressed now.</summary>
        private void Refresh()
        {
            document.rootVisualElement.Q<Label>("title").text = GameText.Format("dev.menu.title", "Dev tools   ({0} to close)", GameInput.Display(GameInput.Dev.DevMenu));

            var sim = Sim;
            battleStatus.text = sim == null ? GameText.Get("dev.menu.no_battle", "No battle running.") : string.Format("{0}   t = {1:0.00}s", sim.Outcome, sim.Now);
            UiSpace.Show(battleButtons, sim != null);
            foreach (var b in battleOnly) b.SetEnabled(Fighting);
            godButton.text = GameText.Get("dev.menu.god", "God mode (squad takes no damage)") + (godMode ? "   ON" : "");
            godButton.EnableInClassList("dev-toggle--on", godMode);
            oneHitButton.text = GameText.Get("dev.menu.one_hit", "One-hit kills (squad's damage)") + (oneHitKills ? "   ON" : "");
            oneHitButton.EnableInClassList("dev-toggle--on", oneHitKills);
            UiSpace.Show(speedBlock, Director != null);
            if (Director != null)
            {
                speedLabel.text = GameText.Format("dev.menu.speed", "Playback speed: {0:0.##}x", Director.playbackSpeed);
                foreach (var s in speedButtons) s.Value.EnableInClassList("dev-toggle--on", Mathf.Approximately(s.Key, Director.playbackSpeed));
            }
            saveReplayButton.SetEnabled(sim != null);

            var flow = Flow;
            UiSpace.Show(campaignBlock, flow != null);
            if (flow == null) { ShowSide(Side.None); return; }
            campaignStatus.text = GameText.Format("dev.menu.campaign_status", "Mission {0}, screen: {1}", Campaign.DevRoster.MissionIndex + 1, flow.DevScreenName);
            rerollEtchingsButton.SetEnabled(flow.DevUpgrading);
            string who = flow.DevMemberName;
            abilitiesLabel.text = who != null ? GameText.Format("dev.menu.abilities_of", "Abilities: {0}", who) : GameText.Get("dev.menu.abilities", "Abilities (on the upgrade screen)");
            rerollAbilitiesButton.SetEnabled(flow.DevUpgrading);
            gainAllButton.SetEnabled(flow.DevUpgrading);
            jumpButton.SetEnabled(flow.DevCanJump);
            jumpButton.text = showing == Side.Missions ? GameText.Get("dev.menu.jump_close", "Close mission list") : GameText.Get("dev.menu.jump", "Jump to mission...");
            bool maps = flow.DevMapIds.Count > 0;
            UiSpace.Show(mapStatus, maps);
            UiSpace.Show(mapButton, maps);
            if (maps)
            {
                string next = flow.DevNextMapId;
                mapStatus.text = next == null ? GameText.Get("dev.menu.map_drawn", "Next mission's map: drawn as usual")
                    : flow.DevMapOverridePending ? GameText.Format("dev.menu.map_pending", "Next mission built goes on: {0}", flow.DevMapName(next))
                    : GameText.Format("dev.menu.map_current", "This mission's map: {0}", flow.DevMapName(next));
                mapButton.text = showing == Side.Maps ? GameText.Get("dev.menu.map_close", "Close map list") : GameText.Get("dev.menu.map", "Next mission's map...");
            }
            unlockSquadButton.SetEnabled(flow.DevPreparing);
            scaleButton.SetEnabled(flow.DevPreparing);
            skipButton.SetEnabled(flow.DevPreparing);
            restartButton.SetEnabled(!flow.DevInBattle);
            restartButton.text = confirmRestart ? GameText.Get("dev.menu.restart_confirm", "Click again to restart") : GameText.Get("dev.menu.restart", "Restart campaign");

            if (showing == Side.Missions && !flow.DevCanJump) ShowSide(Side.None);
            if (showing != Side.None && sideStamp != flow.Version) BuildSide();
        }

        private void Restart()
        {
            if (!confirmRestart) { confirmRestart = true; return; }
            confirmRestart = false;
            Flow.DevRestartCampaign();
        }

        /// <summary>A cheat's events land at the current sim time: play them out even while the world is held for orders.</summary>
        private void Flush()
        {
            if (Director != null && Sim != null) Director.PlayUntil(Sim.Now);
        }

        // ------------------------------------------------------------------ the list beside the panel

        private void ShowSide(Side s)
        {
            showing = Flow != null ? s : Side.None;
            if (side == null) return;
            UiSpace.Show(side, showing != Side.None);
            if (showing != Side.None) BuildSide();
        }

        private void BuildSide()
        {
            var flow = Flow;
            sideList.Clear();
            sideStamp = flow != null ? flow.Version : -1;
            if (flow == null) return;
            if (showing == Side.Missions)
            {
                sideTitle.text = GameText.Get("dev.menu.jump_title", "Jump to the preparation of:");
                sideNote.text = "";
                int current = Campaign.DevRoster.MissionIndex;
                for (int i = 0; i < flow.DevMissionCount; i++)
                {
                    int index = i;
                    string label = (i + 1) + ". " + flow.DevMissionTitle(i) + (i == current ? GameText.Get("dev.menu.current", "  (current)") : "");
                    AddItem(label, i == current, () => { flow.DevJumpToMission(index); ShowSide(Side.None); });
                }
            }
            else if (showing == Side.Maps)
            {
                sideTitle.text = GameText.Get("dev.menu.map_title", "Put the next mission on:");
                sideNote.text = flow.DevInBattle
                    ? GameText.Get("dev.menu.map_note_battle", "In battle: the mission after this one.")
                    : GameText.Get("dev.menu.map_note", "A mission already made keeps its enemies and moves its objectives onto the new map's points.");
                string next = flow.DevNextMapId;
                if (flow.DevMapOverridePending) AddItem(GameText.Get("dev.menu.map_clear", "Draw it as usual"), false, () => { flow.DevOverrideMap(null); ShowSide(Side.None); });
                foreach (var id in flow.DevMapIds)
                {
                    string mapId = id;
                    AddItem(flow.DevMapName(id) + (id == next ? GameText.Get("dev.menu.current", "  (current)") : ""), id == next, () => { flow.DevOverrideMap(mapId); ShowSide(Side.None); });
                }
            }
        }

        private void AddItem(string text, bool current, System.Action act)
        {
            var b = new Button(act) { text = text, focusable = false };
            b.AddToClassList("dev-list-item");
            if (current) b.AddToClassList("dev-list-item--current");
            sideList.Add(b);
        }

        // ------------------------------------------------------------------ saved battles (BattleRecords)

        private MapTemplate CurrentMap { get { return launcher != null && launcher.Maps != null ? launcher.Maps.Current : null; } }

        private void SaveReplay()
        {
            if (Sim == null) return;
            var path = BattleRecords.Save(BattleRecords.Capture(Sim, CurrentMap, new BattleRecords.CatalogResolver(Catalog)));
            replayMessage.text = path != null ? GameText.Format("dev.menu.saved", "Saved: {0}", System.IO.Path.GetFileName(path)) : GameText.Get("dev.menu.save_failed", "Couldn't save (see the Console).");
            BuildReplays();
        }

        /// <summary>A button per saved battle (the newest 8), to play it back.</summary>
        private void BuildReplays()
        {
            if (replayList == null) return;
            replayList.Clear();
            var files = BattleRecords.List();
            replayEmpty.text = files.Count == 0 ? GameText.Format("dev.menu.no_replays", "No saved battles in {0}", BattleRecords.FolderPath) : "";
            UiSpace.Show(replayEmpty, files.Count == 0);
            foreach (var file in files.Take(8))
            {
                string f = file;
                var b = new Button(() => PlaySaved(f)) { text = GameText.Format("dev.menu.play", "Play {0}", System.IO.Path.GetFileNameWithoutExtension(file)), focusable = false };
                b.AddToClassList("dev-list-item");
                replayList.Add(b);
            }
        }

        private void PlaySaved(string file)
        {
            string error;
            var record = BattleRecords.Load(file, out error);
            if (record == null) { replayMessage.text = GameText.Format("dev.menu.read_failed", "Couldn't read it: {0}", error); return; }
            var resolver = new BattleRecords.CatalogResolver(Catalog);
            string refusal = BattleRecords.Refusal(record, resolver);
            if (refusal != null) { replayMessage.text = GameText.Format("dev.menu.refused", "Not played: {0}.", refusal); return; }   // refused, never played
            var map = BattleRecords.FindMap(record.MapName, Campaign != null ? Campaign.Campaign : null, CurrentMap);
            if (!string.IsNullOrEmpty(record.MapName) && map == null) { replayMessage.text = GameText.Format("dev.menu.unknown_map", "Not played: its map ({0}) isn't one this campaign knows.", record.MapName); return; }
            if (launcher == null) { replayMessage.text = GameText.Get("dev.menu.no_launcher", "No battle launcher in this scene."); return; }
            launcher.PlayRecord(record, map, resolver);
            replayMessage.text = GameText.Format("dev.menu.playing", "Playing {0}.", System.IO.Path.GetFileNameWithoutExtension(file));
        }
    }
}
