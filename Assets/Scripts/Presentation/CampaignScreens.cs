using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using TacticsGame.Core;
using UIDocument = UnityEngine.UIElements.UIDocument;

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
    /// UI Toolkit: the new-campaign screen is its own view (NewCampaignView); the rest are built here into the campaign
    /// document (Assets/UI/Campaign/Campaign.uxml), rebuilt whenever what they show changes (Stamp), with the ability popup
    /// (AbilityTipElement) or a line of text by the cursor over whatever has hover text.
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
        [Header("UI")]
        [Tooltip("The campaign screens' document (Assets/UI/Campaign/Campaign.uxml): preparation, results, upgrades, class select, finished.")]
        public UIDocument Document;
        public const string SaveFile = CampaignFlow.SaveFile;
        private const string TutorialSeenKey = "TacticsGame.TutorialPlayed";

        /// <summary>The campaign as state and rules (roster, screen, save, missions): this component shows it.</summary>
        public readonly CampaignFlow Flow = new CampaignFlow();
        private CampaignFlow F { get { return Flow; } }
        private ProgressionConfig Config { get { return F.Config; } }
        private EncounterDefinition Mission { get { return F.Mission; } }

        private NewCampaignView newCampaign;   // the new-campaign screen (its own view)
        private ControlsScreen controls;

        private void Start()
        {
            if (Campaign == null || Controller == null || Context == null || Launcher == null) { enabled = false; return; }
            if (Catalog == null) Catalog = Resources.Load<ContentCatalog>(ContentCatalog.ResourceName);
            if (Catalog == null) Catalog = CampaignFlow.FallbackCatalog(Campaign);
            F.Campaign = Campaign;
            F.Catalog = Catalog;
            F.ScreenShown += () => { resetScroll = true; holdKey = null; dirty = true; };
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
            if (Document == null) Debug.LogError("CampaignScreens: no campaign UIDocument.", this);
            F.Load();
        }

        private void Update()
        {
            if (newCampaign != null)
                newCampaign.Show(enabled && F.Screen == CampaignScreen.NewCampaign, Campaign, Config, Tutorial != null ? Tutorial.Description : null, PlayerPrefs.GetInt(TutorialSeenKey, 0) != 0);
            UpdateView();
        }

        private void OnDisable() { if (layer != null) UiSpace.Show(layer, false); }

        private void OnDestroy() { if (Launcher != null) Launcher.OnEncounterFinished -= F.Finished; }

        // ------------------------------------------------------------------ dev menu (DevMenu)

        public SquadRoster DevRoster { get { return enabled ? F.Roster : null; } }

        // ------------------------------------------------------------------ the tutorial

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

        // ------------------------------------------------------------------ the document

        private VisualElement root, layer, panel, notice;
        private AbilityTipGroup hoverAbilities;
        private EtchingFxLayer etchingFx;   // the animation of the Etching button the cursor is on
        private Label noticeText, hoverText;
        private StatusTipStack hoverStatuses;
        private Button noticeOk;
        private readonly List<ScrollView> scrolls = new List<ScrollView>();   // the shown screen's scrolling lists, in the order they were built
        private bool dirty = true, resetScroll;
        private int shownStamp;

        private bool Ready()
        {
            if (Document == null) return false;
            var r = Document.rootVisualElement;
            if (r == null) return false;
            if (r == root && layer != null) return true;
            root = r;
            layer = r.Q("campaign");
            if (layer == null) return false;
            panel = layer.Q("panel");
            etchingFx = layer.Q<EtchingFxLayer>("etchingFx");
            notice = layer.Q("saveNotice");
            noticeText = notice.Q<Label>("saveNoticeText");
            noticeOk = notice.Q<Button>("saveNoticeOk");
            noticeOk.clicked += () => { F.SaveNotice = null; dirty = true; };
            hoverText = layer.Q<Label>("hoverText");
            hoverText.enableRichText = true;
            hoverStatuses = layer.Q<StatusTipStack>("hoverStatuses");
            hoverAbilities = layer.Q<AbilityTipGroup>("hoverAbilities");
            dirty = true;
            UiPointer.Register(r.panel);   // a click on a screen is not a click in the battle behind it
            return true;
        }

        /// <summary>Show the screen (hidden under a modal screen such as Controls), rebuilt when what it shows changed.</summary>
        private void UpdateView()
        {
            if (!Ready()) return;
            bool up = !UiModal.Open && !(UiDeclutter.Bare && F.Screen == CampaignScreen.Results);   // a replay with nothing on screen
            UiSpace.Show(layer, up);
            if (!up) return;
            int stamp = Stamp();
            if (dirty || stamp != shownStamp) { dirty = false; shownStamp = stamp; Rebuild(); }
            UpdateHold();
        }

        private void LateUpdate()
        {
            if (layer != null && !UiModal.Open) ShowHover();
        }

        /// <summary>What the shown screen depends on, folded into a number: a change rebuilds it (a dev tool's too).</summary>
        private int Stamp()
        {
            unchecked
            {
                int h = (int)F.Screen;
                h = h * 31 + F.Version;
                h = h * 31 + F.MemberIndex;
                h = h * 31 + (F.EtchingId ?? "").GetHashCode();
                h = h * 31 + (F.FirstAbilityId ?? "").GetHashCode();
                h = h * 31 + (F.Message ?? "").GetHashCode();
                h = h * 31 + (F.SaveNotice ?? "").GetHashCode();
                h = h * 31 + F.PickedClasses.Count;
                h = h * 31 + (F.InspectedClass != null ? F.InspectedClass.GetInstanceID() : 0);
                h = h * 31 + (int)F.PendingStart;
                h = h * 31 + (F.Roster != null ? F.Roster.GetHashCode() + F.Roster.MissionIndex : 0);
                h = h * 31 + (ResultsReady ? 1 : 0);
                if (F.Screen == CampaignScreen.Preparation) h = h * 31 + (Mission != null ? Mission.GetHashCode() : 0);
                return h;
            }
        }

        private void Rebuild()
        {
            var keep = resetScroll ? new List<float>() : scrolls.ConvertAll(x => x.scrollOffset.y);
            resetScroll = false;
            StopHold();
            tips.Clear();
            // What it was up for is gone: down with it now (ShowHover only acts on a change, and may find nothing hovered next).
            hoverTip = null;
            hoverStatuses.Beside(null);
            hoverStatuses.Show((EtchingStats)null);
            panel.Clear();
            scrolls.Clear();
            panel.ClearClassList();
            panel.AddToClassList("campaign-panel");
            bool shown = true;
            switch (F.Screen)
            {
                // CampaignScreen.NewCampaign: its own view (NewCampaignView, shown from Update).
                case CampaignScreen.ClassSelect: Frame("campaign-panel--classes"); BuildClassSelect(panel); break;
                case CampaignScreen.Preparation: Frame("campaign-panel--preparation"); BuildPreparation(panel); break;
                case CampaignScreen.Results: panel.AddToClassList("campaign-panel--results"); shown = BuildResults(panel); break;
                case CampaignScreen.Upgrades: Frame("campaign-panel--upgrades"); BuildUpgrades(panel); break;
                case CampaignScreen.Finished: Frame("campaign-panel--finished"); BuildFinished(panel); break;
                default: shown = false; break;
            }
            UiSpace.Show(panel, shown);
            bool note = !string.IsNullOrEmpty(F.SaveNotice);
            UiSpace.Show(notice, note);
            if (note) { noticeText.text = F.SaveNotice; noticeOk.text = GameText.Get("campaign.save_notice_ok", "OK"); }
            for (int i = 0; i < scrolls.Count && i < keep.Count; i++)   // each list stays where it was scrolled to, once it is laid out again
            {
                var s = scrolls[i]; float at = keep[i];
                if (at > 0f) s.contentContainer.RegisterCallbackOnce<GeometryChangedEvent>(_ => s.scrollOffset = new Vector2(0f, at));
            }
        }

        private void Frame(string cls)
        {
            panel.AddToClassList("screen-panel");
            panel.AddToClassList(cls);
        }

        // ------------------------------------------------------------------ building blocks

        private static Label Text(VisualElement into, string text, params string[] cls)
        {
            var l = new Label(text ?? "");
            foreach (var c in cls) l.AddToClassList(c);
            into.Add(l);
            return l;
        }

        /// <summary>A label, unless its GameText line was emptied (hidden).</summary>
        private static void Line(VisualElement into, string text, string cls)
        {
            if (GameText.Shown(text)) Text(into, text, cls);
        }

        private static VisualElement Box(VisualElement into, params string[] cls)
        {
            var e = new VisualElement();
            foreach (var c in cls) e.AddToClassList(c);
            into.Add(e);
            return e;
        }

        private static void Space(VisualElement into, bool small = false)
        {
            Box(into, small ? "campaign__space--small" : "campaign__space");
        }

        /// <summary>A button: 'click' runs, then the screen is rebuilt.</summary>
        private Button Act(VisualElement into, string text, System.Action click, params string[] cls)
        {
            var b = new Button(() => { click(); dirty = true; }) { text = text };
            foreach (var c in cls) b.AddToClassList(c);
            into.Add(b);
            return b;
        }

        private ScrollView Scroll(VisualElement into)
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.AddToClassList("campaign__fill");
            into.Add(scroll);
            scrolls.Add(scroll);
            return scroll;
        }

        /// <summary>The tutorial's button (when there is one), its description on hover.</summary>
        private void TutorialButton(VisualElement into)
        {
            if (Tutorial == null) return;
            Tip(Act(into, GameText.Get("campaign.tutorial", "Play the tutorial"), StartTutorial, "campaign__button--small"), Tutorial.Description);
        }

        // ------------------------------------------------------------------ hover popups

        /// <summary>What a control shows on hover: text (a ritual, a button...), an ability's popups like the battle's
        /// (AbilityTipGroup: with its Diverged form's, and those of the abilities it casts or opens), or an Etching's stats beside it. Built when they come up. A
        /// string converts to one.
        /// Text that names statuses has their popups beside it (StatusTipStack).</summary>
        private sealed class Hover
        {
            public string Text;
            public System.Func<List<TipContent>> Popups;
            public System.Func<EtchingStats> Side;
            public static implicit operator Hover(string text) { return string.IsNullOrEmpty(text) ? null : new Hover { Text = text }; }
        }

        // The shown screen's elements with hover text, and the one the popup is up for.
        private readonly Dictionary<VisualElement, Hover> tips = new Dictionary<VisualElement, Hover>();
        private Hover hoverTip;
        private bool hoverDetails;      // its popups are up with the details key held
        private bool hoverOff;          // no popup until the cursor moves: the picker's own tile can come up under it
        private Vector2? hoverOffAt;    // where the cursor was then
        private const float PopupWidth = 360f;

        private T Tip<T>(T e, Hover tip) where T : VisualElement
        {
            if (tip != null) tips[e] = tip;
            return e;
        }

        /// <summary>
        /// The popup by the cursor for what it is over (the upgrade and class screens): just above it (below when there is no
        /// room above), kept on screen. It is laid out hidden first, then placed once its size is known; an ability's popup
        /// (its Composed and Diverged forms side by side, or one over the other when they don't fit across) widens while it
        /// is taller than the screen.
        /// </summary>
        private void ShowHover()
        {
            Hover tip = null;
            VisualElement over = null;
            Vector2 at = Vector2.zero;
            bool screen = F.Screen == CampaignScreen.Upgrades || F.Screen == CampaignScreen.ClassSelect;
            if (screen && root.panel != null && UiSpace.Pointer(root, out at, true))
                for (var e = root.panel.Pick(at); e != null && tip == null; e = e.parent) if (tips.TryGetValue(e, out tip)) over = e;
            if (hoverOff)
            {
                if (hoverOffAt == null) hoverOffAt = at;
                hoverOff = (at - hoverOffAt.Value).sqrMagnitude < 9f;
                if (hoverOff) tip = null;
            }
            UiSpace.Show(hoverText, tip != null && tip.Popups == null && tip.Side == null);
            if (tip == null || tip.Popups == null) hoverAbilities.Show(null);
            bool fresh = tip != hoverTip;
            hoverTip = tip;
            if (fresh)
            {
                // An Etching's stats beside it; or the statuses a text popup names, beside that.
                hoverStatuses.Beside(tip == null ? null : tip.Side != null ? over : hoverText);
                if (tip != null && tip.Side != null) hoverStatuses.Show(tip.Side());
                else hoverStatuses.Show(tip != null && tip.Popups == null ? StatusRichText.PopupIds(new[] { tip.Text }) : null);
            }
            if (tip == null || tip.Side != null) return;
            if (tip.Popups != null) ShowPopups(tip, at, fresh);
            else ShowTextPopup(tip.Text, at, fresh);
        }

        private void ShowTextPopup(string text, Vector2 at, bool fresh)
        {
            if (fresh) { hoverText.text = StatusRichText.Format(text); hoverText.style.visibility = Visibility.Hidden; return; }
            float h = hoverText.resolvedStyle.height;
            if (float.IsNaN(h) || h <= 0f) return;
            Place(hoverText, PopupRect(at, hoverSize.Of(hoverText, PopupWidth, h)));
        }

        private UiSpace.SteadySize hoverSize;

        private void ShowPopups(Hover tip, Vector2 at, bool fresh)
        {
            var size = UiSpace.Size(root);
            if (fresh || AbilityDetails.Held != hoverDetails) { hoverDetails = AbilityDetails.Held; hoverAbilities.Show(tip.Popups()); }
            if (!hoverAbilities.Fit(size - new Vector2(8f, 8f))) return;   // laid out again next frame
            var r = PopupRect(at, hoverAbilities.Size);
            r.x = hoverAbilities.KeepRoom(r.x, size.x);
            var place = UiSpace.Snap(hoverAbilities, r.position);
            hoverAbilities.style.left = place.x;
            hoverAbilities.style.top = place.y;
        }

        private static void Place(VisualElement e, Rect r)
        {
            var at = UiSpace.Snap(e, r.position);
            e.style.left = at.x;
            e.style.top = at.y;
            e.style.visibility = StyleKeyword.Null;
        }

        // A popup of w x h by the cursor: centred above it, below it when there is no room above, kept on screen.
        private Rect PopupRect(Vector2 mouse, Vector2 popup)
        {
            float w = popup.x, h = popup.y;
            var size = UiSpace.Size(root);
            float x = Mathf.Clamp(mouse.x - w / 2f, 4f, size.x - w - 4f);
            float y = mouse.y - h - 14f;
            if (y < 4f) y = Mathf.Max(4f, Mathf.Min(mouse.y + 24f, size.y - h - 4f));
            return new Rect(x, y, w, h);
        }

        // ------------------------------------------------------------------ picking the squad's classes

        /// <summary>
        /// Pick the squad: the classes on the left (click one to inspect it), the inspected one's description, stats and
        /// starting abilities on the right, with a button to put it in or take it out. Begins once the squad is full.
        /// </summary>
        private void BuildClassSelect(VisualElement p)
        {
            var pool = F.ClassPool();
            int size = Mathf.Max(1, Campaign.SquadSize);
            if (F.InspectedClass == null || !pool.Contains(F.InspectedClass)) F.InspectedClass = pool.Count > 0 ? pool[0] : null;
            Text(p, GameText.Get("campaign.classes.title", "Choose your squad"), "campaign__title");
            Text(p, GameText.Format("campaign.classes.intro", "Pick {0} classes. Click a class to inspect it, then add it to the squad.", size), "campaign__small");
            Space(p);
            var body = Box(p, "campaign__row", "campaign__fill", "campaign__top");

            // ---- the classes
            var list = Box(body, "campaign-classes__list");
            foreach (var c in pool)
            {
                var cls = c;
                bool inSquad = F.PickedClasses.Contains(c);
                var b = Act(list, (inSquad ? "[x]  " : "[  ]  ") + c.DisplayName, () => F.InspectedClass = cls, "campaign-classes__class");
                b.EnableInClassList("campaign__button--chosen", c == F.InspectedClass);
            }
            Box(list, "campaign__grow");
            Text(list, GameText.Format("campaign.classes.squad", "Squad: {0} / {1}", F.PickedClasses.Count, size), "campaign__head");
            foreach (var c in F.PickedClasses) Text(list, c.DisplayName, "campaign__text");

            // ---- the inspected class
            var detail = Box(body, "campaign-classes__detail");
            var u = F.InspectedClass;
            if (u != null)
            {
                var s = Scroll(detail);
                Text(s, u.DisplayName, "campaign__title");
                if (!string.IsNullOrEmpty(u.Description)) { Text(s, u.Description, "campaign__text"); Space(s, true); }
                var numbers = Box(s, "campaign__row");   // its stats, with its radar chart to their right
                ClassStats(Box(numbers, "campaign-classes__stats"), u, pool);
                if (u.Ratings != null && u.Ratings.Rated)
                {
                    if (chartOf != u) { chartOf = u; chartSince = Time.unscaledTime; }   // looked at anew: it opens out again
                    numbers.Add(new RadarChart(Ratings(u.Ratings), 5f, chartSince));
                }
                Space(s, true);
                Text(s, GameText.Get("campaign.classes.starting", "Starting abilities"), "campaign__head");
                var start = Config != null ? Config.StartFor(u) : null;
                var row = Box(s, "campaign-abilities");
                foreach (var id in u.Passives)   // first: it has them whatever it starts with
                {
                    string passive = id;
                    if (!PassiveDisplay.IsHidden(id)) Tip(Tile(row, PassiveCatalog.IconOf(id), PassiveDisplay.NameOf(id), GameText.Get("campaign.classes.passive_note", "passive")), new Hover { Popups = () => TipContent.Passive(passive, AbilityDetails.Held, u) });
                }
                if (u.BasicAttack != null) Tip(AbilityTile(row, u.BasicAttack, GameText.Get("upgrades.basic_attack_note", "basic")), AbilityTip(u.BasicAttack, null, u));
                if (F.PendingStart == LoadoutStart.Default && start != null && start.DefaultAbilities.Count > 0)
                {
                    foreach (var a in start.DefaultAbilities) if (a != null) Tip(AbilityTile(row, a, null), AbilityTip(a, null, u));
                }
                else   // which ones isn't known yet: all it draws from
                {
                    Text(s, GameText.Format("campaign.classes.random", "{0} of its abilities, at random.", start != null ? start.RandomCount : 3), "campaign__small");
                    Space(s, true);
                    Text(s, GameText.Get("campaign.classes.all", "All its abilities"), "campaign__head");
                    var all = Box(s, "campaign-abilities");
                    foreach (var a in u.Actions) if (a != null && a != u.BasicAttack) Tip(AbilityTile(all, a, null), AbilityTip(a, null, u));
                }
                bool inSquad = F.PickedClasses.Contains(u);
                bool full = F.PickedClasses.Count >= size;
                var add = Act(detail, inSquad ? GameText.Get("campaign.classes.remove", "Remove from squad") : full ? GameText.Get("campaign.classes.full", "Squad is full") : GameText.Get("campaign.classes.add", "Add to squad"),
                    () => { if (inSquad) F.PickedClasses.Remove(u); else F.PickedClasses.Add(u); }, "campaign-classes__add");
                add.SetEnabled(inSquad || !full);
            }

            var bottom = Box(p, "campaign__row", "campaign__footer");
            Act(bottom, GameText.Get("campaign.classes.back", "Back"), () => F.Screen = CampaignScreen.NewCampaign, "campaign-classes__back");
            var begin = Act(bottom, F.PickedClasses.Count == size ? GameText.Get("campaign.classes.begin", "Begin campaign") : GameText.Format("campaign.classes.pick_more", "Pick {0} more", size - F.PickedClasses.Count),
                () => F.NewCampaign(F.PendingStart, new List<UnitDefinition>(F.PickedClasses)), "campaign__grow", "campaign__button--tall");
            begin.SetEnabled(F.PickedClasses.Count == size);
        }

        /// <summary>A class's stats, one under the other, each with a bar: full for the most any class of 'pool' has of it.</summary>
        private static void ClassStats(VisualElement box, UnitDefinition u, List<UnitDefinition> pool)
        {
            Text(box, GameText.Get("campaign.classes.stats", "Stats"), "campaign__head");
            System.Action<string, string, System.Func<UnitDefinition, float>> stat = (name, value, of) =>
            {
                float most = 0f;
                foreach (var c in pool) most = Mathf.Max(most, of(c));
                var row = Box(box, "campaign__row", "campaign-classes__stat");
                Text(row, name, "campaign__text", "campaign-classes__stat-name");
                Text(row, value, "campaign__text", "campaign-classes__stat-value");
                var bar = new HudBar();
                bar.AddToClassList("campaign-classes__stat-bar");
                bar.Fill(most > 0f ? of(u) / most : 0f);
                row.Add(bar);
            };
            stat(GameText.Get("campaign.classes.health", "Health"), u.MaxHealth.ToString("0"), c => c.MaxHealth);
            stat(GameText.Get("campaign.classes.max_strain", "Max strain"), u.MaxStrain.ToString("0"), c => c.MaxStrain);
            stat(GameText.Get("campaign.classes.move_speed", "Move speed"), GameText.Format("campaign.classes.move_speed_value", "{0:0.#} m/s", u.MoveSpeed), c => c.MoveSpeed);
            stat(GameText.Get("campaign.classes.dodge", "Dodge"), GameText.Format("campaign.classes.dodge_value", "{0:0}%", u.BaseDodge * 100f), c => c.BaseDodge);
            stat(GameText.Get("campaign.classes.dash", "Dash"), GameText.Format("campaign.classes.dash_value", "{0:0.#}m", u.DashDistance), c => c.DashDistance);
        }

        // The class whose radar chart is up, and since when (RadarChart opens out from there).
        private UnitDefinition chartOf;
        private float chartSince;

        private static KeyValuePair<string, float>[] Ratings(ClassRatings r)
        {
            return new[]
            {
                new KeyValuePair<string, float>(GameText.Get("campaign.classes.utility", "Utility"), r.Utility),
                new KeyValuePair<string, float>(GameText.Get("campaign.classes.offense", "Offense"), r.Offense),
                new KeyValuePair<string, float>(GameText.Get("campaign.classes.defense", "Defense"), r.Defense),
                new KeyValuePair<string, float>(GameText.Get("campaign.classes.complexity", "Complexity"), r.Complexity),
                new KeyValuePair<string, float>(GameText.Get("campaign.classes.speed", "Speed"), r.Speed),
            };
        }

        // ------------------------------------------------------------------ preparation, results, finished

        /// <summary>
        /// The mission briefing: the mission's title, its objectives (each with what it does; none: defeat every enemy), and
        /// the enemies it holds (each kind once, with how many in all, reinforcements included); then the buttons.
        /// </summary>
        private void BuildPreparation(VisualElement p)
        {
            var mission = Mission;
            if (mission == null) { Text(p, GameText.Get("prep.no_mission", "No mission set up."), "campaign__head"); return; }
            Text(p, mission.Title, "campaign__title");
            if (!string.IsNullOrEmpty(F.Message)) Text(p, F.Message, "campaign__small");   // what a dev tool just did
            Space(p, true);
            var s = Scroll(p);
            var objectives = mission.Spec.Objectives != null ? mission.Spec.Objectives.FindAll(o => o != null && o.Unit != null) : new List<ObjectiveEntry>();
            Line(s, objectives.Count > 1 ? GameText.Get("prep.objectives", "Objectives") : GameText.Get("prep.objective_head", "Objective"), "campaign__head");
            if (objectives.Count == 0) Line(s, GameText.Get("prep.objective_none", "Defeat every enemy."), "campaign__text");
            foreach (var o in objectives)
            {
                string name = o.Carrier != null ? GameText.Format("prep.objective_carried", "{0}   (carried by a {1})", o.Unit.DisplayName, o.Carrier.DisplayName) : o.Unit.DisplayName;
                Line(s, name, "campaign__text");
                if (!string.IsNullOrEmpty(o.Unit.Description)) Line(s, o.Unit.Description, "campaign__small");
            }
            Space(s);
            Line(s, GameText.Get("prep.enemies", "Enemies"), "campaign__head");
            var counts = new List<KeyValuePair<UnitDefinition, int>>();   // each kind once, in the order they first come
            foreach (var e in mission.Spec.Enemies)
            {
                if (e == null || e.Unit == null) continue;
                int i = counts.FindIndex(c => c.Key == e.Unit);
                if (i < 0) counts.Add(new KeyValuePair<UnitDefinition, int>(e.Unit, Mathf.Max(1, e.Count)));
                else counts[i] = new KeyValuePair<UnitDefinition, int>(e.Unit, counts[i].Value + Mathf.Max(1, e.Count));
            }
            foreach (var c in counts) Line(s, GameText.Format("prep.enemy_count", "{0} x{1}", c.Key.DisplayName, c.Value), "campaign__text");
            Space(p, true);
            Act(p, GameText.Get("prep.start", "Start mission"), F.StartMission, "campaign__button--big");
            Act(p, GameText.Get("prep.new_campaign", "New campaign"), () => F.Screen = CampaignScreen.NewCampaign, "campaign__button--small");
            TutorialButton(p);
        }

        private bool ResultsReady { get { return F.Result != null && Controller != null && Controller.Sim != null && Controller.Sim.Outcome != BattleOutcome.InProgress; } }

        /// <summary>One row at the top, under the battle's own banner (BattleHUD), so the replay plays in the clear.</summary>
        private bool BuildResults(VisualElement p)
        {
            if (!ResultsReady) return false;
            string text = F.Result.Won
                ? GameText.Format("results.victory", "Victory   <size=14>every member +{0} max Grasp</size>", F.Result.GraspEarned)
                : F.Roster.Stage == CampaignStage.Lost ? GameText.Get("results.defeat_run_over", "Defeat   <size=14>the run is over</size>") : GameText.Get("results.defeat_retry", "Defeat   <size=14>try the mission again</size>");
            Text(p, text, "campaign-results__box");
            string next = F.Roster.Stage == CampaignStage.Upgrading ? GameText.Get("results.to_upgrades", "Continue to upgrades") : F.Roster.Stage == CampaignStage.Finished || F.Roster.Stage == CampaignStage.Lost ? GameText.Get("results.continue", "Continue") : GameText.Get("results.to_preparation", "Back to preparation");
            Act(p, next, () => SceneManager.LoadScene(SceneManager.GetActiveScene().name), "campaign-results__next");
            return true;
        }

        private void BuildFinished(VisualElement p)
        {
            bool lost = F.Roster != null && F.Roster.Stage == CampaignStage.Lost;
            Text(p, lost ? GameText.Get("finished.lost_title", "The run is over") : GameText.Get("finished.won_title", "Campaign complete"), "campaign__title");
            Text(p, lost ? GameText.Format("finished.lost_text", "The squad fell on mission {0} of {1}.", F.Roster.MissionIndex + 1, Campaign.MissionCount)
                         : GameText.Format("finished.won_text", "All {0} missions won.", Campaign.MissionCount), "campaign__small");
            Space(p);
            Act(p, lost ? GameText.Get("finished.new_run", "New run") : GameText.Get("finished.new_campaign", "New campaign"), () => F.Screen = CampaignScreen.NewCampaign, "campaign__button--tall");
        }

        // ------------------------------------------------------------------ upgrades: Knowledge, Cognition, Form

        private enum UpgradeTab { Knowledge, Cognition, Form }   // in the order of their buttons

        /// <summary>
        /// The upgrade phase: a tab per member, in any order, and for the shown one its Grasp (used / max, and the strain an
        /// overburdened unit gains in battle). Three kinds of upgrade, a tab each: Form (stat rituals), Cognition (the offered
        /// Etchings: taking one draws a fresh set) and Knowledge (abilities to learn). Beside all that, the panel's full height,
        /// what the member has; holding the mouse on an ability or Etching destroys it. Done whenever the player says so.
        /// </summary>
        private void BuildUpgrades(VisualElement p)
        {
            var config = Config;
            if (config == null) { Text(p, GameText.Get("upgrades.no_config", "This campaign has no progression config."), "campaign__small"); return; }
            if (F.MemberIndex < 0 || F.MemberIndex >= F.Roster.Members.Count) F.MemberIndex = 0;
            var m = F.Roster.Members[F.MemberIndex];
            var def = Catalog.Unit(m.Class);

            // Picking the ability an Etching goes on takes the whole panel; otherwise what the member has stands on the right.
            bool picking = F.EtchingId != null;
            var columns = def == null || picking ? null : Box(p, "campaign__fill", "campaign-upgrades__columns");
            var main = columns != null ? Box(columns, "campaign-upgrades__main") : p;
            MemberTabs(main);
            if (def == null) { Text(p, GameText.Get("upgrades.no_class", "This member's class is missing from the catalog."), "campaign__small"); FinishButton(p); return; }
            var top = Box(main, "campaign__row");
            Text(top, def.DisplayName, "campaign__title", "campaign-upgrades__name");
            GraspLine(top, m);
            Text(main, F.Message ?? "", "campaign__small");

            if (picking) { AbilityPicker(p, m, def, config.Etching(F.EtchingId)); return; }

            var upgradeTab = (UpgradeTab)m.UpgradeTab;   // each member's menu stays on the tab it was left on
            var tabs = Box(main, "campaign__row");
            foreach (UpgradeTab t in System.Enum.GetValues(typeof(UpgradeTab)))
            {
                var tab = t;
                var b = Act(tabs, TabName(t), () => { if (tab == upgradeTab) return; m.UpgradeTab = (int)tab; F.Save(); resetScroll = true; F.Message = null; }, "campaign-upgrades__tab");
                b.EnableInClassList("campaign__button--chosen", t == upgradeTab);
            }
            Space(main, true);

            var s = Scroll(main);
            switch (upgradeTab)
            {
                case UpgradeTab.Form: BuildForm(s, m, def, config); break;
                case UpgradeTab.Cognition: BuildCognition(s, m, def, config); break;
                case UpgradeTab.Knowledge: BuildKnowledge(s, m, def, config); break;
            }
            BuildHeld(Scroll(Box(columns, "campaign-upgrades__held")), m, def, config);

            FinishButton(p);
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

        /// <summary>"Grasp 140 / 200" and a bar of how much of it is used; under them, how far over it is and the strain that costs in battle.</summary>
        private void GraspLine(VisualElement into, RosterMember m)
        {
            int used = Progression.UsedGrasp(m), max = Progression.MaxGrasp(m, Config);
            var box = Box(into, "campaign-upgrades__grasp");
            var row = Box(box, "campaign__row");
            Text(row, GameText.Format("upgrades.grasp", "Grasp {0} / {1}", used, max), "campaign-upgrades__grasp-text");
            GraspBar(row, used, max);
            if (used > max) Text(box, GameText.Format("upgrades.grasp_over", "<color=#FF7A6A><b>OVERBURDENED</b>: {0} over, +{1:0.#} strain per second in battle</color>", used - max, Progression.OverburdenStrain(m, Config)), "campaign__small");
        }

        /// <summary>How much of a member's max Grasp is used, as a bar.</summary>
        private static void GraspBar(VisualElement into, int used, int max)
        {
            var bar = new HudBar();
            bar.AddToClassList("campaign-grasp-bar");
            bar.Fill(max > 0 ? (float)used / max : used > 0 ? 1f : 0f);
            into.Add(bar);
        }

        // Form: the stat whose rituals are open (null: none; click a stat to open them).
        private StatId? formStat;

        /// <summary>
        /// Form: each stat as a row (its value and what the rituals made it); clicking one opens its rituals beneath it, each
        /// with what it does and its Grasp, red if doing it would overburden the member. Click the stat again to close them.
        /// </summary>
        private void BuildForm(VisualElement into, RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            Text(into, GameText.Get("upgrades.form", "Form"), "campaign__head");
            Text(into, GameText.Get("upgrades.form_text", "Pick a stat to perform a ritual on it. Rituals change a stat by a share of its base value and stack; Perpetuate resets a stat and locks it for good."), "campaign__small");
            Space(into, true);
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
                var stat = f.Stat;
                var b = Act(into, GameText.Format("upgrades.form_stat", "<b>{0}</b>   {1}   {2}", f.Name, FormValue(f.Stat, locked ? baseValue : now), state),
                            () => formStat = open ? (StatId?)null : stat, "campaign-form__stat");
                b.EnableInClassList("campaign__button--chosen", open);
                if (open) BuildRituals(into, m, def, f, config);
            }
        }

        /// <summary>The open stat's rituals: a button each (red when it would overburden), what it does beside it.</summary>
        private void BuildRituals(VisualElement into, RosterMember m, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            if (Progression.IsLocked(m, f.Stat))
            {
                Text(into, GameText.Format("upgrades.ritual_locked_text", "    {0} is Perpetuated: no ritual can change it.", f.Name), "campaign__small");
                Space(into, true);
                return;
            }
            foreach (var r in config.Rituals)
            {
                if (r == null) continue;
                string why;
                bool can = Progression.CanDoRitual(m, r, f.Stat, config, out why);
                bool over = can && Progression.RitualOverburdens(m, r, f.Stat, config);
                var row = Box(into, "campaign__row", "campaign-form__ritual-row");
                string label = r.GraspBonus > 0 ? GameText.Format("upgrades.ritual_bonus", "{0}\n<size=10>+{1} max</size>", r.Name, r.GraspBonus)
                                                : GameText.Format("upgrades.ritual_cost", "{0}\n<size=10>{1}</size>", r.Name, r.GraspCost);
                if (over) label = "<color=#FF8A7A>" + label + "</color>";   // red: it would overburden
                var ritual = r;
                var b = Act(row, label, () =>
                {
                    var done = Progression.DoRitual(m, ritual.Id, f.Stat, config, new System.Random(System.Environment.TickCount));
                    if (done == null) return;
                    F.Save();
                    F.Message = done.Locks ? GameText.Format("upgrades.msg_perpetuated", "{0} Perpetuated.", f.Name)
                            : GameText.Format("upgrades.msg_ritual", "{0}: {1} {2:+0;-0}% of base.", ritual.Name, f.Name, done.Share * f.Effectiveness * 100f);
                }, "campaign-form__ritual");
                b.EnableInClassList("campaign__button--over", over);
                b.SetEnabled(can);
                Tip(b, RitualTip(r, m, def, f, config));
                string effect = RitualEffect(r, m, def, f, config) + (over ? GameText.Get("upgrades.ritual_overburdens", "   <color=#FF7A6A>(overburdens)</color>") : "");
                Text(row, effect, "campaign__text", "campaign-form__effect");
            }
            Space(into);
        }

        /// <summary>Cognition: the offered Etchings as cards; taking one uses its Grasp and draws a fresh set.</summary>
        private void BuildCognition(VisualElement into, RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            Text(into, GameText.Get("upgrades.cognition", "Cognition"), "campaign__head");
            Text(into, GameText.Format("upgrades.cognition_text", "Taking an Etching uses {0} Grasp now; each one held adds {1} to the price of the next. Taking one draws a fresh set.",
                Progression.EtchingPrice(m, config), config.EtchingGraspStep), "campaign__small");
            Space(into, true);
            if (m.Offer.Count == 0) Text(into, GameText.Get("upgrades.cognition_none", "No Etchings to offer."), "campaign__small");
            var cards = Box(into, "campaign-cognition__cards");
            foreach (var id in m.Offer) EtchingCard(cards, m, def, config.Etching(id));
        }

        /// <summary>One offered Etching, outlined in its category's colour: its icon and name, what it does, its Grasp, and (for a
        /// One Ability one) that it asks for an ability. Its numbers are in its popup. Click to take it.</summary>
        private void EtchingCard(VisualElement into, RosterMember m, UnitDefinition def, EtchingDefinition e)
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
            var b = Act(into, "", () =>
            {
                if (one) { F.EtchingId = e.Id; F.FirstAbilityId = null; F.Message = null; resetScroll = true; hoverOff = true; hoverOffAt = null; }
                else if (Progression.TakeEtching(F.Roster, m, def, e, Config)) { F.Save(); F.Message = GameText.Format("upgrades.msg_etched", "{0} etched.", e.Name); }
            }, "campaign-card");
            b.AddToClassList(one ? "campaign-card--one" : "campaign-card--unit");
            EtchingTile.Outline(b, e);
            var head = Box(b, "campaign__row", "campaign-card__head");
            head.Add(EtchingTile.IconOf(e, e.Name));
            Text(head, e.Name, "campaign-card__name");
            Text(b, EtchingRichText.Of(e.Description, m, def, Config), "campaign-card__text");
            Text(b, pick + grasp, "campaign-card__foot");
            b.Query<VisualElement>().ForEach(x => { if (x != b) x.pickingMode = PickingMode.Ignore; });
            Tip(b, EtchingTip(e, m, null));
            etchingFx.Attach(b, e.Category);
        }

        /// <summary>Knowledge: the abilities offered this phase, each at the price learning one costs now.</summary>
        private void BuildKnowledge(VisualElement into, RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            int price = Progression.AbilityPrice(m, config);
            int free = Progression.MaxGrasp(m, config) - Progression.UsedGrasp(m);
            Text(into, GameText.Get("upgrades.knowledge", "Knowledge"), "campaign__head");
            Text(into, GameText.Format("upgrades.knowledge_text", "Learning an ability uses {0} Grasp now; each one learned adds {1} to the price of the rest.", price, config.AbilityGraspStep), "campaign__small");
            Space(into, true);
            var offered = m.AbilityOffer.ConvertAll(id => def.Actions.Find(a => a != null && a.Id == id)).FindAll(a => a != null && !m.Unlocked.Contains(a.Id));
            if (offered.Count == 0) Text(into, Progression.Locked(m, def).Count == 0 ? GameText.Get("upgrades.knowledge_all", "Every ability learned.") : GameText.Get("upgrades.knowledge_none", "Nothing left to learn this time."), "campaign__small");
            var grid = Box(into, "campaign-abilities");
            foreach (var a in offered)
            {
                var ability = a;
                var cell = Box(grid, "campaign-knowledge__offer");
                Tip(AbilityTile(cell, a, null), AbilityTip(a, m));
                string label = price > free ? GameText.Format("upgrades.learn_over", "Learn: {0} Grasp  (over)", price) : GameText.Format("upgrades.learn", "Learn: {0} Grasp", price);
                var b = Act(cell, label, () => { Progression.Learn(m, ability, config); F.Save(); F.Message = GameText.Format("upgrades.msg_learned", "{0} learned.", PairName(ability)); }, "campaign-knowledge__learn");
                b.EnableInClassList("campaign__button--over", price > free);
            }
        }

        /// <summary>An ability as a tile of a grid (campaign-abilities): its picture (its initials until it has one) over its name,
        /// and 'note' in the corner (null: none), bordered in its impact's colour.</summary>
        private static VisualElement AbilityTile(VisualElement into, ActionDefinition a, string note)
        {
            var tile = Tile(into, a.Icon, PairName(a), note, a.DisplayName);
            var impact = AbilityTipView.ImpactOf(a);
            if (impact.HasValue) tile.AddToClassList(impact == ImpactType.Heavy ? "campaign-ability--heavy" : "campaign-ability--light");
            return tile;
        }

        /// <summary>A tile of an ability or a passive: its icon (none: the initials of 'initials', or of its name), its name, and a
        /// small note in the corner.</summary>
        private static VisualElement Tile(VisualElement into, Texture2D picture, string name, string note, string initials = null)
        {
            var tile = Box(into, "campaign-ability");
            var icon = Text(tile, picture == null ? UnitPanel.Initials(initials ?? name) : "", "campaign-ability__icon");
            if (picture != null) icon.style.backgroundImage = Background.FromTexture2D(picture);
            Text(tile, name, "campaign-ability__name");
            if (note != null) Text(tile, note, "campaign-ability__note");
            tile.Query<Label>().ForEach(l => l.pickingMode = PickingMode.Ignore);
            return tile;
        }

        /// <summary>What the member has: its abilities and Etchings (hold the mouse on one to destroy it) and its rituals.</summary>
        private void BuildHeld(VisualElement into, RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            Text(into, GameText.Get("upgrades.held_abilities", "Abilities"), "campaign__head");
            Text(into, GameText.Format("upgrades.destroy_hint", "Hold the mouse on an ability or Etching for {0:0.#}s to destroy it: its Grasp is freed, max Grasp -{1}.", config.DestroyHoldSeconds, config.DestroyGraspLoss), "campaign__small");
            var grid = Box(into, "campaign-abilities");
            if (def.BasicAttack != null) Tip(AbilityTile(grid, def.BasicAttack, GameText.Get("upgrades.basic_attack_note", "basic")), AbilityTip(def.BasicAttack, m));
            foreach (var a in def.Actions)
            {
                if (a == null || a == def.BasicAttack || !m.Unlocked.Contains(a.Id)) continue;
                var use = m.AbilityGrasp.Find(g => g.Id == a.Id);
                var gone = a;
                HoldToDestroy(AbilityTile(grid, a, use != null ? use.Grasp.ToString() : null), "a:" + a.Id, AbilityTip(a, m),
                    () => { Progression.DestroyAbility(m, gone.Id, config); F.Save(); F.Message = GameText.Format("upgrades.msg_destroyed", "{0} destroyed.", PairName(gone)); });
            }
            Space(into);
            Text(into, GameText.Get("upgrades.held_etchings", "Etchings"), "campaign__head");
            if (m.Etchings.Count == 0) Text(into, GameText.Get("upgrades.held_none", "None yet."), "campaign__small");
            var abilities = Progression.Abilities(m, def);
            var etchings = Box(into, "campaign-abilities");
            for (int i = 0; i < m.Etchings.Count; i++)
            {
                var p = m.Etchings[i];
                var e = config.Etching(p.Id);
                var on = string.IsNullOrEmpty(p.ActionId) ? (e != null ? e.SlotReplacement ?? e.SlotAbility(def) : null) : abilities.Find(a => a.Id == p.ActionId);   // a slot's: that ability
                var also = string.IsNullOrEmpty(p.SecondActionId) ? null : abilities.Find(a => a.Id == p.SecondActionId);
                int index = i; string name = e != null ? e.Name : p.Id;
                var tile = new EtchingTile(e, name, p.Grasp.ToString());
                etchings.Add(tile);
                if (e != null) etchingFx.Attach(tile, e.Category);
                HoldToDestroy(tile, "e:" + i + ":" + p.Id, EtchingTip(e, m, on, also, true),
                    () => { Progression.DestroyEtching(m, index, config); F.Save(); F.Message = GameText.Format("upgrades.msg_destroyed", "{0} destroyed.", name); });
            }
            if (m.Rituals.Count > 0)
            {
                Space(into);
                Text(into, GameText.Get("upgrades.held_rituals", "Rituals"), "campaign__head");
                foreach (var r in m.Rituals)
                {
                    var rd = config.Ritual(r.Ritual);
                    var f = config.Form(r.Stat);
                    float eff = Progression.Effectiveness(r.Stat, config);
                    string what = r.Locks ? GameText.Get("upgrades.ritual_locked", "locked")
                                : r.BattlesLeft > 0 ? GameText.Format("upgrades.ritual_bound", "{0:+0;-0}% for {1} battle(s), then {2:+0;-0}%", r.FirstShare * eff * 100f, r.BattlesLeft, r.Share * eff * 100f)   // Bind
                                : string.Format("{0:+0;-0}%", r.Share * eff * 100f);
                    string name = rd != null ? rd.Name : r.Ritual, stat = f != null ? f.Name : r.Stat.ToString();
                    Text(into, r.GraspBonus > 0 ? GameText.Format("upgrades.held_ritual_bonus", "{0} {1}  {2}  <color=#BBBBBB>{3}, +{4} max</color>", name, stat, what, r.Grasp, r.GraspBonus)
                                                : GameText.Format("upgrades.held_ritual", "{0} {1}  {2}  <color=#BBBBBB>{3}</color>", name, stat, what, r.Grasp), "campaign__text");
                }
            }
        }

        // Hold to destroy: the row or tile the mouse went down on, when, its red fill, and what completing it does.
        private string holdKey;
        private float holdStart;
        private VisualElement holdFill;
        private System.Action holdAction;

        /// <summary>
        /// Makes 'row' (a row or a tile) destroyed by holding the left mouse button on it for DestroyHoldSeconds: it fills red
        /// as the hold goes on (UpdateHold), and letting go (or leaving it) stops. 'destroy' runs the moment the hold completes.
        /// </summary>
        private void HoldToDestroy(VisualElement row, string key, Hover tip, System.Action destroy)
        {
            if (!(row is EtchingTile)) row.AddToClassList("campaign-hold");   // a tile keeps its own look: its category outline
            var fill = new VisualElement { pickingMode = PickingMode.Ignore };
            fill.AddToClassList("campaign-hold__fill");
            row.Insert(0, fill);   // under what it shows
            Tip(row, tip);
            row.RegisterCallback<PointerDownEvent>(e =>
            {
                if (e.button != 0) return;
                StopHold();
                holdKey = key; holdStart = Time.realtimeSinceStartup; holdFill = fill; holdAction = destroy;
            });
            row.RegisterCallback<PointerUpEvent>(e => { if (holdKey == key) StopHold(); });
            row.RegisterCallback<PointerLeaveEvent>(e => { if (holdKey == key) StopHold(); });
        }

        private void StopHold()
        {
            if (holdFill != null) holdFill.style.width = 0f;
            holdKey = null; holdFill = null; holdAction = null;
        }

        private void UpdateHold()
        {
            if (holdKey == null || holdFill == null || Config == null) return;
            float t = (Time.realtimeSinceStartup - holdStart) / Mathf.Max(0.1f, Config.DestroyHoldSeconds);
            holdFill.style.width = Length.Percent(Mathf.Clamp01(t) * 100f);
            if (t < 1f) return;
            var destroy = holdAction;
            StopHold();
            if (destroy != null) destroy();
            dirty = true;
        }

        /// <summary>
        /// One tab per member, in any order: its name and its Grasp (red when overburdened), with a bar of how much is used. Clicking one shows that member;
        /// nothing is lost by switching.
        /// </summary>
        private void MemberTabs(VisualElement p)
        {
            var row = Box(p, "campaign__row", "campaign-upgrades__members");
            for (int i = 0; i < F.Roster.Members.Count; i++)
            {
                var mm = F.Roster.Members[i];
                int used = Progression.UsedGrasp(mm), max = Progression.MaxGrasp(mm, Config);
                string state = used > max ? GameText.Format("upgrades.member_over", "<color=#FF7A6A>{0} / {1} over</color>", used, max) : GameText.Format("upgrades.member_grasp", "{0} / {1} Grasp", used, max);
                int index = i;
                var b = Act(row, string.Format("{0}\n<size=11>{1}</size>", F.UnitName(mm), state), () =>
                {
                    if (index == F.MemberIndex) return;
                    F.MemberIndex = index; F.Message = null; F.EtchingId = null; resetScroll = true; formStat = null;
                }, "campaign-upgrades__member");
                b.EnableInClassList("campaign__button--chosen", i == F.MemberIndex);
                GraspBar(b, used, max);
            }
        }

        /// <summary>On to the next mission (any time: nothing has to be taken).</summary>
        private void FinishButton(VisualElement p)
        {
            string next = Campaign.MissionTitle(F.Roster.MissionIndex);
            int over = F.Roster.Members.FindAll(mm => Progression.OverGrasp(mm, Config) > 0).Count;
            string label = (string.IsNullOrEmpty(next) ? GameText.Get("upgrades.done", "Done") : GameText.Format("upgrades.next_mission", "Next mission: {0}", next))
                         + (over > 0 ? GameText.Format("upgrades.overburdened_count", "   ({0} overburdened)", over) : "");
            Act(p, label, F.FinishUpgrades, "campaign__button--tall", "campaign__footer");
        }

        /// <summary>A One Ability Etching was clicked: which ability does it go on? Each one it can go on, with what would change.</summary>
        private void AbilityPicker(VisualElement p, RosterMember m, UnitDefinition def, EtchingDefinition e)
        {
            if (e == null) { F.EtchingId = null; dirty = true; return; }
            var preview = PreviewUnit(m, def);
            var head = Box(p, "campaign__row", "campaign-picker__etching");
            var tile = new EtchingTile(e, e.Name);
            head.Add(Tip(tile, EtchingTip(e, m, null)));
            etchingFx.Attach(tile, e.Category);
            Text(head, EtchingRichText.Of(e.Description, m, def, Config), "campaign__text", "campaign-picker__text");
            Space(p, true);
            // A pair (Related Concepts): the first ability, then the one it links to.
            bool pair = e.Scope == EtchingScope.TwoAbilities;
            var first = pair && F.FirstAbilityId != null ? Progression.Etchable(m, def, e).Find(x => x.Id == F.FirstAbilityId) : null;
            Text(p, !pair ? GameText.Get("etch.pick", "Etch it onto which ability?")
                  : first == null ? GameText.Get("etch.pick_first", "Etch it onto which ability? (the first of two)")
                  : GameText.Format("etch.pick_second", "Link {0} to which other ability?", PairName(first)), "campaign__head");
            var grid = Box(Scroll(p), "campaign-abilities");
            foreach (var a in Progression.Etchable(m, def, e))
            {
                if (first != null && a.Id == first.Id) continue;
                var ability = a;
                var cell = Box(grid, "campaign-picker__ability");
                var pick = AbilityTile(cell, a, null);
                Tip(pick, AbilityTip(a, m));
                pick.AddManipulator(new Clickable(() =>
                {
                    dirty = true;
                    if (pair && first == null) { F.FirstAbilityId = ability.Id; resetScroll = true; return; }
                    if (pair) { if (Progression.TakeEtching(F.Roster, m, def, e, Config, first.Id, ability.Id)) { F.Save(); F.Message = GameText.Format("upgrades.msg_linked", "{0} links {1} and {2}.", e.Name, PairName(first), PairName(ability)); } }
                    else if (Progression.TakeEtching(F.Roster, m, def, e, Config, ability.Id)) { F.Save(); F.Message = GameText.Format("upgrades.msg_etched_onto", "{0} etched onto {1}.", e.Name, PairName(ability)); }
                    F.EtchingId = null; F.FirstAbilityId = null; resetScroll = true;
                }));
                var changes = Box(cell, "campaign-picker__changes");   // one number a line
                foreach (var line in Changes(e, a, preview)) Text(changes, line, "campaign__small");
            }
            Act(p, GameText.Get("etch.back", "Back"), () => { if (F.FirstAbilityId != null) F.FirstAbilityId = null; else F.EtchingId = null; }, "campaign__button--small", "campaign__footer");
        }

        // ------------------------------------------------------------------ the words

        /// <summary>A ritual's effect on a stat in a line: "+1.5 to +4.5 m/s", "-30%, +20 max Grasp", "back to base, locked".</summary>
        private static string RitualEffect(RitualDefinition r, RosterMember m, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            if (r.Kind == RitualKind.Perpetuate) return GameText.Get("upgrades.ritual_effect_lock", "back to its base value, locked for good");
            float b = Progression.RitualStep(def, f.Stat, config);
            float grown = r.GrowthPerUse * Progression.TimesThisPhase(m, r.Id);   // Amass: what this phase's earlier uses add
            float lo = (r.MinShare + grown) * b, hi = (r.MaxShare + grown) * b;
            string sign = r.Kind == RitualKind.Lower ? "-" : "+";
            string range = Mathf.Abs(hi - lo) > 1e-4f ? sign + FormValue(f.Stat, lo, true) + GameText.Get("upgrades.ritual_tip_to", " to ") + sign + FormValue(f.Stat, hi, true)
                                                      : sign + FormValue(f.Stat, lo, true);
            if (r.FirstBattles > 0)   // Bind: something else first
                range = GameText.Format("upgrades.ritual_effect_first", "{0}{1} for {2} battle(s), then {3}", r.FirstBattlesShare >= 0f ? "+" : "-",
                                        FormValue(f.Stat, Mathf.Abs(r.FirstBattlesShare) * b, true), r.FirstBattles, range);
            return r.GraspBonus > 0 ? GameText.Format("upgrades.ritual_effect_bonus", "{0}, +{1} max Grasp", range, r.GraspBonus) : range;
        }

        private string RitualTip(RitualDefinition r, RosterMember m, UnitDefinition def, FormStat f, ProgressionConfig config)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(GameText.Format("upgrades.ritual_tip_title", "<b>{0}</b> on {1}", r.Name, f.Name));
            if (!string.IsNullOrEmpty(r.Description)) sb.Append("\n").Append(r.DescriptionFor(Progression.Effectiveness(f.Stat, config)));
            float b = Progression.RitualStep(def, f.Stat, config);
            if (r.Kind != RitualKind.Perpetuate)
            {
                float grown = r.GrowthPerUse * Progression.TimesThisPhase(m, r.Id);   // Amass
                float lo = (r.MinShare + grown) * b, hi = (r.MaxShare + grown) * b;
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

        /// <summary>What a One Ability Etching would change on 'a', a line for each number ("Cooldown 8s -> 5.6s").</summary>
        private static List<string> Changes(EtchingDefinition e, ActionDefinition a, Unit u)
        {
            var parts = new List<string>();
            if (e.Grant != TranscendGrant.None) parts.AddRange(GrantText(e.GrantFor(), a, u).Split('\n'));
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
                float now = mod.Stat == ActionStat.Duration ? Stats.Base(a, mod.Stat) * u.DurationScale(a) : mod.Stat == ActionStat.Range ? u.RangeOf(a) : u.ActionStat(a, mod.Stat);
                float after = mod.Op == ModOp.Multiply ? now * mod.Value : now + mod.Value;
                parts.Add(GameText.Format("etch.compare", "{0} {1} -> {2}", StatText.Name(mod.Stat), Number(mod.Stat, now), Number(mod.Stat, after)));
            }
            parts.RemoveAll(string.IsNullOrWhiteSpace);
            return parts;
        }

        /// <summary>
        /// A granted Transcend in words, a line for each number it changes: "Transcend (+15 strain)", then "Recovery 1.2s -> 0s"
        /// (Uncloud the Mind), "Cooldown 8s -> 0s" (Echo), "Unstoppable windup (1.5s)" (Body On Strings), "+75% dodge for 2s"
        /// (Flow State), "Windup 1s -> 0.25s" and "Recovery 0.8s -> 1s" (Quickness And Lethargy).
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
                    what = GameText.Format("etch.grant.quick_windup", "Windup {0} -> {1}\nRecovery {2} -> {3}", Number(ActionStat.Windup, windup), Number(ActionStat.Windup, windup * g.Param("windup_mult", 0.25f)),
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
            return GameText.Format("etch.grant", "Transcend (+{0:0} strain)\n{1}", strain, what);
        }

        /// <summary>An Etching's stats beside it on hover (EtchingTipView): the ability it is on (or both of a pair's), its
        /// words when a member owns it (a choice's are on its card), its numbers, and what a granted Transcend changes on that ability. Null for one the pool no longer has.</summary>
        private Hover EtchingTip(EtchingDefinition e, RosterMember m, ActionDefinition on, ActionDefinition also = null, bool owned = false)
        {
            if (e == null) return null;
            return new Hover
            {
                Side = () =>
                {
                    string grant = on != null && e.Grant != TranscendGrant.None ? GrantText(e.GrantFor(), on, PreviewFor(m)).Trim() : null;
                    return EtchingTipView.Stats(e, EtchingRichText.Of(e.Description, m, Catalog.Unit(m.Class), Config), new[] { on, also }, grant, false, owned);
                }
            };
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
            return StatText.IsFraction(stat) ? (v * 100f).ToString("0.#") + "%" : v.ToString("0.#");
        }

        /// <summary>An ability's hover popup: the battle's popup for it (AbilityTipPanel), its numbers the member's own, its
        /// Etchings and rituals in (no member: the ability's own numbers); both forms' when it has a Diverged one.</summary>
        private Hover AbilityTip(ActionDefinition a, RosterMember m, UnitDefinition user = null)
        {
            return new Hover { Popups = () => TipContent.Group(a, AbilityDetails.Held, m != null ? PreviewFor(m) : null, null, user) };
        }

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
