using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// One status effect, the same wherever the battle shows it (over the units, in the unit list, in the hover details): its
    /// name in capitals in its own colour, its stacks, the time left, and a bar in that colour draining with it (full while it
    /// is untimed). Its look is USS (Assets/UI/Theme/StatusList.uss); what it says is UnitHudModel.ShownStatus.
    /// </summary>
    public class StatusBar : VisualElement
    {
        private readonly Label title, time, note;
        private readonly HudBar bar;

        public StatusBar()
        {
            AddToClassList("status-bar");
            pickingMode = PickingMode.Ignore;
            var head = new VisualElement { pickingMode = PickingMode.Ignore };
            head.AddToClassList("status-bar__head");
            Add(head);
            title = Text(head, "status-bar__name");
            time = Text(head, "status-bar__time");
            bar = new HudBar();
            bar.AddToClassList("status-bar__bar");
            Add(bar);
            note = Text(this, "status-bar__note");
        }

        private static Label Text(VisualElement into, string cls)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            into.Add(l);
            return l;
        }

        /// <summary>Show 's', with 'about' (what it does) under it when there is any.</summary>
        public void Show(UnitHudModel.ShownStatus s, string about)
        {
            title.text = s.Stacks > 1 ? GameText.Format("hud.status.stacks", "{0} x{1}", s.Name, s.Stacks) : s.Name;
            title.style.color = s.Color;
            time.text = s.Timed ? GameText.Format("hud.status.time", "{0:0.0}s", s.Left) : "";
            bar.FillColor(s.Color);
            bar.Fill(s.Fill);
            UiSpace.Show(note, !string.IsNullOrEmpty(about));
            note.text = about ?? "";
        }
    }

    /// <summary>A unit's status effects, a StatusBar each, top to bottom; hidden while it has none.</summary>
    [UxmlElement]
    public partial class StatusList : VisualElement
    {
        private readonly List<StatusBar> bars = new List<StatusBar>();
        private readonly List<UnitHudModel.ShownStatus> shown = new List<UnitHudModel.ShownStatus>();

        public StatusList()
        {
            AddToClassList("status-list");
            pickingMode = PickingMode.Ignore;
        }

        /// <summary>Show 'r''s as of 'clock' (the playback clock); 'about': what each one does, by id (null: left out).</summary>
        public int Show(UnitHudModel.UnitReadout r, float clock, System.Func<string, string> about = null)
        {
            UnitHudModel.StatusesOf(r, clock, shown);
            while (bars.Count < shown.Count) { var b = new StatusBar(); Add(b); bars.Add(b); }
            for (int i = 0; i < bars.Count; i++)
            {
                UiSpace.Show(bars[i], i < shown.Count);
                if (i < shown.Count) bars[i].Show(shown[i], about != null ? about(shown[i].Id) : null);
            }
            UiSpace.Show(this, shown.Count > 0);
            return shown.Count;
        }
    }
}
