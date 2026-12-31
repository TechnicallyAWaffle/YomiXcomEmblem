using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The battle HUD (UI Toolkit: Assets/UI/Hud): a nameplate over each unit (HudNameplate: name, activity or windup,
    /// health, strain and important-status bars, lasting statuses), the unit under the mouse in
    /// detail, the battle log (bottom left, opening upward while the mouse is over it), and the outcome once the battle is
    /// over. Driven only by dispatched timeline events through its model (UnitHudModel), never the simulation, which runs
    /// ahead of playback, so it stays in sync during slow motion and replays. Alt (UiDeclutter) leaves only the bars.
    /// </summary>
    [DefaultExecutionOrder(100)]   // after the camera has moved (TacticsCamera, LateUpdate), so the nameplates sit on their units
    public class BattleHUD : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            Director = s.Director;
            Camera = s.Camera;
            Vfx = s.Vfx;
            Inspector = s.Inspector;
        }


        public BattleController Controller;
        public PlaybackDirector Director;
        public Camera Camera;
        [Tooltip("Whose unit is under the mouse (for the details panel).")]
        public CombatVfx Vfx;
        public EnemyInspector Inspector;
        [Tooltip("The HUD's UI document (Assets/UI/Hud/BattleHud.uxml), on the BattleRoot prefab's UI/Hud.")]
        public UIDocument Document;
        [Tooltip("One unit's nameplate (Assets/UI/Hud/Nameplate.uxml).")]
        public VisualTreeAsset NameplateTemplate;
        [Tooltip("Battle log lines shown while the mouse isn't over it; hovering it opens the rest of the history.")]
        public int CollapsedLogLines = 5;
        [Tooltip("Battle log lines kept (shown when hovered, as many as fit on screen).")]
        public int LogHistory = 60;
        public float BarHeightAboveUnit = 2.3f;

        /// <summary>The readouts and the log this HUD shows.</summary>
        public readonly UnitHudModel Model = new UnitHudModel();
        private UnitHudModel M { get { return Model; } }

        /// <summary>Where the battle log is on screen, in IMGUI units (UiScale): the tutorial's side popups keep clear of it.</summary>
        public static Rect LogRect { get; private set; }

        private void Rebuild() { M.LogHistory = LogHistory; M.Rebuild(Director.Timeline); }
        private void OnEvent(TimelineEvent evt) { M.LogHistory = LogHistory; M.Apply(evt); }

        private void OnEnable()
        {
            if (Director == null) return;
            Director.OnPlaybackReset += Rebuild;
            Director.OnEventDispatched += OnEvent;
        }

        private void OnDisable()
        {
            if (Director == null) return;
            Director.OnPlaybackReset -= Rebuild;
            Director.OnEventDispatched -= OnEvent;
            if (hud != null) hud.AddToClassList("hidden");
        }

        // ------------------------------------------------------------------ the document

        private VisualElement root, hud, nameplateLayer, log, logLines;
        private Label banner, alert, logHeader, hint;
        private HudDetails details;
        private readonly Dictionary<string, HudNameplate> nameplates = new Dictionary<string, HudNameplate>();
        private readonly List<Label> logLabels = new List<Label>();
        private readonly Dictionary<string, int> actRank = new Dictionary<string, int>();
        private readonly HashSet<string> seen = new HashSet<string>();
        private bool logExpanded;

        /// <summary>Find the document's parts (again, if the document was rebuilt: a stylesheet reimport does that).</summary>
        private bool Ready()
        {
            if (Document == null || NameplateTemplate == null) return false;
            var r = Document.rootVisualElement;
            if (r == null) return false;
            if (r == root && hud != null) return true;
            root = r;
            hud = r.Q("hud");
            if (hud == null) return false;
            nameplateLayer = hud.Q("nameplates");
            dim = hud.Q("dim");
            dimEdges = hud.Q("dimEdges");
            banner = hud.Q<Label>("banner");
            alert = hud.Q<Label>("alert");
            log = hud.Q("log");
            logHeader = hud.Q<Label>("logHeader");
            logLines = hud.Q("logLines");
            details = new HudDetails(hud.Q("details"));
            hint = hud.Q<Label>("declutterHint");
            inspect = hud.Q("inspect");
            inspectName = hud.Q<Label>("inspectName");
            inspectList = hud.Q<ScrollView>("inspectList");
            inspectStatuses = hud.Q<StatusTipStack>("inspectStatuses");
            schemaTip = hud.Q<AbilityTipGroup>("schemaTip");
            // Nothing in the HUD takes the pointer: the battle under it does (hover is read from the cursor).
            hud.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            nameplates.Clear();
            logLabels.Clear();
            tagLabels.Clear();
            return true;
        }

        private void LateUpdate()
        {
            if (!Ready()) return;
            bool up = Director != null && Director.Timeline != null && !UiModal.Open && !UiDeclutter.Bare;
            hud.EnableInClassList("hidden", !up);
            if (!up) { LogRect = new Rect(); return; }
            if (M.Units.Count == 0) Rebuild();
            ShowInspectStatuses();

            bool declutter = UiDeclutter.On;
            ShowNameplates(declutter);
            ShowSchemaTip();
            ShowTags(declutter);
            ShowAlert(declutter);
            hint.EnableInClassList("hidden", !declutter);
            if (declutter)
            {
                string key = GameInput.Display(GameInput.UI.Declutter);
                hint.text = UiDeclutter.BareNext ? GameText.Format("hud.declutter_hint_replay", "Press {0} to hide everything, and again to show it all.", key)
                                                 : GameText.Format("hud.declutter_hint", "UI hidden. Press {0} to show it again.", key);
                details.Hide();
                log.AddToClassList("hidden");
                banner.AddToClassList("hidden");
                LogRect = new Rect();
                return;
            }
            ShowDetails();
            ShowLog();
            ShowBanner();
        }

        // ------------------------------------------------------------------ what the ability being aimed would do

        private Dictionary<string, HitForecast> forecast;
        private float forecastSince;

        /// <summary>What the order being aimed would do to each unit (BattleSimulation.Forecast), pulsing on their bars; null:
        /// nothing is being aimed. The same one again carries on.</summary>
        public void ShowForecast(Dictionary<string, HitForecast> units)
        {
            if (units == forecast) return;
            forecast = units;
            forecastSince = Time.unscaledTime;
        }

        // ------------------------------------------------------------------ alerts

        [Header("Alerts")]
        [Tooltip("Real seconds an alert (an order that failed) stays up, and takes to fade after that.")]
        [Min(0f)] public float AlertSeconds = 0.5f;
        [Min(0.01f)] public float AlertFadeSeconds = 0.5f;
        private float alertAt = -99f;
        private string alertText;

        /// <summary>'text' large and red across the top of the screen for a moment.</summary>
        public void Alert(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            alertText = text;
            alertAt = Time.unscaledTime;
        }

        private void ShowAlert(bool declutter)
        {
            float left = alertAt + AlertSeconds + AlertFadeSeconds - Time.unscaledTime;
            alert.EnableInClassList("hidden", declutter || left <= 0f);
            if (left <= 0f) return;
            alert.text = alertText;
            alert.style.opacity = Mathf.Clamp01(left / AlertFadeSeconds);   // per frame
        }

        private VisualElement dim, dimEdges;
        private readonly Dictionary<object, Vector2> darkeners = new Dictionary<object, Vector2>();

        /// <summary>
        /// 'owner' darkens the battle behind the HUD (its bars stay clear): 'all' the whole screen, 'edges' toward its edges
        /// (0..1; both 0 ends its claim). Several may at once (a dodge, Planning Mode): the darkest of each is shown.
        /// </summary>
        public void Darken(object owner, float all, float edges)
        {
            if (owner == null) return;
            if (all > 0.001f || edges > 0.001f) darkeners[owner] = new Vector2(all, edges);
            else darkeners.Remove(owner);
            all = 0f; edges = 0f;
            foreach (var d in darkeners.Values) { all = Mathf.Max(all, d.x); edges = Mathf.Max(edges, d.y); }
            if (!Ready() || dim == null) return;
            bool on = (all > 0.001f || edges > 0.001f) && !UiDeclutter.On;
            dim.EnableInClassList("hidden", !on);
            if (!on) return;
            dim.style.backgroundColor = new Color(0f, 0f, 0.02f, all);
            dimEdges.style.backgroundImage = new StyleBackground(TacticalView.Vignette());
            dimEdges.style.opacity = edges;
        }

        // ------------------------------------------------------------------ tags: short labels pinned to points in the battle

        /// <summary>A short label pinned to a point in the battle (Planning Mode numbers its orders with them).</summary>
        public struct HudTag { public Vector3 World; public string Text; public Color Color; }

        private readonly Dictionary<object, IList<HudTag>> tagSets = new Dictionary<object, IList<HudTag>>();
        private readonly List<Label> tagLabels = new List<Label>();

        /// <summary>'owner''s tags, shown from now on (null or empty: none). The list is read each frame, so the owner may
        /// change it in place.</summary>
        public void Tags(object owner, IList<HudTag> tags)
        {
            if (owner == null) return;
            if (tags == null || tags.Count == 0) tagSets.Remove(owner); else tagSets[owner] = tags;
        }

        private void ShowTags(bool declutter)
        {
            int used = 0;
            var cam = Camera != null ? Camera : Camera.main;
            if (!declutter && cam != null && nameplateLayer != null)
                foreach (var set in tagSets.Values)
                    foreach (var tag in set)
                    {
                        if (cam.WorldToScreenPoint(tag.World).z <= 0f) continue;   // behind the camera
                        var label = Tag(used++);
                        label.text = tag.Text;
                        label.style.backgroundColor = tag.Color;
                        var at = RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, tag.World, cam);
                        label.style.left = at.x; label.style.top = at.y;
                        label.RemoveFromClassList("hidden");
                    }
            for (int i = used; i < tagLabels.Count; i++) tagLabels[i].AddToClassList("hidden");
        }

        private Label Tag(int i)
        {
            while (tagLabels.Count <= i)
            {
                var l = new Label { pickingMode = PickingMode.Ignore };
                l.style.position = Position.Absolute;
                l.style.translate = new Translate(Length.Percent(-50), Length.Percent(-50));
                l.style.minWidth = 22; l.style.height = 22;
                l.style.unityTextAlign = TextAnchor.MiddleCenter;
                l.style.unityFontStyleAndWeight = FontStyle.Bold;
                l.style.fontSize = 14;
                l.style.color = Palette.PlanTagInk;
                l.style.paddingLeft = 4; l.style.paddingRight = 4;
                l.style.borderTopLeftRadius = 11; l.style.borderTopRightRadius = 11; l.style.borderBottomLeftRadius = 11; l.style.borderBottomRightRadius = 11;
                nameplateLayer.Add(l);
                tagLabels.Add(l);
            }
            return tagLabels[i];
        }

        // ------------------------------------------------------------------ nameplates

        /// <summary>The share of its health an enemy hit by the ability being aimed is killed under (Execution), marked on every
        /// enemy's bar; 0: none.</summary>
        public float AimedExecute;

        private AbilityTipGroup schemaTip;

        /// <summary>The popup of the Schema whose banner is under the pointer, over that banner.</summary>
        private void ShowSchemaTip()
        {
            SchemaBanner over = null;
            Vector2 at;
            if (!(Inspector != null && Inspector.Open) && PointerInPanel(out at))
                foreach (var pair in nameplates) if (over == null) over = pair.Value.BannerAt(at);
            schemaTip.Show(over != null ? new List<TipContent> { TipContent.For(over.Schema, AbilityDetails.Held) } : null);
            if (over == null) return;
            var screen = UiSpace.Size(root);
            if (!schemaTip.Fit(screen - Vector2.one * 8f)) return;   // laid out again next frame
            var b = over.worldBound;
            float x = schemaTip.KeepRoom(Mathf.Clamp(b.x, 4f, Mathf.Max(4f, screen.x - schemaTip.Size.x - 4f)), screen.x);
            float y = b.yMin - 6f - schemaTip.Size.y;
            if (y < 4f) y = Mathf.Min(b.yMax + 6f, screen.y - schemaTip.Size.y - 4f);
            var place = UiSpace.Snap(schemaTip, new Vector2(x, y));
            schemaTip.style.left = place.x;
            schemaTip.style.top = place.y;
        }

        /// <summary>The unit whose strain bar is outlined and pulsing (the tutorial pointing at it), or null.</summary>
        public string HighlightedStrain;

        /// <summary>Where 'unitId''s bars are, in shares of the screen from its top left (empty: not shown).</summary>
        public Rect BarsOf(string unitId)
        {
            HudNameplate plate;
            if (hud == null || hud.panel == null || !nameplates.TryGetValue(unitId, out plate)) return new Rect();
            Rect b = plate.Bars, all = hud.panel.visualTree.worldBound;
            return all.width > 0f && b.width > 0f ? new Rect(b.x / all.width, b.y / all.height, b.width / all.width, b.height / all.height) : new Rect();
        }

        private void ShowNameplates(bool declutter)
        {
            var cam = Camera != null ? Camera : Camera.main;
            seen.Clear();
            if (cam != null && Controller != null && Controller.Context != null && Controller.Context.Registry != null)
            {
                // The tactical view numbers every unit by when it is next free to act, from now (BattleSimulation.ActOrder).
                actRank.Clear();
                if (TacticalView.On && Controller.Sim != null)
                {
                    var order = Controller.Sim.ActOrder();
                    for (int i = 0; i < order.Count; i++) actRank[order[i].Id] = i + 1;
                }
                foreach (var pair in Controller.Context.Registry)
                {
                    var r = M.Get(pair.Key);
                    if (r == null || pair.Value == null) continue;
                    if (r.Dead && (r.Team != Team.Player || r.Makina)) continue;   // a fallen enemy or Makina: its name and bars go with it
                    Vector3 world = pair.Value.transform.position + Vector3.up * BarHeightAboveUnit;
                    if (cam.WorldToScreenPoint(world).z <= 0f) continue;   // behind the camera
                    var plate = Nameplate(pair.Key);
                    seen.Add(pair.Key);
                    plate.Shown = true;
                    plate.Place(RuntimePanelUtils.CameraTransformWorldToPanel(root.panel, world, cam));
                    int rank;
                    HitForecast coming = null;
                    if (forecast != null) forecast.TryGetValue(pair.Key, out coming);
                    plate.Show(r, Director.PlaybackClock, actRank.TryGetValue(pair.Key, out rank) ? rank : 0, declutter, r.Team == Team.Player ? TemperanceDisplay.ExecuteThreshold : Mathf.Max(r.ExecuteAt, AimedExecute),
                               coming, Time.unscaledTime - forecastSince);
                    plate.HighlightStrain(pair.Key == HighlightedStrain);
                }
            }
            foreach (var pair in nameplates) if (!seen.Contains(pair.Key)) pair.Value.Shown = false;
        }

        private HudNameplate Nameplate(string unitId)
        {
            HudNameplate plate;
            if (nameplates.TryGetValue(unitId, out plate)) return plate;
            plate = new HudNameplate(NameplateTemplate);
            nameplateLayer.Add(plate.Root);
            nameplates[unitId] = plate;
            return plate;
        }

        // ------------------------------------------------------------------ the details panel (hover a unit)

        /// <summary>
        /// The unit under the mouse in detail, beside the cursor (HudDetails). Not while an enemy is being looked at
        /// (EnemyInspector): its abilities are up instead.
        /// </summary>
        private void ShowDetails()
        {
            var r = Vfx != null && !(Inspector != null && Inspector.Open) ? M.Get(Vfx.HoveredUnitId) : null;
            Vector2 pointer;
            if (r == null || r.Dead || !PointerInPanel(out pointer)) { details.Hide(); return; }
            details.Show(M, r, Director.PlaybackClock, Vfx.HoverThreats);
            details.Place(pointer, UiSpace.Size(root));
        }

        // ------------------------------------------------------------------ the battle log

        private const float LogHeaderHeight = 22f, LogLineHeight = 20f, LogPadding = 8f;

        /// <summary>
        /// The battle log, bottom left: on top of the unit panel (the unit giving orders) and the order bar while they are up,
        /// else down in the corner. It stays small, the last CollapsedLogLines entries, until the mouse is
        /// over it; then it opens upward to the rest of the history (newest at the bottom, as many as fit). Lines are rich
        /// text (BattleLogText colours the impacts).
        /// </summary>
        private void ShowLog()
        {
            log.RemoveFromClassList("hidden");
            float guiToPanel = GuiToPanel();
            // Its bottom edge, from the IMGUI panels below it (UnitPanel, the orders bar), in GUI units.
            float bottomGui = UiScale.Height - PlayerOrdersUI.BottomReserved;
            if (UnitPanel.ScreenRect.height > 0f) bottomGui = Mathf.Min(bottomGui, UnitPanel.ScreenRect.y);
            bottomGui -= 6f;
            float bottom = bottomGui * guiToPanel;
            int fit = Mathf.Max(1, Mathf.FloorToInt((bottom - 10f - LogHeaderHeight - LogPadding) / LogLineHeight));
            Vector2 pointer;
            logExpanded = PointerInPanel(out pointer) && log.worldBound.Contains(pointer);
            int shown = Mathf.Min(M.Lines.Count, logExpanded ? Mathf.Min(fit, LogHistory) : Mathf.Min(fit, Mathf.Max(1, CollapsedLogLines)));
            log.EnableInClassList("hud__log--expanded", logExpanded);
            log.style.bottom = root.resolvedStyle.height - bottom;   // the panel's bottom edge, measured up to the log's

            string more = !logExpanded && M.Lines.Count > shown ? GameText.Get("hud.log.more", "   (hover for more)") : "";
            logHeader.text = GameText.Format("hud.log.header", "t = {0:0.000}s   playback x{1:0.00}{2}", Director.PlaybackClock, Director.playbackSpeed, more);
            int rows = Mathf.Max(1, shown);
            while (logLabels.Count < rows)
            {
                var line = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
                line.AddToClassList("hud__log-line");
                logLines.Add(line);
                logLabels.Add(line);
            }
            for (int i = 0; i < logLabels.Count; i++)
            {
                bool on = i < rows;
                logLabels[i].EnableInClassList("hidden", !on);
                if (on) logLabels[i].text = i < shown ? M.Lines[M.Lines.Count - shown + i] : "";
            }

            var b = log.worldBound;
            LogRect = float.IsNaN(b.height) ? new Rect() : new Rect(b.x / guiToPanel, b.y / guiToPanel, b.width / guiToPanel, b.height / guiToPanel);
        }

        // ------------------------------------------------------------------ an enemy looked at (EnemyInspector)

        private VisualElement inspect;
        private Label inspectName;
        private ScrollView inspectList;
        private StatusTipStack inspectStatuses;

        /// <summary>The popups for the statuses of the ability popup the pointer is over in the inspect list, beside it, while the
        /// details key is held (AbilityDetails).</summary>
        private void ShowInspectStatuses()
        {
            AbilityTipElement over = null;
            Vector2 at;
            if (!inspect.ClassListContains("hidden") && PointerInPanel(out at) && inspectList.contentViewport.worldBound.Contains(at))
                inspectList.Query<AbilityTipElement>().ForEach(t =>
                {
                    if (over == null && t.resolvedStyle.display != DisplayStyle.None && t.worldBound.Contains(at)) over = t;
                });
            var named = over != null ? over.Statuses : null;
            if (named != null && named.Count > 0) AbilityDetails.NoteShown();
            inspectStatuses.Show(AbilityDetails.Held ? named : null);
            inspectStatuses.Beside(over);
        }

        /// <summary>The share (0..1) of the screen's width the list of abilities takes.</summary>
        public float InspectShare { get { return Ready() ? (AbilityTipPanel.Width + 28f) / UiSpace.Size(root).x : 0f; } }

        /// <summary>List an enemy's abilities down the right side, each as its popup (null: take the list away), and under them
        /// 'universal' (the ones every unit has) folded into a tab that opens while the pointer is over it.</summary>
        public void Inspect(string unitName, List<TipContent> abilities, List<TipContent> universal)
        {
            if (!Ready()) return;
            UiSpace.Show(inspect, abilities != null);
            inspectList.Clear();
            if (abilities == null) return;
            inspectName.text = unitName;
            hud.Q<Label>("inspectHint").text = GameText.Get("hud.inspect.hint", "Scroll for more. Any other key or click returns to the battle.");
            foreach (var a in abilities)
            {
                var tip = new AbilityTipElement();   // its statuses show beside it from the HUD (ShowInspectStatuses)
                tip.Show(a);
                inspectList.Add(tip);
            }
            if (universal != null && universal.Count > 0) inspectList.Add(UniversalTab(universal));
            inspectList.scrollOffset = Vector2.zero;
        }

        /// <summary>The folded tab of universal abilities: a title, and their popups shown while the pointer is over it.</summary>
        private static VisualElement UniversalTab(List<TipContent> universal)
        {
            var tab = new VisualElement();
            tab.AddToClassList("hud__inspect-universal");
            var title = new Label(GameText.Format("hud.inspect.universal", "Universal abilities ({0})", universal.Count));
            title.AddToClassList("hud__inspect-universal-title");
            title.pickingMode = PickingMode.Ignore;   // the tab takes the pointer
            tab.Add(title);
            var body = new VisualElement();
            body.AddToClassList("hud__inspect-universal-body");
            body.AddToClassList("hidden");
            foreach (var a in universal)
            {
                var tip = new AbilityTipElement();   // its statuses show beside it from the HUD (ShowInspectStatuses)
                tip.Show(a);
                body.Add(tip);
            }
            tab.Add(body);
            tab.RegisterCallback<PointerEnterEvent>(_ => { body.RemoveFromClassList("hidden"); tab.AddToClassList("hud__inspect-universal--open"); });
            tab.RegisterCallback<PointerLeaveEvent>(_ => { body.AddToClassList("hidden"); tab.RemoveFromClassList("hud__inspect-universal--open"); });
            return tab;
        }

        /// <summary>Scroll the list by this much (panel units, down).</summary>
        public void ScrollInspect(float by)
        {
            if (by != 0f && inspectList != null) inspectList.scrollOffset += Vector2.up * by;
        }

        // ------------------------------------------------------------------ the outcome

        /// <summary>A slim banner at the top (under the timeline strip), so the middle of the screen is free to watch the replay.</summary>
        private void ShowBanner()
        {
            bool over = M.BattleOver && Director.ReachedTarget && Controller != null && Controller.Sim != null;
            banner.EnableInClassList("hidden", !over);
            if (over) banner.text = GameText.Format("hud.banner", "{0}   <size=14>{1}: replay</size>", Controller.Sim.Outcome, GameInput.Display(GameInput.Replay.Watch));
        }

        // ------------------------------------------------------------------ spaces

        /// <summary>Panel units per IMGUI (UiScale) unit: the HUD lines up with the IMGUI panels around it.</summary>
        private float GuiToPanel() { return UiSpace.GuiToPanel(root); }

        /// <summary>The cursor in panel units; false while it shouldn't hover anything (window unfocused, cursor outside).</summary>
        private bool PointerInPanel(out Vector2 pointer) { return UiSpace.Pointer(root, out pointer, true); }
    }
}
