using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// How the Martyr gives itself away (MartyrRules, read from the timeline): the space around it bends and black particles
    /// stream out of it from then until it dies, and the battle darkens around it (FocusedView) until PURPOSE begins.
    /// In live play the camera goes to it too (ShowcaseCamera): briefly as it reveals itself, the battle going on; killed
    /// before its time, the clock stops for CollapseSeconds while it twitches. A replay has neither.
    /// </summary>
    [DefaultExecutionOrder(-50)]   // the twitch comes off again before the unit's view moves it
    public class MartyrLook : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s)
        {
            Director = s.Director;
            showcase = s.Showcase;
            focus = s.Focus;
            cam = s.Camera;
        }

        public PlaybackDirector Director;

        [Header("The camera (live play)")]
        [Tooltip("Real seconds the camera takes to get to it, holds on it, and takes to go back, as it reveals itself.")]
        [Min(0.01f)] public float RevealPanSeconds = 0.4f;
        [Min(0f)] public float RevealHoldSeconds = 1.2f;
        [Min(0.01f)] public float RevealReturnSeconds = 0.5f;
        [Tooltip("The camera's distance from it then.")]
        public float RevealDistance = 7f;
        [Tooltip("Killed: real seconds the battle stands still around it before PURPOSE begins, the camera's way there included.")]
        [Min(0.1f)] public float CollapseSeconds = 2f;
        [Min(0.01f)] public float CollapsePanSeconds = 0.35f;
        public float CollapseDistance = 4f;
        [Tooltip("The twitch: how far (metres) and how much (degrees) its body jerks, and how often a second.")]
        public float TwitchMetres = 0.06f;
        public float TwitchDegrees = 7f;
        public float TwitchesPerSecond = 18f;

        [Header("Around it")]
        [Range(0f, 1f)] public float Darkness = 0.7f;
        [Min(0.01f)] public float FadeSeconds = 0.4f;
        [Tooltip("Black particles a second.")]
        public float ParticleRate = 70f;
        [Tooltip("How wide the bent space around it is (metres), and how strongly it bends.")]
        public float WarpRadius = 2.6f;
        [Range(0f, 1f)] public float WarpStrength = 0.45f;

        private static readonly Color Smoke = new Color(0.03f, 0.01f, 0.05f, 0.9f), Edge = new Color(0.35f, 0.12f, 0.5f, 1f);

        private ShowcaseCamera showcase;
        private FocusedView focus;
        private Camera cam;
        private PlaybackDirector listening;

        private string martyrId;       // whoever has given itself away (null: nobody yet, or dead)
        private float knownAt, castAt; // battle time it did, and PURPOSE began (-1: not yet)
        private int scanned;
        private float lastClock;
        private float dark;
        private float frozenUntil = -1f;   // real time its collapse ends

        private VfxKit kit;
        private ParticleSystem smoke, shards;
        private float owed;
        private Material lens;
        private Mesh quad;
        private MaterialPropertyBlock block;

        private bool Frozen { get { return Time.unscaledTime < frozenUntil; } }

        private void OnDisable() { Listen(null); Forget(); }

        private void OnDestroy()
        {
            if (lens != null) Destroy(lens);
            if (quad != null) Destroy(quad);
        }

        private void Listen(PlaybackDirector d)
        {
            if (listening == d) return;
            if (listening != null) listening.OnEventDispatched -= OnEvent;
            listening = d;
            if (listening != null) listening.OnEventDispatched += OnEvent;
        }

        /// <summary>The camera's part, in live play going forward (ShowcaseCamera.Film: nothing otherwise).</summary>
        private void OnEvent(TimelineEvent e)
        {
            if (e.Type != EventType.AbilityFx || showcase == null) return;
            string kind = ((FxInfo)e.Payload).Kind;
            if (kind == MartyrRules.RevealFx) showcase.Film(e.ActorId, RevealPanSeconds, RevealHoldSeconds, RevealReturnSeconds, RevealDistance, false);
            else if (kind == MartyrRules.CollapseFx && showcase.Film(e.ActorId, CollapsePanSeconds, CollapseSeconds - CollapsePanSeconds, RevealReturnSeconds, CollapseDistance, true))
                frozenUntil = Time.unscaledTime + CollapseSeconds;
        }

        private void Update()
        {
            Untwitch();
            Listen(Director);
            Read();
            var view = martyrId != null ? Director.FindView(martyrId) : null;
            bool on = view != null && !view.IsDead;
            Darken(view, on && (castAt < 0f || Frozen));
            if (on) Stream(view);
            if (on && !TacticalView.On) Warp(view);
        }

        private void LateUpdate()
        {
            if (Frozen && martyrId != null) Twitch(Director.FindView(martyrId));
        }

        /// <summary>Who it is as of the playback clock.</summary>
        private void Read()
        {
            var timeline = Director != null ? Director.Timeline : null;
            if (timeline == null) { Forget(); return; }
            float clock = Director.PlaybackClock;
            if (clock < lastClock - 1e-4f || scanned > timeline.Events.Count) Forget();   // scrubbed back or a new battle: read again
            lastClock = clock;
            for (; scanned < timeline.Events.Count; scanned++)
            {
                var e = timeline.Events[scanned];
                if (e.SimTime > clock + 1e-4f) break;
                if (e.Type == EventType.StatusApplied && (e.Payload as string) == MartyrRules.StatusId)
                {
                    if (martyrId != e.TargetId) { martyrId = e.TargetId; knownAt = e.SimTime; castAt = -1f; }
                }
                else if (martyrId == null) continue;
                else if (e.Type == EventType.Death && e.TargetId == martyrId) martyrId = null;
                else if (e.Type == EventType.ActionStarted && e.ActorId == martyrId && e.SimTime >= knownAt && castAt < 0f && IsPurpose(((ActionStartedInfo)e.Payload).ActionId)) castAt = e.SimTime;
            }
        }

        private bool IsPurpose(string actionId)
        {
            return Director.Timeline.InitialState.ExtraActions.Exists(a => a != null && a.Id == actionId && a.BehaviorId == PurposeBehavior.Id);
        }

        private void Forget()
        {
            martyrId = null; castAt = -1f; scanned = 0; lastClock = 0f; owed = 0f; frozenUntil = -1f; dark = 0f;
            if (focus != null) focus.Release(this);
            if (smoke != null) { smoke.Clear(); shards.Clear(); }
        }

        private void Darken(UnitView view, bool on)
        {
            dark = Mathf.MoveTowards(dark, on ? 1f : 0f, Time.unscaledDeltaTime / FadeSeconds);
            if (focus == null) return;
            if (dark <= 0f || view == null) focus.Release(this);
            else focus.Show(this, new[] { view }, dark * Darkness);
        }

        // ------------------------------------------------------------------ the twitch

        private readonly List<Transform> twitching = new List<Transform>();
        private Vector3 shift;
        private Quaternion turn = Quaternion.identity;
        private float nextTwitch;

        private void Twitch(UnitView view)
        {
            if (view == null) return;
            if (Time.unscaledTime >= nextTwitch)
            {
                nextTwitch = Time.unscaledTime + Random.Range(0.5f, 1.5f) / Mathf.Max(1f, TwitchesPerSecond);
                shift = Vector3.Scale(Random.insideUnitSphere, new Vector3(1f, 0.3f, 1f)) * TwitchMetres;
                turn = Quaternion.Euler(Random.insideUnitSphere * TwitchDegrees);
            }
            foreach (Transform t in view.transform)
            {
                twitching.Add(t);
                t.localPosition += shift;
                t.localRotation = turn * t.localRotation;
            }
        }

        private void Untwitch()
        {
            foreach (var t in twitching)
            {
                if (t == null) continue;
                t.localRotation = Quaternion.Inverse(turn) * t.localRotation;
                t.localPosition -= shift;
            }
            twitching.Clear();
        }

        // ------------------------------------------------------------------ around it

        /// <summary>Black particles pouring out of it, as Neurosis's do, in real time: the battle slows and stops around it.</summary>
        private void Stream(UnitView view)
        {
            if (kit == null)
            {
                kit = new VfxKit(transform);
                smoke = kit.System("MartyrSmoke", VfxKit.Tex.Puff, VfxKit.Mode.Paint, VfxKit.Shape.Billboard, -0.05f, 0.5f, 1.4f);
                shards = kit.System("MartyrShards", VfxKit.Tex.Shard, VfxKit.Mode.Ink, VfxKit.Shape.Stretched, 0f);
                foreach (var ps in new[] { smoke, shards })
                {
                    var mat = ps.GetComponent<ParticleSystemRenderer>().sharedMaterial;
                    if (mat != null) mat.renderQueue = SceneDim.OverQueue;   // black against the darkened battle, not under it
                    var main = ps.main; main.useUnscaledTime = true;
                }
            }
            owed += Mathf.Min(ParticleRate * Time.unscaledDeltaTime, 20f);
            Vector3 middle = view.transform.position + Vector3.up;
            for (; owed >= 1f; owed -= 1f)
            {
                Vector3 way = Random.onUnitSphere; way.y = way.y * 0.5f + 0.25f;
                Vector3 swirl = Vector3.Cross(Vector3.up, way) * 1.5f;
                VfxKit.Burst(smoke, middle + way * 0.35f, 1, Smoke, 0.4f, 0.8f, 1.3f, way * 2.8f + swirl);
                if (Random.value < 0.6f) VfxKit.Burst(shards, middle + way * 0.4f, 1, Edge, 0.6f, 0.26f, 0.6f, way * 4.5f + swirl);
            }
        }

        /// <summary>The picture behind it bent and pulsing (the Transcended Move's lens: Resources/VFX/RealityLens).</summary>
        private void Warp(UnitView view)
        {
            if (cam == null) return;
            if (lens == null)
            {
                var shader = Resources.Load<Shader>("VFX/RealityLens");
                if (shader == null) return;
                lens = new Material(shader) { name = "Martyr lens", hideFlags = HideFlags.HideAndDontSave };
                block = new MaterialPropertyBlock();
                quad = VfxKit.MakeQuad();
                quad.hideFlags = HideFlags.HideAndDontSave;
            }
            float t = Time.unscaledTime, k = dark > 0f ? Mathf.Lerp(0.6f, 1f, dark) : 0.6f;
            Vector3 middle = view.transform.position + Vector3.up, to = cam.transform.position - middle;
            for (int i = 0; i < 3; i++)   // one around it, two smaller ones circling it
            {
                float a = t * (i == 1 ? 1.9f : -1.4f) + i * 2f, size = i == 0 ? 1f : 0.55f;
                Vector3 off = i == 0 ? Vector3.zero : new Vector3(Mathf.Cos(a), 0.6f * Mathf.Sin(a * 1.3f), Mathf.Sin(a)) * WarpRadius * 0.45f;
                block.SetFloat("_Strength", WarpStrength * k * Mathf.Sin(t * (5f + 2f * i) + i * 1.7f) * (1f + 0.4f * Mathf.Sin(t * 13f)));
                block.SetFloat("_Split", 0.02f * k);
                block.SetColor("_Tint", new Color(Edge.r, Edge.g, Edge.b, 0.25f * k));
                var how = new RenderParams(lens) { matProps = block, layer = gameObject.layer, shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off, receiveShadows = false };
                Graphics.RenderMesh(how, quad, 0, Matrix4x4.TRS(middle + off + to.normalized * WarpRadius, cam.transform.rotation, Vector3.one * WarpRadius * 2f * size));
            }
        }
    }
}
