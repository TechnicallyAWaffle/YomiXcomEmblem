using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The short animation an Etching's button plays while it is hovered, by its category, in the category's colour:
    ///   Offense    the outline's top snaps into spikes shooting up and outwards; it eases back when the cursor leaves.
    ///   Defense    a faint outline closes in around the button and encases it, with a tint over it.
    ///   Strain     cracks run in from its sides.
    ///   Utility    its edges blur for a moment, then settle.
    ///   Intricacy  mathematical symbols shoot out of every side, slow down and hover there, turning.
    /// A layer over the screen's buttons and under its popups (they reach past the button, which would clip them): put it in
    /// the document after the buttons, fill the screen with it (etching-fx), and Attach each button. Drawn with Painter2D.
    /// Runs on real time: a frozen battle doesn't freeze it.
    /// </summary>
    [UxmlElement]
    public partial class EtchingFxLayer : VisualElement
    {
        // ---- how long each takes, in seconds
        private const float SpikeIn = 0.12f, SpikeOut = 0.6f;
        private const float CloseIn = 0.35f, FadeOut = 0.3f;
        private const float CrackIn = 0.22f;
        private const float BlurSeconds = 0.65f;
        private const float ShootSeconds = 1.1f;

        private class Fx
        {
            public VisualElement Owner;
            public EtchingCategory Category;
            public bool Over;
            public float Age;      // since the cursor came over it
            public float Amount;   // 0..1: how far in it is (spikes out, outline shut, cracks grown)
            public float Alpha;    // fades out when the cursor leaves
            public int Seed;
        }

        private readonly List<Fx> playing = new List<Fx>();
        private readonly IVisualElementScheduledItem ticking;
        private float lastTick;

        public EtchingFxLayer()
        {
            AddToClassList("etching-fx");
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            ticking = schedule.Execute(Tick).Every(16);
            ticking.Pause();
        }

        /// <summary>Play 'category''s animation over 'e' whenever the cursor is on it. 'e' must take the pointer.</summary>
        public void Attach(VisualElement e, EtchingCategory category)
        {
            e.RegisterCallback<PointerEnterEvent>(_ => Enter(e, category));
            e.RegisterCallback<PointerLeaveEvent>(_ => Leave(e));
            e.RegisterCallback<DetachFromPanelEvent>(_ => Drop(e));
        }

        /// <summary>Stop everything at once (its screen was hidden).</summary>
        public void Stop()
        {
            for (int i = playing.Count - 1; i >= 0; i--) Drop(playing[i].Owner);
        }

        private void Enter(VisualElement e, EtchingCategory category)
        {
            var fx = playing.Find(f => f.Owner == e);
            if (fx == null) playing.Add(fx = new Fx { Owner = e, Category = category, Seed = e.GetHashCode() });
            fx.Over = true;
            fx.Age = 0f;
            if (category != EtchingCategory.Offense) fx.Amount = 0f;   // spikes go on from where they were
            fx.Alpha = 1f;
            e.EnableInClassList("etching-outline--warped", category == EtchingCategory.Offense);
            lastTick = Time.realtimeSinceStartup;
            ticking.Resume();
        }

        private void Leave(VisualElement e)
        {
            var fx = playing.Find(f => f.Owner == e);
            if (fx != null) fx.Over = false;
        }

        private void Drop(VisualElement e)
        {
            e.RemoveFromClassList("etching-outline--warped");
            playing.RemoveAll(f => f.Owner == e);
            MarkDirtyRepaint();
        }

        private void Tick()
        {
            float now = Time.realtimeSinceStartup, dt = Mathf.Clamp(now - lastTick, 0f, 0.1f);
            lastTick = now;
            for (int i = playing.Count - 1; i >= 0; i--)
            {
                var fx = playing[i];
                fx.Age += dt;
                bool done = false;
                switch (fx.Category)
                {
                    case EtchingCategory.Offense:
                        fx.Amount = Mathf.MoveTowards(fx.Amount, fx.Over ? 1f : 0f, dt / (fx.Over ? SpikeIn : SpikeOut));
                        done = !fx.Over && fx.Amount <= 0f;
                        break;
                    case EtchingCategory.Utility:
                        done = fx.Age >= BlurSeconds;
                        break;
                    default:
                        float grow = fx.Category == EtchingCategory.Defense ? CloseIn : fx.Category == EtchingCategory.Strain ? CrackIn : ShootSeconds;
                        if (fx.Over) fx.Amount = Mathf.MoveTowards(fx.Amount, 1f, dt / grow);
                        else fx.Alpha = Mathf.MoveTowards(fx.Alpha, 0f, dt / FadeOut);
                        done = fx.Alpha <= 0f;
                        break;
                }
                if (done) Drop(fx.Owner);
            }
            if (playing.Count == 0) ticking.Pause();
            MarkDirtyRepaint();
        }

        // ------------------------------------------------------------------ drawing

        private void Draw(MeshGenerationContext ctx)
        {
            foreach (var fx in playing)
            {
                if (fx.Owner.panel != panel) continue;
                var r = this.WorldToLocal(fx.Owner.worldBound);
                if (float.IsNaN(r.width) || r.width <= 0f || r.height <= 0f) continue;
                var p = ctx.painter2D;
                p.lineJoin = LineJoin.Miter;
                p.lineCap = LineCap.Butt;
                var c = EtchingLook.ColorOf(fx.Category);
                switch (fx.Category)
                {
                    case EtchingCategory.Offense: Spikes(p, r, c, fx); break;
                    case EtchingCategory.Defense: Encase(p, r, c, fx); break;
                    case EtchingCategory.Strain: Cracks(p, r, c, fx); break;
                    case EtchingCategory.Utility: Blur(p, r, c, fx); break;
                    default: Symbols(p, r, c, fx); break;
                }
            }
        }

        /// <summary>A repeatable random number (0..1) for part 'i' of an effect: the same from frame to frame.</summary>
        private static float Rand(Fx fx, int i)
        {
            unchecked
            {
                uint h = (uint)(fx.Seed * 73856093) ^ (uint)(i * 19349663 + 83492791);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return (h & 0xFFFF) / 65535f;
            }
        }

        private static Color Faded(Color c, float a) { c.a *= Mathf.Clamp01(a); return c; }

        private static float EaseOut(float t) { t = 1f - Mathf.Clamp01(t); return 1f - t * t * t; }

        private static float Smooth(float t) { t = Mathf.Clamp01(t); return t * t * (3f - 2f * t); }

        private static void Path(Painter2D p, IList<Vector2> pts, bool close)
        {
            p.BeginPath();
            p.MoveTo(pts[0]);
            for (int i = 1; i < pts.Count; i++) p.LineTo(pts[i]);
            if (close) p.ClosePath();
        }

        // The top of the outline itself, warped: from a little way down one side, over the top and down the other. The button's
        // own top border is hidden meanwhile (etching-outline--warped), so at 0 this is that border.
        private static readonly List<Vector2> points = new List<Vector2>();

        private static void Spikes(Painter2D p, Rect r, Color c, Fx fx)
        {
            const float line = 2f;
            float a = fx.Over ? EaseOut(fx.Amount) : Smooth(fx.Amount);
            r = new Rect(r.x + line * 0.5f, r.y + line * 0.5f, r.width - line, r.height - line);
            int n = Mathf.Clamp(Mathf.RoundToInt(r.width / 13f), 7, 17);
            float step = r.width / n, side = Mathf.Min(r.height * 0.34f, 46f);
            points.Clear();
            // Up the left side: two spikes pointing out and up.
            for (int i = 0; i < 2; i++) SideSpike(points, r.xMin, r.yMin + side * (1f - i * 0.5f), side * 0.5f, -1f, a, 10f + 12f * Rand(fx, 100 + i));
            points.Add(new Vector2(r.xMin, r.yMin));
            for (int i = 0; i < n; i++)
            {
                float x0 = r.xMin + step * i, mid = x0 + step * 0.5f, off = (mid - r.center.x) / (r.width * 0.5f);
                float tall = (i % 2 == 0 ? 20f : 11f) + 16f * Rand(fx, i);
                points.Add(new Vector2(mid + off * tall * 0.75f * a, r.yMin - tall * a));   // leaning out, the more the farther from the middle
                points.Add(new Vector2(x0 + step, r.yMin));
            }
            for (int i = 1; i >= 0; i--) SideSpike(points, r.xMax, r.yMin + side * (1f - i * 0.5f), side * 0.5f, 1f, a, 10f + 12f * Rand(fx, 110 + i));
            // Filled spike by spike: each is three points, the next starting where it ends (the button itself stays clear).
            p.fillColor = Faded(c, 0.28f * a);
            for (int i = 0; i + 2 < points.Count; i++)
            {
                bool tip = points[i + 1].x < r.xMin - 0.01f || points[i + 1].x > r.xMax + 0.01f || points[i + 1].y < r.yMin - 0.01f;
                if (!tip) continue;
                p.BeginPath();
                p.MoveTo(points[i]);
                p.LineTo(points[i + 1]);
                p.LineTo(points[i + 2]);
                p.ClosePath();
                p.Fill();
            }
            p.strokeColor = c;
            p.lineWidth = line;
            p.miterLimit = 12f;
            Path(p, points, false);
            p.Stroke();
        }

        /// <summary>One spike on a side of the outline, between 'bottom' and 'height' above it, pointing out ('dir') and up.</summary>
        private static void SideSpike(List<Vector2> into, float x, float bottom, float height, float dir, float a, float length)
        {
            var low = new Vector2(x, bottom); var high = new Vector2(x, bottom - height);
            var tip = new Vector2(x + dir * length * a, bottom - height * 0.5f - length * 0.9f * a);
            if (dir < 0f) { into.Add(low); into.Add(tip); into.Add(high); }   // the left side is drawn upwards, the right one down
            else { into.Add(high); into.Add(tip); into.Add(low); }
        }

        private static void RoundRect(Painter2D p, Rect r, float radius)
        {
            radius = Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f);
            p.BeginPath();
            p.MoveTo(new Vector2(r.xMin + radius, r.yMin));
            p.ArcTo(new Vector2(r.xMax, r.yMin), new Vector2(r.xMax, r.yMax), radius);
            p.ArcTo(new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax), radius);
            p.ArcTo(new Vector2(r.xMin, r.yMax), new Vector2(r.xMin, r.yMin), radius);
            p.ArcTo(new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin), radius);
            p.ClosePath();
        }

        private static Rect Grown(Rect r, float by) { return new Rect(r.x - by, r.y - by, r.width + by * 2f, r.height + by * 2f); }

        private static void Encase(Painter2D p, Rect r, Color c, Fx fx)
        {
            float shut = EaseOut(fx.Amount), seen = fx.Alpha * fx.Amount;   // the closer, the clearer
            float gap = Mathf.Lerp(30f, 3f, shut);
            p.fillColor = Faded(c, 0.16f * seen);
            RoundRect(p, r, 4f);
            p.Fill();
            p.strokeColor = Faded(c, 0.25f * seen);
            p.lineWidth = 7f;
            RoundRect(p, Grown(r, gap), 5f + gap);
            p.Stroke();
            p.strokeColor = Faded(Color.Lerp(c, Color.white, 0.25f), 0.85f * seen);
            p.lineWidth = 2f;
            RoundRect(p, Grown(r, gap), 5f + gap);
            p.Stroke();
        }

        private static void Cracks(Painter2D p, Rect r, Color c, Fx fx)
        {
            const int perSide = 3, joints = 5;
            float grown = EaseOut(fx.Amount);
            p.lineCap = LineCap.Round;
            for (int k = 0; k < perSide * 2; k++)
            {
                bool left = k < perSide;
                int id = k * 20;
                float y = r.yMin + r.height * ((k % perSide) + 0.25f + 0.5f * Rand(fx, id)) / perSide;
                float reach = Mathf.Min(r.width * 0.3f, 58f) * (0.6f + 0.4f * Rand(fx, id + 1));
                float dir = left ? 1f : -1f;
                var at = new Vector2(left ? r.xMin : r.xMax, y);
                for (int j = 0; j < joints; j++)
                {
                    float from = (float)j / joints;
                    if (grown <= from) break;
                    float part = Mathf.Clamp01((grown - from) * joints);
                    var next = at + new Vector2(dir * reach / joints, (Rand(fx, id + 2 + j) - 0.5f) * 15f) * part;
                    next.y = Mathf.Clamp(next.y, r.yMin + 2f, r.yMax - 2f);
                    Line(p, at, next, Faded(Color.black, 0.55f * fx.Alpha), 4.5f * (1f - from) + 1f);   // the gap it opens
                    Line(p, at, next, Faded(c, fx.Alpha), 2.4f * (1f - from) + 0.6f);
                    if (j == 1 || j == 3)   // a branch off it
                    {
                        var branch = at + new Vector2(dir * reach * 0.16f, (Rand(fx, id + 10 + j) < 0.5f ? -1f : 1f) * (6f + 5f * Rand(fx, id + 12 + j))) * part;
                        branch.y = Mathf.Clamp(branch.y, r.yMin + 2f, r.yMax - 2f);
                        Line(p, at, branch, Faded(c, 0.8f * fx.Alpha), 1.1f);
                    }
                    at = next;
                }
            }
        }

        private static void Line(Painter2D p, Vector2 a, Vector2 b, Color c, float width)
        {
            p.strokeColor = c;
            p.lineWidth = width;
            p.BeginPath();
            p.MoveTo(a);
            p.LineTo(b);
            p.Stroke();
        }

        private static void Blur(Painter2D p, Rect r, Color c, Fx fx)
        {
            float t = Mathf.Clamp01(fx.Age / BlurSeconds);
            float b = t < 0.15f ? Smooth(t / 0.15f) : 1f - Smooth((t - 0.15f) / 0.85f);   // quick out of focus, then settling
            const int layers = 6;
            float shake = Mathf.Sin(fx.Age * 46f) * 2.2f * b;
            for (int i = 1; i <= layers; i++)
            {
                float off = i * 2f * b, alpha = 0.34f * b * (1f - (i - 1f) / layers);
                p.strokeColor = Faded(c, alpha);
                p.lineWidth = 3f;
                var moved = new Rect(r.x + shake, r.y, r.width, r.height);
                RoundRect(p, Grown(moved, off), 4f + off);
                p.Stroke();
                if (i > 3) continue;
                RoundRect(p, Grown(moved, -off), 4f);
                p.Stroke();
            }
        }

        private static void Symbols(Painter2D p, Rect r, Color c, Fx fx)
        {
            int across = Mathf.Max(3, Mathf.RoundToInt(r.width / 38f)), down = Mathf.Max(2, Mathf.RoundToInt(r.height / 42f));
            int n = (across + down) * 2;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            float flown = EaseOut(fx.Amount);
            for (int i = 0; i < n; i++)
            {
                // Evenly along each side, a little out of line.
                Vector2 from, way;
                float jitter = (Rand(fx, i * 7) - 0.5f) * 0.5f;
                if (i < across * 2)
                {
                    float x = r.xMin + r.width * ((i % across) + 0.5f + jitter) / across;
                    bool top = i < across;
                    from = new Vector2(x, top ? r.yMin : r.yMax); way = new Vector2((x - r.center.x) / r.width * 0.9f, top ? -1f : 1f);
                }
                else
                {
                    int k = i - across * 2;
                    float y = r.yMin + r.height * ((k % down) + 0.5f + jitter) / down;
                    bool left = k < down;
                    from = new Vector2(left ? r.xMin : r.xMax, y); way = new Vector2(left ? -1f : 1f, (y - r.center.y) / r.height * 0.9f);
                }
                float far = 16f + 20f * Rand(fx, i * 7 + 1);
                var at = from + way.normalized * (far * flown + Mathf.Sin(fx.Age * 1.3f + i) * 1.2f * flown);
                float size = 5f + 3f * Rand(fx, i * 7 + 2);
                float turn = (Rand(fx, i * 7 + 3) * 2f - 1f) * 0.5f + fx.Age * (Rand(fx, i * 7 + 4) < 0.5f ? -0.45f : 0.45f) * (0.6f + Rand(fx, i * 7 + 5));
                float alpha = fx.Alpha * Mathf.Clamp01(fx.Amount * 6f) * 0.9f;
                float cos = Mathf.Cos(turn), sin = Mathf.Sin(turn);
                p.strokeColor = Faded(c, alpha);
                p.lineWidth = 1.4f;
                foreach (var stroke in Glyphs[(int)(Rand(fx, i * 7 + 6) * 0.999f * Glyphs.Length)])
                {
                    points.Clear();
                    foreach (var v in stroke) points.Add(at + new Vector2(v.x * cos - v.y * sin, v.x * sin + v.y * cos) * size);
                    Path(p, points, false);
                    p.Stroke();
                }
            }
        }

        // ---- the symbols, as strokes in a -1..1 box (y down): drawn, so no font has to have them

        private static Vector2[] S(params float[] xy)
        {
            var v = new Vector2[xy.Length / 2];
            for (int i = 0; i < v.Length; i++) v[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            return v;
        }

        /// <summary>An arc of an ellipse, from 'from' to 'to' degrees (0: right, 90: down).</summary>
        private static Vector2[] Arc(float cx, float cy, float rx, float ry, float from, float to)
        {
            const int steps = 14;
            var v = new Vector2[steps + 1];
            for (int i = 0; i <= steps; i++)
            {
                float a = Mathf.Lerp(from, to, (float)i / steps) * Mathf.Deg2Rad;
                v[i] = new Vector2(cx + Mathf.Cos(a) * rx, cy + Mathf.Sin(a) * ry);
            }
            return v;
        }

        private static readonly Vector2[][][] Glyphs =
        {
            new[] { S(0.7f, -0.75f, 0.45f, -1f, 0.15f, -0.85f, 0f, -0.4f, 0f, 0.4f, -0.15f, 0.85f, -0.45f, 1f, -0.7f, 0.75f) },               // integral
            new[] { S(0.7f, -0.9f, -0.7f, -0.9f, 0.15f, 0f, -0.7f, 0.9f, 0.7f, 0.9f) },                                                        // sum
            new[] { S(-1f, 0.1f, -0.6f, 0f, -0.25f, 0.9f, 0.25f, -0.9f, 1f, -0.9f) },                                                          // root
            new[] { S(-0.85f, -0.8f, 0.85f, -0.8f, 0f, 0.85f, -0.85f, -0.8f) },                                                                // nabla
            new[] { Arc(-0.48f, 0f, 0.48f, 0.42f, 0f, 360f), Arc(0.48f, 0f, 0.48f, 0.42f, 180f, 540f) },                                       // infinity
            new[] { Arc(0f, 0f, 0.6f, 0.95f, 0f, 360f), S(-0.55f, 0f, 0.55f, 0f) },                                                            // theta
            new[] { Arc(0.3f, 0f, 0.95f, 0.8f, 90f, 270f), S(-0.6f, 0f, 0.4f, 0f) },                                                           // element of
            new[] { S(-0.8f, -0.9f, 0f, 0.9f, 0.8f, -0.9f), S(-0.45f, -0.1f, 0.45f, -0.1f) },                                                  // for all
            new[] { S(-0.9f, -0.2f, -0.45f, -0.5f, 0.45f, -0.1f, 0.9f, -0.4f), S(-0.9f, 0.4f, -0.45f, 0.1f, 0.45f, 0.5f, 0.9f, 0.2f) },        // approximately
            new[] { S(-0.85f, -0.75f, 0.85f, -0.75f), S(-0.4f, -0.75f, -0.45f, 0.85f), S(0.4f, -0.75f, 0.4f, 0.6f, 0.7f, 0.85f) },             // pi
            new[] { Arc(0f, 0f, 0.55f, 0.6f, 0f, 360f), S(0f, -1f, 0f, 1f) },                                                                  // phi
            new[] { Arc(0f, 0.35f, 0.55f, 0.5f, 0f, 360f), S(0.53f, 0.2f, 0.45f, -0.6f, 0.1f, -0.95f, -0.35f, -0.8f) },                        // partial
        };
    }
}
