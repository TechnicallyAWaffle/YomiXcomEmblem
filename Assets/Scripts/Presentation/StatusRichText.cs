using System.Collections.Generic;
using System.Text;
using TacticsGame.Core;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Statuses named in text, as every screen shows them: bold, ALL CAPS, in the status's own colour (its catalog Color;
    /// Palette.StatusWord when it has none). StatusKeywords finds them. The words keep their form ("crippling" reads
    /// CRIPPLING). Also which statuses a popup's text names, for the popups beside it (StatusTipStack).
    /// </summary>
    public static class StatusRichText
    {
        // Text -> its styled form. Content text is a small, fixed set; forgotten when the catalog changes.
        private static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        private static StatusCatalog cachedFor;
        private static int cachedVersion = -1;
        private const int CacheLimit = 4000;

        /// <summary>'text' with every status it names styled. Rich-text tags and {tokens} in it are left as they are.</summary>
        public static string Format(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var catalog = StatusCatalog.Current;
            if (catalog != cachedFor || cachedVersion != StatusCatalog.Version || cache.Count > CacheLimit)
            {
                cache.Clear();
                cachedFor = catalog;
                cachedVersion = StatusCatalog.Version;
            }
            string styled;
            if (cache.TryGetValue(text, out styled)) return styled;
            var hits = StatusKeywords.Find(text);
            if (hits.Count == 0) styled = text;
            else
            {
                var sb = new StringBuilder(text.Length + hits.Count * 32);
                int at = 0;
                foreach (var h in hits)
                {
                    sb.Append(text, at, h.Start - at);
                    sb.Append("<b><color=#").Append(ColorUtility.ToHtmlStringRGB(ColorOf(h.Id))).Append('>')
                      .Append(text.Substring(h.Start, h.Length).ToUpperInvariant()).Append("</color></b>");
                    at = h.Start + h.Length;
                }
                sb.Append(text, at, text.Length - at);
                styled = sb.ToString();
            }
            cache[text] = styled;
            return styled;
        }

        /// <summary>The colour a status's name is written in.</summary>
        public static Color ColorOf(string id)
        {
            var e = StatusCatalog.Of(id);
            return e != null && e.Color.a > 0f ? e.Color : Palette.StatusWord;
        }

        /// <summary>The catalog's terms (Weakpoints, Transcend, Dodge) named by a popup's stat labels: "Dodge", "Weakpoints
        /// Exposed". Only terms: a status its numbers name is one it applies.</summary>
        public static IEnumerable<string> TermsIn(IEnumerable<string> labels)
        {
            var catalog = StatusCatalog.Current;
            if (catalog == null || labels == null) yield break;
            foreach (var l in labels) foreach (var id in StatusKeywords.IdsIn(l)) if (catalog.IsTerm(id)) yield return id;
        }

        /// <summary>
        /// The statuses to pop up beside a popup: those its 'texts' name, then 'applied' (statuses the ability puts out that
        /// its words don't name), then those their descriptions name in turn. Only statuses with something to say: not
        /// hidden, with a description.
        /// </summary>
        public static List<string> PopupIds(IEnumerable<string> texts, IEnumerable<string> applied = null)
        {
            var ids = new List<string>();
            if (texts != null) foreach (var t in texts) foreach (var id in StatusKeywords.IdsIn(t)) if (!ids.Contains(id)) ids.Add(id);
            if (applied != null) foreach (var id in applied) if (!string.IsNullOrEmpty(id) && !ids.Contains(id)) ids.Add(id);
            return StatusKeywords.WithNamed(ids).FindAll(id => !StatusDisplay.IsHidden(id) && StatusGlossary.Describe(id) != null);
        }
    }
}
