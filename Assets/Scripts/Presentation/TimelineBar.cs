using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Battle timeline across the top of the screen: one chip per unit, placed at the moment it will be free to act again
    /// ("now" at the left, WindowSeconds ahead at the right). Player chips are blue, enemy chips red. Ready times come from
    /// dispatched events only (windup + recovery, stuns, walks, dashes), never from the simulation's look-ahead.
    ///
    /// While you aim an ability, a gold span runs from now to the moment it would land, with a faint tail to when your unit
    /// would be free again; enemies that will be free before it lands (and so can react) get a red frame. Aiming a move
    /// shows a cyan span to when the walk ends (the unit is free again), with the same red frames. Hovering a chip
    /// centres the camera on that unit and highlights it and its target like hovering the unit does (CombatVfx.HoverOverride).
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
        [Tooltip("GUI units kept clear on the left (combat log) and right (controls panel) of the top edge.")]
        public float ReserveLeft = 480f, ReserveRight = 380f;
        [Tooltip("The orders UI document (Assets/UI/Orders/Orders.uxml), which holds the bar (its timeline container).")]
        public UIDocument Document;

        private const float ChipWidth = 92f, ChipHeight = 22f, RowGap = 3f, AxisHeight = 18f, MaxWidth = 680f;
        private const float CollapsedHeight = 14f, HoverMargin = 30f;

        private struct Chip { public string UnitId, Label; public float At; public bool Player, Beyond, CanReact, Ordering; }

        private readonly Dictionary<string, float> readyAt = new Dictionary<string, float>();   // unit -> sim time it is free
        private readonly HashSet<string> dead = new HashSet<string>();
        private readonly List<Chip> chips = new List<Chip>();
        private readonly List<float> rowEnds = new List<float>();
        private readonly List<int> rowOf = new List<int>();   // row of chips[i]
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

        private void ResetTimes() { readyAt.Clear(); dead.Clear(); }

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
                case TacticsGame.Core.EventType.UnitReady:
                    readyAt[e.ActorId] = e.SimTime;
                    break;
                case TacticsGame.Core.EventType.Landed:
                {
                    float until = e.SimTime + (float)e.Payload, current;
                    readyAt[e.ActorId] = readyAt.TryGetValue(e.ActorId, out current) ? Mathf.Max(current, until) : until;
                    break;
                }
                case TacticsGame.Core.EventType.Dash:
                {
                    float until = e.SimTime + ((DashInfo)e.Payload).Duration, current;
                    readyAt[e.ActorId] = readyAt.TryGetValue(e.ActorId, out current) ? Mathf.Max(current, until) : until;
                    break;
                }
                case TacticsGame.Core.EventType.Death:
                    readyAt.Remove(e.TargetId);
                    dead.Add(e.TargetId);
                    break;
            }
        }

        // ------------------------------------------------------------------ the view (UI Toolkit, in the orders document)

        private VisualElement root, layer, barView, stripView, axis, previewTail, previewSpan, previewMark;
        private Label stripLabel, spanLabel;
        private readonly List<VisualElement> stripTicks = new List<VisualElement>(), secondTicks = new List<VisualElement>(), dropLines = new List<VisualElement>();
        private readonly List<Label> secondLabels = new List<Label>();
        private readonly List<VisualElement> chipViews = new List<VisualElement>();
        private readonly List<Label> chipLabels = new List<Label>();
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
            stripTicks.Clear(); secondTicks.Clear(); secondLabels.Clear(); dropLines.Clear(); chipViews.Clear(); chipLabels.Clear();
            stripView = Part(layer, "timeline__strip");
            stripLabel = Text(layer, "timeline__strip-label");
            stripLabel.text = GameText.Get("timeline.title", "timeline");
            barView = Part(layer, "timeline__bar");
            barView.pickingMode = PickingMode.Position;   // the open bar takes its own clicks (UiPointer): they don't reach the battle
            axis = Part(barView, "timeline__axis");
            previewTail = Part(barView, "timeline__tail");
            previewSpan = Part(barView, "timeline__span");
            previewMark = Part(barView, "timeline__mark");
            spanLabel = Text(barView, "timeline__span-label");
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
            k = UiSpace.GuiToPanel(root);
            float screenW = UiSpace.Size(root).x / k;

            float now = Director.PlaybackClock;
            Unit actor = null, target; ActionDefinition def = null; float landAt = 0f;
            bool preview = Orders != null && Orders.TryGetTargetingPreview(out actor, out def, out target, out landAt);
            // Aiming a move instead: the span runs to when the walk ends and the unit is free to act again.
            Unit mover = null; float moveReady = 0f;
            bool movePreview = !preview && Orders != null && Orders.TryGetMovePreview(out mover, out moveReady);
            BuildChips(now, preview ? landAt : movePreview ? moveReady : float.NegativeInfinity, preview ? actor : mover);

            // Between the log and the controls panel if there's room, otherwise under the log.
            float space = screenW - ReserveLeft - ReserveRight;
            Rect bar;
            if (space >= 360f) { float w = Mathf.Min(MaxWidth, space); bar = new Rect(ReserveLeft + (space - w) / 2f, 10f, w, 0f); }
            else bar = new Rect(10f, 260f, Mathf.Min(MaxWidth, screenW - 20f), 0f);

            int rows = Mathf.Max(1, LayoutRows(bar));
            float spanRow = preview || movePreview ? ChipHeight : 0f;
            bar.height = 8f + rows * (ChipHeight + RowGap) + spanRow + AxisHeight + 6f;

            // Minimized to a slim strip unless the mouse is up near it (top-middle); once open it stays open while hovered.
            Vector2 mouse;
            bool pointer = UiSpace.Pointer(root, out mouse, true);
            mouse /= k;
            var zone = new Rect(bar.x - HoverMargin, 0f, bar.width + HoverMargin * 2f, (expanded ? bar.yMax : bar.y + CollapsedHeight) + HoverMargin);
            expanded = pointer && zone.Contains(mouse);
            UiSpace.Show(barView, expanded);
            UiSpace.Show(stripView, !expanded);
            UiSpace.Show(stripLabel, !expanded);
            if (!expanded)
            {
                ShowCollapsed(new Rect(bar.x, bar.y, bar.width, CollapsedHeight), now, preview ? landAt : movePreview ? moveReady : -1f);
                SetHover(null);
                return;
            }
            Place(barView, bar);

            float axisY = bar.yMax - AxisHeight - 2f;
            Place(axis, new Rect(bar.x + 6f, axisY, bar.width - 12f, 1f), bar);
            int seconds = Mathf.FloorToInt(WindowSeconds);
            for (int s = 0; s <= seconds; s++)
            {
                float x = XFor(bar, s / WindowSeconds);
                Place(Pooled(secondTicks, s, () => Part(barView, "timeline__second")), new Rect(x, axisY - 3f, 1f, 7f), bar);
                var l = Pooled(secondLabels, s, () => Text(barView, "timeline__second-label"));
                l.text = s == 0 ? GameText.Get("timeline.now", "now") : GameText.Format("timeline.seconds", "+{0}s", s);
                Place(l, new Rect(x - 20f, axisY + 2f, 40f, AxisHeight), bar);
            }
            HideFrom(secondTicks, seconds + 1);
            HideFrom(secondLabels, seconds + 1);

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

            string hoverNow = null;
            for (int i = 0; i < chips.Count; i++)
            {
                var c = chips[i];
                var r = ChipRect(bar, i);
                bool hover = r.Contains(mouse);
                if (hover) hoverNow = c.UnitId;
                ShowChip(i, r, c, hover || c.UnitId == hoveredUnit, bar);
                Place(Pooled(dropLines, i, () => Part(barView, "timeline__drop")), new Rect(r.center.x, r.yMax, 1f, axisY - r.yMax), bar);   // drop line to its time
            }
            HideFrom(chipViews, chips.Count);
            HideFrom(dropLines, chips.Count);
            SetHover(hoverNow);
        }

        /// <summary>The span's words after its end, kept inside the bar.</summary>
        private void SpanLabel(Rect bar, float x1, float y, string text)
        {
            spanLabel.text = text;
            float tw = spanLabel.MeasureTextSize(text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x / k;
            spanLabel.style.left = (Mathf.Min(x1 + 4f, bar.xMax - tw - 4f) - bar.x) * k;
            spanLabel.style.top = (y - bar.y) * k;
            spanLabel.style.height = ChipHeight * k;
        }

        /// <summary>The minimized bar: a tick per unit at its ready time (gold for an aimed ability's landing).</summary>
        private void ShowCollapsed(Rect strip, float now, float landAt)
        {
            Place(stripView, strip);
            Place(stripLabel, new Rect(strip.x, strip.yMax, strip.width, 16f));
            int n = 0;
            foreach (var c in chips)
            {
                var t = Pooled(stripTicks, n++, () => Part(stripView, "timeline__tick"));
                t.EnableInClassList("timeline__tick--enemy", !c.Player);
                t.EnableInClassList("timeline__tick--land", false);
                Place(t, new Rect(XFor(strip, c.At) - 2f, strip.y + 2f, 4f, strip.height - 4f), strip);
            }
            if (landAt >= 0f)
            {
                var t = Pooled(stripTicks, n++, () => Part(stripView, "timeline__tick"));
                t.EnableInClassList("timeline__tick--enemy", false);
                t.EnableInClassList("timeline__tick--land", true);
                Place(t, new Rect(XFor(strip, Mathf.Clamp01((landAt - now) / WindowSeconds)) - 1.5f, strip.y, 3f, strip.height), strip);
            }
            HideFrom(stripTicks, n);
        }

        /// <summary>A unit's chip: team colour (lighter while hovered), a red frame if it can react before the aimed ability
        /// lands, a gold one for the unit being ordered.</summary>
        private void ShowChip(int i, Rect r, Chip c, bool highlighted, Rect bar)
        {
            var chip = Pooled(chipViews, i, () =>
            {
                var e = Part(barView, "timeline__chip");
                var l = Text(e, "timeline__chip-label");
                chipLabels.Add(l);
                return e;
            });
            chip.EnableInClassList("timeline__chip--enemy", !c.Player);
            chip.EnableInClassList("timeline__chip--hover", highlighted);
            chip.EnableInClassList("timeline__chip--react", c.CanReact);
            chip.EnableInClassList("timeline__chip--ordering", !c.CanReact && c.Ordering);
            float border = c.CanReact || c.Ordering ? 3f : 2f;   // the frame is outside the chip, as wide as its border
            Place(chip, new Rect(r.x - border, r.y - border, r.width + border * 2f, r.height + border * 2f), bar);
            chipLabels[i].text = c.Beyond ? c.Label + " »" : c.Label;
        }

        private void BuildChips(float now, float landAt, Unit ordering)
        {
            chips.Clear();
            foreach (var u in Director.Timeline.InitialState.Units)
            {
                float t;
                if (dead.Contains(u.Id)) continue;
                if (!readyAt.TryGetValue(u.Id, out t)) t = 0f;   // nothing yet: ready from the start
                float left = Mathf.Max(0f, t - now);
                chips.Add(new Chip
                {
                    UnitId = u.Id, Label = Short(u.DisplayName), At = Mathf.Clamp01(left / WindowSeconds), Beyond = left > WindowSeconds,
                    Player = u.Team == Team.Player,
                    CanReact = u.Team != Team.Player && t < landAt,   // free to act before the aimed ability lands
                    Ordering = ordering != null && ordering.Id == u.Id,
                });
            }
            chips.Sort((a, b) => a.At.CompareTo(b.At));
        }

        /// <summary>Stacks chips into rows so overlapping times don't cover each other. Returns the row count.</summary>
        private int LayoutRows(Rect bar)
        {
            rowEnds.Clear();
            rowOf.Clear();
            foreach (var c in chips)
            {
                float left = Mathf.Clamp(XFor(bar, c.At) - ChipWidth / 2f, bar.x + 2f, bar.xMax - ChipWidth - 2f);
                int row = rowEnds.FindIndex(end => end + 2f <= left);
                if (row < 0) { row = rowEnds.Count; rowEnds.Add(0f); }
                rowEnds[row] = left + ChipWidth;
                rowOf.Add(row);
            }
            return rowEnds.Count;
        }

        private Rect ChipRect(Rect bar, int i)
        {
            float x = Mathf.Clamp(XFor(bar, chips[i].At) - ChipWidth / 2f, bar.x + 2f, bar.xMax - ChipWidth - 2f);
            return new Rect(x, bar.y + 6f + rowOf[i] * (ChipHeight + RowGap), ChipWidth, ChipHeight);
        }

        private static float XFor(Rect bar, float t) { return bar.x + 6f + t * (bar.width - 12f); }

        /// <summary>Hovering a chip highlights its unit and target (via CombatVfx) and glides the camera to it once.</summary>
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

        private static string Short(string name) { return name.Length <= 10 ? name : name.Substring(0, 9) + "."; }
    }
}
