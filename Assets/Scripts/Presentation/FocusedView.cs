using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Focused View: the battle darkened all but a few units, which stay as bright as ever (SceneDim: a sheet in the scene, so
    /// the interface stays clear). One look, shared by everything that picks units out: an enemy looked at (EnemyInspector), a
    /// dodge (DodgeMoment: the dodger and its attacker), a prediction (PredictionView: the units its order touches), a unit
    /// going down (DownedMoment: it and whoever dealt the blow).
    /// Each of them holds a claim (Show, every frame it changes or each frame, as is easier) with its units and how far in it
    /// is (0..1); the view shows every claimed unit bright, as dark as the strongest claim. Release (or a strength of 0) ends a
    /// claim. A service on BattleServices (BattleServices.Focus); BattleScene gives it the camera.
    /// </summary>
    public class FocusedView
    {
        /// <summary>The camera the darkening is drawn for (set by BattleScene).</summary>
        public Camera Camera;
        /// <summary>How dark the battle around the picked units gets at full strength (0..1).</summary>
        public float Darkness = 0.78f;

        private class Claim { public readonly HashSet<UnitView> Views = new HashSet<UnitView>(); public float Strength; }

        private readonly Dictionary<object, Claim> claims = new Dictionary<object, Claim>();
        private readonly SceneDim dim = new SceneDim();
        private readonly HashSet<UnitView> spared = new HashSet<UnitView>();
        private readonly HashSet<UnitView> scratch = new HashSet<UnitView>();

        /// <summary>Is anything picked out now?</summary>
        public bool On { get { return claims.Count > 0; } }

        /// <summary>'owner''s claim: these units bright, at 'strength' (0..1; 0 ends the claim).</summary>
        public void Show(object owner, IEnumerable<UnitView> views, float strength)
        {
            if (owner == null) return;
            if (strength <= 0.001f || views == null) { Release(owner); return; }
            Claim c;
            if (!claims.TryGetValue(owner, out c)) claims[owner] = c = new Claim();
            c.Views.Clear();
            foreach (var v in views) if (v != null) c.Views.Add(v);
            c.Strength = Mathf.Clamp01(strength);
            Apply();
        }

        /// <summary>'owner''s claim by unit id (the views 'director' has for them).</summary>
        public void Show(object owner, PlaybackDirector director, IEnumerable<string> unitIds, float strength)
        {
            if (director == null || unitIds == null) { Release(owner); return; }
            var views = new List<UnitView>();
            foreach (var id in unitIds) { var v = id != null ? director.FindView(id) : null; if (v != null) views.Add(v); }
            Show(owner, views, strength);
        }

        public void Release(object owner)
        {
            if (owner != null && claims.Remove(owner)) Apply();
        }

        /// <summary>Every claim ended and what was made let go of (the battle scene going away).</summary>
        public void Clear()
        {
            claims.Clear();
            spared.Clear();
            dim.Clear();
        }

        private void Apply()
        {
            scratch.Clear();
            float strongest = 0f;
            foreach (var c in claims.Values)
            {
                strongest = Mathf.Max(strongest, c.Strength);
                foreach (var v in c.Views) if (v != null) scratch.Add(v);
            }
            if (!scratch.SetEquals(spared))
            {
                spared.Clear();
                spared.UnionWith(scratch);
                dim.Spare(spared);
            }
            dim.Set(Camera, Darkness * Mathf.SmoothStep(0f, 1f, strongest));
        }
    }
}
