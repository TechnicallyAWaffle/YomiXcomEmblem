using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A dodge, as the player sees it: while the stretch playing ends in a unit's dodge (BattleController.DodgingUnitId, the
    /// clock easing to its stop: PlaybackDirector.PlayUntil with ease seconds) and while that dodge is being ordered, the
    /// screen darkens toward the edges and the camera glides onto the dodger, over whom "Dodge!" comes up once it is there. The edge darkening follows the slowdown in and
    /// fades out once the dodge is ordered. It is part of the HUD (BattleHUD.Darken), under its bars.
    /// Every dodge, the squad's or anyone's, also shows in Focused View (FocusedView): the dodger and the attacker it dodged
    /// stay bright while the rest of the battle darkens: while a dodge is being ordered, and for
    /// SpotlightSeconds of real time after any Dodge.
    /// </summary>
    public class DodgeMoment : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Controller = s.Controller;
            rig = s.CameraRig;
            hud = s.Hud;
            focus = s.Focus;
            vfx = s.Vfx;
        }

        public BattleController Controller;

        [Tooltip("How dark the vignette at the edges gets at the full moment (0..1).")]
        [Range(0f, 1f)] public float EdgeDark = 0.85f;
        [Tooltip("Real seconds the darkening takes to fade out after the dodge is ordered.")]
        [Min(0.01f)] public float FadeOutSeconds = 0.3f;

        [Tooltip("Real seconds a dodge (any unit's) keeps the dodger and its attacker in Focused View (the last FadeOutSeconds of it fading).")]
        [Min(0f)] public float SpotlightSeconds = 0.9f;

        private readonly HashSet<string> spotlit = new HashSet<string>();
        private float spotlightUntil = -1f;
        private PlaybackDirector listening;

        private float strength;     // 0..1, what is drawn
        private string focusedOn;   // the dodger the camera was sent to (once per dodge)
        private TacticsCamera rig;
        private BattleHUD hud;
        private FocusedView focus;
        private CombatVfx vfx;
        private string toTell;      // the dodger whose "Dodge!" is still to come up, once the camera is on it

        private void OnDisable()
        {
            if (listening != null) listening.OnEventDispatched -= OnEvent;
            listening = null;
            if (focus != null) focus.Release(this);
        }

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
            if (director == null || UiDeclutter.On) { if (focus != null) focus.Release(this); return; }
            // A dodge being ordered: its dodger and attacker, for as long as it takes.
            string dodger = Controller.DodgingUnitId;
            if (dodger != null)
            {
                var ids = new HashSet<string> { dodger };
                if (Controller.DodgeAttackerId != null) ids.Add(Controller.DodgeAttackerId);
                if (focus != null) focus.Show(this, director, ids, Mathf.Max(strength, 0.05f));
                return;
            }
            float left = spotlightUntil - Time.unscaledTime;
            if (focus != null) focus.Show(this, director, spotlit, left > 0f ? Mathf.Clamp01(left / FadeOutSeconds) : 0f);
        }

        private void Update()
        {
            Follow();
            if (hud != null) hud.Darken(this, 0f, EdgeDark * strength);   // behind the HUD: bars (a windup's too) and buttons stay clear; Focused View darkens the battle
        }

        /// <summary>"Dodge!" over the dodger, fading as it rises.</summary>
        private void Tell()
        {
            if (toTell != null && vfx != null) vfx.TellDodge(toTell);
            toTell = null;
        }

        private void Follow()
        {
            string id = Controller != null ? Controller.DodgingUnitId : null;
            var director = Controller != null ? Controller.Director : null;
            if (id == null || director == null)
            {
                focusedOn = null;
                Tell();
                strength = Mathf.MoveTowards(strength, 0f, Time.unscaledDeltaTime / FadeOutSeconds);
                return;
            }
            // In with the slowdown (it is already full if the stop came at once), so the moment builds as time does.
            strength = Mathf.Max(strength, director.ReachedTarget ? 1f : Mathf.SmoothStep(0f, 1f, director.EaseProgress));
            if (toTell != null && director.ReachedTarget && (rig == null || !rig.Gliding)) Tell();
            if (focusedOn == id) return;
            var view = director.FindView(id);
            if (view == null) return;
            if (rig != null) rig.FocusOn(view.transform.position, false);
            focusedOn = id;
            toTell = id;
            if (vfx != null) vfx.DodgeToldBy(id);
        }
    }
}
