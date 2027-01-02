using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Every status's identity in one place: how it reads on screen (name, the word that pops when it lands, its colour, its
    /// bars) and what it does (the description in ability popups). Abilities only say how they apply a status (StatusSpec:
    /// its duration, modifiers and rules); a status looks and reads the same whoever applies it.
    /// The battle reads Assets/Resources/StatusCatalog.asset (ResourceName); edit it in the Inspector or in
    /// Tools > Combat Test > Tuning &amp; Text > Statuses. A status missing from it still works: a name made from its id, a
    /// neutral colour, no description (Validate Content lists ids the content uses that it lacks).
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Status Catalog")]
    public class StatusCatalog : ScriptableObject
    {
        public const string ResourceName = "StatusCatalog";

        [System.Serializable]
        public class Entry
        {
            [Tooltip("The status id abilities and rules apply (StatusIds).")]
            public string Id = "status";
            [Tooltip("Its name on the HUD. Empty: made from the id (battle_trance -> battle trance).")]
            public string Name = "";
            [Tooltip("Pops over a unit when it lands, and gives it a ring at the feet. Empty: neither.")]
            public string Word = "";
            [Tooltip("Ring and bar colour. Transparent: a neutral grey.")]
            public Color Color = new Color(0f, 0f, 0f, 0f);
            [Tooltip("Its picture over a unit's head (white on transparent, square). Empty: the placeholder (Assets/UI/StatusIcons), in Color.")]
            public Texture2D Icon;
            [Tooltip("Its duration bar fills toward the end instead of draining (a countdown to something).")]
            public bool CountsUp;
            [Tooltip("Never shown (bookkeeping).")]
            public bool Hidden;
            [Tooltip("While it lasts, a halo in its colour over the unit's head (Trance, Wrath).")]
            public bool Important;
            [Tooltip("While it lasts, a tether in its colour runs to the unit from whoever put it there (Beckon).")]
            public bool Tether;
            [Tooltip("What it does, in a sentence: the popup beside every ability or Etching popup that names or applies it. Empty: none.")]
            [TextArea(1, 4)] public string Description = "";
            [Tooltip("When its name counts as naming it in text. Caps Only, for a name that is also a common word (Reduction: 'Cooldown Reduction'): only written in ALL CAPS.")]
            public NameMatch NameInText = NameMatch.AnyCase;
            [Tooltip("Other words for it in ability, Etching and status text (whole words, any case: CRIPPLES, CRIPPLING).")]
            public List<string> Keywords = new List<string>();
        }

        /// <summary>When a status's name counts as naming it in text (StatusKeywords).</summary>
        public enum NameMatch { AnyCase, CapsOnly, Never }

        public List<Entry> Statuses = new List<Entry>();
        [Tooltip("Words of the rules that aren't statuses but read the same in text: coloured, with a popup saying what they mean (Weakpoints, Transcend, Dodge). Only their Id, Name, Color, Description, Name In Text and Keywords count.")]
        public List<Entry> Terms = new List<Entry>();

        /// <summary>Everything text can name: the statuses, then the terms.</summary>
        public IEnumerable<Entry> Named
        {
            get
            {
                foreach (var e in Statuses) yield return e;
                if (Terms != null) foreach (var e in Terms) yield return e;
            }
        }

        /// <summary>Is 'id' a term (not a status)?</summary>
        public bool IsTerm(string id) { return Terms != null && Terms.Exists(e => e != null && e.Id == id); }

        private Dictionary<string, Entry> byId;

        /// <summary>The entry for 'id' (a status or a term), or null.</summary>
        public Entry Find(string id)
        {
            if (id == null) return null;
            if (byId == null)
            {
                byId = new Dictionary<string, Entry>();
                foreach (var e in Named) if (e != null && !string.IsNullOrEmpty(e.Id)) byId[e.Id] = e;
            }
            Entry entry;
            return byId.TryGetValue(id, out entry) ? entry : null;
        }

        /// <summary>Forget the lookup after an edit (the Inspector, the Tuning window).</summary>
        public void Changed() { byId = null; Version++; }

        private void OnValidate() { Changed(); }

        /// <summary>Goes up on every edit to a catalog, so what is built from one (StatusKeywords) knows to build again.</summary>
        public static int Version { get; private set; }

        // ------------------------------------------------------------------ the catalog the game reads

        private static StatusCatalog current;
        private static bool tried;

        /// <summary>The catalog in use: Resources/StatusCatalog, loaded once; null if there is none (or outside Unity, where
        /// code such as the sim tests sets one with Use).</summary>
        public static StatusCatalog Current
        {
            get
            {
                if (current == null && !tried)
                {
                    tried = true;
                    try { current = Resources.Load<StatusCatalog>(ResourceName); }
                    catch (System.Exception) { current = null; }   // outside Unity
                }
                return current;
            }
        }

        /// <summary>Use 'catalog' from now on (tests; the editor after creating one). Null: load from Resources again.</summary>
        public static void Use(StatusCatalog catalog) { current = catalog; tried = catalog != null; if (catalog != null) catalog.Changed(); }

        /// <summary>The current catalog's entry for 'id', or null.</summary>
        public static Entry Of(string id) { var c = Current; return c != null ? c.Find(id) : null; }
    }
}
