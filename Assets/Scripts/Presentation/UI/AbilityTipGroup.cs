using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The popups that come up for one ability (the orders UI, the campaign screens): its own first, then those that go with it
    /// (its Diverged form, the abilities it casts or opens: TipContent.Group) in columns to its right, and beside them all a
    /// popup for each status any of them names (StatusTipStack), once each. While they are short (TipContent.More), a prompt
    /// under the ability's own names the key that opens them up (AbilityDetails).
    /// The owner calls Show, then Fit every frame until it is true, then sets its left and top (Size, KeepRoom).
    /// A popup taller than the room widens; a group still too big for it is scaled down.
    /// </summary>
    [UxmlElement]
    public partial class AbilityTipGroup : VisualElement
    {
        private const float Gap = 6f, StatusRoom = 280f + StatusTipStack.Gap + StatusTipStack.Margin, MinScale = 0.55f;

        private readonly VisualElement popups = new VisualElement { pickingMode = PickingMode.Ignore };
        private readonly List<AbilityTipElement> tips = new List<AbilityTipElement>();
        private readonly List<float> heights = new List<float>();
        private readonly StatusTipStack statuses = new StatusTipStack();
        private readonly VisualElement prompt = new VisualElement { pickingMode = PickingMode.Ignore };
        private readonly Label promptText = new Label { pickingMode = PickingMode.Ignore };
        private float promptHeight;
        private bool more;
        private int count, changedAt = -1;
        private bool fitted;
        private Vector2 fittedTo;

        public AbilityTipGroup()
        {
            AddToClassList("ability-tips");
            AddToClassList("hidden");
            pickingMode = PickingMode.Ignore;
            popups.AddToClassList("ability-tips__popups");
            prompt.AddToClassList("ability-tips__prompt");
            prompt.AddToClassList("hidden");
            prompt.Add(promptText);
            popups.Add(prompt);
            Add(popups);
            Add(statuses);
            statuses.Beside(popups);
        }

        /// <summary>Its size on screen, once Fit.</summary>
        public Vector2 Size { get; private set; }

        /// <summary>Show these popups (null or none: hide). The same ones again change nothing.</summary>
        public void Show(List<TipContent> content)
        {
            int n = content != null ? content.Count : 0;
            bool changed = n != count;
            while (tips.Count < n) { var t = new AbilityTipElement(); tips.Add(t); heights.Add(0f); popups.Add(t); }
            for (int i = 0; i < tips.Count; i++) if (tips[i].Show(i < n ? content[i] : null)) changed = true;
            count = n;
            bool wasMore = more;
            more = n > 0 && content.Exists(c => c.More);
            UiSpace.Show(prompt, more);
            if (more) promptText.text = AbilityDetails.Prompt;
            if (more != wasMore) changed = true;
            EnableInClassList("hidden", n == 0);
            statuses.Show(n == 0 ? null : content.Where(c => c.Statuses != null).SelectMany(c => c.Statuses).Distinct().ToList());
            if (changed) Relayout();
        }

        // Something changed size: unseen until it is laid out again and placed.
        private void Relayout()
        {
            fitted = false;
            changedAt = Time.frameCount;
            style.visibility = Visibility.Hidden;
        }

        /// <summary>Arrange the popups in 'room'. False: not laid out yet, ask again next frame.</summary>
        public bool Fit(Vector2 room)
        {
            if (more) AbilityDetails.NoteShown();
            if (count == 0 || changedAt == Time.frameCount) return false;
            bool same = fitted && fittedTo == room;
            for (int i = 0; i < count; i++)
            {
                float h = tips[i].resolvedStyle.height;
                if (float.IsNaN(h) || h <= 0f) return false;
                if (Mathf.Abs(h - heights[i]) <= UiSpace.Pixel(this) * 1.5f) continue;   // rounding (UiSpace.Snap)
                heights[i] = h;
                same = false;
            }
            float under = more ? prompt.resolvedStyle.height : 0f;
            if (float.IsNaN(under) || (more && under <= 0f)) return false;
            if (Mathf.Abs(under - promptHeight) > UiSpace.Pixel(this) * 1.5f) { promptHeight = under; same = false; }
            if (same) return true;

            float width = room.x - (count > 1 && statuses.Showing ? StatusRoom : 0f);
            // The ability alone in the first column; the others fill the next ones downwards.
            var column = new int[count];
            int columns = 1;
            float down = 0f, tallest = heights[0] + (more ? Gap + promptHeight : 0f);
            for (int i = 1; i < count; i++)
            {
                if (i == 1 || down + Gap + heights[i] > room.y) { columns++; down = heights[i]; }
                else down += Gap + heights[i];
                column[i] = columns - 1;
                tallest = Mathf.Max(tallest, down);
            }
            float widest = Mathf.Min(AbilityTipPanel.MaxWidth, (width - (columns - 1) * Gap) / columns);
            bool widened = false;
            for (int i = 0; i < count; i++) if (heights[i] > room.y && tips[i].Widen(widest)) widened = true;
            if (widened) { Relayout(); return false; }   // wider is shorter

            float x = 0f, y = 0f, columnWidth = 0f;
            for (int i = 0; i < count; i++)
            {
                if (i > 0 && column[i] != column[i - 1]) { x += columnWidth + Gap; y = 0f; columnWidth = 0f; }
                tips[i].style.left = x;
                tips[i].style.top = y;
                y += heights[i] + Gap;
                columnWidth = Mathf.Max(columnWidth, tips[i].Width);
            }
            prompt.style.top = heights[0] + Gap;
            prompt.style.width = tips[0].Width;
            var full = new Vector2(x + columnWidth, tallest);
            float scale = count == 1 ? 1f : Mathf.Clamp(Mathf.Min(width / full.x, room.y / full.y), MinScale, 1f);
            popups.style.width = full.x;
            popups.style.height = full.y;
            popups.style.scale = new Scale(new Vector2(scale, scale));
            Size = full * scale;
            fitted = true;
            fittedTo = room;
            style.visibility = StyleKeyword.Null;
            return true;
        }

        /// <summary>'x', moved so the statuses' popups have room on one side of a wide group ('screen': the panel's width).</summary>
        public float KeepRoom(float x, float screen)
        {
            if (!statuses.Showing || x >= StatusRoom || x + Size.x + StatusRoom <= screen) return x;
            return Mathf.Max(4f, screen - StatusRoom - Size.x);
        }
    }
}
