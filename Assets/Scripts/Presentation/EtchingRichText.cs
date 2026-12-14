using TacticsGame.Core;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Etching text as the screens show it: {block} (EtchingText.BlockToken) becomes the unit's own guard's name, bold, in
    /// Palette.Guard (Revenge Maxim on a Duelist reads "Parry"), and the statuses it names are styled (StatusRichText).
    /// </summary>
    public static class EtchingRichText
    {
        private static string Format { get { return "<b><color=#" + ColorUtility.ToHtmlStringRGB(Palette.Guard) + ">{0}</color></b>"; } }

        /// <summary>'text' for a unit whose Block slot holds 'blockName'.</summary>
        public static string Of(string text, string blockName) { return EtchingText.Resolve(StatusRichText.Format(text), blockName, Format); }

        /// <summary>'text' for a roster member (an Etching of its own may have replaced its guard).</summary>
        public static string Of(string text, RosterMember m, UnitDefinition def, ProgressionConfig config)
        {
            return Of(text, EtchingText.BlockNameOf(m, def, config));
        }

        /// <summary>'text' for a unit in battle.</summary>
        public static string Of(string text, Unit u) { return Of(text, EtchingText.BlockNameOf(u)); }
    }
}
