using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;

/// <summary>
/// Id fields as lists to pick from (the attributes in Core/ContentAttributes.cs), so a typo can't be made. A value that
/// isn't in the list (an id since removed or renamed) is kept and shown in red as "(unknown)" until it is changed; Validate
/// Content reports it too.
/// </summary>
public abstract class IdPopupDrawer : PropertyDrawer
{
    /// <summary>The ids to offer, in order, and how each is labelled.</summary>
    protected abstract IEnumerable<KeyValuePair<string, string>> Options();

    /// <summary>Room taken at the right of the field for an extra control (StatusIdDrawer's +).</summary>
    protected virtual float ExtraWidth { get { return 0f; } }
    protected virtual void DrawExtra(Rect rect, SerializedProperty property) { }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        if (property.propertyType != SerializedPropertyType.String) { EditorGUI.PropertyField(position, property, label); return; }
        var options = Options().ToList();
        string value = property.stringValue ?? "";
        int at = options.FindIndex(o => o.Key == value);
        bool unknown = at < 0;
        if (unknown) { options.Insert(0, new KeyValuePair<string, string>(value, "(unknown) " + value)); at = 0; }

        var field = new Rect(position.x, position.y, position.width - ExtraWidth, position.height);
        EditorGUI.BeginProperty(field, label, property);
        var color = GUI.color;
        if (unknown) GUI.color = new Color(1f, 0.55f, 0.5f);
        int now = EditorGUI.Popup(field, label, at, options.Select(o => new GUIContent(o.Value)).ToArray());
        GUI.color = color;
        if (now != at) property.stringValue = options[now].Key;
        EditorGUI.EndProperty();
        if (ExtraWidth > 0f) DrawExtra(new Rect(field.xMax + 2f, position.y, ExtraWidth - 2f, position.height), property);
    }

    protected static KeyValuePair<string, string> O(string id, string label = null) { return new KeyValuePair<string, string>(id, label ?? id); }
}

[CustomPropertyDrawer(typeof(BehaviorIdAttribute))]
public class BehaviorIdDrawer : IdPopupDrawer
{
    protected override IEnumerable<KeyValuePair<string, string>> Options()
    {
        return ActionBehaviors.Ids.OrderBy(id => id).Select(id => O(id));
    }
}

[CustomPropertyDrawer(typeof(AIStyleAttribute))]
public class AIStyleDrawer : IdPopupDrawer
{
    protected override IEnumerable<KeyValuePair<string, string>> Options()
    {
        yield return O("", "(basic AI)");
        yield return O(UnitAIs.Auto, "auto (picked from its abilities)");
        foreach (var s in UnitAIs.Styles.Where(s => s != "").OrderBy(s => s)) yield return O(s);
    }
}

[CustomPropertyDrawer(typeof(PassiveIdAttribute))]
public class PassiveIdDrawer : IdPopupDrawer
{
    protected override IEnumerable<KeyValuePair<string, string>> Options() { return ContentIds.Passives.OrderBy(id => id).Select(id => O(id)); }
}

[CustomPropertyDrawer(typeof(TraitIdAttribute))]
public class TraitIdDrawer : IdPopupDrawer
{
    protected override IEnumerable<KeyValuePair<string, string>> Options()
    {
        yield return O("", "(none)");
        foreach (var id in ContentIds.Traits.OrderBy(id => id)) yield return O(id);
    }
}

/// <summary>Status ids from the status catalog; + adds a new status to the catalog and picks it.</summary>
[CustomPropertyDrawer(typeof(StatusIdAttribute))]
public class StatusIdDrawer : IdPopupDrawer
{
    public const string CatalogPath = "Assets/Resources/" + StatusCatalog.ResourceName + ".asset";

    public static StatusCatalog Catalog() { return AssetDatabase.LoadAssetAtPath<StatusCatalog>(CatalogPath); }

    protected override IEnumerable<KeyValuePair<string, string>> Options()
    {
        var c = Catalog();
        if (c == null) yield break;
        foreach (var e in c.Statuses.Where(e => e != null && !string.IsNullOrEmpty(e.Id)).OrderBy(e => e.Id))
            yield return O(e.Id, string.IsNullOrEmpty(e.Name) || e.Name == e.Id.Replace('_', ' ') ? e.Id : e.Id + "  (" + e.Name + ")");
    }

    protected override float ExtraWidth { get { return 22f; } }

    protected override void DrawExtra(Rect rect, SerializedProperty property)
    {
        using (new EditorGUI.DisabledScope(Catalog() == null))
            if (GUI.Button(rect, new GUIContent("+", "Add a new status to the status catalog and use it here")))
                PopupWindow.Show(rect, new NewStatusPopup(property.serializedObject, property.propertyPath));
    }

    /// <summary>A small box to name a new status: added to the catalog (look and description to fill in there), and set on
    /// the field it was opened from.</summary>
    private class NewStatusPopup : PopupWindowContent
    {
        private readonly SerializedObject owner;
        private readonly string path;
        private string id = "";

        public NewStatusPopup(SerializedObject owner, string path) { this.owner = owner; this.path = path; }

        public override Vector2 GetWindowSize() { return new Vector2(260f, 74f); }

        public override void OnGUI(Rect rect)
        {
            var catalog = Catalog();
            GUILayout.Label("New status id (lowercase_with_underscores)", EditorStyles.miniLabel);
            GUI.SetNextControlName("newStatus");
            id = EditorGUILayout.TextField(id);
            EditorGUI.FocusTextInControl("newStatus");
            string clean = (id ?? "").Trim();
            bool taken = catalog != null && catalog.Find(clean) != null;
            if (taken) GUILayout.Label("Already in the catalog: pick it from the list.", EditorStyles.miniLabel);
            using (new EditorGUI.DisabledScope(catalog == null || clean.Length == 0 || taken))
                if (GUILayout.Button("Add to catalog and use"))
                {
                    Undo.RecordObject(catalog, "Add status");
                    catalog.Statuses.Add(new StatusCatalog.Entry { Id = clean });
                    catalog.Statuses.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
                    catalog.Changed();
                    EditorUtility.SetDirty(catalog);
                    owner.Update();
                    var p = owner.FindProperty(path);
                    if (p != null) { p.stringValue = clean; owner.ApplyModifiedProperties(); }
                    editorWindow.Close();
                }
        }
    }
}
