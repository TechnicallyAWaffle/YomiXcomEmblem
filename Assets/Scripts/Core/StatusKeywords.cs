using System.Collections.Generic;

namespace TacticsGame.Core
{
    /// <summary>
    /// The statuses, and the catalog's Terms (Weakpoints, Transcend, Dodge), named in a piece of text (an ability's, an Etching's or a status's own description). The words for a
    /// status are its catalog name (or its id with spaces when it has none), as its NameInText allows, and its Keywords. They
    /// match as whole words in any case (a CapsOnly name: only in ALL CAPS). The longest word wins ("Guard Broken" before "Guard"). Rich-text tags (<b>,
    /// <size=...>), tokens ({block}) and coloured text (<color=...>...</color>: already styled) are skipped, so styling
    /// text twice changes nothing. Hidden statuses are never named. When two statuses share a word, the
    /// first in the catalog has it, and Validate Content warns about it (Conflicts).
    /// Presentation styles the words it finds (StatusRichText) and shows a popup for each status (StatusTipStack).
    /// </summary>
    public static class StatusKeywords
    {
        /// <summary>One status named in the text: where, and which.</summary>
        public struct Hit
        {
            public int Start, Length;
            public string Id;
        }

        // The words of the catalog they were built from, longest first, by their first letter (lower case).
        private static StatusCatalog builtFor;
        private static int builtVersion = -1;
        private static Dictionary<char, List<Word>> words;

        /// <summary>A word that names a status in text.</summary>
        public struct Word
        {
            public string Text, Id;
            public bool CapsOnly;   // only written in ALL CAPS
        }

        /// <summary>The words that name 'e' in text: its name (as its NameInText allows) and its Keywords, trimmed, none empty.</summary>
        public static IEnumerable<Word> WordsOf(StatusCatalog.Entry e)
        {
            if (e == null || string.IsNullOrEmpty(e.Id) || e.Hidden) yield break;
            if (e.NameInText != StatusCatalog.NameMatch.Never)
            {
                string name = !string.IsNullOrEmpty(e.Name) && e.Name.Trim().Length > 0 ? e.Name.Trim() : e.Id.Replace('_', ' ');
                yield return new Word { Text = name, Id = e.Id, CapsOnly = e.NameInText == StatusCatalog.NameMatch.CapsOnly };
            }
            if (e.Keywords != null)
                foreach (var k in e.Keywords) if (!string.IsNullOrEmpty(k) && k.Trim().Length > 0) yield return new Word { Text = k.Trim(), Id = e.Id };
        }

        /// <summary>Every status named in 'text', in order, none overlapping. 'catalog' null: the one in use. 'inColor': also look inside
        /// coloured text (to list the statuses styled text names; styling skips it).</summary>
        public static List<Hit> Find(string text, StatusCatalog catalog = null, bool inColor = false)
        {
            var hits = new List<Hit>();
            if (string.IsNullOrEmpty(text)) return hits;
            var byLetter = Words(catalog ?? StatusCatalog.Current);
            if (byLetter == null || byLetter.Count == 0) return hits;
            int n = text.Length, i = 0;
            while (i < n)
            {
                char c = text[i];
                int skip = SkipMarkup(text, i, inColor);
                if (skip > i) { i = skip; continue; }
                List<Word> candidates;
                if (IsWordChar(c) && (i == 0 || !IsWordChar(text[i - 1])) && byLetter.TryGetValue(char.ToLowerInvariant(c), out candidates))
                {
                    bool found = false;
                    foreach (var w in candidates)
                    {
                        int len = w.Text.Length;
                        if (i + len > n || (i + len < n && IsWordChar(text[i + len]))) continue;
                        if (string.Compare(text, i, w.Text, 0, len, System.StringComparison.OrdinalIgnoreCase) != 0) continue;
                        if (w.CapsOnly && !AllCaps(text, i, len)) continue;
                        hits.Add(new Hit { Start = i, Length = len, Id = w.Id });
                        i += len;
                        found = true;
                        break;
                    }
                    if (found) continue;
                }
                i++;
            }
            return hits;
        }

