using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A few units outlined, for one frame (call it every frame it should show): each gets a UnitHighlighter highlight in
    /// 'color'. The rest of the battle is darkened by Focused View (FocusedView), which the caller claims alongside: a
    /// prediction (PredictionView: the units it involves).
    /// </summary>
    public static class UnitSpotlight
    {
        public static void Show(PlaybackDirector director, ICollection<string> unitIds, Color color)
        {
            if (director == null || director.Views == null || unitIds == null || unitIds.Count == 0) return;
            foreach (var view in director.Views)
            {
                if (view == null || view.IsDead) continue;
                if (unitIds.Contains(view.UnitId)) UnitHighlighter.Request(view, color);
            }
        }
    }
}
