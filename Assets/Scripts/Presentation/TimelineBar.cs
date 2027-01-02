using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Battle timeline across the top of the screen: every unit's icon (UnitIcon: its silhouette on its side's colour), at the
    /// moment it will be free to act again ("now" at the left, WindowSeconds ahead at the right). Icons that would cover each
    /// other go in rows of their own, so each stays exactly over its time. Ready times come from dispatched events only
    /// (windup + recovery, stuns, walks, dashes), never from the simulation's look-ahead. Hovering an icon names its unit,
    /// centres the camera on it and highlights it and its target like hovering the unit does (CombatVfx.HoverOverride).
    ///
    /// While you aim an ability, a gold span runs from now to the moment it would land, with a faint tail to when your unit
    /// would be free again; enemies that will be free before it lands (and so can react) get a red frame. Aiming a move
    /// shows a cyan span to when the walk ends (the unit is free again), with the same red frames.
    /// It stays minimized to a slim strip of ticks until the mouse comes up near it. UI Toolkit, in the orders document
    /// (built here; styled in Assets/UI/Orders/Timeline.uss), over the order panel.
    /// </summary>
    public class TimelineBar : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            Vfx = s.Vfx;
            Orders = s.Orders;
            CameraRig = s.CameraRig;
        }

        public PlaybackDirector Director;
        public CombatVfx Vfx;
        public PlayerOrdersUI Orders;
        public TacticsCamera CameraRig;
        [Tooltip("Seconds of future the bar spans.")]
        public float WindowSeconds = 5f;
        [Tooltip("GUI units kept clear on the left (Temperance's bar, the unit list) and right (controls panel) of the top edge.")]
        public float ReserveLeft = 480f, ReserveRight = 380f;
        [Tooltip("The orders UI document (Assets/UI/Orders/Orders.uxml), which holds the bar (its timeline container).")]
        public UIDocument Document;

        private const float IconSize = 26f, IconGap = 2f, Lead = 7f, SpanHeight = 22f, AxisHeight = 18f, MaxWidth = 680f;   // Lead: from the icons down to the axis
        private const float Inset = IconSize / 2f + 3f;   // from the bar's ends to now and WindowSeconds: an icon at either is over it, inside the bar
        private const float CollapsedHeight = 14f, HoverMargin = 30f;

        /// <summary>A unit on the bar: when it is free (At: a share of the window), and the row its icon goes in.</summary>
        private class Entry { public Unit Unit; public int Order; public float At; public int Row; public bool CanReact, Ordering; }

        private readonly Dictionary<string, float> readyAt = new Dictionary<string, float>();   // unit -> sim time it is free
        private readonly HashSet<string> dead = new HashSet<string>();
        private readonly List<Unit> joined = new List<Unit>();   // summoned or arrived since the start
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<float> rowEnds = new List<float>();
        private string hoveredUnit, focusedUnit;
        private bool expanded;

        private void OnEnable()
        {
            if (Director == null) return;
            Director.OnEventDispatched += OnEvent;
            Director.OnPlaybackReset += ResetTimes;
        }

        private void OnDisable()
        {
            if (Director != null)
            {
                Director.OnEventDispatched -= OnEvent;
                Director.OnPlaybackReset -= ResetTimes;
            }
            if (Vfx != null && hoveredUnit != null) Vfx.HoverOverride = null;
        }

        private void ResetTimes() { readyAt.Clear(); dead.Clear(); joined.Clear(); }

        private void OnEvent(TimelineEvent e)
        {
            switch (e.Type)
            {
                case TacticsGame.Core.EventType.ActionStarted:
                {
                    var a = (ActionStartedInfo)e.Payload;
                    if (!a.Free) readyAt[e.ActorId] = e.SimTime + a.Windup + a.Recovery;   // reactions run alongside: no change
                    break;
                }
                case TacticsGame.Core.EventType.ActionResolved:
                    if (!((ActionResolvedInfo)e.Payload).Free) readyAt[e.ActorId] = e.SimTime + ((ActionResolvedInfo)e.Payload).Recovery;
                    break;
                case TacticsGame.Core.EventType.ActionInterrupted:
                    readyAt[e.ActorId] = e.SimTime;   // free again (a stun follows separately)
                    break;
                case TacticsGame.Core.EventType.Stun:
                    readyAt[e.TargetId] = e.SimTime + ((StunInfo)e.Payload).Duration;
                    break;
                case TacticsGame.Core.EventType.ChannelStarted:
                {
                    // Busy for the whole channel; the recovery after it is added when it ends.
                    float until = e.SimTime + ((ChannelInfo)e.Payload).Seconds, current;
                    readyAt[e.ActorId] = readyAt.TryGetValue(e.ActorId, out current) ? Mathf.Max(current, until) : until;
                    break;
                }
                case TacticsGame.Core.EventType.ChannelEnded:
                    readyAt[e.ActorId] = e.SimTime + ((ChannelInfo)e.Payload).Recovery;
                    break;
                case TacticsGame.Core.EventType.SpeedChanged:
                {
                    float at = ((SpeedInfo)e.Payload).ReadyAt;   // a windup or recovery sped up or slowed down
                    if (at >= 0f) readyAt[e.ActorId] = at;
                    break;
                }
                case TacticsGame.Core.EventType.AerialSlam:
                {
                    // Both are up in the air until the slam lands.
                    float until = AerialSlamPath.End((AerialSlamInfo)e.Payload), current;
                    foreach (var id in new[] { e.ActorId, e.TargetId })
                        readyAt[id] = readyAt.TryGetValue(id, out current) ? Mathf.Max(current, until) : until;
                    break;
                }
                case TacticsGame.Core.EventType.MoveStarted:
                {
                    var m = (MoveInfo)e.Payload;
                    if (m.Fly) { readyAt[e.ActorId] = e.SimTime + m.SecondsFor(FlightSystem.Length(m.Path)); break; }
                    float length = 0f;
                    for (int i = 1; i < m.Path.Count; i++)
                    {
                        Vector3 leg = m.Path[i] - m.Path[i - 1]; leg.y = 0f;   // walking speed is over the ground; jumps add their own time
                        length += leg.magnitude;
                    }
                    var terrain = Director.Timeline != null ? Director.Timeline.InitialState.Terrain : null;
                    readyAt[e.ActorId] = e.SimTime + m.SecondsFor(length) + (terrain != null ? terrain.JumpSecondsAlong(m.Path) : 0f);
                    break;
                }
                case TacticsGame.Core.EventType.ChargeStarted:   // a charging unit decides (keep charging or release) all the time
                case TacticsGame.Core.EventType.MoveEnded:
                case TacticsGame.Core.EventType.Landed:
                case TacticsGame.Core.EventType.UnitReady:
                    readyAt[e.ActorId] = e.SimTime;
                    break;
                case TacticsGame.Core.EventType.Dash:
                {
                    float until = e.SimTime + ((DashInfo)e.Payload).Duration, current;
                    readyAt[e.ActorId] = readyAt.TryGetValue(e.ActorId, out current) ? Mathf.Max(current, until) : until;
                    break;
                }
                case TacticsGame.Core.EventType.UnitSpawned:
                {
                    var u = ((SpawnInfo)e.Payload).Unit;
                    if (u == null || u.Actions == null || u.Actions.Count == 0) break;   // nothing it could do
                    dead.Remove(u.Id);
                    joined.RemoveAll(x => x.Id == u.Id);
                    joined.Add(u);
                    readyAt[u.Id] = e.SimTime;
                    break;
                }
                case TacticsGame.Core.EventType.Death:
                    readyAt.Remove(e.TargetId);
                    dead.Add(e.TargetId);
                    break;
            }
        }

        // ------------------------------------------------------------------ the view (UI Toolkit, in the orders document)

        private VisualElement root, layer, barView, stripView, drops, axis, previewTail, previewSpan, previewMark;
        private Label stripLabel, spanLabel, nameLabel;
        private readonly List<VisualElement> stripTicks = new List<VisualElement>(), secondTicks = new List<VisualElement>(), dropLines = new List<VisualElement>();
        private readonly List<Label> secondLabels = new List<Label>();
        private readonly List<UnitIcon> icons = new List<UnitIcon>();
        private float k = 1f;   // panel units per GUI unit (UiSpace.GuiToPanel)

        private bool Ready()
        {
            if (Document == null) return false;
            var r = Document.rootVisualElement;
            if (r == null) return false;
            if (r == root && layer != null) return true;
            root = r;
            layer = r.Q("timeline");
            if (layer == null) return false;
            layer.Clear();
            stripTicks.Clear(); secondTicks.Clear(); secondLabels.Clear(); dropLines.Clear(); icons.Clear();
            stripView = Part(layer, "timeline__strip");
            stripLabel = Text(layer, "timeline__strip-label");
            stripLabel.text = GameText.Get("timeline.title", "timeline");
            barView = Part(layer, "timeline__bar");
            barView.pickingMode = PickingMode.Position;   // the open bar takes its own clicks (UiPointer): they don't reach the battle
            drops = Part(barView, "timeline__drops");   // under everything else: a line passes behind the icons below its own
            axis = Part(barView, "timeline__axis");
            previewTail = Part(barView, "timeline__tail");
            previewSpan = Part(barView, "timeline__span");
            previewMark = Part(barView, "timeline__mark");
            spanLabel = Text(barView, "timeline__span-label");
            nameLabel = Text(layer, "timeline__name");
            UiPointer.Register(r.panel);
            return true;
        }

        private static VisualElement Part(VisualElement into, string cls)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            e.AddToClassList(cls);
            into.Add(e);
            return e;
        }

        private static Label Text(VisualElement into, string cls)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            into.Add(l);
            return l;
        }

        /// <summary>Put 'e' at 'r' (GUI units; inside 'within' when it is given, relative to its top-left).</summary>
        private void Place(VisualElement e, Rect r, Rect within = default(Rect))
        {
            e.style.left = (r.x - within.x) * k;
            e.style.top = (r.y - within.y) * k;
            e.style.width = r.width * k;
            e.style.height = r.height * k;
        }

        private T Pooled<T>(List<T> pool, int i, System.Func<T> make) where T : VisualElement
        {
            while (pool.Count <= i) pool.Add(make());
            UiSpace.Show(pool[i], true);
            return pool[i];
        }

        private static void HideFrom<T>(List<T> pool, int from) where T : VisualElement
        {
            for (int i = from; i < pool.Count; i++) UiSpace.Show(pool[i], false);
        }

        private void LateUpdate()
        {
            if (!Ready()) return;
            bool up = !UiModal.Open && Director != null && Director.Timeline != null && !UiDeclutter.On;   // Alt: hidden with the rest of the UI
            UiSpace.Show(layer, up);
            if (!up) { SetHover(null); return; }
            Vector2 mouse;
            bool pointer = UiSpace.Pointer(root, out mouse, true);
            Show(pointer, mouse);
        }

        /// <summary>The bar with the mouse at 'mouse' (panel units; 'pointer' false: nowhere).</summary>
        private void Show(bool pointer, Vector2 mouse)
        {
            k = UiSpace.GuiToPanel(root);
            float screenW = UiSpace.Size(root).x / k;

            float now = Director.PlaybackClock;
            Unit actor = null, target; ActionDefinition def = null; float landAt = 0f;
            bool preview = Orders != null && Orders.TryGetTargetingPreview(out actor, out def, out target, out landAt);
            // Aiming a move instead: the span runs to when the walk ends and the unit is free to act again.
            Unit mover = null; float moveReady = 0f;
            bool movePreview = !preview && Orders != null && Orders.TryGetMovePreview(out mover, out moveReady);
            BuildEntries(now, preview ? landAt : movePreview ? moveReady : float.NegativeInfinity, preview ? actor : mover);

            // Between what is on the left and the controls panel if there's room, otherwise across the screen.
            float space = screenW - ReserveLeft - ReserveRight;
            Rect bar;
            if (space >= 360f) { float w = Mathf.Min(MaxWidth, space); bar = new Rect(ReserveLeft + (space - w) / 2f, 8f, w, 0f); }
            else { float w = Mathf.Min(MaxWidth, screenW - 20f); bar = new Rect((screenW - w) / 2f, 8f, w, 0f); }

            // Minimized to a slim strip unless the mouse is up near it (top-middle); once open it stays open while hovered.
            mouse /= k;
            int rows = Mathf.Max(1, LayOut(bar));
            float spanRow = preview || movePreview ? SpanHeight : 0f;
            bar.height = 5f + rows * (IconSize + IconGap) + Lead + spanRow + AxisHeight + 5f;
            var zone = new Rect(bar.x - HoverMargin, 0f, bar.width + HoverMargin * 2f, (expanded ? bar.yMax : bar.y + CollapsedHeight) + HoverMargin);
            expanded = pointer && zone.Contains(mouse);
            UiSpace.Show(barView, expanded);
            UiSpace.Show(stripView, !expanded);
            UiSpace.Show(stripLabel, !expanded);
            if (!expanded)
            {
                ShowCollapsed(new Rect(bar.x, bar.y, bar.width, CollapsedHeight), now, preview ? landAt : movePreview ? moveReady : -1f);
                UiSpace.Show(nameLabel, false);
                SetHover(null);
                return;
            }
            Place(barView, bar);

            float axisY = bar.yMax - 5f - AxisHeight;
            Place(axis, new Rect(XFor(bar, 0f), axisY, XFor(bar, 1f) - XFor(bar, 0f), 1f), bar);
            int seconds = Mathf.FloorToInt(WindowSeconds) + 1;
            for (int s = 0; s < seconds; s++)
            {
                float x = XFor(bar, s / WindowSeconds);
                Place(Pooled(secondTicks, s, () => Part(barView, "timeline__second")), new Rect(x, axisY - 3f, 1f, 7f), bar);
                var l = Pooled(secondLabels, s, () => Text(barView, "timeline__second-label"));
                l.text = s == 0 ? GameText.Get("timeline.now", "now") : GameText.Format("timeline.seconds", "+{0}s", s);
                Place(l, new Rect(x - 20f, axisY + 2f, 40f, AxisHeight), bar);
            }
            HideFrom(secondTicks, seconds);
            HideFrom(secondLabels, seconds);

            UiSpace.Show(previewTail, preview);
            UiSpace.Show(previewSpan, preview || movePreview);
            UiSpace.Show(previewMark, preview || movePreview);
            UiSpace.Show(spanLabel, preview || movePreview);
            barView.EnableInClassList("timeline__bar--move", movePreview);
            if (preview)
            {
                // The aimed ability: windup as a gold span to where it lands, recovery as a faint tail to when you're free.
                float land = Mathf.Clamp01((landAt - now) / WindowSeconds);
                float free = Mathf.Clamp01((landAt + def.Recovery / Mathf.Max(0.01f, actor.EffectiveActionSpeed()) - now) / WindowSeconds);
                float y = axisY - spanRow - 2f;
                float x0 = XFor(bar, 0f), x1 = XFor(bar, land), x2 = XFor(bar, free);
                Place(previewTail, new Rect(x1, y + 7f, Mathf.Max(0f, x2 - x1), 6f), bar);
                Place(previewSpan, new Rect(x0, y + 5f, Mathf.Max(2f, x1 - x0), 10f), bar);
                Place(previewMark, new Rect(x1 - 1f, y, 3f, axisY - y), bar);
                SpanLabel(bar, x1, y, GameText.Format("timeline.lands", "{0} lands +{1:0.00}s", def.DisplayName, landAt - now));
            }
            else if (movePreview)
            {
                // The aimed move: walking time as a span to where the unit is free again.
                float free = Mathf.Clamp01((moveReady - now) / WindowSeconds);
                float y = axisY - spanRow - 2f;
                float x0 = XFor(bar, 0f), x1 = XFor(bar, free);
                Place(previewSpan, new Rect(x0, y + 5f, Mathf.Max(2f, x1 - x0), 10f), bar);
                Place(previewMark, new Rect(x1 - 1f, y, 3f, axisY - y), bar);
                SpanLabel(bar, x1, y, GameText.Format("timeline.walk", "Walk: free +{0:0.00}s{1}", moveReady - now, moveReady - now > WindowSeconds ? " »" : ""));
            }

            Entry over = null; var overAt = new Rect();
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                float at = XFor(bar, e.At);
                var r = new Rect(at - IconSize / 2f, bar.y + 5f + e.Row * (IconSize + IconGap), IconSize, IconSize);
                if (r.Contains(mouse)) { over = e; overAt = r; }
                ShowIcon(i, r, e, bar);
                Place(Pooled(dropLines, i, () => Part(drops, "timeline__drop")), new Rect(at, r.yMax, 1f, axisY - r.yMax), bar);
            }
            HideFrom(icons, entries.Count);
            HideFrom(dropLines, entries.Count);
            UiSpace.Show(nameLabel, over != null);
            if (over != null)
            {
                nameLabel.text = over.Unit.DisplayName;
                nameLabel.style.left = (overAt.xMax + 4f) * k;
                nameLabel.style.top = overAt.center.y * k;
            }
            SetHover(over != null ? over.Unit.Id : null);
        }

        /// <summary>The span's words after its end, kept inside the bar.</summary>
        private void SpanLabel(Rect bar, float x1, float y, string text)
        {
            spanLabel.text = text;
            float tw = spanLabel.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x / k;
            spanLabel.style.left = (Mathf.Min(x1 + 4f, bar.xMax - tw - 4f) - bar.x) * k;
            spanLabel.style.top = (y - bar.y) * k;
            spanLabel.style.height = SpanHeight * k;
        }

        /// <summary>The minimized bar: a tick per unit at its ready time (gold for an aimed order's end).</summary>
        private void ShowCollapsed(Rect strip, float now, float landAt)
        {
            Place(stripView, strip);
            Place(stripLabel, new Rect(strip.x, strip.yMax, strip.width, 16f));
            int n = 0;
            foreach (var e in entries) Tick(strip, n++, e.At, 4f, 2f, e.Unit.Team != Team.Player, false);
            if (landAt >= 0f) Tick(strip, n++, Mathf.Clamp01((landAt - now) / WindowSeconds), 3f, 0f, false, true);
            HideFrom(stripTicks, n);
        }

        private void Tick(Rect strip, int i, float at, float width, float inset, bool enemy, bool land)
        {
            var t = Pooled(stripTicks, i, () => Part(stripView, "timeline__tick"));
            t.EnableInClassList("timeline__tick--enemy", enemy);
            t.EnableInClassList("timeline__tick--land", land);
            Place(t, new Rect(XFor(strip, at) - width / 2f, strip.y + inset, width, strip.height - inset * 2f), strip);
        }

        /// <summary>A unit's icon: lighter while hovered, a red frame if it can react before the aimed ability lands, a gold one
        /// for the unit being ordered.</summary>
        private void ShowIcon(int i, Rect r, Entry e, Rect bar)
        {
            var icon = Pooled(icons, i, () =>
            {
                var made = new UnitIcon();
                made.AddToClassList("timeline__icon");
                barView.Add(made);
                return made;
            });
            icon.Show(e.Unit.Definition != null ? e.Unit.Definition.Icon : null, e.Unit.DisplayName, e.Unit.Team);
            icon.EnableInClassList("timeline__icon--hover", e.Unit.Id == hoveredUnit);
            icon.EnableInClassList("timeline__icon--react", e.CanReact);
            icon.EnableInClassList("timeline__icon--ordering", !e.CanReact && e.Ordering);
            Place(icon, r, bar);
        }

        private void BuildEntries(float now, float landAt, Unit ordering)
        {
            entries.Clear();
            foreach (var u in Director.Timeline.InitialState.Units) AddEntry(u, now, landAt, ordering);
            foreach (var u in joined) AddEntry(u, now, landAt, ordering);
            entries.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Order.CompareTo(b.Order));   // ties keep their order: no flicker
        }

        private void AddEntry(Unit u, float now, float landAt, Unit ordering)
        {
            float t;
            if (dead.Contains(u.Id)) return;
            if (!readyAt.TryGetValue(u.Id, out t)) t = 0f;   // nothing yet: ready from the start
            entries.Add(new Entry
            {
                Unit = u, Order = entries.Count, At = Mathf.Clamp01(Mathf.Max(0f, t - now) / WindowSeconds),
                CanReact = u.Team != Team.Player && t < landAt,   // free to act before the aimed ability lands
                Ordering = ordering != null && ordering.Id == u.Id,
            });
        }

        /// <summary>Gives every icon the first row where it covers no other at its own time. Returns the row count.</summary>
        private int LayOut(Rect bar)
        {
            rowEnds.Clear();
            foreach (var e in entries)
            {
                float left = XFor(bar, e.At) - IconSize / 2f;
                e.Row = rowEnds.FindIndex(end => end + IconGap <= left);
                if (e.Row < 0) { e.Row = rowEnds.Count; rowEnds.Add(0f); }
                rowEnds[e.Row] = left + IconSize;
            }
            return rowEnds.Count;
        }

        private static float XFor(Rect bar, float t) { return bar.x + Inset + t * (bar.width - Inset * 2f); }

        /// <summary>Hovering an icon highlights its unit and target (via CombatVfx) and glides the camera to it once.</summary>
        private void SetHover(string unitId)
        {
            if (unitId == hoveredUnit) return;
            hoveredUnit = unitId;
            if (Vfx != null) Vfx.HoverOverride = unitId;
            if (unitId == null) { focusedUnit = null; return; }
            if (unitId == focusedUnit) return;
            focusedUnit = unitId;
            var view = Director.FindView(unitId);
            if (view != null && CameraRig != null) CameraRig.FocusOn(view.transform.position, false);
        }
    }
}
