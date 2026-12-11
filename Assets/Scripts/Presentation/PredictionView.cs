using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A prediction on screen (the order panel's hold-right-click preview: BattleSimulation.Predict): Focused View
    /// (FocusedView) keeps the units its order would touch bright and outlined (UnitSpotlight) while the rest of the battle
    /// darkens toward a vignette, and the branch plays on the battle's own
    /// views (PlaybackDirector.BeginBranch): from StartSpeed, speeding up toward PeakSpeed until the order's impact, then
    /// easing quickly (SettleSeconds) down to SlowSpeed for as long as it is held. Let go (End), the screen fades out and back
    /// in on the battle as it stands (PlaybackDirector.EndBranch).
    /// </summary>
    public class PredictionView : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            focus = s.Focus;
        }

        private FocusedView focus;

        public PlaybackDirector Director;
        [Tooltip("The clock's speed as the prediction starts...")]
        public float StartSpeed = 0.4f;
        [Tooltip("... speeding up to this by the moment of impact...")]
        public float PeakSpeed = 2.5f;
        [Tooltip("... then easing down to this after it, for as long as it is held.")]
        public float SlowSpeed = 0.1f;
        [Tooltip("Real seconds the ease down to Slow Speed takes after the impact.")]
        [Min(0.01f)] public float SettleSeconds = 0.25f;
        [Tooltip("How dark the vignette at the screen's edges gets while predicting (0..1).")]
        [Range(0f, 1f)] public float Dim = 0.8f;
        [Tooltip("Real seconds of each half of the fade back to the battle as it stands.")]
        [Min(0.01f)] public float FadeSeconds = 0.15f;
        public Color HighlightColor = new Color(1f, 0.85f, 0.4f, 1f);

        private enum State { Off, Playing, FadingOut, FadingIn }
        private State state;
        private Prediction prediction;
        private float speed, impactSeenAt = -1f, dim, blackout;

        /// <summary>Is a prediction showing (or fading back)?</summary>
        public bool Active { get { return state != State.Off; } }

        /// <summary>Show 'p' now, from the present.</summary>
        public void Begin(Prediction p)
        {
            if (p == null || Director == null || Director.InBranch) return;
            prediction = p;
            speed = StartSpeed;
            impactSeenAt = -1f;
            Director.BeginBranch(p.Branch.Timeline, p.EndsAt);
            Director.SpeedOverride = () => speed;
            state = State.Playing;
        }

        /// <summary>Let go: fade back to the battle as it stands.</summary>
        public void End() { if (state == State.Playing) state = State.FadingOut; }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            switch (state)
            {
                case State.Playing:
                {
                    dim = Mathf.MoveTowards(dim, 1f, dt / FadeSeconds);
                    float clock = Director.PlaybackClock, impact = prediction.ImpactAt;
                    if (impact > prediction.StartsAt && clock < impact - 1e-4f)
                    {
                        float k = Mathf.InverseLerp(prediction.StartsAt, impact, clock);
                        speed = Mathf.Lerp(StartSpeed, PeakSpeed, k * k);   // faster and faster toward the impact
                    }
                    else
                    {
                        if (impactSeenAt < 0f) impactSeenAt = Time.unscaledTime;
                        float t = Mathf.Clamp01((Time.unscaledTime - impactSeenAt) / SettleSeconds);
                        float from = impact > prediction.StartsAt ? PeakSpeed : 1f;
                        speed = Mathf.Lerp(from, SlowSpeed, t * (2f - t));   // quickly down, then held
                    }
                    break;
                }
                case State.FadingOut:
                    blackout = Mathf.MoveTowards(blackout, 1f, dt / FadeSeconds);
                    if (blackout >= 1f) { Director.EndBranch(); prediction = null; state = State.FadingIn; }
                    break;
                case State.FadingIn:
                    dim = 0f;
                    blackout = Mathf.MoveTowards(blackout, 0f, dt / FadeSeconds);
                    if (blackout <= 0f) state = State.Off;
                    break;
                default:
                    dim = Mathf.MoveTowards(dim, 0f, dt / FadeSeconds);
                    break;
            }
        }

        private void LateUpdate()
        {
            if (state == State.Playing && prediction != null) UnitSpotlight.Show(Director, prediction.Involved, HighlightColor);
            if (focus == null) return;
            if (prediction != null && dim > 0.001f) focus.Show(this, Director, prediction.Involved, dim);
            else focus.Release(this);
        }

        private void OnDisable()
        {
            if (focus != null) focus.Release(this);
            if (Director != null && Director.InBranch) Director.EndBranch();
            state = State.Off; prediction = null; blackout = 0f;
        }

        private void OnGUI()
        {
            if (UiModal.Open) return;   // a UI Toolkit screen (Controls...) is up over the battle
            if (Event.current.type != UnityEngine.EventType.Repaint || (dim <= 0.001f && blackout <= 0.001f)) return;
            GUI.depth = 10;   // under the HUD and the orders panel
            var screen = new Rect(0f, 0f, Screen.width, Screen.height);
            var old = GUI.color;
            if (dim > 0.001f)
            {
                GUI.color = new Color(1f, 1f, 1f, Dim * dim);   // the battle itself is darkened by Focused View; this is its edges
                GUI.DrawTexture(screen, TacticalView.Vignette(), ScaleMode.StretchToFill);
            }
            if (blackout > 0.001f)
            {
                GUI.color = new Color(0f, 0f, 0f, blackout);
                GUI.DrawTexture(screen, Texture2D.whiteTexture);
            }
            GUI.color = old;
        }
    }
}
