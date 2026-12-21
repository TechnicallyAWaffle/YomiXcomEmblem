using TacticsGame.Core;
using UnityEngine;
using UnityEngine.UIElements;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// An Etching as a tile, like an ability's: its icon (its initials until it has one) over its name, a note in the corner,
    /// outlined in its category's colour. The stats beside it on hover are the owner's (EtchingTipView, StatusTipStack), its hover animation EtchingFxLayer's.
    /// Styled in Assets/UI/Theme/Etching.uss.
    /// </summary>
    public class EtchingTile : VisualElement
    {
        /// <param name="e">The Etching; null for one read back from a saved battle: 'name' alone, in the plain outline.</param>
        /// <param name="note">In the corner (its Grasp, "x2"); null: none.</param>
        public EtchingTile(EtchingDefinition e, string name, string note = null)
        {
            AddToClassList("etching-tile");
            Outline(this, e);
            Add(IconOf(e, name));
            Text(name, "etching-tile__name");
            if (!string.IsNullOrEmpty(note)) Text(note, "etching-tile__note");
        }

        /// <summary>Outlines 'e' in the Etching's category colour.</summary>
        public static void Outline(VisualElement e, EtchingDefinition etching)
        {
            e.AddToClassList(EtchingLook.OutlineClass);
            e.AddToClassList(EtchingLook.ClassOf(etching != null ? etching.Category : EtchingCategory.Intricacy));
        }

        /// <summary>The Etching's picture, or its initials until it has one.</summary>
        public static Label IconOf(EtchingDefinition e, string name) { return IconOf(e != null ? e.Icon : null, name); }

        /// <summary>A picture, or the name's initials for none (an ability's, beside the Etching on it).</summary>
        public static Label IconOf(Texture2D picture, string name)
        {
            bool art = picture != null;
            var icon = new Label(art ? "" : UnitPanel.Initials(name)) { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("etching-icon");
            if (art) icon.style.backgroundImage = Background.FromTexture2D(picture);
            return icon;
        }

        private void Text(string text, string cls)
        {
            var l = new Label(text) { pickingMode = PickingMode.Ignore };
            l.AddToClassList(cls);
            Add(l);
        }
    }
}
