using UnityEngine;
using UnityEngine.UIElements;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>One Schema a unit holds, over its nameplate (HudNameplate): its picture on a banner in its colour, cut into a
    /// swallowtail at the foot. Its size is BattleHud.uss's (np__schema).</summary>
    public class SchemaBanner : VisualElement
    {
        private const float Tail = 0.2f, Border = 1.5f;
        private readonly VisualElement icon = new VisualElement { pickingMode = PickingMode.Ignore };

        public SchemaDefinition Schema { get; private set; }

        public SchemaBanner()
        {
            AddToClassList("np__schema");
            pickingMode = PickingMode.Ignore;
            icon.AddToClassList("np__schema-icon");
            Add(icon);
            generateVisualContent += Draw;
        }

        public void Show(SchemaDefinition s)
        {
            EnableInClassList("hidden", s == null);
            if (s == Schema) return;
            Schema = s;
            if (s == null) return;
            icon.style.backgroundImage = s.Icon != null ? new StyleBackground(s.Icon) : new StyleBackground(StyleKeyword.None);
            MarkDirtyRepaint();
        }

        private void Draw(MeshGenerationContext c)
        {
            if (Schema == null) return;
            var r = contentRect;
            float inset = Border * 0.5f, top = inset, foot = r.height - inset;
            var p = c.painter2D;
            p.fillColor = Color.Lerp(Color.black, Schema.Color, 0.45f);
            p.strokeColor = Schema.Color;
            p.lineWidth = Border;
            p.lineJoin = LineJoin.Miter;
            p.BeginPath();
            p.MoveTo(new Vector2(inset, top));
            p.LineTo(new Vector2(r.width - inset, top));
            p.LineTo(new Vector2(r.width - inset, foot));
            p.LineTo(new Vector2(r.width * 0.5f, foot - r.height * Tail));
            p.LineTo(new Vector2(inset, foot));
            p.ClosePath();
            p.Fill();
            p.Stroke();
        }
    }
}
