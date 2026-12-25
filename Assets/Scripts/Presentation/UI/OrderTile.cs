using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Something on the orders panel the pointer can press (OrdersView): what it does and what its popup says. Filled each
    /// frame by PlayerOrdersUI; the view draws it and finds it under the cursor. Presses are read from GameInput in Update,
    /// not from UI Toolkit's events, so a held press (a Transcend, a long Focus) and the keys go through one path.
    /// </summary>
    public class OrderControl
    {
        public bool Enabled = true;
        /// <summary>Acts on the press itself (a hold starts: Transcend, long Focus); else Click acts on the release over it.</summary>
        public System.Action Down;
        public System.Action Click;
        /// <summary>The popup while hovered: an ability's (TipDef, built only when it is shown), or a plain one.</summary>
        public ActionDefinition TipDef;
        /// <summary>A passive's popup, by its id.</summary>
        public string TipPassive;
        public string TipTitle, TipBody, TipStats, TipWarning;

        public virtual void Reset()
        {
            Enabled = true; Down = null; Click = null; TipDef = null;
            TipPassive = TipTitle = TipBody = TipStats = TipWarning = null;
        }
    }

    public enum OrderTileFrame { None, Followup, Linked, Scorched }   // Scorched: burned out by Mindscorching Kinesion (red)

    /// <summary>Whether an order tile is on the panel (PlayerOrdersUI.TileFilter, the tutorial's).</summary>
    public enum TileAccess { Shown, Hidden }

    /// <summary>One tile on the orders panel (an ability, Move, Dash, Focus): where it goes and how it looks.</summary>
    public class OrderTileSpec : OrderControl
    {
        /// <summary>Inside the panel's tile area, in panel units.</summary>
        public Rect Rect;
        public string Key, Name, Detail;
        public Texture Icon;
        /// <summary>An icon with the name as a small line under it (the class's abilities); else the icon alone.</summary>
        public bool Captioned;
        public OrderTileFrame Frame;
        /// <summary>Share of its cooldown left (0: none shown).</summary>
        public float Cooldown;
        /// <summary>The impact stripe of a damaging ability (null: none).</summary>
        public ImpactType? Impact;
        public bool Transcendable;
        /// <summary>One of the unit's passives: nothing to press, only its popup.</summary>
        public bool Passive;
        /// <summary>A press held toward a Transcend or a long Focus: the bar's fill (0..1) and the tint, both off below 0.</summary>
        public float Hold = -1f;
        /// <summary>The ability is EMPOWERED (Empowerment): a slowly pulsing outline.</summary>
        public bool Empowered;
        /// <summary>What the tile is: its ability's id, or "move" / "focus" (PlayerOrdersUI.TileFilter, HoveredTile).</summary>
        public string Id;
        /// <summary>Outlined and pulsing (a tile the tutorial just added, or wants looked at).</summary>
        public bool Pulse;

        public override void Reset()
        {
            base.Reset();
            Key = Name = Detail = null; Icon = null; Captioned = false; Frame = OrderTileFrame.None;
            Cooldown = 0f; Impact = null; Transcendable = false; Hold = -1f; Id = null; Pulse = false; Empowered = false; Passive = false;
        }
    }

    /// <summary>A plain button on the orders panel (Confirm, Back, Stop, a grapple's choices).</summary>
    public class OrderButtonSpec : OrderControl
    {
        public string Text;
        public float Width;
        /// <summary>Gold: the choice that carries on what is under way (another strike, keep holding).</summary>
        public bool Gold;

        public override void Reset() { base.Reset(); Text = null; Width = 0f; Gold = false; }
    }

    /// <summary>
    /// An order tile (UI Toolkit): the key in the top-left corner, the name (wrapped, shrunk to fit) or the icon, a line of
    /// costs along the bottom; a gold (follow-up) or cyan (linked) frame; the cooldown wipe; the impact stripe on the right
    /// and the Transcend stripe on the left, with the hold bar filling along the bottom. Styled in Assets/UI/Orders/Orders.uss.
    /// </summary>
    public class OrderTile : VisualElement
    {
        private const float NameMax = 11f, NameMin = 8f, CaptionMax = 9f, CaptionMin = 6f;
        private const float PulseSeconds = 1.6f;   // one slow breath of an EMPOWERED outline

        private readonly VisualElement body, icon, impact, transcend, hold, empower;
        private readonly Label key, title, detail, caption, corner;
        private readonly CooldownWipe wipe;
        private readonly Label measure;
        private string fitFor;
        private Color tint = new Color(-1f, 0f, 0f);
        private Texture shownIcon;
        private bool iconSet;

        public OrderTileSpec Spec { get; private set; }

        /// <summary>'measure': a hidden label in the name's style (NameMax, bold) that text is measured with.</summary>
        public OrderTile(Label measure)
        {
            this.measure = measure;
            AddToClassList("order-tile");
            var frame = Part("order-tile__frame", this);
            frame.pickingMode = PickingMode.Ignore;
            empower = Part("order-tile__empower", this);
            empower.pickingMode = PickingMode.Ignore;
            body = Part("order-tile__body", this);
            icon = Part("order-tile__icon", body);
            title = Text("order-tile__name");
            caption = Text("order-tile__caption");
            corner = Text("order-tile__corner");
            key = Text("order-tile__key");
            detail = Text("order-tile__detail");
            wipe = new CooldownWipe();
            body.Add(wipe);
            impact = Part("order-tile__impact", body);
            transcend = Part("order-tile__transcend", body);
            hold = Part("order-tile__hold", body);
            body.Query<VisualElement>().ForEach(e => { if (e != body) e.pickingMode = PickingMode.Ignore; });
            body.pickingMode = PickingMode.Ignore;   // the tile itself is what the pointer finds
        }

        private static VisualElement Part(string cls, VisualElement into)
        {
            var e = new VisualElement();
            e.AddToClassList(cls);
            into.Add(e);
            return e;
        }

        private Label Text(string cls)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            body.Add(l);
            return l;
        }

        /// <summary>Show 'spec' ('transcendColor': the hold's tint).</summary>
        public void Show(OrderTileSpec spec, Color transcendColor)
        {
            Spec = spec;
            userData = spec;
            var r = spec.Rect;
            style.left = r.x; style.top = r.y; style.width = r.width; style.height = r.height;
            SetEnabled(spec.Enabled);
            EnableInClassList("order-tile--followup", spec.Frame == OrderTileFrame.Followup);
            EnableInClassList("order-tile--linked", spec.Frame == OrderTileFrame.Linked);
            EnableInClassList("order-tile--scorched", spec.Frame == OrderTileFrame.Scorched);
            EnableInClassList("order-tile--empowered", spec.Empowered);
            EnableInClassList("order-tile--passive", spec.Passive);
            if (spec.Empowered) empower.style.opacity = 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2f * Mathf.PI / PulseSeconds));   // per frame
            // A pulsing outline: the class flips every half second and the USS transition eases between the two.
            EnableInClassList("order-tile--pulse", spec.Pulse);
            EnableInClassList("order-tile--pulse-on", spec.Pulse && Mathf.Repeat(Time.unscaledTime, 1f) < 0.5f);
            bool hasDetail = !string.IsNullOrEmpty(spec.Detail), hasIcon = spec.Icon != null;
            EnableInClassList("order-tile--keyed", spec.Key != null);
            EnableInClassList("order-tile--detailed", hasDetail);
            EnableInClassList("order-tile--icon", hasIcon);
            EnableInClassList("order-tile--captioned", hasIcon && spec.Captioned);

            key.text = spec.Key ?? "";
            key.EnableInClassList("hidden", spec.Key == null);
            if (!iconSet || shownIcon != spec.Icon)
            {
                iconSet = true;
                shownIcon = spec.Icon;
                icon.style.backgroundImage = spec.Icon is Texture2D ? Background.FromTexture2D((Texture2D)spec.Icon) : new StyleBackground(StyleKeyword.None);
            }
            icon.EnableInClassList("hidden", !hasIcon);
            title.EnableInClassList("hidden", hasIcon);
            caption.EnableInClassList("hidden", !hasIcon || !spec.Captioned);
            corner.EnableInClassList("hidden", !hasIcon || !spec.Captioned || !hasDetail);
            detail.EnableInClassList("hidden", hasIcon || !hasDetail);
            title.text = spec.Name ?? "";
            caption.text = spec.Name ?? "";
            detail.text = spec.Detail ?? "";
            corner.text = spec.Detail ?? "";
            Fit(spec, r, hasIcon, hasDetail);

            wipe.Share = spec.Cooldown;
            impact.EnableInClassList("hidden", !spec.Impact.HasValue);
            impact.EnableInClassList("order-tile__impact--heavy", spec.Impact == ImpactType.Heavy);
            transcend.EnableInClassList("hidden", !spec.Transcendable);
            hold.EnableInClassList("hidden", spec.Hold <= 0f);
            if (spec.Hold > 0f) hold.style.width = (r.width - 4f) * Mathf.Clamp01(spec.Hold);
            // Held toward a Transcend: the tile's colour runs to violet as the hold builds.
            Color want = spec.Hold >= 0f ? Color.Lerp(new Color(0.23f, 0.24f, 0.28f), transcendColor * 0.55f, 0.4f + 0.6f * Mathf.Clamp01(spec.Hold)) : new Color(-1f, 0f, 0f);
            if (want != tint)
            {
                tint = want;
                body.style.backgroundColor = want.r < 0f ? new StyleColor(StyleKeyword.Null) : new StyleColor(new Color(want.r, want.g, want.b, 1f));
            }
        }

        /// <summary>
        /// The name, as large as fits (NameMax down to NameMin): no word cut, every line inside the tile. A caption: one line,
        /// as large as fits the width. Measured with the hidden label at NameMax (text scales with its size).
        /// </summary>
        private void Fit(OrderTileSpec spec, Rect r, bool hasIcon, bool hasDetail)
        {
            string text = spec.Name ?? "";
            string stamp = text + "|" + r.width + "|" + r.height + "|" + hasIcon + spec.Captioned + hasDetail + (spec.Key != null);
            if (stamp == fitFor || measure == null || measure.panel == null) return;
            fitFor = stamp;
            if (hasIcon)
            {
                if (!spec.Captioned) return;
                float w = Measure(text, 0f).x * CaptionMax / NameMax, room = r.width - 6f;
                float size = w > room ? Mathf.Max(CaptionMin, Mathf.Floor(CaptionMax * room / w)) : CaptionMax;
                caption.style.fontSize = size;
                // The picture takes the height down to the caption's line.
                icon.style.bottom = 1f + Mathf.Max(2f, size * 1.35f);
                return;
            }
            icon.style.bottom = StyleKeyword.Null;
            float width = r.width - 8f, height = r.height - (spec.Key != null ? 8f : 2f) - (hasDetail ? 10f : 2f);
            float longest = 0f;
            foreach (var word in text.Split(' ')) longest = Mathf.Max(longest, Measure(word, 0f).x);
            float s = NameMax;
            while (s > NameMin)
            {
                // At size s the text wraps as it would at NameMax in a box NameMax/s times as wide.
                float k = NameMax / s;
                if (longest / k <= width && Measure(text, width * k).y / k <= height + 1f) break;
                s -= 1f;
            }
            title.style.fontSize = s;
        }

        private Vector2 Measure(string text, float width)
        {
            return measure.MeasureTextSize(text, width, width > 0f ? MeasureMode.Exactly : MeasureMode.Undefined, 0f, MeasureMode.Undefined);
        }
    }
}
