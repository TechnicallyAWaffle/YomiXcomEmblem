using TacticsGame.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// A unit's icon, on the timeline and in the unit list: its silhouette (UnitDefinition.Icon, made from its model by
    /// Tools > Combat Test > Make Unit Icons) on a tile in its side's colour, or its initials until it has one. Its look is
    /// USS (Assets/UI/Theme/UnitIcon.uss); the size is whatever it is put in.
    /// </summary>
    [UxmlElement]
    public partial class UnitIcon : VisualElement
    {
        private readonly Label initials;
        private Texture2D shown;

        public UnitIcon()
        {
            AddToClassList("unit-icon");
            pickingMode = PickingMode.Ignore;
            initials = new Label { pickingMode = PickingMode.Ignore };
            initials.AddToClassList("unit-icon__initials");
            Add(initials);
        }

        public void Show(Texture2D picture, string name, Team team)
        {
            EnableInClassList("unit-icon--enemy", team != Team.Player);
            EnableInClassList("unit-icon--art", picture != null);
            initials.text = picture != null ? "" : Initials(name);
            if (picture == shown) return;
            shown = picture;
            style.backgroundImage = picture != null ? Background.FromTexture2D(picture) : new StyleBackground(StyleKeyword.Null);
        }

        /// <summary>What stands in for a picture there is none of: "Phantom Strike" is PS, "Tank" TA.</summary>
        public static string Initials(string name)
        {
            if (string.IsNullOrEmpty(name)) return "?";
            var words = name.Split(new[] { ' ', '-' }, System.StringSplitOptions.RemoveEmptyEntries);
            return words.Length >= 2 ? (words[0].Substring(0, 1) + words[1].Substring(0, 1)).ToUpper() : name.Substring(0, Mathf.Min(2, name.Length)).ToUpper();
        }
    }
}
