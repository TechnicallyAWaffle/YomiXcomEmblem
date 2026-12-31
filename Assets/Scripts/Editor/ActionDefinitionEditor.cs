using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Which of an ability's sections are worth showing: the common ones always; a specialist one (ActionSection, one per
/// [Header] group) when its behavior reads it (ActionBehavior.Sections) or the asset has anything set in it (so nothing
/// that is set is ever hidden); everything when "Show every section" is on. Shared by the ability Inspector and the
/// Tuning window's Details.
/// </summary>
public static class ActionSectionView
{
    private const string ShowAllKey = "TacticsGame.ActionSections.ShowAll";

    /// <summary>"Show every section", remembered per machine.</summary>
    public static bool ShowAll
    {
        get { return EditorPrefs.GetBool(ShowAllKey, false); }
        set { EditorPrefs.SetBool(ShowAllKey, value); }
    }

    // Header text (its start) -> the section it opens. Headers not listed are common sections.
    private static readonly KeyValuePair<string, ActionSection>[] Headers =
    {
        new KeyValuePair<string, ActionSection>("Forms", ActionSection.Forms),
        new KeyValuePair<string, ActionSection>("Area", ActionSection.Area),
        new KeyValuePair<string, ActionSection>("Aura", ActionSection.Aura),
        new KeyValuePair<string, ActionSection>("Summon", ActionSection.Summon),
        new KeyValuePair<string, ActionSection>("Guard break", ActionSection.GuardBreak),
        new KeyValuePair<string, ActionSection>("Channel", ActionSection.Channel),
        new KeyValuePair<string, ActionSection>("Aerial slam", ActionSection.AerialSlam),
        new KeyValuePair<string, ActionSection>("Support", ActionSection.Support),
        new KeyValuePair<string, ActionSection>("Traps", ActionSection.Traps),
        new KeyValuePair<string, ActionSection>("Linked action", ActionSection.LinkedAction),
        new KeyValuePair<string, ActionSection>("Schemas", ActionSection.Schemas),
        new KeyValuePair<string, ActionSection>("Charge", ActionSection.Charge),
        new KeyValuePair<string, ActionSection>("Projectiles", ActionSection.Projectiles),
    };

    private static Dictionary<string, ActionSection> sectionOfField;

    /// <summary>The section a top-level ActionDefinition field belongs to (None: a common one).</summary>
    public static ActionSection SectionOf(string fieldName)
    {
        if (sectionOfField == null)
        {
            sectionOfField = new Dictionary<string, ActionSection>();
            var current = ActionSection.None;
            foreach (var f in typeof(ActionDefinition).GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).OrderBy(f => f.MetadataToken))
            {
                var header = f.GetCustomAttribute<HeaderAttribute>();
                if (header != null)
                {
                    current = ActionSection.None;
                    foreach (var h in Headers) if (header.header.StartsWith(h.Key)) { current = h.Value; break; }
                }
                sectionOfField[f.Name] = current;
            }
        }
        ActionSection s;
        return sectionOfField.TryGetValue(fieldName ?? "", out s) ? s : ActionSection.None;
    }

    private static SerializedObject defaults;

    /// <summary>The sections to show for this ability: its behavior's, plus every section it has a non-default value in.</summary>
    public static ActionSection Shown(SerializedObject so)
    {
        var def = so.targetObject as ActionDefinition;
        var shown = def != null ? ActionBehaviors.Get(def.BehaviorId).Sections : ActionSection.None;
        if (defaults == null || defaults.targetObject == null)
        {
            var fresh = ScriptableObject.CreateInstance<ActionDefinition>();
            fresh.hideFlags = HideFlags.HideAndDontSave;
            defaults = new SerializedObject(fresh);
        }
        var it = so.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            var section = SectionOf(it.name);
            if (section == ActionSection.None || (shown & section) != 0) continue;
            var d = defaults.FindProperty(it.propertyPath);
            if (d == null || !SerializedProperty.DataEquals(it, d)) shown |= section;
        }
        return shown;
    }

    /// <summary>Should this top-level property be drawn, given the sections shown?</summary>
    public static bool Visible(SerializedProperty p, ActionSection shown)
    {
        if (ShowAll) return true;
        var section = SectionOf(p.name);
        return section == ActionSection.None || (shown & section) != 0;
    }

    /// <summary>The toggle and a line naming the sections folded away.</summary>
    public static void DrawHeader(SerializedObject so, ActionSection shown)
    {
        var def = so.targetObject as ActionDefinition;
        EditorGUILayout.BeginHorizontal();
        bool all = EditorGUILayout.ToggleLeft("Show every section", ShowAll, GUILayout.Width(150f));
        if (all != ShowAll) ShowAll = all;
        if (!ShowAll)
        {
            var hidden = Headers.Select(h => h.Value).Distinct().Where(s => (shown & s) == 0).Select(s => ObjectNames.NicifyVariableName(s.ToString())).ToArray();
            if (hidden.Length > 0)
                EditorGUILayout.LabelField("Not used by " + (def != null ? def.BehaviorId : "this behavior") + ": " + string.Join(", ", hidden), EditorStyles.miniLabel);
        }
        EditorGUILayout.EndHorizontal();
    }
}

/// <summary>The ability Inspector: the common sections, and only the specialist ones its behavior uses or it has set
/// (ActionSectionView).</summary>
[CustomEditor(typeof(ActionDefinition))]
[CanEditMultipleObjects]
public class ActionDefinitionEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var shown = ActionSectionView.Shown(serializedObject);
        ActionSectionView.DrawHeader(serializedObject, shown);
        var it = serializedObject.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.name == "m_Script")
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(it);
                continue;
            }
            if (!ActionSectionView.Visible(it, shown)) continue;
            EditorGUILayout.PropertyField(it, true);
        }
        serializedObject.ApplyModifiedProperties();
    }
}
