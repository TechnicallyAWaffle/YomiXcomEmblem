using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A unit's status effects as small icons side by side (over its head): each its own picture (StatusCatalog's Icon), or
    /// the placeholder in its colour until it has one. Its look, the placeholder included, is USS
    /// (Assets/UI/Theme/StatusIcons.uss); which statuses is UnitHudModel.StatusesOf, as for StatusList, which spells them out.
    /// </summary>
    [UxmlElement]
    public partial class StatusIcons : VisualElement
    {
        private readonly List<VisualElement> icons = new List<VisualElement>();
        private readonly List<string> ids = new List<string>();   // what icons[i] shows
        private readonly List<UnitHudModel.ShownStatus> shown = new List<UnitHudModel.ShownStatus>();

        public StatusIcons()
        {
            AddToClassList("status-icons");
            pickingMode = PickingMode.Ignore;
        }

        /// <summary>Show 'r''s as of 'clock' (the playback clock).</summary>
        public void Show(UnitHudModel.UnitReadout r, float clock)
        {
            UnitHudModel.StatusesOf(r, clock, shown);
            while (icons.Count < shown.Count)
            {
                var made = new VisualElement { pickingMode = PickingMode.Ignore };
                made.AddToClassList("status-icon");
                Add(made);
                icons.Add(made);
                ids.Add(null);
            }
            for (int i = 0; i < icons.Count; i++)
            {
                UiSpace.Show(icons[i], i < shown.Count);
                if (i >= shown.Count || ids[i] == shown[i].Id) continue;
                ids[i] = shown[i].Id;
                var own = StatusDisplay.IconOf(shown[i].Id);
                icons[i].style.backgroundImage = own != null ? Background.FromTexture2D(own) : new StyleBackground(StyleKeyword.Null);
                icons[i].style.unityBackgroundImageTintColor = own != null ? Color.white : shown[i].Color;
            }
            UiSpace.Show(this, shown.Count > 0);
        }
    }
}
