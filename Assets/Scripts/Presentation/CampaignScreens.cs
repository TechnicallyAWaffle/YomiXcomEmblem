using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Runs a campaign (CampaignDefinition) as a loop of screens over the squad roster (saved between sessions):
    ///   New campaign: pick how the squad starts: the tuned default loadouts or random ones (ProgressionConfig).
    ///   Preparation:  the next mission, its map set out behind the panel with the enemies on it (BattleLauncher.Preview),
    ///                 who they are, what it pays, and the squad with its Etchings.
    ///   Battle:       the launcher fights it. Afterwards the result (and what was earned); Continue goes on.
    ///   Upgrades:     after each win (and before the first mission if the squad starts with Grasp): every member, in any
    ///                 order (a tab each), spends Grasp on Form (stat rituals), Cognition (Etchings) and Knowledge
    ///                 (abilities), and can destroy what it has (Progression). Then the next mission.
    /// A win moves on to the next mission (built by the campaign's mission builder, or hand-made); a loss ends the run
    /// (CampaignDefinition.LossEndsRun) or retries it. After the last mission the campaign is complete. The scene reloads between battles, so each one starts clean; the roster's Stage says
    /// which screen comes up. While a campaign is set, the custom-battle screen (PreBattleSetup) stays off.
    /// Uses GUILayout: anything that changes the set of controls ends the GUI pass with GUIUtility.ExitGUI.
    /// </summary>
    public class CampaignScreens : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            Context = s.Context;
            Launcher = s.Launcher;
            TutorialRunner = s.Tutorial;
            newCampaign = s.NewCampaign;
            controls = s.Controls;
        }

        public BattleController Controller;
        public BattleContext Context;
        public BattleLauncher Launcher;
        public CampaignDefinition Campaign;
        [Tooltip("Resolves the roster's classes. Empty: Resources/ContentCatalog, else the campaign's squad and the missions' enemies.")]
        public ContentCatalog Catalog;
        [Tooltip("The tutorial offered on the new-campaign and preparation screens (empty: none). Its steps and text are edited on its asset.")]
        public TutorialDefinition Tutorial;
        [Tooltip("Plays the tutorial over its battle; added to this object if empty.")]
        public TutorialRunner TutorialRunner;
        public const string SaveFile = CampaignFlow.SaveFile;
        private const string TutorialSeenKey = "TacticsGame.TutorialPlayed";

        /// <summary>The campaign as state and rules (roster, screen, save, missions): this component draws it.</summary>
        public readonly CampaignFlow Flow = new CampaignFlow();
        private CampaignFlow F { get { return Flow; } }
        private ProgressionConfig Config { get { return F.Config; } }
        private EncounterDefinition Mission { get { return F.Mission; } }

        private NewCampaignView newCampaign;   // the new-campaign screen (UI Toolkit)
        private ControlsScreen controls;
        private Vector2 scroll;
        private GUIStyle head, title, small, card, wrapped, tipStyle, tabStyle, graspStyle, ritualStyle, holdStyle, formRowStyle;
        private static readonly Color OneAbilityCard = new Color(0.45f, 1f, 0.95f), UnitCard = new Color(1f, 0.9f, 0.7f);   // card tints
        private const float AbilityColumn = 330f;   // the upgrade panel's right column (names wrap rather than cut off)

        private void Start()
        {
            if (Campaign == null || Controller == null || Context == null || Launcher == null) { enabled = false; return; }
            if (Catalog == null) Catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourceName);
            if (Catalog == null) Catalog = CampaignFlow.FallbackCatalog(Campaign);
            F.Campaign = Campaign;
            F.Catalog = Catalog;
            F.ScreenShown += () => { scroll = Vector2.zero; holdKey = null; };
            F.PreviewMission = mission => Launcher.Preview(F.Roster, Catalog, mission, Config);
            F.LaunchMission = mission => Launcher.Launch(F.Roster, Catalog, mission, Config);
            Launcher.OnEncounterFinished += F.Finished;
            if (newCampaign != null)
            {
                newCampaign.StartChosen += start => F.ChooseStart(start);
                newCampaign.TutorialChosen += StartTutorial;
                newCampaign.ControlsChosen += () => { if (controls != null) controls.Open(); };
            }
            else Debug.LogError("CampaignScreens: no NewCampaignView on the battle root.", this);
            F.Load();
        }

        private void Update()
        {
            if (newCampaign != null)
                newCampaign.Show(enabled && F.Screen == CampaignScreen.NewCampaign, Campaign, Config, Tutorial != null ? Tutorial.Description : null, PlayerPrefs.GetInt(TutorialSeenKey, 0) != 0);
        }

        private void OnDestroy() { if (Launcher != null) Launcher.OnEncounterFinished -= F.Finished; }

        private void DrawSaveNotice()
        {
            if (string.IsNullOrEmpty(F.SaveNotice)) return;
            GUILayout.BeginArea(new Rect(20f, 20f, 620f, 110f), GUI.skin.box);
            GUILayout.Label(F.SaveNotice, wrapped);
            if (GUILayout.Button(GameText.Get("campaign.save_notice_ok", "OK"), GUILayout.Width(80f))) F.SaveNotice = null;
            GUILayout.EndArea();
        }

        // ------------------------------------------------------------------ dev menu (DevMenu)

        public SquadRoster DevRoster { get { return enabled ? F.Roster : null; } }

        // ------------------------------------------------------------------ the tutorial

        /// <summary>The tutorial's button (when there is one): bigger on the new-campaign screen, marked until it has been played once.</summary>
        private bool DrawTutorialButton(bool big)
        {
            if (Tutorial == null) return false;
            bool played = PlayerPrefs.GetInt(TutorialSeenKey, 0) != 0;
            string label = GameText.Get("campaign.tutorial", "Play the tutorial") + (big && !played ? GameText.Get("campaign.tutorial_new", "  (new players start here)") : "");
            if (big) GUILayout.Space(6f);
            return TipButton(new GUIContent(label, Tutorial.Description), GUILayout.Height(big ? 36f : 28f));
        }

        /// <summary>
        /// Fight the tutorial's battle with its own squad (a roster made for it, never saved: the campaign is untouched) while
        /// the TutorialRunner plays its steps. Leaving it reloads the scene, back to the screen the campaign was on.
        /// </summary>
        private void StartTutorial()
        {
            if (Tutorial == null) return;
            if (TutorialRunner == null) { Debug.LogError("CampaignScreens: no TutorialRunner on the battle root.", this); return; }
            TutorialRunner.Controller = Controller;
            if (TutorialRunner.Director == null) TutorialRunner.Director = Controller.Director;
            TutorialRunner.OnExit -= TutorialExited;
            TutorialRunner.OnExit += TutorialExited;

            var squad = new SquadRoster();
            var catalog = ScriptableObject.CreateInstance<ContentCatalog>();
            for (int i = 0; i < Tutorial.Squad.Count; i++)
            {
                var t = Tutorial.Squad[i];
                if (t == null || t.Unit == null) continue;
                if (!catalog.Units.Contains(t.Unit)) catalog.Units.Add(t.Unit);
                var m = new RosterMember { Id = "t" + (i + 1), Class = ContentCatalog.IdOf(t.Unit), HasLoadout = true };
                foreach (var a in t.Abilities) if (a != null) m.Loadout.Add(a.Id);
                squad.Members.Add(m);
            }
            F.EnterTutorial();
            PlayerPrefs.SetInt(TutorialSeenKey, 1);
            TutorialRunner.Begin(Tutorial);
            Launcher.Launch(squad, catalog, Tutorial.Map, new EncounterSpec { Id = "tutorial", Temperance = new TemperanceSettings { Enabled = false } }, "tutorial");
        }

        private void TutorialExited()
        {
            TutorialRunner.OnExit -= TutorialExited;
            Time.timeScale = 1f;   // the battle may have been held (frozen) when it was left
            Time.fixedDeltaTime = 0.02f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            UiScale.Begin();
            // A change queued mid-pass (Defer) lands here, before anything is laid out, so the Layout and Repaint passes that
            // follow see the same set of controls.
            if (deferred != null && Event.current.type == UnityEngine.EventType.Layout) { var d = deferred; deferred = null; d(); }
            if (head == null)
            {
                head = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
                title = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
                small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
                small.normal.textColor = new Color(0.8f, 0.8f, 0.8f);
                card = new GUIStyle(GUI.skin.button) { fontSize = 12, wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(8, 8, 8, 8) };
                wrapped = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true, richText = true };
                graspStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, richText = true, alignment = TextAnchor.MiddleLeft };
                ritualStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, richText = true };
                formRowStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(10, 10, 4, 4) };
                holdStyle = new GUIStyle(GUI.skin.box) { fontSize = 13, wordWrap = true, richText = true, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(6, 6, 4, 4) };
                holdStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
                tipStyle = new GUIStyle(small) { richText = true };   // the hover text: ability details
                tabStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, richText = true };   // the upgrade screen's member tabs
                popupStyle = new GUIStyle(GUI.skin.box) { fontSize = 12, wordWrap = true, richText = true, alignment = TextAnchor.UpperLeft, padding = new RectOffset(10, 10, 8, 8) };
                popupStyle.normal.textColor = new Color(0.92f, 0.92f, 0.92f);
            }
            hoverTip = null;
            hoverReal = UiScale.HoverIsReal();   // before any area or scroll view, where the event mouse is in plain GUI units
            switch (F.Screen)
            {
                // CampaignScreen.NewCampaign: the UI Toolkit screen (NewCampaignView, shown from Update).
                case CampaignScreen.ClassSelect: Panel(new Vector2(940f, 620f), true, DrawClassSelect); break;
                case CampaignScreen.Preparation: Panel(new Vector2(460f, 620f), false, DrawPreparation); break;
                case CampaignScreen.Results: DrawResults(); break;
                case CampaignScreen.Upgrades: Panel(new Vector2(1000f, 640f), true, DrawUpgrades); break;
                case CampaignScreen.Finished: Panel(new Vector2(520f, 220f), true, DrawFinished); break;
            }
            DrawSaveNotice();
            DrawHoverPopup();
        }

        /// <summary>What a control shows on hover: text (an Etching's description, a ritual...), or an ability's popup, the same
        /// one the battle shows (AbilityTipPanel), with the member's numbers when there is one. A string converts to one.</summary>
        private sealed class Hover
        {
            public string Text;
            public ActionDefinition Ability;
            public RosterMember Member;
            public static implicit operator Hover(string text) { return string.IsNullOrEmpty(text) ? null : new Hover { Text = text }; }
        }

        // What is under the cursor on the upgrade and class screens, taken while repainting (TrackTip).
        private Hover hoverTip;
        private bool hoverReal;   // UiScale.HoverIsReal this pass: off when the GUI event's mouse is stale (touchpads) or the cursor is away
        private GUIStyle popupStyle;
        private const float PopupWidth = 360f;

        /// <summary>
        /// The hover text of the control under the cursor (GUI.tooltip), taken only while repainting: that is when IMGUI works out
        /// what is hovered, and on other events GUI.tooltip can still hold an earlier frame's text.
        /// </summary>
        private void TakeTooltip() { }   // the hover text is taken by the controls themselves now (TrackTip): GUI.tooltip stuck in builds

        /// <summary>A label with hover text: drawn without Unity's tooltip (GUI.tooltip can keep the last hovered control's
        /// text in a build), its text taken for the popup only while the real cursor is over it (TrackTip).</summary>
        private void TipLabel(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            GUILayout.Label(content.text, style, options);
            TrackTip(content.tooltip);
        }

        /// <summary>A button with hover text, as TipLabel.</summary>
        private bool TipButton(GUIContent content, params GUILayoutOption[] options)
        {
            return TipButton(content, GUI.skin.button, options);
        }

        private bool TipButton(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            bool clicked = GUILayout.Button(content.text, style, options);
            TrackTip(content.tooltip);
            return clicked;
        }

        /// <summary>A label with an ability's popup (or any Hover) on hover.</summary>
        private void TipLabel(string text, Hover tip, GUIStyle style, params GUILayoutOption[] options)
        {
            GUILayout.Label(text, style, options);
            TrackTip(tip);
        }

        /// <summary>A button with an ability's popup (or any Hover) on hover.</summary>
        private bool TipButton(string text, Hover tip, params GUILayoutOption[] options)
        {
            bool clicked = GUILayout.Button(text, GUI.skin.button, options);
            TrackTip(tip);
            return clicked;
        }

        /// <summary>
        /// The control just drawn shows 'tip' if it is under the cursor right now: only while repainting (when its rect is
        /// final), only when the hover is real (UiScale.HoverIsReal: focused window, the GUI's mouse where the OS cursor is), and
        /// the text is cleared at the start of every pass, so nothing lingers once the cursor leaves.
        /// </summary>
        private void TrackTip(Hover tip)
        {
            if (Event.current.type != UnityEngine.EventType.Repaint || tip == null || !hoverReal) return;
            if (GUILayoutUtility.GetLastRect().Contains(Event.current.mousePosition)) hoverTip = tip;
        }

        /// <summary>The hover popup just above the cursor (below it when there is no room above), kept on screen: an ability's
        /// popup as the battle draws it (AbilityTipPanel), its Composed and Diverged forms side by side; else the text.</summary>
        private void DrawHoverPopup()
        {
            if (hoverTip == null || (F.Screen != CampaignScreen.Upgrades && F.Screen != CampaignScreen.ClassSelect) || !hoverReal) return;
            Vector2 mouse = UiScale.CursorGui;
            if (hoverTip.Ability != null) { DrawAbilityPopup(hoverTip.Ability, hoverTip.Member, mouse); return; }
            var content = new GUIContent(hoverTip.Text);
            float h = popupStyle.CalcHeight(content, PopupWidth);
            var rect = PopupRect(mouse, PopupWidth, h);
            GUI.Box(rect, GUIContent.none);
            GUI.Box(rect, GUIContent.none);   // doubled for a more opaque background with the default skin
            GUI.Box(rect, content, popupStyle);
        }

        // A popup of w x h by the cursor: centred above it, below it when there is no room above, kept on screen.
        private static Rect PopupRect(Vector2 mouse, float w, float h)
        {
            float x = Mathf.Clamp(mouse.x - w / 2f, 4f, UiScale.Width - w - 4f);
            float y = mouse.y - h - 14f;
            if (y < 4f) y = Mathf.Max(4f, Mathf.Min(mouse.y + 24f, UiScale.Height - h - 4f));
            return new Rect(x, y, w, h);
        }

        private const float PopupPairGap = 6f;

        /// <summary>An ability's popup by the cursor, with the member's numbers (none: the ability's own). A Forsaken ability
        /// shows both forms: side by side when they fit across the screen, else one over the other.</summary>
        private void DrawAbilityPopup(ActionDefinition a, RosterMember m, Vector2 mouse)
        {
            var u = m != null ? PreviewFor(m) : null;
            var popups = new List<TipContent>();
            if (a.DivergedVersion == null) popups.Add(TipContent.For(a, u));
            else
            {
                popups.Add(TipContent.For(a, u, null, GameText.Get("campaign.form.composed", "Composed")));
                popups.Add(TipContent.For(a.DivergedVersion, u, null, GameText.Get("campaign.form.diverged", "Diverged")));
            }
            int n = popups.Count;
            bool across = n * AbilityTipPanel.Width + (n - 1) * PopupPairGap <= UiScale.Width - 8f;
            float maxWidth = across ? (UiScale.Width - 8f - (n - 1) * PopupPairGap) / n : UiScale.Width - 8f;
            float maxHeight = across ? UiScale.Height - 8f : (UiScale.Height - 8f - (n - 1) * PopupPairGap) / n;
            var widths = popups.Select(p => AbilityTipPanel.WidthToFit(p, maxHeight, Mathf.Min(AbilityTipPanel.MaxWidth, maxWidth))).ToList();
            var heights = popups.Select((p, i) => AbilityTipPanel.Height(p, widths[i])).ToList();
            float totalW = across ? widths.Sum() + (n - 1) * PopupPairGap : widths.Max();
            float totalH = across ? heights.Max() : heights.Sum() + (n - 1) * PopupPairGap;
            var area = PopupRect(mouse, totalW, totalH);
            float x = area.x, y = area.y;
            for (int i = 0; i < n; i++)
            {
                AbilityTipPanel.Draw(new Rect(x, y, widths[i], heights[i]), popups[i]);
                if (across) x += widths[i] + PopupPairGap; else y += heights[i] + PopupPairGap;
            }
        }

        /// <summary>A panel: centred, or (for preparation) on the left so the map stays in view.</summary>
        private void Panel(Vector2 size, bool centred, System.Action draw)
        {
            float w = Mathf.Min(size.x, UiScale.Width - 40f), h = Mathf.Min(size.y, UiScale.Height - 40f);
            var area = centred ? new Rect((UiScale.Width - w) / 2f, (UiScale.Height - h) / 2f, w, h) : new Rect(20f, (UiScale.Height - h) / 2f, w, h);
            GUI.Box(area, GUIContent.none);
            GUI.Box(area, GUIContent.none);   // doubled for a more opaque background with the default skin
            GUILayout.BeginArea(new Rect(area.x + 14f, area.y + 10f, area.width - 28f, area.height - 20f));
            draw();
            GUILayout.EndArea();
        }

        // ------------------------------------------------------------------ picking the squad's classes

        /// <summary>
        /// Pick the squad: the classes on the left (click one to inspect it), the inspected one's description, stats and
        /// starting abilities on the right, with a button to put it in or take it out. Begins once the squad is full.
        /// </summary>
        private void DrawClassSelect()
        {
            var pool = F.ClassPool();
            int size = Mathf.Max(1, Campaign.SquadSize);
            if (F.InspectedClass == null || !pool.Contains(F.InspectedClass)) F.InspectedClass = pool.Count > 0 ? pool[0] : null;
            GUILayout.Label(GameText.Get("campaign.classes.title", "Choose your squad"), title);
            GUILayout.Label(GameText.Format("campaign.classes.intro", "Pick {0} classes. Click a class to inspect it, then add it to the squad.", size), small);
            GUILayout.Space(8f);
            bool begin = false, back = false;
            GUILayout.BeginHorizontal();

            // ---- the classes
            GUILayout.BeginVertical(GUILayout.Width(230f));
            foreach (var c in pool)
            {
                bool inSquad = F.PickedClasses.Contains(c);
                var old = GUI.backgroundColor;
                if (c == F.InspectedClass) GUI.backgroundColor = OneAbilityCard;
                if (GUILayout.Button((inSquad ? "[x]  " : "[  ]  ") + c.DisplayName, GUILayout.Height(40f))) F.InspectedClass = c;
                GUI.backgroundColor = old;
            }
            GUILayout.FlexibleSpace();
            GUILayout.Label(GameText.Format("campaign.classes.squad", "Squad: {0} / {1}", F.PickedClasses.Count, size), head);
            foreach (var c in F.PickedClasses) GUILayout.Label(c.DisplayName, wrapped);
            GUILayout.EndVertical();
            GUILayout.Space(14f);

            // ---- the inspected class
            GUILayout.BeginVertical();
            var u = F.InspectedClass;
            if (u != null)
            {
                scroll = GUILayout.BeginScrollView(scroll);
                GUILayout.Label(u.DisplayName, title);
                if (!string.IsNullOrEmpty(u.Description)) { GUILayout.Label(u.Description, wrapped); GUILayout.Space(6f); }
                GUILayout.Label(GameText.Get("campaign.classes.stats", "Stats"), head);
                GUILayout.Label(GameText.Format("campaign.classes.stats_line1", "Health {0:0}     Max strain {1:0}     Move speed {2:0.#} m/s", u.MaxHealth, u.MaxStrain, u.MoveSpeed), wrapped);
                GUILayout.Label(GameText.Format("campaign.classes.stats_line2", "Dodge {0:0}%     Block {1:0}%     Dash {2:0.#}m", u.BaseDodge * 100f, u.BaseBlock * 100f, u.DashDistance), wrapped);
                GUILayout.Space(6f);
                GUILayout.Label(GameText.Get("campaign.classes.starting", "Starting abilities"), head);
                var start = Config != null ? Config.StartFor(u) : null;
                if (u.BasicAttack != null) TipLabel(PairName(u.BasicAttack) + "  (basic attack)", AbilityTip(u.BasicAttack, null), wrapped);
                if (F.PendingStart == LoadoutStart.Default && start != null && start.DefaultAbilities.Count > 0)
                {
                    foreach (var a in start.DefaultAbilities) if (a != null) TipLabel(PairName(a), AbilityTip(a, null), wrapped);
                }
                else GUILayout.Label(string.Format("{0} of its abilities, at random.", start != null ? start.RandomCount : 3), small);
                var later = u.Actions.FindAll(a => a != null && a != u.BasicAttack && (F.PendingStart != LoadoutStart.Default || start == null || !start.DefaultAbilities.Contains(a)));
                if (later.Count > 0)
                {
                    GUILayout.Space(6f);
                    GUILayout.Label(F.PendingStart == LoadoutStart.Default ? GameText.Get("campaign.classes.later", "Can unlock later") : GameText.Get("campaign.classes.all", "All its abilities"), head);
                    foreach (var a in later) TipLabel(PairName(a), AbilityTip(a, null), wrapped);
                }
                GUILayout.EndScrollView();
                GUILayout.Space(6f);
                bool inSquad = F.PickedClasses.Contains(u);
                bool full = F.PickedClasses.Count >= size;
                GUI.enabled = inSquad || !full;
                if (GUILayout.Button(inSquad ? GameText.Get("campaign.classes.remove", "Remove from squad") : full ? GameText.Get("campaign.classes.full", "Squad is full") : GameText.Get("campaign.classes.add", "Add to squad"), GUILayout.Height(34f)))
                {
                    if (inSquad) F.PickedClasses.Remove(u); else F.PickedClasses.Add(u);
                }
                GUI.enabled = true;
            }
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            back = GUILayout.Button(GameText.Get("campaign.classes.back", "Back"), GUILayout.Width(120f), GUILayout.Height(36f));
            GUI.enabled = F.PickedClasses.Count == size;
            begin = GUILayout.Button(F.PickedClasses.Count == size ? GameText.Get("campaign.classes.begin", "Begin campaign") : GameText.Format("campaign.classes.pick_more", "Pick {0} more", size - F.PickedClasses.Count), GUILayout.Height(36f));
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            TakeTooltip();
            if (back) { F.Screen = CampaignScreen.NewCampaign; GUIUtility.ExitGUI(); }
            if (begin) { F.NewCampaign(F.PendingStart, new List<UnitDefinition>(F.PickedClasses)); GUIUtility.ExitGUI(); }
        }

        /// <summary>
        /// The mission briefing: the mission's title, its objectives (each with what it does; none: defeat every enemy), and
        /// the enemies it holds (each kind once, with how many in all, reinforcements included); then the buttons.
        /// </summary>
        private void DrawPreparation()
        {
            var mission = Mission;
            if (mission == null) { GUILayout.Label(GameText.Get("prep.no_mission", "No mission set up."), head); return; }
            GUILayout.Label(mission.Title, title);
            if (!string.IsNullOrEmpty(F.Message)) GUILayout.Label(F.Message, small);   // what a dev tool just did
            GUILayout.Space(6f);
            scroll = GUILayout.BeginScrollView(scroll);
            var objectives = mission.Spec.Objectives != null ? mission.Spec.Objectives.FindAll(o => o != null && o.Unit != null) : new List<ObjectiveEntry>();
            Line(objectives.Count > 1 ? GameText.Get("prep.objectives", "Objectives") : GameText.Get("prep.objective_head", "Objective"), head);
            if (objectives.Count == 0) Line(GameText.Get("prep.objective_none", "Defeat every enemy."), wrapped);
            foreach (var o in objectives)
            {
                string name = o.Carrier != null ? GameText.Format("prep.objective_carried", "{0}   (carried by a {1})", o.Unit.DisplayName, o.Carrier.DisplayName) : o.Unit.DisplayName;
                Line(name, wrapped);
                if (!string.IsNullOrEmpty(o.Unit.Description)) Line(o.Unit.Description, small);
            }
            GUILayout.Space(8f);
            Line(GameText.Get("prep.enemies", "Enemies"), head);
            var counts = new List<KeyValuePair<UnitDefinition, int>>();   // each kind once, in the order they first come
            foreach (var e in mission.Spec.Enemies)
            {
                if (e == null || e.Unit == null) continue;
                int i = counts.FindIndex(c => c.Key == e.Unit);
                if (i < 0) counts.Add(new KeyValuePair<UnitDefinition, int>(e.Unit, Mathf.Max(1, e.Count)));
                else counts[i] = new KeyValuePair<UnitDefinition, int>(e.Unit, counts[i].Value + Mathf.Max(1, e.Count));
            }
            foreach (var c in counts) Line(GameText.Format("prep.enemy_count", "{0} x{1}", c.Key.DisplayName, c.Value), wrapped);
            GUILayout.EndScrollView();
            GUILayout.Space(6f);
            bool go = GUILayout.Button(GameText.Get("prep.start", "Start mission"), GUILayout.Height(40f));
            bool restart = GUILayout.Button(GameText.Get("prep.new_campaign", "New campaign"), GUILayout.Height(28f));
            bool tutorialPrep = DrawTutorialButton(false);
            if (go) { F.StartMission(); GUIUtility.ExitGUI(); }
            if (restart) { F.Screen = CampaignScreen.NewCampaign; GUIUtility.ExitGUI(); }
            if (tutorialPrep) { StartTutorial(); GUIUtility.ExitGUI(); }
        }

        /// <summary>A label, unless its GameText line was emptied (hidden).</summary>
        private static void Line(string text, GUIStyle style)
        {
            if (GameText.Shown(text)) GUILayout.Label(text, style);
        }

        private void DrawResults()
        {
            if (F.Result == null || Controller.Sim == null || Controller.Sim.Outcome == BattleOutcome.InProgress) return;
            // One row at the top, under the battle's own banner (BattleHUD), so the replay plays in the clear.
            float w = 640f, x = UiScale.Width / 2f - w / 2f, y = 78f;
            var box = new GUIStyle(GUI.skin.box) { fontSize = 18, alignment = TextAnchor.MiddleCenter, wordWrap = true, richText = true };
            string text = F.Result.Won
                ? GameText.Format("results.victory", "Victory   <size=14>every member +{0} max Grasp</size>", F.Result.GraspEarned)
                : F.Roster.Stage == CampaignStage.Lost ? GameText.Get("results.defeat_run_over", "Defeat   <size=14>the run is over</size>") : GameText.Get("results.defeat_retry", "Defeat   <size=14>try the mission again</size>");
            GUI.Box(new Rect(x, y, w - 230f, 42f), text, box);
            string next = F.Roster.Stage == CampaignStage.Upgrading ? GameText.Get("results.to_upgrades", "Continue to upgrades") : F.Roster.Stage == CampaignStage.Finished || F.Roster.Stage == CampaignStage.Lost ? GameText.Get("results.continue", "Continue") : GameText.Get("results.to_preparation", "Back to preparation");
            if (GUI.Button(new Rect(x + w - 220f, y + 3f, 220f, 36f), next)) SceneManager.LoadScene(SceneManager.GetActiveScene().name);
        }

        private void DrawFinished()
        {
            bool lost = F.Roster != null && F.Roster.Stage == CampaignStage.Lost;
            GUILayout.Label(lost ? GameText.Get("finished.lost_title", "The run is over") : GameText.Get("finished.won_title", "Campaign complete"), title);
            GUILayout.Label(lost ? GameText.Format("finished.lost_text", "The squad fell on mission {0} of {1}.", F.Roster.MissionIndex + 1, Campaign.MissionCount)
                                 : GameText.Format("finished.won_text", "All {0} missions won.", Campaign.MissionCount), small);
            GUILayout.Space(10f);
            if (GUILayout.Button(lost ? GameText.Get("finished.new_run", "New run") : GameText.Get("finished.new_campaign", "New campaign"), GUILayout.Height(36f))) { F.Screen = CampaignScreen.NewCampaign; GUIUtility.ExitGUI(); }
        }

        // ------------------------------------------------------------------ upgrades: Form, Cognition, Knowledge

        private enum UpgradeTab { Form, Cognition, Knowledge }
        private UpgradeTab upgradeTab = UpgradeTab.Cognition;
        private static readonly Color OverColor = new Color(1f, 0.48f, 0.42f);

        /// <summary>
        /// The upgrade phase: a tab per member, in any order, and for the shown one its Grasp (used / max, and the strain an
        /// overburdened unit gains in battle). Three kinds of upgrade, a tab each: Form (stat rituals), Cognition (the offered
        /// Etchings: taking one draws a fresh set) and Knowledge (abilities to learn). Beside them what the member has; holding
        /// the mouse on an ability or Etching destroys it. Done whenever the player says so.
        /// </summary>
        private void DrawUpgrades()
        {
            var config = Config;
            if (config == null) { GUILayout.Label(GameText.Get("upgrades.no_config", "This campaign has no progression config."), small); return; }
            if (F.MemberIndex < 0 || F.MemberIndex >= F.Roster.Members.Count) F.MemberIndex = 0;
            var m = F.Roster.Members[F.MemberIndex];
            var def = Catalog.Unit(m.Class);

            DrawMemberTabs();
            if (def == null) { GUILayout.Label(GameText.Get("upgrades.no_class", "This member's class is missing from the catalog."), small); DrawFinishButton(); return; }
            GUILayout.BeginHorizontal();
            GUILayout.Label(def.DisplayName, title, GUILayout.Width(260f));
            DrawGraspLine(m);
            GUILayout.EndHorizontal();
            GUILayout.Label(F.Message ?? "", small);

            if (F.EtchingId != null) { DrawAbilityPicker(m, def, config.Etching(F.EtchingId)); return; }

            GUILayout.BeginHorizontal();
            foreach (UpgradeTab t in System.Enum.GetValues(typeof(UpgradeTab)))
            {
                var old = GUI.backgroundColor;
                if (t == upgradeTab) GUI.backgroundColor = new Color(1f, 0.85f, 0.4f);
                if (GUILayout.Button(TabName(t), tabStyle, GUILayout.Height(38f), GUILayout.Width(150f)) && t != upgradeTab)
                {
                    upgradeTab = t; scroll = Vector2.zero; F.Message = null;
                    GUI.backgroundColor = old;
                    GUIUtility.ExitGUI();
                }
                GUI.backgroundColor = old;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);

            scroll = GUILayout.BeginScrollView(scroll);
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(GUILayout.Width(600f));
            switch (upgradeTab)
            {
                case UpgradeTab.Form: DrawForm(m, def, config); break;
                case UpgradeTab.Cognition: DrawCognition(m, def, config); break;
                case UpgradeTab.Knowledge: DrawKnowledge(m, def, config); break;
            }
            GUILayout.EndVertical();
            GUILayout.Space(12f);
            GUILayout.BeginVertical(GUILayout.Width(AbilityColumn));
            DrawHeld(m, def, config);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            DrawFinishButton();
        }

        /// <summary>An upgrade tab's button: its name and what it upgrades.</summary>
        private static string TabName(UpgradeTab t)
        {
            switch (t)
            {
                case UpgradeTab.Form: return GameText.Get("upgrades.tab_form", "Form\n<size=11>stats</size>");
                case UpgradeTab.Cognition: return GameText.Get("upgrades.tab_cognition", "Cognition\n<size=11>Etchings</size>");
                default: return GameText.Get("upgrades.tab_knowledge", "Knowledge\n<size=11>abilities</size>");
            }
        }

        /// <summary>"Grasp 140 / 200 (60 free)", or how far over it is and the strain that costs in battle.</summary>
        private void DrawGraspLine(RosterMember m)
        {
            int used = Progression.UsedGrasp(m), max = Progression.MaxGrasp(m, Config);
            string text = used > max
                ? GameText.Format("upgrades.grasp_over", "Grasp {0} / {1}   <color=#FF7A6A><b>OVERBURDENED</b>: {2} over, +{3:0.#} strain per second in battle</color>", used, max, used - max, Progression.OverburdenStrain(m, Config))
                : GameText.Format("upgrades.grasp", "Grasp {0} / {1}   <color=#BBBBBB>({2} free)</color>", used, max, max - used);
            GUILayout.Label(text, graspStyle, GUILayout.Height(30f));
        }

        // Form: the stat whose rituals are open (null: none; click a stat to open them).
        private StatId? formStat;

        /// <summary>
        /// Form: each stat as a row (its value and what the rituals made it); clicking one opens its rituals beneath it, each
        /// with what it does and its Grasp, red if doing it would overburden the member. Click the stat again to close them.
        /// </summary>
        private void DrawForm(RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            GUILayout.Label(GameText.Get("upgrades.form", "Form"), head);
            GUILayout.Label(GameText.Get("upgrades.form_text", "Pick a stat to perform a ritual on it. Rituals change a stat by a share of its base value and stack; Perpetuate resets a stat and locks it for good."), small);
            GUILayout.Space(4f);
            foreach (var f in config.FormStats)
            {
                if (f == null) continue;
                bool locked = Progression.IsLocked(m, f.Stat);
                float share = Progression.RitualShare(m, f.Stat, config);
                float baseValue = StatValue(def, f.Stat);
                float now = baseValue + share * Progression.StatBase(def, f.Stat, config);
                string state = locked ? GameText.Get("upgrades.form_locked", "<color=#E6C27F>PERPETUATED</color>")
                             : Mathf.Abs(share) < 1e-4f ? GameText.Get("upgrades.form_base", "base")
                             : share > 0f ? GameText.Format("upgrades.form_raised", "<color=#9BE69B>+{0:0}%</color>", share * 100f)
                             : GameText.Format("upgrades.form_lowered", "<color=#FF7A6A>-{0:0}%</color>", -share * 100f);
                bool open = formStat.HasValue && formStat.Value == f.Stat;
                var old = GUI.backgroundColor;
                if (open) GUI.backgroundColor = new Color(1f, 0.85f, 0.4f);
                bool clicked = GUILayout.Button(GameText.Format("upgrades.form_stat", "<b>{0}</b>   {1}   {2}", f.Name, FormValue(f.Stat, locked ? baseValue : now), state),
                                                formRowStyle, GUILayout.Height(30f));
                GUI.backgroundColor = old;
                if (clicked) { formStat = open ? (StatId?)null : f.Stat; GUIUtility.ExitGUI(); }
                if (open) DrawRituals(m, def, f, config);
            }
        }

        /// <summary>The open stat's rituals: a button each (red when it would overburden), what it does beside it.</summary>
        private void DrawRituals(RosterMember m, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            if (Progression.IsLocked(m, f.Stat))
            {
                GUILayout.Label(GameText.Format("upgrades.ritual_locked_text", "    {0} is Perpetuated: no ritual can change it.", f.Name), small);
                GUILayout.Space(4f);
                return;
            }
            foreach (var r in config.Rituals)
            {
                if (r == null) continue;
                string why;
                bool can = Progression.CanDoRitual(m, r, f.Stat, config, out why);
                bool over = can && Progression.RitualOverburdens(m, r, f.Stat, config);
                GUILayout.BeginHorizontal();
                GUILayout.Space(18f);
                string label = r.GraspBonus > 0 ? GameText.Format("upgrades.ritual_bonus", "{0}\n<size=10>+{1} max</size>", r.Name, r.GraspBonus)
                                                : GameText.Format("upgrades.ritual_cost", "{0}\n<size=10>{1}</size>", r.Name, r.GraspCost);
                var old = GUI.backgroundColor;
                if (over) { GUI.backgroundColor = new Color(1f, 0.25f, 0.2f); label = "<color=#FF8A7A>" + label + "</color>"; }   // red: it would overburden
                GUI.enabled = can;
                bool clicked = TipButton(new GUIContent(label, RitualTip(r, def, f, config)), ritualStyle, GUILayout.Width(96f), GUILayout.Height(36f));
                GUI.enabled = true;
                GUI.backgroundColor = old;
                string effect = RitualEffect(r, def, f, config) + (over ? GameText.Get("upgrades.ritual_overburdens", "   <color=#FF7A6A>(overburdens)</color>") : "");
                GUILayout.Label(effect, wrapped, GUILayout.Height(36f));
                GUILayout.EndHorizontal();
                if (clicked)
                {
                    var done = Progression.DoRitual(m, r.Id, f.Stat, config, new System.Random(System.Environment.TickCount));
                    if (done != null)
                    {
                        F.Save();
                        F.Message = done.Locks ? GameText.Format("upgrades.msg_perpetuated", "{0} Perpetuated.", f.Name)
                                : GameText.Format("upgrades.msg_ritual", "{0}: {1} {2:+0;-0}% of base.", r.Name, f.Name, done.Share * f.Effectiveness * 100f);
                    }
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.Space(6f);
        }

        /// <summary>A ritual's effect on a stat in a line: "+1.5 to +4.5 m/s", "-30%, +20 max Grasp", "back to base, locked".</summary>
        private static string RitualEffect(RitualDefinition r, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            if (r.Kind == RitualKind.Perpetuate) return GameText.Get("upgrades.ritual_effect_lock", "back to its base value, locked for good");
            float b = Progression.RitualStep(def, f.Stat, config);
            float lo = r.MinShare * b, hi = r.MaxShare * b;
            string sign = r.Kind == RitualKind.Lower ? "-" : "+";
            string range = Mathf.Abs(hi - lo) > 1e-4f ? sign + FormValue(f.Stat, lo, true) + GameText.Get("upgrades.ritual_tip_to", " to ") + sign + FormValue(f.Stat, hi, true)
                                                      : sign + FormValue(f.Stat, lo, true);
            return r.GraspBonus > 0 ? GameText.Format("upgrades.ritual_effect_bonus", "{0}, +{1} max Grasp", range, r.GraspBonus) : range;
        }

        private string RitualTip(RitualDefinition r, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(GameText.Format("upgrades.ritual_tip_title", "<b>{0}</b> on {1}", r.Name, f.Name));
            if (!string.IsNullOrEmpty(r.Description)) sb.Append("\n").Append(r.DescriptionFor(Progression.Effectiveness(f.Stat, config)));
            float b = Progression.RitualStep(def, f.Stat, config);
            if (r.Kind != RitualKind.Perpetuate)
            {
                float lo = r.MinShare * b, hi = r.MaxShare * b;
                string sign = r.Kind == RitualKind.Lower ? "-" : "+";
                sb.Append("\n").Append(sign).Append(FormValue(f.Stat, lo, true));
                if (Mathf.Abs(hi - lo) > 1e-4f) sb.Append(GameText.Get("upgrades.ritual_tip_to", " to ")).Append(sign).Append(FormValue(f.Stat, hi, true));
            }
            sb.Append("\n").Append(r.GraspBonus > 0 ? GameText.Format("upgrades.ritual_tip_bonus", "<color=#BBBBBB>{0} Grasp, +{1} max Grasp</color>", r.GraspCost, r.GraspBonus)
                                                   : GameText.Format("upgrades.ritual_tip_cost", "<color=#BBBBBB>{0} Grasp</color>", r.GraspCost));
            return sb.ToString();
        }

        /// <summary>A stat's base value on the class (before any floor: what the unit really has).</summary>
        private static float StatValue(UnitDefinition def, StatId stat)
        {
            return Progression.StatBase(def, stat, null);
        }

        private static string FormValue(StatId stat, float v, bool change = false)
        {
            switch (stat)
            {
                case StatId.Dodge: return (v * 100f).ToString("0.#") + "%";
                case StatId.ActionSpeed: return change ? (v * 100f).ToString("0.#") + "%" : "x" + v.ToString("0.00");
                case StatId.MoveSpeed: return v.ToString("0.##") + " m/s";
                case StatId.StrainRecovery: return v.ToString("0.##") + "/s";
                case StatId.DashDistance: return v.ToString("0.#") + "m";
            }
            return v.ToString("0.#");
        }

        /// <summary>Cognition: the offered Etchings as cards; taking one uses its Grasp and draws a fresh set.</summary>
        private void DrawCognition(RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            GUILayout.Label(GameText.Get("upgrades.cognition", "Cognition"), head);
            GUILayout.Label(GameText.Format("upgrades.cognition_text", "Taking an Etching uses {0} Grasp now; each one held adds {1} to the price of the next. Taking one draws a fresh set.",
                Progression.EtchingPrice(m, config), config.EtchingGraspStep), small);
            GUILayout.Space(4f);
            if (m.Offer.Count == 0) GUILayout.Label(GameText.Get("upgrades.cognition_none", "No Etchings to offer."), small);
            for (int i = 0; i < m.Offer.Count; i += 3)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < Mathf.Min(i + 3, m.Offer.Count); j++) EtchingCard(m, def, config.Etching(m.Offer[j]));
                GUILayout.EndHorizontal();
            }
        }

        /// <summary>Knowledge: the abilities offered this phase, each at the price learning one costs now.</summary>
        private void DrawKnowledge(RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            int price = Progression.AbilityPrice(m, config);
            int free = Progression.MaxGrasp(m, config) - Progression.UsedGrasp(m);
            GUILayout.Label(GameText.Get("upgrades.knowledge", "Knowledge"), head);
            GUILayout.Label(GameText.Format("upgrades.knowledge_text", "Learning an ability uses {0} Grasp now; each one learned adds {1} to the price of the rest.", price, config.AbilityGraspStep), small);
            GUILayout.Space(4f);
            var offered = m.AbilityOffer.ConvertAll(id => def.Actions.Find(a => a != null && a.Id == id)).FindAll(a => a != null && !m.Unlocked.Contains(a.Id));
            if (offered.Count == 0) GUILayout.Label(Progression.Locked(m, def).Count == 0 ? GameText.Get("upgrades.knowledge_all", "Every ability learned.") : GameText.Get("upgrades.knowledge_none", "Nothing left to learn this time."), small);
            foreach (var a in offered)
            {
                GUILayout.BeginHorizontal();
                TipLabel(PairName(a), AbilityTip(a, m), wrapped, GUILayout.Width(420f));
                string label = price > free ? GameText.Format("upgrades.learn_over", "Learn: {0} Grasp  (over)", price) : GameText.Format("upgrades.learn", "Learn: {0} Grasp", price);
                var old = GUI.backgroundColor;
                if (price > free) GUI.backgroundColor = OverColor;
                bool learn = GUILayout.Button(label, GUILayout.Width(160f), GUILayout.Height(26f));
                GUI.backgroundColor = old;
                GUILayout.EndHorizontal();
                if (learn) { Progression.Learn(m, a, config); F.Save(); F.Message = GameText.Format("upgrades.msg_learned", "{0} learned.", PairName(a)); GUIUtility.ExitGUI(); }
            }
        }

        /// <summary>What the member has: its abilities and Etchings (hold the mouse on one to destroy it) and its rituals.</summary>
        private void DrawHeld(RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            GUILayout.Label(GameText.Get("upgrades.held_abilities", "Abilities"), head);
            GUILayout.Label(GameText.Format("upgrades.destroy_hint", "Hold the mouse on an ability or Etching for {0:0.#}s to destroy it: its Grasp is freed, max Grasp -{1}.", config.DestroyHoldSeconds, config.DestroyGraspLoss), small);
            if (def.BasicAttack != null) TipLabel(GameText.Format("upgrades.basic_attack", "{0}  (basic attack)", PairName(def.BasicAttack)), AbilityTip(def.BasicAttack, m), wrapped);
            foreach (var a in def.Actions)
            {
                if (a == null || a == def.BasicAttack || !m.Unlocked.Contains(a.Id)) continue;
                var use = m.AbilityGrasp.Find(g => g.Id == a.Id);
                string text = use != null ? GameText.Format("upgrades.held_ability", "{0}  <color=#BBBBBB>{1}</color>", PairName(a), use.Grasp) : PairName(a);
                if (HoldToDestroy("a:" + a.Id, text, AbilityTip(a, m)))
                {
                    var gone = a;
                    Defer(() => { Progression.DestroyAbility(m, gone.Id, config); F.Save(); F.Message = GameText.Format("upgrades.msg_destroyed", "{0} destroyed.", PairName(gone)); });
                }
            }
            GUILayout.Space(8f);
            GUILayout.Label(GameText.Get("upgrades.held_etchings", "Etchings"), head);
            if (m.Etchings.Count == 0) GUILayout.Label(GameText.Get("upgrades.held_none", "None yet."), small);
            var abilities = Progression.Abilities(m, def);
            for (int i = 0; i < m.Etchings.Count; i++)
            {
                var p = m.Etchings[i];
                var e = config.Etching(p.Id);
                var on = string.IsNullOrEmpty(p.ActionId) ? null : abilities.Find(a => a.Id == p.ActionId);
                var also = string.IsNullOrEmpty(p.SecondActionId) ? null : abilities.Find(a => a.Id == p.SecondActionId);
                string where = on == null ? "" : also != null ? GameText.Format("upgrades.etched_on_two", "  on {0} and {1}", PairName(on), PairName(also)) : GameText.Format("upgrades.etched_on", "  on {0}", PairName(on));
                string text = GameText.Format("upgrades.held_etching", "{0}{1}  <color=#BBBBBB>{2}</color>", e != null ? e.Name : p.Id, where, p.Grasp);
                if (HoldToDestroy("e:" + i + ":" + p.Id, text, EtchingTip(e, on)))
                {
                    int index = i; string name = e != null ? e.Name : p.Id;
                    Defer(() => { Progression.DestroyEtching(m, index, config); F.Save(); F.Message = GameText.Format("upgrades.msg_destroyed", "{0} destroyed.", name); });
                }
            }
            if (m.Rituals.Count > 0)
            {
                GUILayout.Space(8f);
                GUILayout.Label(GameText.Get("upgrades.held_rituals", "Rituals"), head);
                foreach (var r in m.Rituals)
                {
                    var rd = config.Ritual(r.Ritual);
                    var f = config.Form(r.Stat);
                    string what = r.Locks ? GameText.Get("upgrades.ritual_locked", "locked") : string.Format("{0:+0;-0}%", r.Share * Progression.Effectiveness(r.Stat, config) * 100f);
                    string name = rd != null ? rd.Name : r.Ritual, stat = f != null ? f.Name : r.Stat.ToString();
                    GUILayout.Label(r.GraspBonus > 0 ? GameText.Format("upgrades.held_ritual_bonus", "{0} {1}  {2}  <color=#BBBBBB>{3}, +{4} max</color>", name, stat, what, r.Grasp, r.GraspBonus)
                                                     : GameText.Format("upgrades.held_ritual", "{0} {1}  {2}  <color=#BBBBBB>{3}</color>", name, stat, what, r.Grasp), wrapped);
                }
            }
        }

        // Hold to destroy: the row the mouse went down on, and when.
        private string holdKey;
        private float holdStart;

        // A change to what the screen shows, waiting for the start of the next GUI pass (OnGUI).
        private System.Action deferred;

        /// <summary>
        /// Run 'change' at the start of the next GUI pass. For a change made during a Layout or Repaint pass (a hold that
        /// completes while the mouse is still), where GUIUtility.ExitGUI would leave GUILayout's Begin/End calls unmatched.
        /// </summary>
        private void Defer(System.Action change)
        {
            if (deferred == null) deferred = change;
        }

        /// <summary>
        /// A row that is destroyed by holding the left mouse button on it for DestroyHoldSeconds: it fills red as the hold goes
        /// on, and letting go (or leaving it) stops. True the moment the hold completes.
        /// </summary>
        private bool HoldToDestroy(string key, string text, Hover tip)
        {
            GUILayout.Label(text, holdStyle);
            Rect r = GUILayoutUtility.GetLastRect();
            TrackTip(tip);
            var e = Event.current;
            if (e.type == UnityEngine.EventType.MouseDown && e.button == 0 && r.Contains(e.mousePosition)) { holdKey = key; holdStart = Time.realtimeSinceStartup; e.Use(); }
            if (holdKey != key) return false;
            if (e.rawType == UnityEngine.EventType.MouseUp || (e.isMouse && !r.Contains(e.mousePosition))) { holdKey = null; return false; }
            float t = (Time.realtimeSinceStartup - holdStart) / Mathf.Max(0.1f, Config.DestroyHoldSeconds);
            if (e.type == UnityEngine.EventType.Repaint)
            {
                var old = GUI.color;
                GUI.color = new Color(1f, 0.25f, 0.2f, 0.55f);
                GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(t), r.height), Texture2D.whiteTexture);
                GUI.color = old;
            }
            if (t < 1f) return false;
            holdKey = null;
            return true;
        }

        /// <summary>
        /// One tab per member, in any order: its name and its Grasp (red when overburdened). Clicking one shows that member;
        /// nothing is lost by switching.
        /// </summary>
        private void DrawMemberTabs()
        {
            GUILayout.BeginHorizontal();
            for (int i = 0; i < F.Roster.Members.Count; i++)
            {
                var mm = F.Roster.Members[i];
                int used = Progression.UsedGrasp(mm), max = Progression.MaxGrasp(mm, Config);
                string state = used > max ? GameText.Format("upgrades.member_over", "<color=#FF7A6A>{0} / {1} over</color>", used, max) : GameText.Format("upgrades.member_grasp", "{0} / {1} Grasp", used, max);
                var old = GUI.backgroundColor;
                if (i == F.MemberIndex) GUI.backgroundColor = new Color(1f, 0.85f, 0.4f);
                bool clicked = GUILayout.Button(string.Format("{0}\n<size=11>{1}</size>", F.UnitName(mm), state), tabStyle, GUILayout.Height(40f), GUILayout.MinWidth(110f));
                GUI.backgroundColor = old;
                if (clicked && i != F.MemberIndex)
                {
                    F.MemberIndex = i; F.Message = null; F.EtchingId = null; scroll = Vector2.zero; holdKey = null; formStat = null;
                    GUIUtility.ExitGUI();
                }
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(4f);
        }

        /// <summary>On to the next mission (any time: nothing has to be taken).</summary>
        private void DrawFinishButton()
        {
            GUILayout.Space(6f);
            string next = Campaign.MissionTitle(F.Roster.MissionIndex);
            int over = F.Roster.Members.FindAll(mm => Progression.OverGrasp(mm, Config) > 0).Count;
            string label = (string.IsNullOrEmpty(next) ? GameText.Get("upgrades.done", "Done") : GameText.Format("upgrades.next_mission", "Next mission: {0}", next))
                         + (over > 0 ? GameText.Format("upgrades.overburdened_count", "   ({0} overburdened)", over) : "");
            if (GUILayout.Button(label, GUILayout.Height(38f))) { F.FinishUpgrades(); GUIUtility.ExitGUI(); }
        }

        /// <summary>One offered Etching: its name, what it does, its Grasp, and (for a One Ability one) that it asks for an ability. Click to take it.</summary>
        private void EtchingCard(RosterMember m, UnitDefinition def, EtchingDefinition e)
        {
            if (e == null) return;
            // One Ability Etchings read apart from unit-wide ones by their teal card.
            bool one = e.Scope != EtchingScope.Unit;
            int free = Progression.MaxGrasp(m, Config) - Progression.UsedGrasp(m);
            int price = Progression.EtchingPrice(m, Config);
            string grasp = price > free ? GameText.Format("upgrades.card_grasp_over", "<color=#FF7A6A>{0} Grasp (overburdens)</color>", price)
                                        : GameText.Format("upgrades.card_grasp", "<color=#BBBBBB>{0} Grasp</color>", price);
            string pick = e.Scope == EtchingScope.TwoAbilities ? GameText.Get("upgrades.card_pick_two", "<i><color=#7FE6D9>Click, then pick the two abilities</color></i>\n")
                        : one ? GameText.Get("upgrades.card_pick_one", "<i><color=#7FE6D9>Click, then pick the ability</color></i>\n") : "";
            string text = GameText.Format("upgrades.card", "<b><size=15>{0}</size></b>\n{1}\n{2}{3}", e.Name, e.Description, pick, grasp);
            var oldBackground = GUI.backgroundColor;
            GUI.backgroundColor = one ? OneAbilityCard : UnitCard;
            bool clicked = GUILayout.Button(text, card, GUILayout.Width(192f), GUILayout.Height(160f));
            GUI.backgroundColor = oldBackground;
            if (clicked)
            {
                if (one) { F.EtchingId = e.Id; F.FirstAbilityId = null; F.Message = null; scroll = Vector2.zero; }
                else if (Progression.TakeEtching(F.Roster, m, def, e, Config)) { F.Save(); F.Message = GameText.Format("upgrades.msg_etched", "{0} etched.", e.Name); }
                GUIUtility.ExitGUI();
            }
        }

        /// <summary>A One Ability Etching was clicked: which ability does it go on? Each one it can go on, with what would change.</summary>
        private void DrawAbilityPicker(RosterMember m, UnitDefinition def, EtchingDefinition e)
        {
            if (e == null) { F.EtchingId = null; return; }
            var preview = PreviewUnit(m, def);
            GUILayout.Label(e.Name, head);
            GUILayout.Label(e.Description, small);
            GUILayout.Space(6f);
            // A pair (Related Concepts): the first ability, then the one it links to.
            bool pair = e.Scope == EtchingScope.TwoAbilities;
            var first = pair && F.FirstAbilityId != null ? Progression.Etchable(m, def, e).Find(x => x.Id == F.FirstAbilityId) : null;
            GUILayout.Label(!pair ? GameText.Get("etch.pick", "Etch it onto which ability?")
                          : first == null ? GameText.Get("etch.pick_first", "Etch it onto which ability? (the first of two)")
                          : GameText.Format("etch.pick_second", "Link {0} to which other ability?", PairName(first)), head);
            scroll = GUILayout.BeginScrollView(scroll);
            foreach (var a in Progression.Etchable(m, def, e))
            {
                if (first != null && a.Id == first.Id) continue;
                GUILayout.BeginHorizontal();
                if (TipButton(PairName(a), AbilityTip(a, m), GUILayout.Width(200f), GUILayout.Height(30f)))
                {
                    if (pair && first == null) { F.FirstAbilityId = a.Id; scroll = Vector2.zero; GUIUtility.ExitGUI(); }
                    if (pair) { if (Progression.TakeEtching(F.Roster, m, def, e, Config, first.Id, a.Id)) { F.Save(); F.Message = GameText.Format("upgrades.msg_linked", "{0} links {1} and {2}.", e.Name, PairName(first), PairName(a)); } }
                    else if (Progression.TakeEtching(F.Roster, m, def, e, Config, a.Id)) { F.Save(); F.Message = GameText.Format("upgrades.msg_etched_onto", "{0} etched onto {1}.", e.Name, PairName(a)); }
                    F.EtchingId = null; F.FirstAbilityId = null; scroll = Vector2.zero;
                    GUIUtility.ExitGUI();
                }
                GUILayout.Label(Changes(e, a, preview), small);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            TakeTooltip();
            if (GUILayout.Button(GameText.Get("etch.back", "Back"), GUILayout.Height(30f))) { if (F.FirstAbilityId != null) F.FirstAbilityId = null; else F.EtchingId = null; GUIUtility.ExitGUI(); }
        }

        /// <summary>What a One Ability Etching would change on 'a', number by number ("Cooldown 8s -> 5.6s").</summary>
        private static string Changes(EtchingDefinition e, ActionDefinition a, Unit u)
        {
            var parts = new List<string>();
            if (e.Grant != TranscendGrant.None) parts.Add(GrantText(e.GrantFor(), a, u));
            foreach (var mod in e.ModifiersFor(a))
            {
                if (e.ModifiersFor(a) == e.ActionModifiers && !Stats.Has(a, mod.Stat)) continue;   // a fallback changes what the ability lacks
                if (mod.Stat == ActionStat.Damage && a.Damage <= 0f && a.AuraDamagePerSecond > 0f)   // a dome that hurts (Baneful Domain): its damage per second
                {
                    float dps = u.ActionStat(a, ActionStat.Damage, a.AuraDamagePerSecond);
                    parts.Add(GameText.Format("etch.compare_per_second", "{0} {1:0.#}/s -> {2:0.#}/s", StatText.Name(ActionStat.Damage), dps, mod.Op == ModOp.Multiply ? dps * mod.Value : dps + mod.Value));
                    continue;
                }
                if (Stats.Base(a, mod.Stat) <= 0f && a.SummonUnit != null)   // only what it summons has it: passed on to that unit
                {
                    parts.Add(GameText.Format("etch.compare_summon", "{0} {1} for {2}", StatText.Name(mod.Stat), mod.Op == ModOp.Multiply ? "x" + mod.Value.ToString("0.##") : (mod.Value >= 0f ? "+" : "") + mod.Value.ToString("0.##"), a.SummonUnit.DisplayName));
                    continue;
                }
                float now =mod.Stat == ActionStat.Duration ? Stats.Base(a, mod.Stat) * u.DurationScale(a) : mod.Stat == ActionStat.Range ? u.RangeOf(a) : u.ActionStat(a, mod.Stat);
                float after = mod.Op == ModOp.Multiply ? now * mod.Value : now + mod.Value;
                parts.Add(GameText.Format("etch.compare", "{0} {1} -> {2}", StatText.Name(mod.Stat), Number(mod.Stat, now), Number(mod.Stat, after)));
            }
            return string.Join(GameText.Get("etch.compare_separator", "    "), parts.ToArray());
        }

        /// <summary>
        /// A granted Transcend in words, with the number it does away with: "Transcend (+15 strain): Recovery 1.2s -> 0s"
        /// (Uncloud the Mind), "Cooldown 8s -> 0s" (Echo), "Unstoppable windup (1.5s)" (Body On Strings), "+75% dodge for 2s"
        /// (Flow State), "Windup 1s -> 0.25s, Recovery 0.8s -> 1s" (Quickness And Lethargy).
        /// </summary>
        private static string GrantText(GrantedTranscend g, ActionDefinition a, Unit u)
        {
            string what;
            float strain = u != null && u.GrantOf(a) == g.Kind ? u.TranscendStrainOf(a) : g.Strain;
            switch (g.Kind)
            {
                case TranscendGrant.DodgeOnCast:
                    what = GameText.Format("etch.grant.dodge_on_cast", "+{0:0}% dodge for {1} from the cast", g.Param("dodge", 0.75f) * 100f, Number(ActionStat.Duration, g.Param("seconds", 2f)));
                    break;
                case TranscendGrant.QuickWindup:
                {
                    float windup = u != null ? u.ActionStat(a, ActionStat.Windup) : Stats.Base(a, ActionStat.Windup);
                    float recovery = u != null ? u.ActionStat(a, ActionStat.Recovery) : Stats.Base(a, ActionStat.Recovery);
                    what = GameText.Format("etch.grant.quick_windup", "Windup {0} -> {1}, Recovery {2} -> {3}", Number(ActionStat.Windup, windup), Number(ActionStat.Windup, windup * g.Param("windup_mult", 0.25f)),
                        Number(ActionStat.Recovery, recovery), Number(ActionStat.Recovery, recovery * g.Param("recovery_mult", 1.25f)));
                    break;
                }
                case TranscendGrant.NoRecovery:
                    what = GameText.Format("etch.grant.no_recovery", "Recovery {0} -> 0s", Number(ActionStat.Recovery, u != null ? u.ActionStat(a, ActionStat.Recovery) : Stats.Base(a, ActionStat.Recovery)));
                    break;
                case TranscendGrant.CritChance:
                    what = GameText.Format("etch.grant.crit_chance", "{0:0}% critical strike chance", g.Param("crit_chance", 0.5f) * 100f);
                    break;
                case TranscendGrant.BreakWeakpoints:
                    what = GameText.Format("etch.grant.break_weakpoints", "breaks up to {0:0} weakpoints on each enemy hit, from any side", g.Param("breaks", 2f));
                    break;
                case TranscendGrant.ExposeWeakpoints:
                    what = GameText.Format("etch.grant.expose_weakpoints", "exposes {0:0} weakpoints on enemies hit for {1}", g.Param("count", 4f), Number(ActionStat.Duration, g.Param("seconds", 3f)));
                    break;
                case TranscendGrant.ShieldOnCast:
                    what = GameText.Format("etch.grant.shield_on_cast", "a {0:0} health shield for {1}", g.Param("shield", 40f), Number(ActionStat.Duration, g.Param("seconds", 1.5f)));
                    break;
                case TranscendGrant.NoCooldown:
                    what = GameText.Format("etch.grant.no_cooldown", "Cooldown {0} -> 0s", Number(ActionStat.Cooldown, u != null ? u.ActionStat(a, ActionStat.Cooldown) : Stats.Base(a, ActionStat.Cooldown)));
                    break;
                default:
                    what = GameText.Format("etch.grant.unstoppable_windup", "Unstoppable windup ({0})", Number(ActionStat.Windup, u != null ? u.ActionStat(a, ActionStat.Windup) : Stats.Base(a, ActionStat.Windup)));
                    break;
            }
            return GameText.Format("etch.grant", "Transcend (+{0:0} strain): {1}", strain, what);
        }

        /// <summary>An Etching's hover text: its name, what it does, and the ability it is on (with a granted Transcend's numbers).</summary>
        private string EtchingTip(EtchingDefinition e, ActionDefinition on)
        {
            if (e == null) return "";
            var sb = new System.Text.StringBuilder();
            sb.Append("<b>").Append(e.Name).Append("</b>");
            if (on != null) sb.Append("  <color=#7FE6D9>on ").Append(PairName(on)).Append("</color>");
            if (!string.IsNullOrEmpty(e.Description)) sb.Append("\n").Append(e.Description);
            if (on != null && e.Grant != TranscendGrant.None)
            {
                var m = F.Roster != null && F.MemberIndex >= 0 && F.MemberIndex < F.Roster.Members.Count ? F.Roster.Members[F.MemberIndex] : null;
                sb.Append("\n").Append(GrantText(e.GrantFor(), on, m != null ? PreviewFor(m) : null));
            }
            return sb.ToString();
        }

        private static string Number(ActionStat stat, float v)
        {
            switch (stat)
            {
                case ActionStat.Windup: case ActionStat.Recovery: case ActionStat.Cooldown: case ActionStat.StunDuration: case ActionStat.Duration:
                    return v.ToString("0.###") + "s";
                case ActionStat.Range: case ActionStat.AreaRadius: case ActionStat.DisplaceDistance:
                    return v.ToString("0.#") + "m";
            }
            return v.ToString("0.#");
        }

        /// <summary>An ability's hover popup: the battle's popup for it (AbilityTipPanel), its numbers the member's own, its
        /// Etchings and rituals in (no member: the ability's own numbers).</summary>
        private Hover AbilityTip(ActionDefinition a, RosterMember m) { return new Hover { Ability = a, Member = m }; }

        /// <summary>An ability's name in the campaign's lists: with a Diverged form, both ("Divulge / Devour").</summary>
        public static string PairName(ActionDefinition a)
        {
            if (a == null) return "";
            return a.DivergedVersion != null ? a.DisplayName + " / " + a.DivergedVersion.DisplayName : a.DisplayName;
        }

        // The member's unit, built once per member and Etching / unlock count, for the hover text's numbers.
        private string previewKey;
        private Unit previewUnit;

        private Unit PreviewFor(RosterMember m)
        {
            var def = Catalog != null ? Catalog.Unit(m.Class) : null;
            if (def == null) return null;
            string key = m.Id + "|" + m.Etchings.Count + "|" + m.Unlocked.Count + "|" + m.Rituals.Count + "|" + Progression.OverGrasp(m, Config);
            if (key != previewKey || previewUnit == null) { previewKey = key; previewUnit = PreviewUnit(m, def); }
            return previewUnit;
        }

        /// <summary>The member's unit as it would fight now (its Etchings in), for the numbers the picker shows.</summary>
        private Unit PreviewUnit(RosterMember m, UnitDefinition def)
        {
            var slot = new SquadSlot { Member = m, Definition = def, Loadout = Progression.Abilities(m, def), Growth = Progression.Growth(m, Config, def) };
            return TacticsGame.Core.Campaign.MakeUnit(slot, "preview", Vector3.zero);
        }

    }
}
