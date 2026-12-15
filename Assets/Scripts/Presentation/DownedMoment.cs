using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A unit going DOWN or being UNRAVELED, as the player sees it in live play. The battle is simulated ahead of what is shown, so a killing blow
    /// is known before it plays: LeadSeconds of battle time before it, the camera glides onto the unit about to fall, Focused
    /// View (FocusedView) keeps it and whoever dealt the blow bright while the rest of the battle darkens, and the clock slows
    /// toward SlowSpeed (PlaybackDirector.MomentScale) as the blow lands. It holds there HoldSeconds of real time, then eases
    /// back (EaseSeconds). Units falling close together share one moment. Not in a replay (its cinematic camera films those
    /// moments itself) or under a prediction.
    /// </summary>
    public class DownedMoment : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            rig = s.CameraRig;
            focus = s.Focus;
        }

        public PlaybackDirector Director;

        [Tooltip("Battle seconds before the blow the moment begins: the camera glides over and time starts to slow.")]
        [Min(0.05f)] public float LeadSeconds = 0.3f;
        [Tooltip("The clock's speed at the blow, as a share of normal (0..1).")]
        [Range(0.02f, 1f)] public float SlowSpeed = 0.15f;
        [Tooltip("Real seconds the moment holds after the blow, slowed and in Focused View.")]
        [Min(0f)] public float HoldSeconds = 0.12f;
        [Tooltip("Real seconds it takes to ease back to normal speed and brightness.")]
        [Min(0.01f)] public float EaseSeconds = 0.18f;

        private TacticsCamera rig;
        private FocusedView focus;

        private readonly HashSet<string> units = new HashSet<string>();
        private TacticsGame.Core.BattleTimeline scanned;   // the timeline looked ahead in, and how far
        private int scanFrom;
        private PlaybackDirector listening;
        private bool active;           // a blow coming, or being held
        private float blowAt;          // battle time of the (last) blow in the moment
        private float heldSince = -1f; // real time the blow played (-1: not yet)
        private float k;               // 0..1: how far in the moment is (darkness and slowdown)

        private void OnDisable()
        {
            if (listening != null) listening.OnPlaybackReset -= Rewound;
            listening = null;
            Stop();
            k = 0f;
            if (Director != null) Director.SetMomentScale(this, 1f);
        }

        private void Rewound() { Stop(); scanFrom = 0; }   // playback went back to the start

        private void Stop()
        {
            active = false;
            heldSince = -1f;
            units.Clear();
            if (focus != null) focus.Release(this);
        }

        private void Update()
        {
            var d = Director;
            if (d != listening)
            {
                if (listening != null) listening.OnPlaybackReset -= Rewound;
                listening = d;
                if (listening != null) listening.OnPlaybackReset += Rewound;
            }
            if (d == null || d.Timeline == null || d.IsReplay || d.InBranch)
            {
                Stop();
                k = 0f;
                if (d != null) d.SetMomentScale(this, 1f);
                scanned = null;   // look again from where playback stands once back in live play
                return;
            }
            LookAhead(d);

            if (active)
            {
                if (heldSince < 0f && d.PlaybackClock >= blowAt - 1e-4f) heldSince = Time.unscaledTime;
                float toward = heldSince >= 0f ? 1f : 1f - Mathf.Clamp01((blowAt - d.PlaybackClock) / LeadSeconds);
                k = Mathf.Max(k, toward);
                if (heldSince >= 0f && Time.unscaledTime - heldSince >= HoldSeconds) active = false;
            }
            else k = Mathf.MoveTowards(k, 0f, Time.unscaledDeltaTime / EaseSeconds);

            float eased = Mathf.SmoothStep(0f, 1f, k);
            d.SetMomentScale(this, Mathf.Lerp(1f, SlowSpeed, eased));
            if (focus == null) return;
            if (k <= 0f) { units.Clear(); focus.Release(this); }
            else focus.Show(this, d, units, eased);
        }

        /// <summary>Deaths and Unravels due within LeadSeconds of the clock that have not been seen yet: they start (or join) the moment.</summary>
        private void LookAhead(PlaybackDirector d)
        {
            if (scanned != d.Timeline) { scanned = d.Timeline; scanFrom = d.NextEventIndex; }
            scanFrom = Mathf.Max(scanFrom, d.NextEventIndex);
            var events = d.Timeline.Events;
            float horizon = d.PlaybackClock + LeadSeconds;
            while (scanFrom < events.Count && events[scanFrom].SimTime <= horizon)
            {
                var e = events[scanFrom++];
                bool falls = e.Type == TacticsGame.Core.EventType.Death || e.Type == TacticsGame.Core.EventType.Unravel;   // DOWNED or UNRAVELED
                if (!falls || e.TargetId == null) continue;
                if (!active)
                {
                    // A new moment (a fading one gives way): the camera goes to the unit about to fall.
                    units.Clear();
                    active = true;
                    blowAt = e.SimTime;
                    var view = d.FindView(e.TargetId);
                    if (view != null && rig != null) rig.FocusOn(view.transform.position, false);
                }
                heldSince = e.SimTime > blowAt + 1e-4f ? -1f : heldSince;   // a later fall in the same moment holds on till it lands
                blowAt = Mathf.Max(blowAt, e.SimTime);
                units.Add(e.TargetId);
                if (e.ActorId != null && e.ActorId != e.TargetId) units.Add(e.ActorId);
            }
        }
    }
}
