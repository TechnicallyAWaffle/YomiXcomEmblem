using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// A long IMGUI list inside a scroll view, drawn only where it is on screen: rows on (or near) the view are drawn, and the
/// rest become empty space of the height they last had, so the scroll bar and every position stay where they were.
///   - Which rows are drawn is decided on the Layout pass and kept for the event and Repaint passes after it (IMGUI needs
///     the same controls in each pass of one event).
///   - A row's height is measured on Repaint (from its top to the next row's) and remembered by its key; a row never drawn
///     yet counts as the estimate. Give a row a new key when its height changes a lot (opened, filtered differently).
///   - IMGUI tells fields apart by the order they are drawn in, so when the drawn rows change while a field of the list
///     has keyboard focus, the focus is dropped: typing can't carry on into another row's field.
/// Used by the Tuning &amp; Text window.
/// </summary>
public class CulledRows
{
    public struct Row
    {
        public string Key;
        public Action Draw;
        public Row(string key, Action draw) { Key = key; Draw = draw; }
    }

    /// <summary>How far past the view, above and below, rows are still drawn (pixels): a little, for rows whose height
    /// is still the estimate.</summary>
    private const float Margin = 60f;

    private readonly float estimate;
    private readonly Dictionary<string, float> heights = new Dictionary<string, float>();
    private float top;                      // the list's top in the scroll view's content, as of the last Repaint
    private bool[] drawn = new bool[0];
    private int firstDrawn = -1, lastDrawn = -1;
    private int idFrom, idTo;               // the control ids the list's fields had on the last Layout

    /// <param name="estimate">The height of a row not measured yet.</param>
    public CulledRows(float estimate) { this.estimate = estimate; }

    /// <summary>Draw 'rows' at this point of a scroll view scrolled to 'scroll', whose visible area is 'viewHeight' tall.</summary>
    public void Draw(List<Row> rows, Vector2 scroll, float viewHeight)
    {
        var type = Event.current.type;   // as the pass began (a row may Use() the event)
        if (type == EventType.Layout || drawn.Length != rows.Count) Plan(rows, scroll.y, viewHeight);
        var marker = GUILayoutUtility.GetRect(0f, 0f);
        if (type == EventType.Repaint) top = marker.y;
        int from = GUIUtility.GetControlID(FocusType.Passive);

        float skip = 0f;
        int prev = -1;
        Rect prevRect = default(Rect);
        for (int i = 0; i < rows.Count; i++)
        {
            if (!drawn[i])
            {
                skip += HeightOf(rows[i].Key);
                continue;
            }
            if (skip > 0f) { GUILayout.Space(skip); skip = 0f; }
            var r = EditorGUILayout.BeginVertical();
            rows[i].Draw();
            EditorGUILayout.EndVertical();
            if (type != EventType.Repaint) continue;
            if (prev >= 0)
            {
                // From its top to the next row's: margins included. One followed by skipped space: its own height.
                heights[rows[prev].Key] = prev == i - 1 ? r.y - prevRect.y : prevRect.height + 2f;
            }
            prev = i; prevRect = r;
        }
        if (type == EventType.Repaint && prev >= 0) heights[rows[prev].Key] = prevRect.height + 2f;
        if (skip > 0f) GUILayout.Space(skip);
        if (type == EventType.Layout) { idFrom = from; idTo = GUIUtility.GetControlID(FocusType.Passive); }
    }

    private float HeightOf(string key)
    {
        float h;
        return heights.TryGetValue(key, out h) ? h : estimate;
    }

    private void Plan(List<Row> rows, float scrollY, float viewHeight)
    {
        if (drawn.Length != rows.Count) drawn = new bool[rows.Count];
        float from = scrollY - Margin, to = scrollY + viewHeight + Margin;
        float y = top;
        int first = -1, last = -1;
        for (int i = 0; i < rows.Count; i++)
        {
            float h = HeightOf(rows[i].Key);
            drawn[i] = y + h >= from && y <= to;
            if (drawn[i]) { if (first < 0) first = i; last = i; }
            y += h;
        }
        bool moved = first != firstDrawn || last != lastDrawn;
        firstDrawn = first; lastDrawn = last;
        int focused = GUIUtility.keyboardControl;
        if (moved && focused != 0 && focused > idFrom && focused < idTo)
        {
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
        }
    }
}
