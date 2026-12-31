using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// An ability's fields, drawn by section (each field names its own: SectionAttribute) in the groups listed here, each a
/// foldout; a closed one says what is set in it. A common section always shows; a specialist one when the ability's behavior
/// reads it (ActionBehavior.Sections) or the asset has anything set in it (so nothing that is set is ever hidden); everything
/// when "Show every section" is on. Shared by the ability Inspector and the Tuning window's Details.
/// </summary>
public static class ActionSectionView
{
    private struct Entry
    {
        public ActionSection Section;
        public string Title;
        public bool Common;
    }

    private class Group
    {
        public string Title;
        public bool OpenAtFirst;
        public Entry[] Entries;
    }

    private static Entry Common(ActionSection section, string title) { return new Entry { Section = section, Title = title, Common = true }; }
    private static Entry Special(ActionSection section, string title) { return new Entry { Section = section, Title = title }; }

    // The groups, top to bottom, and the sections in each. A field of a section missing here still shows, under "Other".
    private static readonly Group[] Groups =
    {
        new Group { Title = "Identity and behavior", OpenAtFirst = true, Entries = new[]
        {
            Common(ActionSection.Identity, "Identity"),
            Common(ActionSection.BehaviorNumbers, "Behavior numbers"),
        } },
        new Group { Title = "Targeting, timing and cost", OpenAtFirst = true, Entries = new[]
        {
            Common(ActionSection.Targeting, "Targeting"),
            Common(ActionSection.Timing, "Timing (seconds, before the unit's action speed)"),
            Common(ActionSection.Cost, "Cost"),
            Common(ActionSection.Requirements, "Required status"),
        } },
        new Group { Title = "Hit", OpenAtFirst = true, Entries = new[]
        {
            Common(ActionSection.Hit, "Hit"),
            Special(ActionSection.GuardBreak, "Guard break"),
            Special(ActionSection.Support, "Healing and displacement"),
            Common(ActionSection.Weakpoints, "Weakpoints"),
        } },
        new Group { Title = "Statuses", OpenAtFirst = true, Entries = new[]
        {
            Common(ActionSection.Statuses, "Statuses"),
            Special(ActionSection.Schemas, "Schemas"),
        } },
        new Group { Title = "Area, aura and projectiles", Entries = new[]
        {
            Special(ActionSection.Area, "Area"),
            Special(ActionSection.Aura, "Aura (a dome around the user, or left at the target)"),
            Special(ActionSection.Projectiles, "Projectiles"),
            Special(ActionSection.Traps, "Traps"),
            Special(ActionSection.Summon, "Summon"),
        } },
        new Group { Title = "Channel and charge", Entries = new[]
        {
            Special(ActionSection.Channel, "Channel"),
            Special(ActionSection.Charge, "Charge"),
            Special(ActionSection.AerialSlam, "Aerial slam (Displace Distance is its height)"),
        } },
        new Group { Title = "Chains and links", Entries = new[]
        {
            Common(ActionSection.Links, "Follow-ups and linked abilities"),
            Special(ActionSection.LinkedAction, "Linked action"),
            Special(ActionSection.Forms, "Forms (the Forsaken)"),
        } },
        new Group { Title = "Transcend", Entries = new[] { Common(ActionSection.Transcend, "Transcend") } },
        new Group { Title = "Presentation and text", Entries = new[]
        {
            Common(ActionSection.Text, "Text"),
            Common(ActionSection.Presentation, "Presentation"),
        } },
        new Group { Title = "Other", OpenAtFirst = true, Entries = new[] { Common(ActionSection.None, "Other") } },
    };

    private static readonly HashSet<ActionSection> Listed = new HashSet<ActionSection>(Groups.SelectMany(g => g.Entries).Select(e => e.Section));

    // ---- what is remembered per machine

    private const string PrefPrefix = "TacticsGame.ActionSections.";

    /// <summary>"Show every section".</summary>
    private static bool ShowAll
    {
        get { return EditorPrefs.GetBool(PrefPrefix + "ShowAll", false); }
        set { EditorPrefs.SetBool(PrefPrefix + "ShowAll", value); }
    }

    private static bool IsOpen(Group g) { return EditorPrefs.GetBool(PrefPrefix + "Open." + g.Title, g.OpenAtFirst); }
    private static void SetOpen(Group g, bool open) { EditorPrefs.SetBool(PrefPrefix + "Open." + g.Title, open); }

    // ---- which fields are where

    private static Dictionary<string, ActionSection> sectionOfField;

    /// <summary>The section a top-level ActionDefinition field is in (None, "Other": it names none, or one no group lists).</summary>
    private static ActionSection SectionOf(string fieldName)
    {
        if (sectionOfField == null)
        {
            sectionOfField = new Dictionary<string, ActionSection>();
            foreach (var f in typeof(ActionDefinition).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                var section = f.GetCustomAttribute<SectionAttribute>();
                sectionOfField[f.Name] = section != null && Listed.Contains(section.Section) ? section.Section : ActionSection.None;
            }
        }
        ActionSection s;
        return sectionOfField.TryGetValue(fieldName, out s) ? s : ActionSection.None;
    }

    private static SerializedObject defaults;

    /// <summary>Is this top-level field set to anything but what a new ability has?</summary>
    private static bool IsSet(SerializedProperty p)
    {
        if (defaults == null || defaults.targetObject == null)
        {
            var fresh = ScriptableObject.CreateInstance<ActionDefinition>();
            fresh.hideFlags = HideFlags.HideAndDontSave;
            defaults = new SerializedObject(fresh);
        }
        var d = defaults.FindProperty(p.propertyPath);
        return d == null || p.hasMultipleDifferentValues || !SerializedProperty.DataEquals(p, d);
    }

