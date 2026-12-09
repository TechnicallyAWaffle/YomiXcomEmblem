using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>What aiming at a unit would do (PlayerOrdersUI fills it, TargetPopup draws it).</summary>
    public class TargetPreview
    {
        /// <summary>The target and ability it is about: the ring fills again when this changes.</summary>
        public string Key;
        public string Name;
        /// <summary>The chance it lands (0..1); null for an ability that doesn't roll to hit, or a target it can't be used on.</summary>
        public float? Chance;
        /// <summary>What makes up the chance: a name and its value each.</summary>
        public readonly List<KeyValuePair<string, string>> Stats = new List<KeyValuePair<string, string>>();
        /// <summary>One more line: high ground, or why it can't be used.</summary>
        public string Note;

        public void Stat(string label, float share) { Stats.Add(new KeyValuePair<string, string>(label, Mathf.RoundToInt(share * 100f) + "%")); }
    }

    /// <summary>The popup by the cursor while aiming at a unit: the chance to land as a ring (HitRing), and beside it the
    /// target's name and what makes the chance up. Styled in Assets/UI/Orders/Orders.uss.</summary>
    [UxmlElement]
    public partial class TargetPopup : VisualElement
    {
        private readonly HitRing ring;
        private readonly Label title, note;
        private readonly VisualElement stats;
        private readonly List<VisualElement> rows = new List<VisualElement>();
        private string shownKey;

        public TargetPopup()
        {
            AddToClassList("target-popup");
            pickingMode = PickingMode.Ignore;
            ring = new HitRing();
            Add(ring);
            var words = new VisualElement { pickingMode = PickingMode.Ignore };
            words.AddToClassList("target-popup__words");
            Add(words);
            title = Text("target-popup__name", words);
            stats = new VisualElement { pickingMode = PickingMode.Ignore };
            words.Add(stats);
            note = Text("target-popup__note", words);
        }

        private static Label Text(string cls, VisualElement into)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            into.Add(l);
            return l;
        }

        /// <summary>Show 'p' (null hides it), every frame.</summary>
        public void Show(TargetPreview p)
        {
            UiSpace.Show(this, p != null);
            if (p == null) { shownKey = null; return; }
            UiSpace.Show(ring, p.Chance.HasValue);
            if (p.Chance.HasValue) ring.Show(p.Chance.Value, p.Key != shownKey);
            shownKey = p.Chance.HasValue ? p.Key : null;

            title.text = p.Name;
            while (rows.Count < p.Stats.Count)
            {
                var row = new VisualElement { pickingMode = PickingMode.Ignore };
                row.AddToClassList("target-popup__stat");
                Text("target-popup__stat-label", row);
                Text("target-popup__stat-value", row);
                stats.Add(row);
                rows.Add(row);
            }
            for (int i = 0; i < rows.Count; i++)
            {
                UiSpace.Show(rows[i], i < p.Stats.Count);
                if (i >= p.Stats.Count) continue;
                ((Label)rows[i][0]).text = p.Stats[i].Key;
                ((Label)rows[i][1]).text = p.Stats[i].Value;
            }
            UiSpace.Show(note, !string.IsNullOrEmpty(p.Note));
            note.text = p.Note ?? "";
        }
    }
}
