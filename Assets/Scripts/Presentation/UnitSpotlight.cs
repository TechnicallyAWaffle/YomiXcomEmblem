using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A few units picked out and the rest of the field greyed out, for one frame (call it every frame it should show): the
    /// picked ones get a UnitHighlighter highlight in 'color', every other living unit is muted (UnitHighlighter.RequestMuted).
    /// A dodge (DodgeMoment: the dodger and its attacker) and a prediction (PredictionView: the units it involves) use it.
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
                else UnitHighlighter.RequestMuted(view);
            }
        }
    }
}
