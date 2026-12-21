using TacticsGame.Core;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>How an Etching's category reads on screen: its name, its colour (Palette) and its USS class (Theme/Etching.uss).</summary>
    public static class EtchingLook
    {
        /// <summary>On anything outlined in a category's colour; the category's own class sets which.</summary>
        public const string OutlineClass = "etching-outline";

        public static string NameOf(EtchingCategory c)
        {
            switch (c)
            {
                case EtchingCategory.Offense: return GameText.Get("etch.category.offense", "Offense");
                case EtchingCategory.Defense: return GameText.Get("etch.category.defense", "Defense");
                case EtchingCategory.Strain: return GameText.Get("etch.category.strain", "Strain");
                case EtchingCategory.Utility: return GameText.Get("etch.category.utility", "Utility");
                default: return GameText.Get("etch.category.intricacy", "Intricacy");
            }
        }

        public static Color ColorOf(EtchingCategory c)
        {
            switch (c)
            {
                case EtchingCategory.Offense: return Palette.EtchingOffense;
                case EtchingCategory.Defense: return Palette.EtchingDefense;
                case EtchingCategory.Strain: return Palette.EtchingStrain;
                case EtchingCategory.Utility: return Palette.EtchingUtility;
                default: return Palette.EtchingIntricacy;
            }
        }

        public static string ClassOf(EtchingCategory c) { return "etching-outline--" + c.ToString().ToLowerInvariant(); }
    }
}
