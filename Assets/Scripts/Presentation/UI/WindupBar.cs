using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What a unit is winding up, over its nameplate and over its section of the unit list: the ability's name and the time
    /// left, on a bar filling to the moment it lands, with an icon for an attack's reach. A Light one is slim and blue, a
    /// Heavy one (it will break windups) orange in a pulsing frame, a charge builds to full, a channel drains as it runs out
    /// (one that ends in a Heavy hit looks and fills like a Heavy windup). All but a channel blink for the last 20%, so an
    /// incoming hit is easy to spot. Hidden while there is none. Its look is USS (Assets/UI/Theme/WindupBar.uss), by class:
    /// windup--light, --heavy, --charge, --channel.
    /// </summary>
    [UxmlElement]
    public partial class WindupBar : VisualElement
    {
        private readonly Label label;
        private readonly VisualElement icon;
        private readonly HudBar bar;
        private string kindClass;
        private WindupKind iconKind;

        public WindupBar()
        {
            AddToClassList("windup");
            AddToClassList("hidden");
            pickingMode = PickingMode.Ignore;
            label = new Label { pickingMode = PickingMode.Ignore };
            label.AddToClassList("windup__label");
            Add(label);
            var frame = new VisualElement { pickingMode = PickingMode.Ignore };
            frame.AddToClassList("windup__frame");
            Add(frame);
            icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("windup__icon");
            icon.AddToClassList("hidden");
            frame.Add(icon);
            bar = new HudBar();
            bar.AddToClassList("windup__bar");
            frame.Add(bar);
        }

        /// <summary>The class a readout's windup is coloured by.</summary>
        public static string KindClass(UnitHudModel.UnitReadout r)
        {
            return r.Charging ? "windup--charge" : r.WindupHeavy ? "windup--heavy" : r.Channeling ? "windup--channel" : "windup--light";
        }

        /// <summary>Show what 'r' is winding up as of 'clock' (the playback clock). False: nothing.</summary>
        public bool Show(UnitHudModel.UnitReadout r, float clock)
        {
            bool winding = !r.Dead && r.WindupName != null;
            UiSpace.Show(this, winding);
            if (!winding) return false;

            string kind = KindClass(r);
            if (kind != kindClass)
            {
                if (kindClass != null) RemoveFromClassList(kindClass);
                kindClass = kind;
                AddToClassList(kind);
            }
            bool heavy = kind == "windup--heavy", channel = kind == "windup--channel";
            float left = Mathf.Max(0f, r.WindupEnd - clock);
            float fill = r.WindupFull > 0f ? Mathf.Clamp01(1f - left / r.WindupFull) : 1f;
            EnableInClassList("windup--flash", !channel && fill > 0.8f && Mathf.Repeat(Time.unscaledTime * 8f, 1f) < 0.5f);
            EnableInClassList("windup--pulse", heavy && Mathf.Sin(Time.unscaledTime * 12f) > 0f);
            if (channel) fill = 1f - fill;

            label.text = r.Charging ? GameText.Format("hud.windup.charge", "{0}  {1:0}%", r.WindupName, fill * 100f)
                : r.Channeling ? GameText.Format("hud.windup.channel", "{0} (channel)  {1:0.00}s", r.WindupName, left)
                : GameText.Format("hud.windup.time", "{0}  {1:0.00}s", r.WindupName, left);
            bar.Fill(fill);

            if (r.WindupAttack != iconKind)
            {
                iconKind = r.WindupAttack;
                UiSpace.Show(icon, iconKind != WindupKind.None);
                if (iconKind != WindupKind.None) icon.style.backgroundImage = new StyleBackground(iconKind == WindupKind.Ranged ? HudIcons.Ranged : HudIcons.Melee);
            }
            return true;
        }
    }
}
