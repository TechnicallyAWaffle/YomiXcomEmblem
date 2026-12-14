using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The popups beside an ability or Etching popup, one for each status its text names (StatusRichText.PopupIds), stacked
    /// top to bottom. Each one shows the status's name in its colour and its catalog description, styled the same way.
    /// It sits to the right of what it is beside, or to the left when there is no room, kept on screen. Styled in
    /// Assets/UI/Theme/StatusTip.uss.
    /// AbilityTipElement keeps one beside itself. Other popups (the Etching list, the campaign's hover text, the enemy
    /// inspect list) own one: Show what to pop up, and Beside what it goes next to.
    /// </summary>
    [UxmlElement]
    public partial class StatusTipStack : VisualElement
    {
        public const float Gap = 6f, Margin = 4f;

        private readonly List<string> shown = new List<string>();
        private VisualElement anchor;
        private Vector2 at;
        private bool placed;

        public StatusTipStack()
        {
            AddToClassList("status-tips");
            AddToClassList("hidden");
            pickingMode = PickingMode.Ignore;
            RegisterCallback<GeometryChangedEvent>(_ => Place());
            // What it is beside can move without it being laid out again (its popup's container is placed): keep up.
            schedule.Execute(Place).Every(16);
        }

        /// <summary>Whether it has popups up.</summary>
        public bool Showing { get { return shown.Count > 0; } }

        /// <summary>Show a popup for each of 'ids' (null or none: hide). The same list again changes nothing.</summary>
        public void Show(IList<string> ids)
        {
            int n = ids != null ? ids.Count : 0;
            bool same = n == shown.Count;
            for (int i = 0; same && i < n; i++) same = ids[i] == shown[i];
            if (same) return;
            shown.Clear();
            if (ids != null) shown.AddRange(ids);
            Clear();
            EnableInClassList("hidden", n == 0);
            if (n == 0) return;
            foreach (var id in shown) Add(Card(id));
            placed = false;
            style.visibility = Visibility.Hidden;   // until it has a size and is placed
        }

        /// <summary>Keep it beside 'e' (null: nowhere): to its right, or its left when the right has no room. Its top is
        /// level with e's, moved up if it would run off the bottom. It follows e as e (or anything holding it) moves.</summary>
        public void Beside(VisualElement e)
        {
            if (e == anchor) return;
            anchor = e;
            Place();
        }

        private void Place()
        {
            if (shown.Count == 0 || panel == null || parent == null || anchor == null || anchor.panel != panel) return;
            var a = anchor.worldBound;
            if (float.IsNaN(a.width) || a.width <= 0f) return;
            float w = resolvedStyle.width, h = resolvedStyle.height;
            if (float.IsNaN(w) || float.IsNaN(h) || w <= 0f || h <= 0f) return;   // not laid out yet
            var screen = panel.visualTree.worldBound;
            float x = a.xMax + Gap;
            if (x + w > screen.xMax - Margin) x = a.xMin - Gap - w;
            if (x < screen.xMin + Margin) x = Mathf.Max(screen.xMin + Margin, screen.xMax - Margin - w);
            float y = Mathf.Clamp(a.yMin,screen.yMin + Margin, Mathf.Max(screen.yMin + Margin, screen.yMax - Margin - h));
            var local = parent.WorldToLocal(new Vector2(x, y));
            // Only a real move sets it again (placing it fires GeometryChanged, which places it again).
            if (!placed || Mathf.Abs(at.x - local.x) > 0.5f || Mathf.Abs(at.y - local.y) > 0.5f)
            {
                at = local;
                style.left = local.x;
                style.top = local.y;
            }
            if (!placed) { placed = true; style.visibility = StyleKeyword.Null; }
        }

        private static VisualElement Card(string id)
        {
            var card = new VisualElement { pickingMode = PickingMode.Ignore };
            card.AddToClassList("status-tip");
            var color = StatusRichText.ColorOf(id);
            card.style.borderLeftColor = color;   // the status's own colour
            var title = new Label(StatusDisplay.NameOf(id).ToUpperInvariant()) { pickingMode = PickingMode.Ignore };
            title.AddToClassList("status-tip__title");
            title.style.color = color;
            card.Add(title);
            var body = new Label(StatusRichText.Format(StatusGlossary.Describe(id) ?? "")) { pickingMode = PickingMode.Ignore, enableRichText = true };
            body.AddToClassList("status-tip__body");
            card.Add(body);
            return card;
        }
    }
}
