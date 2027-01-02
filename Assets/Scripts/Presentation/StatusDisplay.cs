using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// How each status reads on screen, shared by the HUD (name, duration bar) and CombatVfx (ring at the feet, the word
    /// that pops when it lands): a read-only view of the status catalog (StatusCatalog), the one place a status's look is
    /// set. A status the catalog doesn't have still works everywhere: a name made from its id and a neutral colour.
    /// Follow-up chain windows ("<ability id>_chain", ChainAttackBehavior) are made per ability, so they aren't catalog
    /// entries: they are always hidden.
    /// </summary>
    public static class StatusDisplay
    {
        public struct Look
        {
            public Color Color;
            public string Word;      // pops over the unit when applied, and gives it a ring at the feet; null = neither
            public string Name;      // HUD label; null = made from the id ("battle_trance" -> "battle trance")
            public bool CountsUp;    // the duration bar fills toward the end instead of draining (a countdown to something)
            public bool Important;   // a halo over the unit while it lasts (CombatVfx)
        }

        private static readonly Color Neutral = new Color(0.85f, 0.85f, 0.85f);

        public static bool IsHidden(string id)
        {
            if (id == null || id.EndsWith("_chain")) return true;
            var e = StatusCatalog.Of(id);
            return e != null && e.Hidden;
        }

        /// <summary>The look for a status: its catalog entry's, or a neutral default.</summary>
        public static Look Get(string id)
        {
            Look look;
            return TryGet(id, out look) ? look : new Look { Color = Neutral };
        }

        /// <summary>The look for a status, if its catalog entry sets one (CombatVfx only draws rings and words for those).</summary>
        public static bool TryGet(string id, out Look look)
        {
            var e = StatusCatalog.Of(id);
            bool set = e != null && (e.Color.a > 0f || !string.IsNullOrEmpty(e.Word) || !string.IsNullOrEmpty(e.Name) || e.CountsUp || e.Important);
            look = set
                ? new Look { Color = e.Color.a > 0f ? e.Color : Neutral, Word = Empty(e.Word), Name = Empty(e.Name), CountsUp = e.CountsUp, Important = e.Important }
                : new Look { Color = Neutral };
            return set;
        }

        public static string NameOf(string id)
        {
            var look = Get(id);
            return look.Name ?? (id ?? "").Replace('_', ' ');
        }

        /// <summary>Its own picture, or null: it shows the placeholder.</summary>
        public static Texture2D IconOf(string id)
        {
            var e = StatusCatalog.Of(id);
            return e != null ? e.Icon : null;
        }

        private static string Empty(string s) { return string.IsNullOrEmpty(s) ? null : s; }
    }
}