    // ---- drawing

    /// <summary>
    /// Every field of the ability by section. 'draw' draws one field; 'wants' (optional) leaves fields out, and with them the
    /// sections and groups that have none left.
    /// </summary>
    public static void Draw(SerializedObject so, Action<SerializedProperty> draw, Func<SerializedProperty, bool> wants = null)
    {
        var fields = new Dictionary<ActionSection, List<SerializedProperty>>();
        var it = so.GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
        {
            if (it.name == "m_Script") continue;
            var section = SectionOf(it.name);
            List<SerializedProperty> list;
            if (!fields.TryGetValue(section, out list)) fields[section] = list = new List<SerializedProperty>();
            list.Add(it.Copy());
        }

        var read = ActionSection.None;   // the specialist sections its behavior reads (any of theirs, with several abilities selected)
        foreach (var o in so.targetObjects) read |= ActionBehaviors.Get(((ActionDefinition)o).BehaviorId).Sections;
        Func<Entry, bool> shows = e => e.Common || ShowAll || (read & e.Section) != 0 || (fields.ContainsKey(e.Section) && fields[e.Section].Exists(IsSet));

        DrawShowAll(Groups.SelectMany(g => g.Entries).Where(e => !shows(e)));
        foreach (var g in Groups)
        {
            var parts = new List<KeyValuePair<Entry, List<SerializedProperty>>>();
            foreach (var e in g.Entries)
            {
                List<SerializedProperty> list;
                if (!fields.TryGetValue(e.Section, out list) || !shows(e)) continue;
                if (wants != null) list = list.FindAll(p => wants(p));
                if (list.Count > 0) parts.Add(new KeyValuePair<Entry, List<SerializedProperty>>(e, list));
            }
            if (parts.Count == 0) continue;

            bool wasOpen = IsOpen(g), open = DrawFoldout(g.Title, wasOpen, wasOpen ? null : Summary(parts.SelectMany(p => p.Value)));
            if (open != wasOpen) SetOpen(g, open);
            if (!wasOpen) continue;   // as this pass began: IMGUI needs the same controls in each pass of one event
            EditorGUI.indentLevel++;
            foreach (var part in parts)
            {
                if (part.Key.Title != g.Title) EditorGUILayout.LabelField(part.Key.Title, EditorStyles.miniBoldLabel);
                foreach (var p in part.Value) draw(p);
            }
            EditorGUI.indentLevel--;
            EditorGUILayout.Space(4f);
        }
    }

    /// <summary>The toggle, and a line naming the sections left out.</summary>
    private static void DrawShowAll(IEnumerable<Entry> leftOut)
    {
        var names = leftOut.Select(e => ObjectNames.NicifyVariableName(e.Section.ToString())).ToArray();
        bool was = ShowAll, now = EditorGUILayout.ToggleLeft("Show every section", was);
        if (now != was) ShowAll = now;
        if (!was) EditorGUILayout.LabelField(names.Length > 0 ? "Not used by this ability: " + string.Join(", ", names) : " ", EditorStyles.wordWrappedMiniLabel);
    }

    private static GUIStyle foldout;

    private static bool DrawFoldout(string title, bool open, string summary)
    {
        if (foldout == null) foldout = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
        var rect = EditorGUI.IndentedRect(EditorGUILayout.GetControlRect());
        int indent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;   // the rect has it already
        if (!string.IsNullOrEmpty(summary))
        {
            float left = foldout.CalcSize(new GUIContent(title)).x + 8f;
            EditorGUI.LabelField(new Rect(rect.x + left, rect.y, Mathf.Max(0f, rect.width - left), rect.height), new GUIContent(summary, summary), EditorStyles.miniLabel);
        }
        open = EditorGUI.Foldout(rect, open, title, true, foldout);
        EditorGUI.indentLevel = indent;
        return open;
    }

    /// <summary>What is set among these fields, in a line: "Channel Seconds 2.5, Lands After Channel".</summary>
    private static string Summary(IEnumerable<SerializedProperty> fields)
    {
        return string.Join(", ", fields.Where(IsSet).Select(p => (p.displayName + " " + ValueOf(p)).TrimEnd()));
    }

    private static string ValueOf(SerializedProperty p)
    {
        if (p.hasMultipleDifferentValues) return "(several)";
        switch (p.propertyType)
        {
            case SerializedPropertyType.Float: return p.floatValue.ToString("0.###");
            case SerializedPropertyType.Integer: return p.intValue.ToString();
            case SerializedPropertyType.Boolean: return p.boolValue ? "" : "off";
            case SerializedPropertyType.Enum: return p.enumValueIndex >= 0 && p.enumValueIndex < p.enumDisplayNames.Length ? p.enumDisplayNames[p.enumValueIndex] : "";
            case SerializedPropertyType.ObjectReference: return p.objectReferenceValue != null ? p.objectReferenceValue.name : "";
            case SerializedPropertyType.Generic: return p.isArray ? "(" + p.arraySize + ")" : "";
            default: return "";   // text: that it is set is enough
        }
    }
}

/// <summary>The ability Inspector: its fields by section (ActionSectionView).</summary>
[CustomEditor(typeof(ActionDefinition))]
[CanEditMultipleObjects]
public class ActionDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(serializedObject.FindProperty("m_Script"));
        ActionSectionView.Draw(serializedObject, p => EditorGUILayout.PropertyField(p, true));
        serializedObject.ApplyModifiedProperties();
    }
}
