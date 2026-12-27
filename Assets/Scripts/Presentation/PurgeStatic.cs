using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;
using EventType = TacticsGame.Core.EventType;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// PURGE MINDS winding up, drawn over the screen: electricity crackling along its borders, more of it, brighter and reaching
    /// further in the closer an Obliterator is to letting it go (the furthest along, with several). Read from the timeline at
    /// the playback clock, so it holds while the battle does. The middle of the screen stays clear.
    /// </summary>
    public class PurgeStatic : MonoBehaviour, IBattleBound
    {
        /// <summary>Wired by the composition root (BattleScene).</summary>
        public void Bind(BattleServices s) { Director = s.Director; }

        public PlaybackDirector Director;
        public Color Tint = new Color(0.72f, 0.6f, 1f, 1f);
        [Tooltip("How many arcs run along the borders at the end of the windup.")]
        [Min(1)] public int Arcs = 26;
        [Tooltip("How far in from the border they reach by then, as a share of the screen's height.")]
        [Range(0.01f, 0.5f)] public float Reach = 0.13f;
        [Tooltip("How many times a second they jump.")]
        [Min(1f)] public float JumpsPerSecond = 16f;
        [Tooltip("Real seconds it takes to go out once the pulse is released (or the windup broken).")]
        [Min(0.01f)] public float FadeSeconds = 0.25f;

        private class Windup { public string ActionId; public float Start, End; }

        private readonly Dictionary<string, Windup> windups = new Dictionary<string, Windup>();   // by unit
        private readonly TimelineActions defs = new TimelineActions();
        private BattleTimeline read;
        private int scanned;
        private float lastClock, shown;
        private Texture2D bolt;

        private void Update()
        {
            float target = Progress();
            shown = target >= shown ? target : Mathf.MoveTowards(shown, target, Time.unscaledDeltaTime / FadeSeconds);
        }

        /// <summary>How far along the furthest PURGE MINDS is (0: none winding up).</summary>
        private float Progress()
        {
            var timeline = Director != null ? Director.Timeline : null;
            if (timeline == null) { windups.Clear(); read = null; return 0f; }
            float clock = Director.PlaybackClock;
            if (timeline != read || clock < lastClock - 1e-4f || scanned > timeline.Events.Count)   // a new battle, or scrubbed back: read again
            {
                read = timeline; scanned = 0; windups.Clear();
                defs.Reset(timeline);
            }
            lastClock = clock;
            for (; scanned < timeline.Events.Count && timeline.Events[scanned].SimTime <= clock + 1e-4f; scanned++) Read(timeline.Events[scanned]);
            float best = 0f;
            foreach (var w in windups.Values) best = Mathf.Max(best, Mathf.Clamp01((clock - w.Start) / Mathf.Max(0.01f, w.End - w.Start)));
            return best;
        }

        private void Read(TimelineEvent e)
        {
            switch (e.Type)
            {
                case EventType.UnitSpawned: defs.Add(((SpawnInfo)e.Payload).Unit); break;
                case EventType.ActionStarted:
                {
                    var info = (ActionStartedInfo)e.Payload;
                    ActionDefinition def;
                    if (e.ActorId != null && defs.TryGet(info.ActionId, out def) && def.BehaviorId == PurgeMindsBehavior.Id)
                        windups[e.ActorId] = new Windup { ActionId = info.ActionId, Start = e.SimTime, End = e.SimTime + info.Windup };
                    break;
                }
                case EventType.SpeedChanged:
                {
                    Windup w;
                    float ends = ((SpeedInfo)e.Payload).WindupEndsAt;
                    if (ends < 0f || e.ActorId == null || !windups.TryGetValue(e.ActorId, out w)) break;
                    // From as far along as it is, on to its new end.
                    float k = Mathf.Clamp01((e.SimTime - w.Start) / Mathf.Max(0.01f, w.End - w.Start));
                    if (k < 0.999f) w.Start = (e.SimTime - k * ends) / (1f - k);
                    w.End = ends;
                    break;
                }
                case EventType.ActionResolved:
                {
                    Windup w;
                    if (e.ActorId != null && windups.TryGetValue(e.ActorId, out w) && ((ActionResolvedInfo)e.Payload).ActionId == w.ActionId) windups.Remove(e.ActorId);
                    break;
                }
                case EventType.ActionInterrupted: if (e.ActorId != null) windups.Remove(e.ActorId); break;
                case EventType.Death: if (e.TargetId != null) windups.Remove(e.TargetId); break;
            }
        }

        // ------------------------------------------------------------------ drawing

        private void OnGUI()
        {
            if (UiModal.Open || shown <= 0.01f || Event.current.type != UnityEngine.EventType.Repaint) return;
            if (bolt == null) bolt = MakeBolt();
            float w = Screen.width, h = Screen.height, k = shown * shown;
            var old = GUI.color;
            // A glow hugging the borders.
            float band = h * Reach * (0.4f + 0.8f * shown);
            float flicker = 0.75f + 0.25f * Mathf.PerlinNoise(Time.unscaledTime * 14f, 0f);
            GUI.color = new Color(Tint.r, Tint.g, Tint.b, 0.4f * k * flicker);
            Segment(new Vector2(0f, 0f), new Vector2(w, 0f), band);
            Segment(new Vector2(0f, h), new Vector2(w, h), band);
            Segment(new Vector2(0f, 0f), new Vector2(0f, h), band);
            Segment(new Vector2(w, 0f), new Vector2(w, h), band);
            // The arcs, each somewhere new every jump.
            int arcs = Mathf.CeilToInt(Arcs * (0.15f + 0.85f * k)), jump = Mathf.FloorToInt(Time.unscaledTime * JumpsPerSecond);
            for (int i = 0; i < arcs; i++) Arc(new System.Random(unchecked(jump / (1 + i % 3) * 7919 + i * 104729)), w, h);
            GUI.color = old;
        }

        /// <summary>One bolt running along a border, jagging in from it and back, with a white core.</summary>
        private void Arc(System.Random rng, float w, float h)
        {
            float around = 2f * (w + h), at = (float)rng.NextDouble() * around, length = h * (0.12f + 0.3f * (float)rng.NextDouble()) * (0.5f + 0.5f * shown);
            float reach = h * Reach * (0.25f + 0.75f * shown) * (0.4f + 0.6f * (float)rng.NextDouble());
            const int joints = 9;
            Vector2 last = Vector2.zero;
            float alpha = 0.35f + 0.65f * shown, width = h / 1080f * (3f + 6f * shown);
            for (int i = 0; i <= joints; i++)
            {
                float t = i / (float)joints;
                Vector2 inward, p = Border(Mathf.Repeat(at + length * t, around), w, h, out inward);
                p += inward * (reach * Mathf.Sin(t * Mathf.PI) * (0.35f + 0.65f * (float)rng.NextDouble()));
                if (i > 0)
                {
                    GUI.color = new Color(Tint.r, Tint.g, Tint.b, 0.7f * alpha);
                    Segment(last, p, width * 3f);
                    GUI.color = new Color(1f, 1f, 1f, alpha);
                    Segment(last, p, width);
                }
                last = p;
            }
        }

        /// <summary>The point 'd' along the screen's border, clockwise from the top left, and which way is in.</summary>
        private static Vector2 Border(float d, float w, float h, out Vector2 inward)
        {
            if (d < w) { inward = Vector2.up; return new Vector2(d, 0f); }
            d -= w;
            if (d < h) { inward = Vector2.left; return new Vector2(w, d); }
            d -= h;
            if (d < w) { inward = Vector2.down; return new Vector2(w - d, h); }
            inward = Vector2.right;
            return new Vector2(0f, h - (d - w));
        }

        private void Segment(Vector2 a, Vector2 b, float width)
        {
            Vector2 d = b - a;
            var was = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, d.magnitude, width), bolt);
            GUI.matrix = was;
        }

        /// <summary>Bright down the middle, fading to both sides.</summary>
        private static Texture2D MakeBolt()
        {
            const int size = 32;
            var tex = new Texture2D(1, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < size; y++)
            {
                float v = 1f - Mathf.Abs((y + 0.5f) / size * 2f - 1f);
                tex.SetPixel(0, y, new Color(1f, 1f, 1f, v * v));
            }
            tex.Apply();
            return tex;
        }

        private void OnDestroy() { if (bolt != null) Destroy(bolt); }
    }
}
