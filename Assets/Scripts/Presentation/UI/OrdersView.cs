using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What the orders UI shows this frame (PlayerOrdersUI fills it, OrdersView draws it): the panel at the bottom (header,
    /// hint, tiles, the mode's buttons, the plan, the Stop buttons) and the overlays (the Transcend veil and banner, the
    /// hold timer, the labels over the world and by the cursor). Positions are in panel units (top-left origin). Its
    /// controls are pooled: Clear, then Tile / Button hand out reset ones in order.
    /// </summary>
    public class OrdersFrame
    {
        public bool Panel;
        public string Header, Hint;
        public bool HintIsMessage;
        public float TilesHeight, PanelWidth;
        /// <summary>Where the target's bars are (shares of the screen, from its top left; empty: nowhere): its popup keeps off them.</summary>
        public Rect TargetPlate;
        /// <summary>The unit's passives' corner of the tile area (empty: it has none), its title along the top.</summary>
        public Rect PassivesAt;
        public string Note, Plan;

        public readonly List<OrderTileSpec> Tiles = new List<OrderTileSpec>();
        public readonly List<OrderButtonSpec> Actions = new List<OrderButtonSpec>(), PlanButtons = new List<OrderButtonSpec>();

        /// <summary>The Transcend veil's strength (0..1), its flash (0..1), and its banner (null: none) at BannerAlpha.</summary>
        public float Veil, Flash, BannerAlpha;
        public string Banner;
        public string HoldTimer;

        /// <summary>Over the world, in panel units (null / NaN: not shown).</summary>
        public Vector2? Marker;
        public readonly List<Vector2> Combos = new List<Vector2>();
        public Vector2? MoveLabelAt;
        public string MoveLabel;
        /// <summary>By the cursor: the units in sight of a move.</summary>
        public string CursorText;
        /// <summary>By the cursor: what aiming at the unit under it would do (null: none).</summary>
        public TargetPreview Target;

        private readonly List<OrderTileSpec> tilePool = new List<OrderTileSpec>();
        private readonly List<OrderButtonSpec> buttonPool = new List<OrderButtonSpec>();
        private int buttonsUsed;

        public void Clear()
        {
            Panel = false; Header = Hint = Note = Plan = null; HintIsMessage = false; TilesHeight = 0f; PassivesAt = new Rect();
            Tiles.Clear(); Actions.Clear(); PlanButtons.Clear(); buttonsUsed = 0;
            Veil = Flash = BannerAlpha = 0f; Banner = null; HoldTimer = null;
            Marker = null; Combos.Clear(); MoveLabelAt = null; MoveLabel = null; CursorText = null; Target = null; TargetPlate = new Rect();
        }

        /// <summary>The next tile (reset), added to Tiles.</summary>
        public OrderTileSpec Tile()
        {
            if (tilePool.Count <= Tiles.Count) tilePool.Add(new OrderTileSpec());
            var t = tilePool[Tiles.Count];
            t.Reset();
            Tiles.Add(t);
            return t;
        }

        /// <summary>The next button (reset), added to 'into' (Actions or PlanButtons).</summary>
        public OrderButtonSpec Button(List<OrderButtonSpec> into, string text, float width, System.Action click, bool enabled = true)
        {
            if (buttonPool.Count <= buttonsUsed) buttonPool.Add(new OrderButtonSpec());
            var b = buttonPool[buttonsUsed++];
            b.Reset();
            b.Text = text; b.Width = width; b.Click = click; b.Enabled = enabled;
            into.Add(b);
            return b;
        }
    }

    /// <summary>
    /// The orders UI in UI Toolkit (Assets/UI/Orders/Orders.uxml), drawn from an OrdersFrame. Nothing here acts: the
    /// controller (PlayerOrdersUI) reads the pointer and asks ControlAt what is under it. The panel and its controls take
    /// the pointer (UiPointer sees them, so a click on them never reaches the battle); everything else lets it through.
    /// </summary>
    public class OrdersView
    {
        private readonly UIDocument document;
        private VisualElement root, orders, panel, tiles, actions, planButtons, labels, veil, vignette, flash;
        private Label header, hint, note, plan, banner, holdTimer, marker, moveLabel, cursorBox, measure, passives;
        private AbilityTipGroup tip;
        private TargetPopup targetPopup;
        private readonly List<OrderTile> tileViews = new List<OrderTile>();
        private readonly List<Label> combos = new List<Label>();
        private readonly Dictionary<List<OrderButtonSpec>, List<Label>> buttonViews = new Dictionary<List<OrderButtonSpec>, List<Label>>();
        private OrdersFrame lastFrame;

        public OrdersView(UIDocument document) { this.document = document; }

        /// <summary>Find the document's parts (again, if the document was rebuilt: a stylesheet reimport does that).</summary>
        public bool Ready()
        {
            if (document == null) return false;
            var r = document.rootVisualElement;
            if (r == null) return false;
            if (r == root && orders != null) return true;
            root = r;
            orders = r.Q("orders");
            if (orders == null) return false;
            panel = orders.Q("panel");
            header = orders.Q<Label>("header");
            hint = orders.Q<Label>("hint");
            tiles = orders.Q("tiles");
            actions = orders.Q("actions");
            note = orders.Q<Label>("note");
            plan = orders.Q<Label>("plan");
            planButtons = orders.Q("planButtons");
            labels = orders.Q("labels");
            veil = orders.Q("veil");
            vignette = orders.Q("vignette");
            flash = orders.Q("flash");
            banner = orders.Q<Label>("banner");
            holdTimer = orders.Q<Label>("holdTimer");
            marker = orders.Q<Label>("marker");
            moveLabel = orders.Q<Label>("moveLabel");
            cursorBox = orders.Q<Label>("cursorBox");
            tip = orders.Q<AbilityTipGroup>("tip");
            targetPopup = orders.Q<TargetPopup>("targetPopup");
            measure = orders.Q<Label>("measure");
            passives = orders.Q<Label>("passives");
            vignette.style.backgroundImage = Background.FromTexture2D(Vignette());
            // Only the panel and its controls take the pointer.
            orders.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
            panel.pickingMode = PickingMode.Position;
            tileViews.Clear(); combos.Clear(); buttonViews.Clear();
            UiPointer.Register(r.panel);
            return true;
        }

        /// <summary>The panel's size in panel units (the screen, for placing things on it).</summary>
        public float Width { get { return UiSpace.Size(root).x; } }
        public float Height { get { return UiSpace.Size(root).y; } }

        /// <summary>Panel units per IMGUI (UiScale) unit.</summary>
        public float GuiToPanel { get { return UiSpace.GuiToPanel(root); } }

        /// <summary>The order panel's box (panel units; empty while it is hidden).</summary>
        public Rect PanelBounds
        {
            get
            {
                if (panel == null || !Shown(panel)) return new Rect();
                var b = panel.worldBound;
                return float.IsNaN(b.height) ? new Rect() : b;
            }
        }

        private bool Shown(VisualElement e) { return !e.ClassListContains("hidden") && !orders.ClassListContains("hidden"); }

        /// <summary>A world point in panel units; false behind the camera.</summary>
        public bool WorldToPanel(Camera cam, Vector3 world, out Vector2 at) { return UiSpace.WorldToPanel(root, cam, world, out at); }

        /// <summary>The cursor in panel units (UiSpace.Pointer).</summary>
        public bool Pointer(out Vector2 at, bool hover) { return UiSpace.Pointer(root, out at, hover); }

        /// <summary>The control under the cursor (as last laid out), or null.</summary>
        public OrderControl ControlAtPointer(bool hover)
        {
            Vector2 at;
            if (lastFrame == null || !lastFrame.Panel || panel == null || !Shown(panel) || !Pointer(out at, hover)) return null;
            foreach (var t in tileViews)
                if (t.parent != null && !t.ClassListContains("hidden") && t.worldBound.Contains(at)) return t.Spec;
            foreach (var pair in buttonViews)
                foreach (var b in pair.Value)
                    if (!b.ClassListContains("hidden") && b.userData != null && b.worldBound.Contains(at)) return (OrderControl)b.userData;
            return null;
        }

        /// <summary>The bounds of 'control''s element (panel units), or none.</summary>
        public Rect BoundsOf(OrderControl control)
        {
            foreach (var t in tileViews) if (t.Spec == control && !t.ClassListContains("hidden")) return t.worldBound;
            foreach (var pair in buttonViews) foreach (var b in pair.Value) if (b.userData == control && !b.ClassListContains("hidden")) return b.worldBound;
            return new Rect();
        }

        /// <summary>Hide everything (nobody is giving orders, the UI is decluttered, a screen is up over the battle).</summary>
        public void Hide()
        {
            if (orders == null) return;
            orders.AddToClassList("hidden");
            lastFrame = null;
        }

        public void Render(OrdersFrame f, bool suspended, Color transcendColor)
        {
            lastFrame = f;
            orders.RemoveFromClassList("hidden");
            orders.EnableInClassList("orders--suspended", suspended);

            // The Transcend veil, its flash and banner, and the hold timer.
            Opacity(veil, f.Veil * 0.3f);
            Opacity(vignette, f.Veil * 0.85f);
            Opacity(flash, f.Flash * 0.35f);
            SetText(banner, f.Banner);
            if (f.Banner != null) banner.style.opacity = f.BannerAlpha;
            SetText(holdTimer, f.HoldTimer);

            // Over the world.
            Place(marker, f.Marker);
            while (combos.Count < f.Combos.Count)
            {
                var l = new Label(GameText.Get("orders.preview.combo_tag", "COMBO")) { pickingMode = PickingMode.Ignore };
                l.AddToClassList("orders__combo");
                labels.Add(l);
                combos.Add(l);
            }
            for (int i = 0; i < combos.Count; i++) Place(combos[i], i < f.Combos.Count ? f.Combos[i] : (Vector2?)null);
            moveLabel.text = f.MoveLabel ?? "";
            Place(moveLabel, f.MoveLabel != null ? f.MoveLabelAt : null);

            // The panel.
            panel.EnableInClassList("hidden", !f.Panel);
            if (f.Panel)
            {
                panel.style.width = f.PanelWidth;
                SetText(header, GameText.Shown(f.Header) ? f.Header : null);   // a line emptied in GameText is hidden
                SetText(hint, GameText.Shown(f.Hint) ? f.Hint : null);
                hint.EnableInClassList("orders__hint--message", f.HintIsMessage);
                tiles.EnableInClassList("hidden", f.Tiles.Count == 0);
                tiles.style.height = f.TilesHeight;
                bool any = f.PassivesAt.height > 0f;
                SetText(passives, any ? GameText.Get("orders.passives", "Passives") : null);
                if (any)
                {
                    passives.style.top = f.PassivesAt.y;
                    passives.style.width = f.PassivesAt.width;
                    passives.style.height = f.PassivesAt.height;
                }
                while (tileViews.Count < f.Tiles.Count) { var t = new OrderTile(measure); tiles.Add(t); tileViews.Add(t); }
                for (int i = 0; i < tileViews.Count; i++)
                {
                    bool on = i < f.Tiles.Count;
                    tileViews[i].EnableInClassList("hidden", !on);
                    if (on) tileViews[i].Show(f.Tiles[i], transcendColor);
                }
                Buttons(actions, f.Actions);
                SetText(note, f.Note);
                actions.EnableInClassList("hidden", f.Actions.Count == 0 && f.Note == null);
                SetText(plan, f.Plan);
                Buttons(planButtons, f.PlanButtons);
            }

            // By the cursor.
            Vector2 at;
            bool hovering = Pointer(out at, true), cursor = hovering && f.CursorText != null;
            cursorBox.EnableInClassList("hidden", !cursor);
            if (cursor)
            {
                cursorBox.text = f.CursorText;
                cursorBox.style.left = at.x + 18f;
                cursorBox.style.top = at.y + 4f;
            }
            targetPopup.Show(hovering ? f.Target : null);
            if (hovering && f.Target != null)
            {
                // Above the cursor, beside the target's bars (what the ability would do pulses on them), kept on screen (its size
                // as last laid out).
                float w = targetPopup.resolvedStyle.width, h = targetPopup.resolvedStyle.height, x = at.x + 18f;
                if (f.TargetPlate.width > 0f)
                {
                    x = Mathf.Max(x, f.TargetPlate.xMax * Width + 10f);
                    if (!float.IsNaN(w) && x + w > Width - 4f) x = f.TargetPlate.xMin * Width - w - 10f;
                }
                targetPopup.style.left = Mathf.Clamp(x, 4f, Mathf.Max(4f, Width - (float.IsNaN(w) ? 0f : w) - 4f));
                targetPopup.style.top = Mathf.Max(4f, at.y - 6f - (float.IsNaN(h) ? 0f : h));
            }
        }

        private void Buttons(VisualElement row, List<OrderButtonSpec> specs)
        {
            List<Label> views;
            if (!buttonViews.TryGetValue(specs, out views)) buttonViews[specs] = views = new List<Label>();
            row.EnableInClassList("hidden", specs.Count == 0 && row != actions);

            while (views.Count < specs.Count)
            {
                var b = new Label { pickingMode = PickingMode.Position };
                b.AddToClassList("orders__button");
                row.Insert(views.Count, b);   // before the note (the actions row ends with it)
                views.Add(b);
            }
            for (int i = 0; i < views.Count; i++)
            {
                var b = views[i];
                bool on = i < specs.Count;
                b.EnableInClassList("hidden", !on);
                b.userData = on ? specs[i] : null;
                if (!on) continue;
                var s = specs[i];
                b.text = s.Text;
                b.style.width = s.Width;
                b.SetEnabled(s.Enabled);
                b.EnableInClassList("orders__button--gold", s.Gold);
            }
        }

        // ------------------------------------------------------------------ the ability popup

        /// <summary>
        /// The popups ('c', the ability's own first: null hides them) just above 'anchor' (panel units) and the order panel, kept on screen. A long one
        /// widens a step a frame to fit above them; if even the widest is too tall it comes down over the panel, and at worst
        /// it starts at the top of the screen. Hidden until it has been placed, so it never shows where it isn't going.
        /// </summary>
        public void ShowTip(List<TipContent> c, Rect anchor)
        {
            if (tip == null) return;
            tip.Show(c);
            if (c == null) return;
            var pb = PanelBounds;
            float above = Mathf.Min(anchor.y, pb.height > 0f ? pb.y : anchor.y) - 10f;
            if (!tip.Fit(new Vector2(Width - 8f, above))) return;   // laid out again next frame
            float width = tip.Size.x, height = tip.Size.y;
            float x = tip.KeepRoom(Mathf.Clamp(anchor.x, 4f, Width - width - 4f), Width);
            float y = height <= above ? above + 4f - height : Mathf.Max(4f, Height - height - 4f);
            var at = UiSpace.Snap(tip, new Vector2(x, y));
            tip.style.left = at.x;
            tip.style.top = at.y;
        }

        // ------------------------------------------------------------------ helpers

        private static void Opacity(VisualElement e, float a)
        {
            e.EnableInClassList("hidden", a <= 0.001f);
            if (a > 0.001f) e.style.opacity = a;
        }

        private static void SetText(Label l, string text)
        {
            l.EnableInClassList("hidden", text == null);
            if (text != null) l.text = text;
        }

        private static void Place(VisualElement e, Vector2? at)
        {
            e.EnableInClassList("hidden", !at.HasValue);
            if (!at.HasValue) return;
            e.style.left = at.Value.x;
            e.style.top = at.Value.y;
        }

        private static Texture2D vignetteTex;

        /// <summary>A soft black vignette: clear in the middle, dark at the edges.</summary>
        private static Texture2D Vignette()
        {
            if (vignetteTex != null) return vignetteTex;
            const int n = 128;
            vignetteTex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / 1.41421f;
                    px[y * n + x] = new Color(0f, 0f, 0f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 1f, d)));
                }
            vignetteTex.SetPixels(px);
            vignetteTex.Apply();
            return vignetteTex;
        }
    }
}
