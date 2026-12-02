using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Bare-bones IMGUI readout for test scenes: health/strain bars over each unit, a combat log and the outcome.
    /// Driven only by dispatched timeline events (never the simulation, which runs ahead of playback),
    /// so it stays in sync during slow motion and replays. Replace with real UI later.
    /// </summary>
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
        [Tooltip("Whose unit is under the mouse (for the details panel). Found in the scene if empty.")]
        public CombatVfx Vfx;
        [Tooltip("Battle log lines shown while the mouse isn't over it; hovering it opens the rest of the history.")]
        public int CollapsedLogLines = 5;
        [Tooltip("Battle log lines kept (shown when hovered, as many as fit on screen).")]
        public int LogHistory = 60;
        public float BarHeightAboveUnit = 2.3f;

        /// <summary>The readouts and the log this HUD draws.</summary>
        public readonly UnitHudModel Model = new UnitHudModel();
        private UnitHudModel M { get { return Model; } }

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
        }

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            GUI.depth = 5;   // behind the combat text and the orders panel (its ability popup covers these bars)
            UiScale.Begin();
            if (Director == null || Director.Timeline == null) return;
            if (M.Units.Count == 0) Rebuild();
            var cam = Camera != null ? Camera : Camera.main;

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
                    if (r.Dead && (r.Team != Team.Player || r.Makina)) continue;   // a fallen enemy or Makina: its name and bars go with it   // Compositions of Destruction's projectile: an object, no bars
                    Vector2 at;
                    if (!UiScale.WorldToGui(cam, pair.Value.transform.position + Vector3.up * BarHeightAboveUnit, out at)) continue;
                    DrawUnit(r, at);
                    int rank;
                    if (!r.Dead && actRank.TryGetValue(pair.Key, out rank)) DrawActRank(r, at, rank);
                }
            }
            if (UiDeclutter.On) { UiDeclutter.DrawHint(); return; }   // Alt: just the bars, and how to bring the rest back
            DrawDetails();

            DrawLog();

            if (M.BattleOver && Director.ReachedTarget && Controller != null && Controller.Sim != null)
            {
                // A slim banner at the top (under the timeline strip), so the middle of the screen is free to watch the replay.
                var style = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleCenter, richText = true };
                GUI.Box(new Rect(UiScale.Width / 2f - 220, 30, 440, 42), Controller.Sim.Outcome + "   <size=14>R: replay</size>", style);
            }
        }

        private bool logExpanded;

        /// <summary>Where the battle log is on screen (GUI space): the tutorial's side popups keep clear of it.</summary>
        public static Rect LogRect { get; private set; }

        /// <summary>
        /// The battle log, bottom left: on top of the unit panel (the unit giving orders, its Etchings) while there is one,
        /// else down in the corner over the order bar. Like the timeline it stays small, the last CollapsedLogLines entries,
        /// until the mouse is over it; then it opens upward to the rest of the history (newest at the bottom, as many as
        /// fit). Fixed rows rather than GUILayout: the log can change mid-frame (a battle starting clears it), which would
        /// break a layout measured earlier. Lines are rich text (BattleLogText colours the impacts).
        /// </summary>
        private void DrawLog()
        {
            const float line = 20f, head = 26f, width = 460f;
            float bottom = (UnitPanel.ScreenRect.height > 0f ? UnitPanel.ScreenRect.y : UiScale.Height - PlayerOrdersUI.BottomReserved) - 6f;
            int fit = Mathf.Max(1, Mathf.FloorToInt((bottom - 10f - head - 4f) / line));
            int shown = Mathf.Min(M.Lines.Count, logExpanded ? Mathf.Min(fit, LogHistory) : Mathf.Min(fit, Mathf.Max(1, CollapsedLogLines)));
            float height = head + 4f + Mathf.Max(1, shown) * line;
            var box = new Rect(10, bottom - height, width, height);
            LogRect = box;
            if (Event.current.type == UnityEngine.EventType.Repaint) logExpanded = UiScale.Hovering(box);
            GUI.Box(box, GUIContent.none);
            if (logExpanded) GUI.Box(box, GUIContent.none);   // more opaque while open: it covers the battle
            if (logStyle == null) logStyle = new GUIStyle(GUI.skin.label) { richText = true, wordWrap = false, clipping = TextClipping.Clip };
            string more = !logExpanded && M.Lines.Count > shown ? GameText.Get("hud.log.more", "   (hover for more)") : "";
            GUI.Label(new Rect(box.x + 6, box.y + 4, width - 12, 20), GameText.Format("hud.log.header", "t = {0:0.000}s   playback x{1:0.00}{2}", Director.PlaybackClock, Director.playbackSpeed, more), logStyle);
            for (int i = 0; i < shown; i++) GUI.Label(new Rect(box.x + 6, box.y + head + i * line, width - 12, line), M.Lines[M.Lines.Count - shown + i], logStyle);
        }

        private GUIStyle logStyle;

        private readonly Dictionary<string, int> actRank = new Dictionary<string, int>();
        private GUIStyle rankStyle;

        /// <summary>The tactical view: the order this unit will next act in from now (1 = first), above its bars (and its windup
        /// bar, if it is winding up), in its team's colour.</summary>
        private void DrawActRank(UnitHudModel.UnitReadout r, Vector2 at, int rank)
        {
            if (rankStyle == null) rankStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 18, fontStyle = FontStyle.Bold };
            bool winding = r.WindupName != null;
            Color c = r.Team == Team.Player ? new Color(0.6f, 0.82f, 1f) : r.Team == Team.Enemy ? new Color(1f, 0.6f, 0.55f) : new Color(0.85f, 0.6f, 1f);
            CombatVfx.OutlinedLabel(new Rect(at.x - 30f, at.y - (winding ? 76f : 34f), 60f, 26f), rank.ToString(), rankStyle, c, 1.5f);
        }

        private void DrawUnit(UnitHudModel.UnitReadout r, Vector2 at)
        {
            const float width = 90f;
            float x = at.x - width / 2f;
            var label = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 13 };
            label.normal.textColor = r.Team == Team.Player ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.6f, 0.6f);
            string title = r.Dead ? r.Name + " (down)" : r.Name;
            bool winding = !r.Dead && r.WindupName != null;
            bool declutter = UiDeclutter.On;   // Alt: only the windup, health, strain and important-status bars
            if (!declutter) CombatVfx.OutlinedLabel(Fitted(at.x, at.y - (winding ? 54 : 36), 18, title, label, width + 80f), title, label, label.normal.textColor, 1f);
            if (winding) DrawWindup(r, x, at.y, width);
            else if (!r.Dead && !declutter)
            {
                // Held or holding (and hanging in the air) says more than the moment-to-moment activity.
                string activity = r.HeldBy != null ? "held by " + r.HeldBy : r.Suspended ? "suspended" : r.Airborne && (r.Activity == "" || r.Activity == "recovering" || r.Activity == "moving") ? "airborne" : r.Holding != null && (r.Activity == "" || r.Activity == "recovering") ? "holding " + r.Holding : r.Activity;
                if (!string.IsNullOrEmpty(activity)) CombatVfx.OutlinedLabel(new Rect(x - 40, at.y - 20, width + 80, 18), activity, label, label.normal.textColor, 1f);
            }

            HealthBar(new Rect(x, at.y, width, 7), r.Health, r.Dead ? 0f : r.Shield, r.MaxHealth, HealthColorOf(r.Team), r.Team == Team.Player && !r.Dead ? TemperanceDisplay.ExecuteThreshold : 0f);
            Bar(new Rect(x, at.y + 9, width, 4), r.MaxStrain > 0f ? r.Strain / r.MaxStrain : 0f, new Color(1f, 0.7f, 0.2f), r.MaxStrain);
            float below = at.y + 15f;
            if (!r.Dead) below = DrawImportantStatuses(r, x, below, width);
            if (declutter) return;
            if (r.Statuses.Count > 0 && !r.Dead)
            {
                // Lasting statuses (stances, holds) as one line of names; timed ones are in the details panel (hover the unit).
                var small = new GUIStyle(label) { alignment = TextAnchor.UpperCenter, fontSize = 12 };
                var shown = r.Statuses.FindAll(s => !StatusDisplay.IsHidden(s) && !r.Timers.ContainsKey(s)).ConvertAll(s => UnitHudModel.StatusLabel(r, s));
                if (shown.Count > 0)
                {
                    CombatVfx.OutlinedLabel(new Rect(x - 40, below, width + 80, 16), string.Join(" · ", shown.ToArray()), small, small.normal.textColor, 1f);
                    below += 12f;
                }
            }
            if (r.Order != null && !r.Dead)
            {
                var order = new GUIStyle(label) { alignment = TextAnchor.UpperCenter, fontSize = 12, fontStyle = FontStyle.Bold };
                order.normal.textColor = new Color(1f, 0.85f, 0.4f);
                CombatVfx.OutlinedLabel(new Rect(x - 60, below, width + 120, 16), r.Order, order, order.normal.textColor, 1f);
            }
        }

        // ------------------------------------------------------------------ details panel (hover a unit)

        private const float PanelWidth = 300f, PanelPad = 8f;
        private GUIStyle panelTitle, panelText, panelSmall;

        /// <summary>
        /// The unit under the mouse in detail, beside the cursor: its health and strain, what an enemy is winding up (the
        /// ability's name, time left and description), and every status on it with what it does and, if timed, how long is left.
        /// An enemy's passives are always listed, with what they do (PassiveDisplay).
        /// </summary>
        private void DrawDetails()
        {
            if (Vfx == null) Vfx = FindAnyObjectByType<CombatVfx>();
            var r = Vfx != null ? M.Get(Vfx.HoveredUnitId) : null;
            if (r == null || r.Dead) return;
            if (panelTitle == null)
            {
                panelTitle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, wordWrap = true };
                panelText = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true };
                panelSmall = new GUIStyle(panelText) { fontSize = 11 };
                panelSmall.normal.textColor = new Color(0.8f, 0.8f, 0.8f);
            }
            float inner = PanelWidth - 2f * PanelPad;

            // Measure first (rows of label + optional note), then draw.
            var rows = new List<KeyValuePair<string, string>>();   // (heading, note) per row
            var colors = new List<Color>();
            string windup = null, windupNote = null;
            if (r.Team != Team.Player && r.WindupName != null)
            {
                ActionDefinition def;
                M.Defs.TryGetValue(r.WindupId ?? "", out def);
                float left = Mathf.Max(0f, r.WindupEnd - Director.PlaybackClock);
                windup = GameText.Format("hud.details.windup", "{0}: {1}  {2:0.00}s", r.Channeling ? GameText.Get("hud.details.channeling", "Channeling") : r.Charging ? GameText.Get("hud.details.charging", "Charging") : GameText.Get("hud.details.winding_up", "Winding up"), r.WindupName, left);
                windupNote = def != null && !string.IsNullOrEmpty(def.Description) ? def.Description : null;
            }
            foreach (var id in r.Statuses)
            {
                if (StatusDisplay.IsHidden(id)) continue;
                StatusTimerInfo t;
                bool timed = r.Timers.TryGetValue(id, out t);
                string head = UnitHudModel.StatusLabel(r, id) + (timed ? string.Format("  {0:0.00}s", Mathf.Max(0f, t.ExpiresAt - Director.PlaybackClock)) : "");
                rows.Add(new KeyValuePair<string, string>(head, M.StatusEffects(id)));
                colors.Add(StatusDisplay.Get(id).Color);
            }
            // An enemy's passives, always: what it will do that no windup warns of.
            if (r.Team != Team.Player)
                foreach (var id in r.Passives)
                {
                    if (PassiveDisplay.IsHidden(id)) continue;   // a rule of its AI, not something to read off it
                    rows.Add(new KeyValuePair<string, string>(GameText.Format("hud.details.passive", "Passive: {0}", PassiveDisplay.NameOf(id)), PassiveDisplay.DescriptionOf(id)));
                    colors.Add(PassiveColor);
                }

            // Its always-on abilities (a Makina's passives), whatever side it is on: they have no button.
            foreach (var a in r.AlwaysOn)
            {
                rows.Add(new KeyValuePair<string, string>(GameText.Format("hud.details.passive", "Passive: {0}", a.DisplayName), string.IsNullOrEmpty(a.Description) ? null : a.Description));
                colors.Add(PassiveColor);
            }

            string title = GameText.Format("hud.details.title", "{0}   health {1:0}/{2:0}   {5} {3:0}/{4:0}", r.Name, r.Health, r.MaxHealth, r.Strain, r.MaxStrain, string.IsNullOrEmpty(r.StrainName) ? GameText.Get("orders.word.strain", "strain") : r.StrainName.ToLowerInvariant());
            float h = PanelPad + panelTitle.CalcHeight(new GUIContent(title), inner);
            if (windup != null) h += 4f + panelText.CalcHeight(new GUIContent(windup), inner) + (windupNote != null ? panelSmall.CalcHeight(new GUIContent(windupNote), inner) : 0f);
            if (rows.Count > 0) h += 6f;
            foreach (var row in rows) h += panelText.CalcHeight(new GUIContent(row.Key), inner) + (row.Value != null ? panelSmall.CalcHeight(new GUIContent(row.Value), inner) : 0f) + 2f;
            h += PanelPad;

            Vector2 m = Event.current.mousePosition;
            float x = Mathf.Clamp(m.x + 18f, 4f, UiScale.Width - PanelWidth - 4f), y = Mathf.Clamp(m.y + 16f, 4f, UiScale.Height - h - 4f);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.82f);
            GUI.DrawTexture(new Rect(x, y, PanelWidth, h), Texture2D.whiteTexture);
            GUI.color = old;

            float cy = y + PanelPad;
            panelTitle.normal.textColor = r.Team == Team.Player ? new Color(0.6f, 0.8f, 1f) : new Color(1f, 0.6f, 0.6f);
            cy += Line(x, cy, inner, title, panelTitle);
            if (windup != null)
            {
                cy += 4f;
                panelText.normal.textColor = r.WindupHeavy ? HeavyWindup : r.Channeling ? ChannelWindup : r.Charging ? ChargeWindup : LightWindup;
                cy += Line(x, cy, inner, windup, panelText);
                if (windupNote != null) cy += Line(x, cy, inner, windupNote, panelSmall);
            }
            if (rows.Count > 0) cy += 6f;
            for (int i = 0; i < rows.Count; i++)
            {
                panelText.normal.textColor = colors[i];
                cy += Line(x, cy, inner, rows[i].Key, panelText);
                if (rows[i].Value != null) cy += Line(x, cy, inner, rows[i].Value, panelSmall);
                cy += 2f;
            }
        }

        private static float Line(float x, float y, float width, string text, GUIStyle style)
        {
            float h = style.CalcHeight(new GUIContent(text), width);
            GUI.Label(new Rect(x + PanelPad, y, width, h), text, style);
            return h;
        }

        /// <summary>A label rect centred on 'centerX', at least 'minWidth' wide and wide enough for all of 'text' (never clipped).</summary>
        private static Rect Fitted(float centerX, float y, float height, string text, GUIStyle style, float minWidth)
        {
            float w = Mathf.Max(minWidth, style.CalcSize(new GUIContent(text)).x + 12f);
            return new Rect(centerX - w / 2f, y, w, height);
        }

        private static readonly Color PassiveColor = new Color(0.85f, 0.75f, 1f);
        private static readonly Color HeavyWindup = new Color(1f, 0.32f, 0.1f), LightWindup = new Color(0.45f, 0.85f, 1f), ChargeWindup = new Color(0.8f, 0.45f, 1f),
                                      ChannelWindup = new Color(0.4f, 1f, 0.75f);

        /// <summary>
        /// Windup in progress: the ability name and time left over a bar that fills to the moment it lands, with an icon on
        /// its left for an attack (crosshair: ranged, sword: melee). A Light one is a slim blue bar. A Heavy one (it will break
        /// windups) is unmistakable: bigger bold red-orange text and a thick bar in a pulsing frame.
        /// Both blink for the last 20% so an incoming hit is easy to spot.
        /// </summary>
        private void DrawWindup(UnitHudModel.UnitReadout r, float x, float y, float width)
        {
            float left = Mathf.Max(0f, r.WindupEnd - Director.PlaybackClock);
            float fill = r.WindupFull > 0f ? Mathf.Clamp01(1f - left / r.WindupFull) : 1f;
            bool heavy = r.WindupHeavy && !r.Charging && !r.Channeling;
            Color color = r.Channeling ? ChannelWindup : r.Charging ? ChargeWindup : heavy ? HeavyWindup : LightWindup;
            if (r.Channeling) fill = 1f - fill;   // a channel drains as it runs out
            else if (fill > 0.8f && Mathf.Repeat(Time.unscaledTime * 8f, 1f) < 0.5f) color = Color.Lerp(color, Color.white, 0.7f);

            var text = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = heavy ? 14 : 11, fontStyle = heavy ? FontStyle.Bold : FontStyle.Normal, wordWrap = false, clipping = TextClipping.Overflow };
            text.normal.textColor = color;
            string name = r.WindupName;
            string label = r.Charging ? string.Format("{0}  {1:0}%", name, fill * 100f) : r.Channeling ? string.Format("{0} (channel)  {1:0.00}s", name, left) : string.Format("{0}  {1:0.00}s", name, left);
            CombatVfx.OutlinedLabel(Fitted(x + width / 2f, y - 39, 18, label, text, width + 100f), label, text, text.normal.textColor, heavy ? 2f : 1f);

            float h = heavy ? 10f : 5f;
            var bar = new Rect(x - 5f, y - 7f - h, width + 10f, h);
            var old = GUI.color;
            if (heavy)
            {
                // A frame that pulses between the bar's colour and white.
                GUI.color = Color.Lerp(HeavyWindup, Color.white, 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 12f));
                GUI.DrawTexture(new Rect(bar.x - 3f, bar.y - 3f, bar.width + 6f, bar.height + 6f), Texture2D.whiteTexture);
            }
            GUI.color = new Color(0f, 0f, 0f, 0.8f);
            GUI.DrawTexture(new Rect(bar.x - 1f, bar.y - 1f, bar.width + 2f, bar.height + 2f), Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * fill, bar.height), Texture2D.whiteTexture);
            if (r.WindupAttack != WindupKind.None)
            {
                const float icon = 16f;
                var at = new Rect(bar.x - icon - 5f, bar.y + bar.height / 2f - icon / 2f, icon, icon);
                GUI.color = new Color(0f, 0f, 0f, 0.8f);
                GUI.DrawTexture(new Rect(at.x - 1f, at.y - 1f, at.width + 2f, at.height + 2f), Texture2D.whiteTexture);
                GUI.color = color;
                GUI.DrawTexture(at, r.WindupAttack == WindupKind.Ranged ? HudIcons.Ranged : HudIcons.Melee);
            }
            GUI.color = old;
        }

        /// <summary>Important statuses (the status catalog's Important: Trance, Wrath, Unstoppable) as duration bars in their colour, under
        /// the health and strain bars; their names are in the details panel. One with no timer (Unstoppable lasts a windup)
        /// runs out with the windup, or stays full. Returns where the next line goes.</summary>
        private float DrawImportantStatuses(UnitHudModel.UnitReadout r, float x, float y, float width)
        {
            foreach (var id in r.Statuses)
            {
                if (StatusDisplay.IsHidden(id)) continue;
                var look = StatusDisplay.Get(id);
                if (!look.Important) continue;
                Bar(new Rect(x, y, width, 4), ImportantFill(r, id, look), look.Color);
                y += 6f;
            }
            return y;
        }

        /// <summary>How full an important status's bar is: its time left, the windup it lasts for, or full.</summary>
        private float ImportantFill(UnitHudModel.UnitReadout r, string id, StatusDisplay.Look look)
        {
            StatusTimerInfo t;
            float left;
            if (r.Timers.TryGetValue(id, out t) && t.Duration > 0f) left = Mathf.Clamp01((t.ExpiresAt - Director.PlaybackClock) / t.Duration);
            else if (r.WindupName != null && !r.Charging && r.WindupFull > 0f) left = Mathf.Clamp01((r.WindupEnd - Director.PlaybackClock) / r.WindupFull);
            else left = 1f;
            return look.CountsUp ? 1f - left : left;
        }

        /// <summary>Health bars: the squad's (and anyone else's) green, the enemy's red.</summary>
        public static readonly Color PlayerHealthColor = new Color(0.3f, 0.9f, 0.3f), EnemyHealthColor = new Color(0.95f, 0.25f, 0.22f);
        /// <summary>A shield's stretch of a health bar.</summary>
        public static readonly Color ShieldColor = new Color(0.35f, 0.65f, 1f);

        /// <summary>On no side (Team.Rogue: an INSANE Forsaken, Deliverance): everyone's enemy.</summary>
        public static readonly Color NeutralHealthColor = new Color(0.95f, 0.8f, 0.3f);

        public static Color HealthColorOf(Team team) { return team == Team.Enemy ? EnemyHealthColor : team == Team.Rogue ? NeutralHealthColor : PlayerHealthColor; }

        /// <summary>
        /// A health bar with its shield in it: health from the left in 'color', then the shield in blue straight after it.
        /// The bar stands for the max health, or for health and shield together when they come to more (the health part
        /// shrinks to make room, so a big shield on a full unit still shows). Cut into segments of 10 health like Bar.
        /// </summary>
        /// <param name="executeAt">Temperance's execution threshold (a share of max health; 0: none): a gold divider there.</param>
        public static void HealthBar(Rect rect, float health, float shield, float max, Color color, float executeAt = 0f)
        {
            health = Mathf.Max(0f, health); shield = Mathf.Max(0f, shield);
            float scale = Mathf.Max(max, health + shield);
            Bar(rect, scale > 0f ? health / scale : 0f, color, scale);
            if (executeAt > 0f && scale > 0f)
            {
                var keep = GUI.color;
                float x = rect.x + rect.width * Mathf.Clamp01(executeAt * max / scale);
                GUI.color = new Color(0f, 0f, 0f, 0.8f);
                GUI.DrawTexture(new Rect(x - 1.5f, rect.y - 3f, 3f, rect.height + 6f), Texture2D.whiteTexture);
                GUI.color = ExecuteDividerColor;
                GUI.DrawTexture(new Rect(x - 0.75f, rect.y - 2f, 1.5f, rect.height + 4f), Texture2D.whiteTexture);
                GUI.color = keep;
            }
            if (shield <= 0f || scale <= 0f) return;
            float x0 = rect.x + rect.width * health / scale, w = rect.width * shield / scale;
            var old = GUI.color;
            GUI.color = ShieldColor;
            GUI.DrawTexture(new Rect(x0, rect.y, Mathf.Max(1f, w), rect.height), Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, 0.55f);
            GUI.DrawTexture(new Rect(x0, rect.y, Mathf.Max(1f, w), 1f), Texture2D.whiteTexture);   // a lit top edge, so it reads as a layer over the bar
            GUI.color = old;
        }

        /// <summary>A bar filled to 'fill'; with 'max' above 0, cut into segments of SegmentSize (health and strain: one per 10).</summary>
        /// <summary>The gold divider at Temperance's execution threshold on the squad's health bars.</summary>
        public static Color ExecuteDividerColor = new Color(1f, 0.82f, 0.25f);

        private static void Bar(Rect rect, float fill, Color color, float max = 0f)
        {
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(fill), rect.height), Texture2D.whiteTexture);
            GUI.color = old;
            Segments(rect, max);
        }

        /// <summary>How much health or strain each segment of a bar stands for.</summary>
        public const float SegmentSize = 10f;

        /// <summary>
        /// Thin dark lines across a bar of 'max' every SegmentSize (the last segment may be shorter). Too many to tell apart
        /// (closer than MinSegmentWidth pixels) and none are drawn.
        /// </summary>
        public static void Segments(Rect rect, float max)
        {
            if (max <= SegmentSize + 1e-3f) return;
            float step = rect.width * SegmentSize / max;
            if (step < MinSegmentWidth) return;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.75f);
            for (float v = SegmentSize; v < max - 1e-3f; v += SegmentSize)
                GUI.DrawTexture(new Rect(rect.x + rect.width * v / max - 0.5f, rect.y, 1f, rect.height), Texture2D.whiteTexture);
            GUI.color = old;
        }

        private const float MinSegmentWidth = 2.5f;
    }
}