        /// <summary>The statuses named in 'text', each once, in the order they first appear.</summary>
        public static List<string> IdsIn(string text, StatusCatalog catalog = null)
        {
            var ids = new List<string>();
            foreach (var h in Find(text, catalog, true)) if (!ids.Contains(h.Id)) ids.Add(h.Id);
            return ids;
        }

        /// <summary>
        /// 'ids', then the statuses their own descriptions name, then the statuses those name, and so on. Each appears once,
        /// in the order first reached (Broken Ascension names HASTE, so HASTE follows it).
        /// </summary>
        public static List<string> WithNamed(IEnumerable<string> ids, StatusCatalog catalog = null)
        {
            catalog = catalog ?? StatusCatalog.Current;
            var all = new List<string>();
            if (ids != null) foreach (var id in ids) if (!string.IsNullOrEmpty(id) && !all.Contains(id)) all.Add(id);
            for (int i = 0; i < all.Count; i++)
            {
                var e = catalog != null ? catalog.Find(all[i]) : null;
                if (e == null || string.IsNullOrEmpty(e.Description)) continue;
                foreach (var id in IdsIn(e.Description, catalog)) if (!all.Contains(id)) all.Add(id);
            }
            return all;
        }

        /// <summary>Words two statuses both claim, as "word: first_id, other_id" (only the first one's is used).</summary>
        public static List<string> Conflicts(StatusCatalog catalog)
        {
            var problems = new List<string>();
            if (catalog == null) return problems;
            var owner = new Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase);
            foreach (var e in catalog.Named)
                foreach (var w in WordsOf(e))
                {
                    string first;
                    if (!owner.TryGetValue(w.Text, out first)) owner[w.Text] = e.Id;
                    else if (first != e.Id) problems.Add("'" + w.Text + "': " + first + ", " + e.Id);
                }
            return problems;
        }

        // ------------------------------------------------------------------ building

        private static Dictionary<char, List<Word>> Words(StatusCatalog catalog)
        {
            if (catalog == null) return null;
            if (catalog == builtFor && builtVersion == StatusCatalog.Version && words != null) return words;
            var claimed = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
            var built = new Dictionary<char, List<Word>>();
            foreach (var e in catalog.Named)
                foreach (var w in WordsOf(e))
                {
                    if (!claimed.Add(w.Text)) continue;   // the first status in the catalog has it
                    char first = char.ToLowerInvariant(w.Text[0]);
                    List<Word> list;
                    if (!built.TryGetValue(first, out list)) built[first] = list = new List<Word>();
                    list.Add(w);
                }
            foreach (var list in built.Values) list.Sort((a, b) => b.Text.Length.CompareTo(a.Text.Length));
            builtFor = catalog;
            builtVersion = StatusCatalog.Version;
            words = built;
            return words;
        }

        private static bool IsWordChar(char c) { return char.IsLetterOrDigit(c); }

        private static bool AllCaps(string text, int start, int length)
        {
            for (int i = start; i < start + length; i++) if (char.IsLower(text[i])) return false;
            return true;
        }

        /// <summary>The index just after a rich-text tag or {token} starting at 'i', or 'i' when there is none there. A '<'
        /// or '{' that doesn't open one (a "<50%") is plain text.</summary>
        private static int SkipMarkup(string text, int i, bool inColor)
        {
            char c = text[i];
            if (c != '<' && c != '{') return i;
            if (i + 1 >= text.Length) return i;
            char next = text[i + 1];
            if (c == '<' && !(char.IsLetter(next) || next == '/' || next == '#')) return i;
            char close = c == '<' ? '>' : '}';
            for (int j = i + 1; j < text.Length; j++)
            {
                if (text[j] == close)
                {
                    // Coloured text is already styled (a status named before, the {block} guard's name): skip all of it.
                    if (c == '<' && !inColor && string.Compare(text, i, "<color", 0, 6, System.StringComparison.OrdinalIgnoreCase) == 0)
                    {
                        int end = text.IndexOf("</color>", j + 1, System.StringComparison.OrdinalIgnoreCase);
                        if (end >= 0) return end + 8;
                    }
                    return j + 1;
                }
                if (text[j] == c || text[j] == '\n') return i;
            }
            return i;
        }
    }
}
