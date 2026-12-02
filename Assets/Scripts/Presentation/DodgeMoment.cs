using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A dodge, as the player sees it: while the stretch playing ends in a unit's dodge (BattleController.DodgingUnitId, the
    /// clock easing to its stop: PlaybackDirector.PlayUntil with ease seconds) and while that dodge is being ordered, the
    /// screen darkens toward the edges and the camera glides onto the dodger. The darkening follows the slowdown in and
    /// fades out once the dodge is ordered. Drawn under the HUD and the orders panel, so bars and buttons stay clear.
    /// Every dodge, the squad's or anyone's, also picks out the dodger and the attacker it dodged while the other units are
    /// greyed out (UnitSpotlight): while a dodge is being ordered, and for SpotlightSeconds of real time after any Dodge.
    /// </summary>
    public class DodgeMoment : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            rig = s.CameraRig;
        }

        public BattleController Controller;

        [Tooltip("How dark the whole screen gets at the full moment (0..1).")]
        [Range(0f, 1f)] public float Dim = 0.35f;
        [Tooltip("How dark the vignette at the edges gets at the full moment (0..1).")]
        [Range(0f, 1f)] public float EdgeDark = 0.85f;
        [Tooltip("Real seconds the darkening takes to fade out after the dodge is ordered.")]
        [Min(0.01f)] public float FadeOutSeconds = 0.3f;

        [Tooltip("Real seconds a dodge (any unit's) keeps the dodger and its attacker picked out, the rest greyed out.")]
        [Min(0f)] public float SpotlightSeconds = 0.9f;
        public Color SpotlightColor = new Color(0.4f, 1f, 0.95f, 1f);

        private readonly HashSet<string> spotlit = new HashSet<string>();
        private float spotlightUntil = -1f;
        private PlaybackDirector listening;

        private float strength;     // 0..1, what is drawn
        private string focusedOn;   // the dodger the camera was sent to (once per dodge)
        private TacticsCamera rig;

        private void OnDisable() { if (listening != null) listening.OnEventDispatched -= OnEvent; listening = null; }

        /// <summary>A dodge played out: its dodger and attacker are picked out for SpotlightSeconds.</summary>
        private void OnEvent(TacticsGame.Core.TimelineEvent e)
        {
            if (e.Type != TacticsGame.Core.EventType.Dodge || e.TargetId == null) return;
            if (Time.unscaledTime > spotlightUntil) spotlit.Clear();
            spotlit.Add(e.TargetId);
            if (e.ActorId != null) spotlit.Add(e.ActorId);
            spotlightUntil = Time.unscaledTime + SpotlightSeconds;
        }

        private void LateUpdate()
        {
            var director = Controller != null ? Controller.Director : null;
            if (director != listening)
            {
                if (listening != null) listening.OnEventDispatched -= OnEvent;
                listening = director;
                if (listening != null) listening.OnEventDispatched += OnEvent;
            }
            if (director == null || UiDeclutter.On) return;
            // A dodge being ordered: its dodger and attacker, for as long as it takes.
            string dodger = Controller.DodgingUnitId;
            if (dodger != null)
            {
                var ids = new HashSet<string> { dodger };
                if (Controller.DodgeAttackerId != null) ids.Add(Controller.DodgeAttackerId);
                UnitSpotlight.Show(director, ids, SpotlightColor);
                return;
            }
            if (Time.unscaledTime <= spotlightUntil) UnitSpotlight.Show(director, spotlit, SpotlightColor);
        }

        private void Update()
        {
            string id = Controller != null ? Controller.DodgingUnitId : null;
            var director = Controller != null ? Controller.Director : null;
            if (id == null || director == null)
            {
                focusedOn = null;
                strength = Mathf.MoveTowards(strength, 0f, Time.unscaledDeltaTime / FadeOutSeconds);
                return;
            }
            // In with the slowdown (it is already full if the stop came at once), so the moment builds as time does.
            strength = Mathf.Max(strength, director.ReachedTarget ? 1f : Mathf.SmoothStep(0f, 1f, director.EaseProgress));
            if (focusedOn == id) return;
            var view = director.FindView(id);
            if (view == null) return;
            if (rig != null) rig.FocusOn(view.transform.position, false);
            focusedOn = id;
        }

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            if (strength <= 0.001f || Event.current.type != EventType.Repaint || UiDeclutter.On) return;
            GUI.depth = 10;   // behind the HUD and the orders panel
            var screen = new Rect(0f, 0f, Screen.width, Screen.height);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0.02f, Dim * strength);
            GUI.DrawTexture(screen, Texture2D.whiteTexture);
            GUI.color = new Color(1f, 1f, 1f, EdgeDark * strength);
            GUI.DrawTexture(screen, TacticalView.Vignette(), ScaleMode.StretchToFill);
            GUI.color = old;
        }
    }
}
