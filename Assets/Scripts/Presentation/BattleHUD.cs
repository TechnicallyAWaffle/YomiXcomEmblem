using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The battle HUD (UI Toolkit: Assets/UI/Hud): a nameplate over each unit (HudNameplate: name, activity or windup,
    /// health, strain and important-status bars, lasting statuses, the order it carries out), the unit under the mouse in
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
        }

        public BattleController Controller;
        public PlaybackDirector Director;
        public Camera Camera;
        [Tooltip("Whose unit is under the mouse (for the details panel).")]
        public CombatVfx Vfx;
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

        private VisualElement root, hud, nameplateLayer, log, logLines, details, detailsRows;
        private Label banner, logHeader, detailsTitle, detailsWindup, detailsWindupNote, hint;
        private readonly Dictionary<string, HudNameplate> nameplates = new Dictionary<string, HudNameplate>();
        private readonly List<Label> logLabels = new List<Label>();
        private readonly List<VisualElement> detailRows = new List<VisualElement>();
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
            log = hud.Q("log");
            logHeader = hud.Q<Label>("logHeader");
            logLines = hud.Q("logLines");
            details = hud.Q("details");
            detailsTitle = hud.Q<Label>("detailsTitle");
            detailsWindup = hud.Q<Label>("detailsWindup");
            detailsWindupNote = hud.Q<Label>("detailsWindupNote");
            detailsRows = hud.Q("detailsRows");
            hint = hud.Q<Label>("declutterHint");
            // Nothing in the HUD takes the pointer: the battle under it does (hover is read from the cursor).
            hud.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            nameplates.Clear();
            logLabels.Clear();
            detailRows.Clear();
            return true;
        }

        private void LateUpdate()
        {
            if (!Ready()) return;
            bool up = Director != null && Director.Timeline != null && !UiModal.Open;
            hud.EnableInClassList("hidden", !up);
            if (!up) { LogRect = new Rect(); return; }
            if (M.Units.Count == 0) Rebuild();

            bool declutter = UiDeclutter.On;
            ShowNameplates(declutter);
            hint.EnableInClassList("hidden", !declutter);
            if (declutter)
            {
                hint.text = GameText.Format("hud.declutter_hint", "UI hidden. Press {0} to show it again.", GameInput.Display(GameInput.UI.Declutter));
                details.AddToClassList("hidden");
                log.AddToClassList("hidden");
                banner.AddToClassList("hidden");
                LogRect = new Rect();
                return;
            }
            ShowDetails();
            ShowLog();
            ShowBanner();
        }

        private VisualElement dim, dimEdges;

        /// <summary>Darken the battle behind the HUD (its bars stay clear): 'all' the whole screen, 'edges' toward its edges (0..1).</summary>
        public void Darken(float all, float edges)
        {
            if (!Ready() || dim == null) return;
            bool on = (all > 0.001f || edges > 0.001f) && !UiDeclutter.On;
            dim.EnableInClassList("hidden", !on);
            if (!on) return;
            dim.style.backgroundColor = new Color(0f, 0f, 0.02f, all);
            dimEdges.style.backgroundImage = new StyleBackground(TacticalView.Vignette());
            dimEdges.style.opacity = edges;
        }

        // ------------------------------------------------------------------ nameplates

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
                    plate.Show(r, Director.PlaybackClock, actRank.TryGetValue(pair.Key, out rank) ? rank : 0, declutter, TemperanceDisplay.ExecuteThreshold);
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
        /// The unit under the mouse in detail, beside the cursor: its health and strain, what an enemy is winding up (the
        /// ability's name, time left and description), and every status on it with what it does and, if timed, how long is
        /// left. An enemy's passives are always listed, with what they do (PassiveDisplay), and anyone's always-on abilities.
        /// </summary>
        private void ShowDetails()
        {
            var r = Vfx != null ? M.Get(Vfx.HoveredUnitId) : null;
            Vector2 pointer;
            if (r == null || r.Dead || !PointerInPanel(out pointer)) { details.AddToClassList("hidden"); return; }
            details.RemoveFromClassList("hidden");
            details.EnableInClassList("hud__details--player", r.Team == Team.Player);
            details.EnableInClassList("hud__details--enemy", r.Team != Team.Player);

            detailsTitle.text = GameText.Format("hud.details.title", "{0}   health {1:0}/{2:0}   {5} {3:0}/{4:0}", r.Name, r.Health, r.MaxHealth, r.Strain, r.MaxStrain, string.IsNullOrEmpty(r.StrainName) ? GameText.Get("orders.word.strain", "strain") : r.StrainName.ToLowerInvariant());

            bool windup = r.Team != Team.Player && r.WindupName != null;
            detailsWindup.EnableInClassList("hidden", !windup);
            string note = null;
            if (windup)
            {
                ActionDefinition def;
                M.Defs.TryGetValue(r.WindupId ?? "", out def);
                float left = Mathf.Max(0f, r.WindupEnd - Director.PlaybackClock);
                detailsWindup.text = GameText.Format("hud.details.windup", "{0}: {1}  {2:0.00}s", r.Channeling ? GameText.Get("hud.details.channeling", "Channeling") : r.Charging ? GameText.Get("hud.details.charging", "Charging") : GameText.Get("hud.details.winding_up", "Winding up"), r.WindupName, left);
                detailsWindup.EnableInClassList("windup--heavy", r.WindupHeavy && !r.Charging);
                detailsWindup.EnableInClassList("windup--channel", r.Channeling && !r.WindupHeavy);
                detailsWindup.EnableInClassList("windup--charge", r.Charging && !r.Channeling);
                note = def != null && !string.IsNullOrEmpty(def.Description) ? def.Description : null;
            }
            detailsWindupNote.EnableInClassList("hidden", note == null);
            if (note != null) detailsWindupNote.text = note;

            int n = 0;
            foreach (var id in r.Statuses)
            {
                if (StatusDisplay.IsHidden(id)) continue;
                StatusTimerInfo t;
                bool timed = r.Timers.TryGetValue(id, out t);
                string head = UnitHudModel.StatusLabel(r, id) + (timed ? string.Format("  {0:0.00}s", Mathf.Max(0f, t.ExpiresAt - Director.PlaybackClock)) : "");
                DetailRow(n++, head, M.StatusEffects(id), StatusDisplay.Get(id).Color);
            }
            // An enemy's passives, always: what it will do that no windup warns of.
            if (r.Team != Team.Player)
                foreach (var id in r.Passives)
                {
                    if (PassiveDisplay.IsHidden(id)) continue;   // a rule of its AI, not something to read off it
                    DetailRow(n++, GameText.Format("hud.details.passive", "Passive: {0}", PassiveDisplay.NameOf(id)), PassiveDisplay.DescriptionOf(id), PassiveColor);
                }
            // Its always-on abilities (a Makina's passives), whatever side it is on: they have no button.
            foreach (var a in r.AlwaysOn)
                DetailRow(n++, GameText.Format("hud.details.passive", "Passive: {0}", a.DisplayName), string.IsNullOrEmpty(a.Description) ? null : a.Description, PassiveColor);
            for (int i = n; i < detailRows.Count; i++) detailRows[i].AddToClassList("hidden");
            detailsRows.EnableInClassList("hidden", n == 0);

            // Beside the cursor, kept on screen (its size as last laid out).
            float w = details.resolvedStyle.width, h = details.resolvedStyle.height, W = root.resolvedStyle.width, H = root.resolvedStyle.height;
            if (float.IsNaN(h)) h = 0f;
            float x = Mathf.Clamp(pointer.x + 18f, 4f, Mathf.Max(4f, W - w - 4f)), y = Mathf.Clamp(pointer.y + 16f, 4f, Mathf.Max(4f, H - h - 4f));
            details.style.translate = new Translate(x, y);
        }

        private void DetailRow(int index, string head, string note, Color color)
        {
            while (detailRows.Count <= index)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("hud__details-row");
                var h = new Label { pickingMode = PickingMode.Ignore };
                h.AddToClassList("hud__details-row-head");
                var nt = new Label { pickingMode = PickingMode.Ignore };
                nt.AddToClassList("hud__details-note");
                row.Add(h);
                row.Add(nt);
                detailsRows.Add(row);
                detailRows.Add(row);
            }
            var e = detailRows[index];
            e.RemoveFromClassList("hidden");
            var headLabel = (Label)e[0];
            var noteLabel = (Label)e[1];
            headLabel.text = head;
            headLabel.style.color = color;   // the status's own colour (status catalog)
            noteLabel.EnableInClassList("hidden", note == null);
            if (note != null) noteLabel.text = note;
        }

        private static readonly Color PassiveColor = new Color(0.85f, 0.75f, 1f);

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
