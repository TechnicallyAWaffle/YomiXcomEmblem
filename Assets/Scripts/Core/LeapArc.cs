using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>How fast a LeapArc is flown along the way. Rise: faster, then slower to a stop at its end. Crash: from a stop,
    /// faster and faster to its end.</summary>
    public enum ArcEase { Steady, Rise, Crash }

    /// <summary>The way a leap flies (a hover's rise, Crash Down): a Bezier curve from From to To, pulled toward Control. The
    /// simulation and the views both read it from here.</summary>
    public struct LeapArc
    {
        public Vector3 From, Control, To;
        public float Seconds;
        public ArcEase Ease;

        /// <summary>Where it is at k (0..1) of its time.</summary>
        public Vector3 At(float k) { k = Eased(k); float j = 1f - k; return From * (j * j) + Control * (2f * j * k) + To * (k * k); }

        private float Eased(float k)
        {
            switch (Ease)
            {
                case ArcEase.Rise: return k * k * (3f - 2f * k);
                case ArcEase.Crash: return Mathf.Pow(k, 1.5f);
                default: return k;
            }
        }

        /// <summary>Up from 'from' to 'top', its highest point, levelling out there.</summary>
        public static LeapArc Rise(Vector3 from, Vector3 top, float seconds)
        {
            return new LeapArc { From = from, Control = TerrainMap.Level(Vector3.Lerp(from, top, 2f / 3f), top.y), To = top, Seconds = seconds, Ease = ArcEase.Rise };
        }

        /// <summary>On from 'top', its highest point, over and down onto 'to', landing straight down.</summary>
        public static LeapArc Crash(Vector3 top, Vector3 to, float seconds)
        {
            return new LeapArc { From = top, Control = TerrainMap.Level(to, top.y), To = to, Seconds = seconds, Ease = ArcEase.Crash };
        }
    }
}
