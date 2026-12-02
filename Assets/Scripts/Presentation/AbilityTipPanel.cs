using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// What one popup shows: a title (with an optional tag after it, e.g. the Forsaken's form), its words, its stat sections
    /// (AbilityTipView), and, for a plain button (Move, Wait...), a line of stats and a warning instead.
    /// </summary>
    public class TipContent
    {
        public string Title, Tag, Body, Stats, Warning;
        public List<TipSection> Sections;

        /// <summary>An ability's popup: its name, Description and numbers ('who': that unit's, upgrades in; 'tag': after the name).</summary>
        public static TipContent For(ActionDefinition def, Unit who = null, BattleSimulation sim = null, string tag = null)
        {
            return new TipContent
            {
                Title = def.DisplayName, Tag = tag,
                Body = string.IsNullOrEmpty(def.Description) ? null : def.Description,
                Sections = AbilityTipView.Build(def, who, sim),
            };
        }
    }

    /// <summary>
    /// Draws a popup (TipContent): the one look every ability popup has, in battle (PlayerOrdersUI) and on the campaign screens
    /// (CampaignScreens). Callers choose where it goes; this measures and draws it: the USE chips, the big headline cells, the
    /// stat grid, the cost, and the notes and text under them.
    /// </summary>
    public static class AbilityTipPanel
    {
        public const float Width = 420f, MaxWidth = 900f;
        private const float Pad = 9f, CellGap = 4f, SectionGap = 7f, MinCellWidth = 128f;

        // Row and line heights, measured from the styles' fonts (Styles): a fixed height cut labels off at the bottom on
        // screens whose UI scale rounds the text a pixel or two taller than the one it was tuned on.
        private static float cellLabelHeight, cellValueHeight, chipValueHeight, bigValueHeight, bigLabelLine, sectionTitleHeight;
        private static float CellHeight { get { return 2f + cellLabelHeight + cellValueHeight; } }
        private static float ChipHeight { get { return 1f + cellLabelHeight + chipValueHeight; } }
        private static float BigHeight { get { return 2f + bigValueHeight + bigLabelLine * 2f + 3f; } }   // room for a blurb wrapped onto two lines

        private static GUIStyle titleStyle, bodyStyle, statsStyle, warnStyle, sectionStyle, cellLabel, cellValue, chipValue, bigValue, bigLabel, noteStyle;

        /// <summary>A one-line label's height in 'style': its font's line, its padding, and a margin for rounding.</summary>
        private static float LineHeight(GUIStyle style) { return Mathf.Ceil(style.lineHeight) + style.padding.vertical + 2f; }

        private static void Styles()
        {
            if (titleStyle != null) return;
            titleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, wordWrap = true, fontSize = 15, richText = true };
            bodyStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            statsStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 };
            statsStyle.normal.textColor = new Color(0.75f, 0.85f, 1f);
            warnStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
            warnStyle.normal.textColor = new Color(1f, 0.75f, 0.4f);
            sectionStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, fontStyle = FontStyle.Bold };
            sectionStyle.normal.textColor = new Color(1f, 0.85f, 0.45f, 0.9f);
            cellLabel = new GUIStyle(GUI.skin.label) { fontSize = 10, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip, wordWrap = false };
            cellLabel.normal.textColor = new Color(0.7f, 0.75f, 0.85f);
            cellValue = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Clip, richText = true, wordWrap = false };
            cellValue.normal.textColor = Color.white;
            chipValue = new GUIStyle(cellValue) { fontSize = 12 };
            bigValue = new GUIStyle(GUI.skin.label) { fontSize = 21, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Clip, richText = true };
            bigValue.normal.textColor = Color.white;
            bigLabel = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.UpperCenter, clipping = TextClipping.Clip };
            bigLabel.normal.textColor = new Color(0.8f, 0.82f, 0.9f);
            noteStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 12 };
            noteStyle.normal.textColor = new Color(0.85f, 0.88f, 0.95f);

            cellLabelHeight = LineHeight(cellLabel);
            cellValueHeight = LineHeight(cellValue);
            chipValueHeight = LineHeight(chipValue);
            bigValueHeight = LineHeight(bigValue);
            bigLabelLine = Mathf.Ceil(bigLabel.lineHeight);
            sectionTitleHeight = LineHeight(sectionStyle);
        }

        private static string TitleText(TipContent c) { return string.IsNullOrEmpty(c.Tag) ? c.Title : c.Title + "  <color=#B9A6E6>(" + c.Tag + ")</color>"; }
        private static string Bullets(List<string> notes) { return string.Join("\n", notes.Select(n => "• " + n).ToArray()); }

        // Grid cells per row for an inner width: 3 at the usual width, more as the popup widens.
        private static int Columns(float inner) { return Mathf.Max(3, Mathf.FloorToInt((inner + CellGap) / (MinCellWidth + CellGap))); }
        private static int PerRow(TipSection s, int cols) { return s.Kind == TipSectionKind.Chips ? cols + 2 : s.Kind == TipSectionKind.Headline ? Mathf.Max(1, Mathf.Min(AbilityTipView.MaxHeadline, s.Cells.Count)) : cols; }
        private static float RowHeight(TipSection s) { return s.Kind == TipSectionKind.Chips ? ChipHeight : s.Kind == TipSectionKind.Headline ? BigHeight : CellHeight; }
        private static float TitleHeight(TipSection s) { return string.IsNullOrEmpty(s.Title) ? 2f : sectionTitleHeight; }

        private static float SectionHeight(TipSection s, float inner, int cols)
        {
            int rows = Mathf.CeilToInt(s.Cells.Count / (float)PerRow(s, cols));
            float h = TitleHeight(s) + rows * (RowHeight(s) + CellGap);
            if (s.Notes.Count > 0) h += noteStyle.CalcHeight(new GUIContent(Bullets(s.Notes)), inner - 8f) + 2f;
            if (!string.IsNullOrEmpty(s.Text)) h += noteStyle.CalcHeight(new GUIContent(s.Text), inner - 8f) + 2f;
            return h;
        }

        private static float TextHeight(GUIStyle style, string text, float inner, float extra) { return string.IsNullOrEmpty(text) ? 0f : style.CalcHeight(new GUIContent(text), inner) + extra; }

        /// <summary>The popup's height at 'width'.</summary>
        public static float Height(TipContent c, float width)
        {
            Styles();
            float inner = width - Pad * 2f;
            int cols = Columns(inner);
            float h = Pad * 2f + 2f + titleStyle.CalcHeight(new GUIContent(TitleText(c)), inner)
                      + TextHeight(bodyStyle, c.Body, inner, 4f) + TextHeight(statsStyle, c.Stats, inner, 2f) + TextHeight(warnStyle, c.Warning, inner, 2f);
            if (c.Sections != null) foreach (var s in c.Sections) h += SectionHeight(s, inner, cols) + SectionGap;
            return h;
        }

        /// <summary>
        /// The narrowest width, from Width up to 'maxWidth' a step at a time, at which the popup is no taller than
        /// 'maxHeight' (a long popup on a short screen widens rather than running off it); 'maxWidth' if none is.
        /// </summary>
        public static float WidthToFit(TipContent c, float maxHeight, float maxWidth)
        {
            maxWidth = Mathf.Max(Width, maxWidth);
            float width = Width;
            while (width < maxWidth - 0.5f && Height(c, width) > maxHeight) width = Mathf.Min(maxWidth, width + 120f);
            return width;
        }

        /// <summary>Draws the popup in 'box' (its width from WidthToFit or Width, its height from Height).</summary>
        public static void Draw(Rect box, TipContent c)
        {
            Styles();
            Fill(box, new Color(0.08f, 0.08f, 0.1f, 1f));   // solid, so nothing behind the popup shows through
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.97f);
            GUI.Box(box, GUIContent.none);
            GUI.color = old;

            float inner = box.width - Pad * 2f, left = box.x + Pad, cy = box.y + Pad;
            int cols = Columns(inner);
            string title = TitleText(c);
            float h = titleStyle.CalcHeight(new GUIContent(title), inner);
            GUI.Label(new Rect(left, cy, inner, h), title, titleStyle); cy += h;
            h = TextHeight(bodyStyle, c.Body, inner, 4f);
            if (h > 0f) { GUI.Label(new Rect(left, cy, inner, h), c.Body, bodyStyle); cy += h; }
            if (c.Sections != null)
                foreach (var s in c.Sections) cy += DrawSection(s, left, cy, inner, cols) + SectionGap;
            h = TextHeight(statsStyle, c.Stats, inner, 2f);
            if (h > 0f) { GUI.Label(new Rect(left, cy, inner, h), c.Stats, statsStyle); cy += h; }
            h = TextHeight(warnStyle, c.Warning, inner, 2f);
            if (h > 0f) GUI.Label(new Rect(left, cy, inner, h), c.Warning, warnStyle);
        }

        // One section: a faint panel with its heading, its cells in rows, then any notes and text. Returns its height.
        private static float DrawSection(TipSection s, float left, float cy, float inner, int cols)
        {
            float sh = SectionHeight(s, inner, cols);
            Fill(new Rect(left - 3f, cy - 1f, inner + 6f, sh + 2f), new Color(1f, 1f, 1f, 0.04f));
            Fill(new Rect(left - 3f, cy - 1f, 2f, sh + 2f), new Color(1f, 0.85f, 0.45f, 0.6f));
            if (!string.IsNullOrEmpty(s.Title)) GUI.Label(new Rect(left + 2f, cy, inner, sectionTitleHeight), s.Title, sectionStyle);
            float ry = cy + TitleHeight(s);
            int per = PerRow(s, cols); float rh = RowHeight(s);
            float cw = (inner - CellGap * (per - 1)) / per;
            for (int i = 0; i < s.Cells.Count; i++)
            {
                var c = s.Cells[i];
                var cell = new Rect(left + (i % per) * (cw + CellGap), ry + (i / per) * (rh + CellGap), cw, rh);
                if (s.Kind == TipSectionKind.Headline) { DrawBig(cell, c); continue; }
                Fill(cell, new Color(0f, 0f, 0f, 0.35f));
                // The label on top, the value under it: each its own measured line, neither overlapping the other.
                if (s.Kind == TipSectionKind.Chips)
                {
                    DrawFitted(new Rect(cell.x + 4f, cell.y, cell.width - 6f, cellLabelHeight), c.Label, cellLabel);
                    DrawFitted(new Rect(cell.x + 4f, cell.y + cellLabelHeight - 2f, cell.width - 6f, chipValueHeight), AbilityTipView.ValueText(c), chipValue);
                    continue;
                }
                DrawFitted(new Rect(cell.x + 5f, cell.y + 1f, cell.width - 8f, cellLabelHeight), c.Label, cellLabel);
                DrawFitted(new Rect(cell.x + 5f, cell.y + cellLabelHeight - 1f, cell.width - 8f, cellValueHeight), AbilityTipView.ValueText(c), cellValue);
            }
            float ny = ry + Mathf.CeilToInt(s.Cells.Count / (float)per) * (rh + CellGap);
            if (s.Notes.Count > 0)
            {
                string notes = Bullets(s.Notes);
                float nh = noteStyle.CalcHeight(new GUIContent(notes), inner - 8f);
                GUI.Label(new Rect(left + 4f, ny, inner - 8f, nh), notes, noteStyle);
                ny += nh + 2f;
            }
            if (!string.IsNullOrEmpty(s.Text))
                GUI.Label(new Rect(left + 4f, ny, inner - 8f, noteStyle.CalcHeight(new GUIContent(s.Text), inner - 8f)), s.Text, noteStyle);
            return sh;
        }

        // A headline cell: a big number over its blurb, centred, on a brighter panel. A long blurb drops a size, then wraps
        // onto a second line, so it is never cut off.
        private static void DrawBig(Rect cell, TipCell c)
        {
            Fill(cell, new Color(0.25f, 0.2f, 0.32f, 0.55f));
            GUI.Label(new Rect(cell.x, cell.y + 2f, cell.width, bigValueHeight), AbilityTipView.ValueText(c), bigValue);
            var labelRect = new Rect(cell.x + 2f, cell.y + 1f + bigValueHeight, cell.width - 4f, cell.height - 2f - bigValueHeight);
            int size = bigLabel.fontSize;
            if (bigLabel.CalcSize(new GUIContent(c.Label)).x > labelRect.width) bigLabel.fontSize = size - 1;
            bigLabel.wordWrap = bigLabel.CalcSize(new GUIContent(c.Label)).x > labelRect.width;
            GUI.Label(labelRect, c.Label, bigLabel);
            bigLabel.fontSize = size; bigLabel.wordWrap = false;
        }

        /// <summary>One line of text in 'rect': a size or two smaller if it is too wide at the style's own (never wrapped onto a
        /// second line the cell has no room for); still too wide, it is clipped at the cell's edge.</summary>
        private static void DrawFitted(Rect rect, string text, GUIStyle style)
        {
            int size = style.fontSize;
            var content = new GUIContent(text);
            while (style.fontSize > size - 2 && style.CalcSize(content).x > rect.width) style.fontSize--;
            GUI.Label(rect, content, style);
            style.fontSize = size;
        }

        private static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
