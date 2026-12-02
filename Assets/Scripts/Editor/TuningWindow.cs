using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;

/// <summary>
/// Tools > Combat Test > Tuning &amp; Text: every player-facing string and tuning number in one place.
///   - Abilities: every ActionDefinition asset, grouped by class folder. Table shows the key numbers of all of them side by
///     side (name, windup, recovery, cooldown, range, damage, accuracy, stun, strain); Details opens one at a time with
///     every field, its statuses included.
///   - Units: every UnitDefinition asset's names and stats.
///   - Statuses: the status catalog (Assets/Resources/StatusCatalog.asset): each status's look and description, and the
///     abilities that apply it; new statuses are added here.
///   - Battle Rules: battle-wide numbers (fall damage, focus, grapple timings...): overrides of BattleSimulation's tunable
///     fields kept in Assets/Resources/BattleTuning.asset, which every battle applies (see BattleTuning).
///   - Text: every line of interface wording the code shows (GameText: menus, notices, popups, tooltip headings, Etching
///     comparisons), found in the scripts (GameTextIndex), grouped by key; edits are kept in Assets/Resources/GameText.asset
///     and show at once, in Play mode too. An ability's own tooltip lines are changed on the ability (Abilities > Details:
///     Tooltip lines, ActionDefinition.TipOverrides).
/// Search narrows any tab by name; the Text / Numbers filter narrows Details. Edits go through Undo and mark the assets
/// dirty: Save writes them to disk. SquadAssets never overwrites a field edited here (it only creates assets that are missing).
/// </summary>
public class TuningWindow : EditorWindow
{
    private enum Tab { Abilities, Units, BattleRules, Text, Statuses }
    private enum Show { All, Text, Numbers }
    private static readonly string[] TabNames = { "Abilities", "Units", "Battle Rules", "Text", "Statuses" };

    private const string TuningPath = "Assets/Resources/" + BattleTuning.ResourceName + ".asset";
    private const string GameTextPath = "Assets/Resources/" + GameText.ResourceName + ".asset";

    // Table columns: the ActionDefinition fields and their headers.
    private static readonly string[] TableFields = { "Windup", "Recovery", "Cooldown", "Range", "Damage", "BaseAccuracy", "StunDuration", "StrainOnSelf", "StrainOnTarget" };
    private static readonly string[] TableHeads = { "Windup", "Recovery", "Cooldown", "Range", "Damage", "Accuracy", "Stun", "Strain", "Tgt strain" };
    private const float NameWidth = 170f, CellWidth = 64f;

    // Fields code looks up by value (renaming them breaks the ability): shown, not editable.
    private static readonly HashSet<string> Locked = new HashSet<string> { "Id", "BehaviorId", "AIProfile", "m_Script" };
    // Fields drawn their own way below the rest (an ability's Params: as its behavior's numbers).
    private static readonly HashSet<string> DrawnSeparately = new HashSet<string> { "Params", "TipOverrides" };

    private Tab tab;
    private Show show;
    private bool table = true;
    private string search = "";
    private Vector2 scroll;
    private readonly HashSet<string> open = new HashSet<string>();
    private List<ActionDefinition> actions = new List<ActionDefinition>();
    private List<UnitDefinition> units = new List<UnitDefinition>();
    private BattleTuning tuning;

    [MenuItem("Tools/Combat Test/Tuning & Text")]
    public static void Open() { GetWindow<TuningWindow>("Tuning & Text").Show(); }

    private void OnEnable() { Reload(); }
    private void OnProjectChange() { Reload(); Repaint(); }
    private void OnFocus() { Reload(); }

    private void Reload()
    {
        actions = Find<ActionDefinition>().OrderBy(a => Folder(a)).ThenBy(a => a.DisplayName).ToList();
        units = Find<UnitDefinition>().OrderBy(u => Folder(u)).ThenBy(u => u.DisplayName).ToList();
        tuning = AssetDatabase.LoadAssetAtPath<BattleTuning>(TuningPath);
        gameText = AssetDatabase.LoadAssetAtPath<GameText>(GameTextPath);
        textIndex = null;   // scanned again when the Text tab is next drawn (scripts may have changed)
    }

    private static List<T> Find<T>() where T : Object
    {
        return AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(x => x != null).ToList();
    }

    /// <summary>The folder an asset is in (Actions/Fighter -> "Fighter"): its class.</summary>
    private static string Folder(Object o)
    {
        string dir = System.IO.Path.GetDirectoryName(AssetDatabase.GetAssetPath(o)) ?? "";
        dir = dir.Replace('\\', '/');
        return dir.Substring(dir.LastIndexOf('/') + 1);
    }

    private bool Matches(string name, Object o)
    {
        if (string.IsNullOrEmpty(search)) return true;
        string s = search.Trim();
        return (name ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               o.name.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               Folder(o).IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void OnGUI()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        tab = (Tab)GUILayout.Toolbar((int)tab, TabNames, EditorStyles.toolbarButton, GUILayout.Width(650f));
        GUILayout.Space(8f);
        search = GUILayout.TextField(search, EditorStyles.toolbarSearchField, GUILayout.MinWidth(120f));
        if (tab == Tab.Abilities) table = GUILayout.Toggle(table, table ? "Table" : "Details", EditorStyles.toolbarButton, GUILayout.Width(60f));
        if (tab == Tab.Text)
        {
            editedOnly = GUILayout.Toggle(editedOnly, "Edited only", EditorStyles.toolbarButton, GUILayout.Width(80f));
            if (GUILayout.Button("Rescan", EditorStyles.toolbarButton, GUILayout.Width(60f))) textIndex = null;
        }
        if (tab != Tab.BattleRules && tab != Tab.Text && tab != Tab.Statuses && !(tab == Tab.Abilities && table))
            show = (Show)EditorGUILayout.EnumPopup(show, EditorStyles.toolbarDropDown, GUILayout.Width(80f));
        if (GUILayout.Button("Save", EditorStyles.toolbarButton, GUILayout.Width(50f))) AssetDatabase.SaveAssets();
        EditorGUILayout.EndHorizontal();

        scroll = EditorGUILayout.BeginScrollView(scroll);
        switch (tab)
        {
            case Tab.Abilities:
                if (table) DrawActionTable();
                else DrawAssets(actions, a => a.DisplayName);
                break;
            case Tab.Units:
                DrawAssets(units, u => u.DisplayName);
                break;
            case Tab.BattleRules:
                DrawRules();
                break;
            case Tab.Text:
                DrawText();
                break;
            case Tab.Statuses:
                DrawStatuses();
                break;
        }
        EditorGUILayout.EndScrollView();
    }

    // ------------------------------------------------------------------ text (GameText)

    private GameText gameText;
    private List<GameTextIndex.Entry> textIndex;
    private bool editedOnly;
    private GUIStyle defaultTextStyle;

    /// <summary>
    /// Every GameText line, grouped by its key's first part: the key, its default wording, and its edited text if it has
    /// one. Edit copies the default in to start from; Hide keeps an empty text (hidden where the code allows); Reset drops
    /// the edit. {0}, {1}... are values the code fills in: keep them.
    /// </summary>
    private void DrawText()
    {
        if (textIndex == null) textIndex = GameTextIndex.Scan();
        if (defaultTextStyle == null)
        {
            defaultTextStyle = new GUIStyle(EditorStyles.wordWrappedMiniLabel);
            defaultTextStyle.normal.textColor = new Color(0.62f, 0.62f, 0.62f);
        }
        if (gameText == null)
        {
            EditorGUILayout.HelpBox("No GameText asset yet: every line shows its default wording. Create it to start editing.", MessageType.Info);
            if (!GUILayout.Button("Create " + GameTextPath, GUILayout.Width(320f))) return;
            if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
            gameText = CreateInstance<GameText>();
            AssetDatabase.CreateAsset(gameText, GameTextPath);
            AssetDatabase.SaveAssets();
            GameText.Reload();
        }

        var edited = new Dictionary<string, GameText.Line>();
        foreach (var l in gameText.Lines) if (l != null && !string.IsNullOrEmpty(l.Key)) edited[l.Key] = l;
        EditorGUILayout.LabelField(string.Format("{0} lines, {1} edited. {{0}}, {{1}}... are values filled in by the game: keep them. Hide leaves a line empty (hidden where the game allows it).",
            textIndex.Count, edited.Count), EditorStyles.wordWrappedMiniLabel);

        string s = (search ?? "").Trim();
        string group = null;
        bool groupOpen = false;
        foreach (var e in textIndex)
        {
            GameText.Line line;
            bool isEdited = edited.TryGetValue(e.Key, out line);
            if (editedOnly && !isEdited) continue;
            if (s.Length > 0 && e.Key.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && e.Default.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 &&
                !(isEdited && (line.Text ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0)) continue;
            if (e.Group != group)
            {
                group = e.Group;
                string k = "text:" + group;
                bool was = open.Contains(k) || s.Length > 0 || editedOnly;
                groupOpen = EditorGUILayout.Foldout(was, ObjectNames.NicifyVariableName(group), true, EditorStyles.foldoutHeader);
                if (groupOpen && !open.Contains(k) && s.Length == 0 && !editedOnly) open.Add(k);
                else if (!groupOpen) open.Remove(k);
            }
            if (!groupOpen) continue;
            DrawTextLine(e, isEdited ? line : null);
        }
        if (textIndex.Count == 0) EditorGUILayout.HelpBox("No GameText.Get / GameText.Format calls found in Assets/Scripts.", MessageType.Info);
    }

    private void DrawTextLine(GameTextIndex.Entry e, GameText.Line line)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.SelectableLabel(e.Key, EditorStyles.miniBoldLabel, GUILayout.Height(16f));
        GUILayout.FlexibleSpace();
        if (GUILayout.Button(new GUIContent("Source", e.File + ":" + e.Line), EditorStyles.miniButtonLeft, GUILayout.Width(52f)))
            AssetDatabase.OpenAsset(AssetDatabase.LoadAssetAtPath<MonoScript>(e.File), e.Line);
        if (line == null)
        {
            if (GUILayout.Button("Edit", EditorStyles.miniButtonMid, GUILayout.Width(40f))) SetText(e.Key, e.Default);
            if (GUILayout.Button("Hide", EditorStyles.miniButtonRight, GUILayout.Width(40f))) SetText(e.Key, "");
        }
        else if (GUILayout.Button("Reset", EditorStyles.miniButtonRight, GUILayout.Width(50f))) { RemoveText(e.Key); line = null; }
        EditorGUILayout.EndHorizontal();
        GUILayout.Label((line != null ? "Default: " : "") + e.Default, defaultTextStyle);
        if (e.OtherDefaults.Count > 0)
            EditorGUILayout.HelpBox("This key has other defaults elsewhere in the code: " + string.Join(" | ", e.OtherDefaults.ToArray()), MessageType.Warning);
        if (line != null)
        {
            EditorGUI.BeginChangeCheck();
            string now = EditorGUILayout.TextArea(line.Text ?? "", EditorStyles.textArea);
            if (EditorGUI.EndChangeCheck()) SetText(e.Key, now);
            if (string.IsNullOrEmpty(line.Text)) EditorGUILayout.LabelField("(hidden)", EditorStyles.centeredGreyMiniLabel);
            string missing = MissingPlaceholders(e.Default, line.Text ?? "");
            if (missing != null && !string.IsNullOrEmpty(line.Text)) EditorGUILayout.HelpBox("Leaves out " + missing + ": that value won't show.", MessageType.None);
        }
        EditorGUILayout.EndVertical();
    }

    /// <summary>The {0}, {1}... the default has and the text doesn't (null: none missing).</summary>
    private static string MissingPlaceholders(string def, string text)
    {
        var missing = new List<string>();
        for (int i = 0; i < 10; i++) { string p = "{" + i; if (def.Contains(p) && !text.Contains(p)) missing.Add("{" + i + "}"); }
        return missing.Count > 0 ? string.Join(", ", missing.ToArray()) : null;
    }

    private void SetText(string key, string text)
    {
        Undo.RecordObject(gameText, "Edit text");
        var line = gameText.Lines.Find(l => l != null && l.Key == key);
        if (line == null) gameText.Lines.Add(line = new GameText.Line { Key = key });
        line.Text = text;
        EditorUtility.SetDirty(gameText);
        GameText.Reload();
    }

    private void RemoveText(string key)
    {
        Undo.RecordObject(gameText, "Reset text");
        gameText.Lines.RemoveAll(l => l == null || l.Key == key);
        EditorUtility.SetDirty(gameText);
        GameText.Reload();
    }

    // ------------------------------------------------------------------ statuses (StatusCatalog)

    private const string CatalogPath = "Assets/Resources/" + StatusCatalog.ResourceName + ".asset";
    private string newStatusId = "";

    /// <summary>
    /// Every status in the status catalog: how it reads on screen (name, word, colour, bars, hidden) and what it does (the
    /// description every ability popup that applies it shows), with the abilities that apply it. Add a status here before an
    /// ability applies it.
    /// </summary>
    private void DrawStatuses()
    {
        var catalog = AssetDatabase.LoadAssetAtPath<StatusCatalog>(CatalogPath);
        if (catalog == null)
        {
            EditorGUILayout.HelpBox("No status catalog at " + CatalogPath + ": create one with Assets > Create > TacticsGame > Status Catalog, in Assets/Resources.", MessageType.Warning);
            return;
        }
        // id -> the abilities that apply it (through their status lists, or in code: StatusesApplied).
        var users = new Dictionary<string, List<string>>();
        foreach (var a in actions)
        {
            var ids = new HashSet<string>();
            foreach (var specs in StatusGlossary.SpecLists(a)) if (specs != null) foreach (var spec in specs) if (spec != null && !string.IsNullOrEmpty(spec.Id)) ids.Add(spec.Id);
            foreach (var id in ActionBehaviors.Get(a.BehaviorId).StatusesApplied(a)) ids.Add(id);
            foreach (var id in ids)
            {
                List<string> l;
                if (!users.TryGetValue(id, out l)) users[id] = l = new List<string>();
                l.Add(a.DisplayName);
            }
        }

        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.LabelField(string.Format("{0} statuses in {1}.", catalog.Statuses.Count, CatalogPath), EditorStyles.wordWrappedMiniLabel);
        newStatusId = EditorGUILayout.TextField(newStatusId, GUILayout.Width(180f));
        bool valid = !string.IsNullOrEmpty(newStatusId.Trim()) && catalog.Find(newStatusId.Trim()) == null;
        using (new EditorGUI.DisabledScope(!valid))
            if (GUILayout.Button("Add status", EditorStyles.miniButton, GUILayout.Width(80f)))
            {
                Undo.RecordObject(catalog, "Add status");
                catalog.Statuses.Add(new StatusCatalog.Entry { Id = newStatusId.Trim() });
                catalog.Statuses.Sort((x, y) => string.CompareOrdinal(x.Id, y.Id));
                catalog.Changed();
                EditorUtility.SetDirty(catalog);
                search = newStatusId.Trim(); newStatusId = "";
            }
        EditorGUILayout.EndHorizontal();

        var missing = users.Keys.Where(id => catalog.Find(id) == null && !id.EndsWith("_chain")).OrderBy(id => id).ToList();
        if (missing.Count > 0) EditorGUILayout.HelpBox("Applied by abilities but not in the catalog (shown with a made-up name and no description): " + string.Join(", ", missing.ToArray()), MessageType.Warning);

        var so = new SerializedObject(catalog);
        var list = so.FindProperty("Statuses");
        string s = (search ?? "").Trim();
        EditorGUI.BeginChangeCheck();
        for (int i = 0; i < list.arraySize; i++)
        {
            var e = list.GetArrayElementAtIndex(i);
            string id = e.FindPropertyRelative("Id").stringValue, name = e.FindPropertyRelative("Name").stringValue, text = e.FindPropertyRelative("Description").stringValue;
            List<string> by;
            users.TryGetValue(id ?? "", out by);
            if (s.Length > 0 && (id ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && (name ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0
                && (text ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && (by == null || !by.Exists(n => n.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0))) continue;

            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.LabelField(StatusDisplay.NameOf(id).ToUpperInvariant() + "   (" + id + ")" + (by != null ? "   used by " + string.Join(", ", by.ToArray()) : "   not applied by any ability asset"), EditorStyles.miniBoldLabel);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(e.FindPropertyRelative("Name"), GUIContent.none);
            EditorGUILayout.PropertyField(e.FindPropertyRelative("Word"), GUIContent.none, GUILayout.Width(140f));
            EditorGUILayout.PropertyField(e.FindPropertyRelative("Color"), GUIContent.none, GUILayout.Width(70f));
            EditorGUIUtility.labelWidth = 62f;
            EditorGUILayout.PropertyField(e.FindPropertyRelative("CountsUp"), new GUIContent("Counts up"), GUILayout.Width(80f));
            EditorGUILayout.PropertyField(e.FindPropertyRelative("Important"), new GUIContent("Important"), GUILayout.Width(80f));
            EditorGUILayout.PropertyField(e.FindPropertyRelative("Hidden"), new GUIContent("Hidden"), GUILayout.Width(80f));
            EditorGUIUtility.labelWidth = 0f;
            EditorGUILayout.EndHorizontal();
            var desc = e.FindPropertyRelative("Description");
            desc.stringValue = EditorGUILayout.TextArea(desc.stringValue ?? "", EditorStyles.textArea);
            if (string.IsNullOrEmpty(desc.stringValue)) EditorGUILayout.LabelField("(no description: ability popups say nothing about it)", EditorStyles.centeredGreyMiniLabel);
            EditorGUILayout.EndVertical();
        }
        if (EditorGUI.EndChangeCheck()) { so.ApplyModifiedProperties(); catalog.Changed(); }
    }

    /// <summary>
    /// An ability's hover popup lines as its behavior words them now (ActionBehavior.Describe and the numbers), each with
    /// Edit / Hide to add an override for it (ActionDefinition.TipOverrides), then the overrides themselves. The orders
    /// panel's own lines (Windup, Recovery, Cooldown, Strain...) can be overridden by their labels the same way.
    /// </summary>
    private void DrawTipLines(ActionDefinition def)
    {
        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("Tooltip lines", EditorStyles.miniBoldLabel);
        var behavior = ActionBehaviors.Get(def.BehaviorId);
        var raw = new List<KeyValuePair<string, string>>();
        var saved = def.TipOverrides;
        def.TipOverrides = null;   // the lines as generated, before this ability's own changes
        try
        {
            var full = new AbilityTip(def, null);
            behavior.Describe(full);
            var numbers = new AbilityTip(def, null);
            ActionBehavior.DescribeNumbers(numbers, behavior);
            foreach (var c in numbers.Effect) raw.Add(c);
            foreach (var c in full.Effect) if (!raw.Exists(r => r.Key == c.Key)) raw.Add(c);
        }
        catch (System.Exception ex) { EditorGUILayout.HelpBox("Couldn't word its lines here: " + ex.Message, MessageType.None); }
        finally { def.TipOverrides = saved; }
        foreach (var c in raw)
        {
            bool has = def.TipOverrides != null && def.TipOverrides.Exists(o => o != null && string.Equals((o.Label ?? "").Trim(), c.Key, System.StringComparison.OrdinalIgnoreCase));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(c.Key, c.Value, EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(has))
            {
                if (GUILayout.Button("Edit", EditorStyles.miniButtonLeft, GUILayout.Width(40f))) AddTipOverride(def, c.Key, false);
                if (GUILayout.Button("Hide", EditorStyles.miniButtonRight, GUILayout.Width(40f))) AddTipOverride(def, c.Key, true);
            }
            EditorGUILayout.EndHorizontal();
        }
        var so = new SerializedObject(def);
        so.Update();
        EditorGUILayout.PropertyField(so.FindProperty("TipOverrides"), new GUIContent("Overrides"), true);
        so.ApplyModifiedProperties();
        EditorGUI.indentLevel--;
    }

    private static void AddTipOverride(ActionDefinition def, string label, bool hide)
    {
        Undo.RecordObject(def, "Tooltip line");
        if (def.TipOverrides == null) def.TipOverrides = new List<ActionDefinition.TipOverride>();
        def.TipOverrides.Add(new ActionDefinition.TipOverride { Label = label, Hide = hide });
        EditorUtility.SetDirty(def);
    }

    // ------------------------------------------------------------------ abilities table

    private void DrawActionTable()
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Ability", EditorStyles.miniBoldLabel, GUILayout.Width(NameWidth));
        foreach (var h in TableHeads) GUILayout.Label(h, EditorStyles.miniBoldLabel, GUILayout.Width(CellWidth));
        EditorGUILayout.EndHorizontal();

        string group = null;
        foreach (var a in actions)
        {
            if (!Matches(a.DisplayName, a)) continue;
            string folder = Folder(a);
            if (folder != group)
            {
                group = folder;
                GUILayout.Space(4f);
                EditorGUILayout.LabelField(folder, EditorStyles.boldLabel);
            }
            var so = new SerializedObject(a);
            so.Update();
            EditorGUILayout.BeginHorizontal();
            var name = so.FindProperty("DisplayName");
            name.stringValue = EditorGUILayout.TextField(name.stringValue, GUILayout.Width(NameWidth));
            foreach (var field in TableFields)
            {
                var p = so.FindProperty(field);
                if (p != null) p.floatValue = EditorGUILayout.FloatField(p.floatValue, GUILayout.Width(CellWidth));
            }
            if (GUILayout.Button("Details", EditorStyles.miniButton, GUILayout.Width(56f)))
            {
                table = false;
                open.Add(AssetDatabase.GetAssetPath(a));
                search = a.DisplayName;
                GUI.FocusControl(null);
            }
            EditorGUILayout.EndHorizontal();
            so.ApplyModifiedProperties();
        }
    }

    // ------------------------------------------------------------------ details (abilities, units)

    private void DrawAssets<T>(List<T> assets, System.Func<T, string> nameOf) where T : Object
    {
        string group = null;
        foreach (var o in assets)
        {
            string name = nameOf(o);
            if (!Matches(name, o)) continue;
            string folder = Folder(o);
            if (folder != group)
            {
                group = folder;
                GUILayout.Space(4f);
                EditorGUILayout.LabelField(folder, EditorStyles.boldLabel);
            }
            DrawDetails(o, string.Format("{0}   ({1})", string.IsNullOrEmpty(name) ? o.name : name, o.name));
        }
    }

    private void DrawDetails(Object o, string title)
    {
        string key = AssetDatabase.GetAssetPath(o);
        bool wasOpen = open.Contains(key);
        bool isOpen = EditorGUILayout.Foldout(wasOpen, title, true);
        if (isOpen != wasOpen) { if (isOpen) open.Add(key); else open.Remove(key); }
        if (!isOpen) return;

        var so = new SerializedObject(o);
        so.Update();
        EditorGUI.indentLevel++;
        bool isAction = o is ActionDefinition;
        var shown = isAction ? ActionSectionView.Shown(so) : ActionSection.None;
        if (isAction) ActionSectionView.DrawHeader(so, shown);
        var it = so.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (isAction && !ActionSectionView.Visible(it, shown)) continue;
            DrawProperty(it.Copy());
        }
        EditorGUI.indentLevel--;
        so.ApplyModifiedProperties();
        var action = o as ActionDefinition;
        if (action != null && show != Show.Numbers) DrawTipLines(action);
        if (action != null && show != Show.Text) DrawBehaviorNumbers(action);
        GUILayout.Space(6f);
    }

    /// <summary>An ability's behavior numbers (ActionBehavior.Parameters): ticked ones are set on this ability (its Params).</summary>
    private static void DrawBehaviorNumbers(ActionDefinition def)
    {
        var declared = ActionBehaviors.Get(def.BehaviorId).Parameters.ToList();
        if (declared.Count == 0) return;
        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("Behavior numbers (" + def.BehaviorId + ")", EditorStyles.miniBoldLabel);
        if (def.Params == null) def.Params = new List<BehaviorParam>();
        foreach (var p in declared)
        {
            int at = def.Params.FindIndex(x => x.Key == p.Key);
            bool on = at >= 0, nowOn;
            float now;
            if (!OverrideRow(ObjectNames.NicifyVariableName(p.Key.Replace('_', ' ')), false, false, p.Value, on, on ? def.Params[at].Value : p.Value, out nowOn, out now)) continue;
            Undo.RecordObject(def, "Behavior number");
            if (at >= 0) def.Params.RemoveAt(at);
            if (nowOn) def.Params.Add(new BehaviorParam(p.Key, now));
            EditorUtility.SetDirty(def);
        }
        EditorGUI.indentLevel--;
    }

    /// <summary>One field: strings and numbers (per the Text / Numbers filter); lists of statuses opened up entry by entry;
    /// references to other assets left out.</summary>
    private void DrawProperty(SerializedProperty p)
    {
        if (DrawnSeparately.Contains(p.name)) return;
        if (Locked.Contains(p.name))
        {
            if (show != Show.Numbers && p.propertyType == SerializedPropertyType.String)
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.TextField(p.displayName, p.stringValue);
            return;
        }
        switch (p.propertyType)
        {
            case SerializedPropertyType.String:
                if (show != Show.Numbers) EditorGUILayout.PropertyField(p);
                return;
            case SerializedPropertyType.Float:
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.Boolean:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.Vector3:
                if (show != Show.Text) EditorGUILayout.PropertyField(p);
                return;
            case SerializedPropertyType.Generic:
                if (!p.isArray) return;
                if (p.arrayElementType == "string")
                {
                    if (show != Show.Numbers) EditorGUILayout.PropertyField(p, true);
                    return;
                }
                if (p.arrayElementType.StartsWith("PPtr")) return;   // other assets (a unit's abilities): edit those in their own entry
                for (int i = 0; i < p.arraySize; i++)
                {
                    var el = p.GetArrayElementAtIndex(i);
                    EditorGUILayout.LabelField(string.Format("{0}: {1}", p.displayName, ElementName(el, i)), EditorStyles.miniBoldLabel);
                    EditorGUI.indentLevel++;
                    var child = el.Copy();
                    var end = el.GetEndProperty();
                    bool enter = true;
                    while (child.NextVisible(enter) && !SerializedProperty.EqualContents(child, end))
                    {
                        enter = false;
                        DrawProperty(child.Copy());
                    }
                    EditorGUI.indentLevel--;
                }
                return;
        }
    }

    /// <summary>How a list entry is labelled: a status by its Id, a modifier by the stat it changes (and ability), else its index.</summary>
    private static string ElementName(SerializedProperty el, int index)
    {
        var id = el.FindPropertyRelative("Id");
        if (id != null && id.propertyType == SerializedPropertyType.String) return id.stringValue;
        var stat = el.FindPropertyRelative("Stat");
        if (stat != null && stat.propertyType == SerializedPropertyType.Enum && stat.enumValueIndex >= 0)
        {
            var action = el.FindPropertyRelative("ActionId");
            string name = stat.enumDisplayNames[stat.enumValueIndex];
            return action != null && !string.IsNullOrEmpty(action.stringValue) ? action.stringValue + " " + name : name;
        }
        return index.ToString();
    }

    // ------------------------------------------------------------------ battle rules

    private void DrawRules()
    {
        if (tuning == null)
        {
            EditorGUILayout.HelpBox("No battle tuning asset yet: every battle uses BattleRules' defaults.", MessageType.Info);
            if (GUILayout.Button("Create " + TuningPath)) CreateTuning();
            return;
        }
        EditorGUILayout.HelpBox("Every battle plays by these numbers. A value that differs from BattleRules' default shows the default beside it, with Reset.", MessageType.None);
        var so = new SerializedObject(tuning);
        EditorGUI.BeginChangeCheck();
        DrawRuleFields(so.FindProperty("Rules"), new BattleRules(), tuning.Rules);
        if (EditorGUI.EndChangeCheck()) so.ApplyModifiedProperties();
    }

    /// <summary>The numbers under 'parent' (BattleRules, or one of its groups: GrappleRules...), each with its default and
    /// Reset when it differs; a group is drawn under its name, its numbers indented.</summary>
    private void DrawRuleFields(SerializedProperty parent, object defaults, object current)
    {
        var type = defaults.GetType();
        var end = parent.GetEndProperty();
        var p = parent.Copy();
        bool enter = true;
        while (p.NextVisible(enter) && !SerializedProperty.EqualContents(p, end))
        {
            enter = false;
            var field = type.GetField(p.name);
            if (field == null) continue;
            if (typeof(RuleSettings).IsAssignableFrom(field.FieldType))
            {
                var groupDefaults = field.GetValue(defaults);
                var groupCurrent = field.GetValue(current) ?? groupDefaults;
                EditorGUILayout.Space(6f);
                EditorGUILayout.LabelField(ObjectNames.NicifyVariableName(p.name), EditorStyles.boldLabel);
                EditorGUI.indentLevel++;
                DrawRuleFields(p.Copy(), groupDefaults, groupCurrent);
                EditorGUI.indentLevel--;
                continue;
            }
            if (!MatchesField(field)) continue;
            object def = field.GetValue(defaults);
            bool differs = !Equals(def, field.GetValue(current));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.PropertyField(p, new GUIContent(ObjectNames.NicifyVariableName(p.name), p.tooltip), GUILayout.MinWidth(320f));
            if (differs)
            {
                GUILayout.Label("default " + (def is float ? ((float)def).ToString("0.###") : def.ToString()), EditorStyles.miniLabel, GUILayout.Width(90f));
                if (GUILayout.Button("Reset", EditorStyles.miniButton, GUILayout.Width(44f)))
                {
                    if (p.propertyType == SerializedPropertyType.Float) p.floatValue = (float)def;
                    else if (p.propertyType == SerializedPropertyType.Integer) p.intValue = (int)def;
                    else if (p.propertyType == SerializedPropertyType.Boolean) p.boolValue = (bool)def;
                }
            }
            else GUILayout.Space(138f);
            EditorGUILayout.EndHorizontal();
        }
    }

    private bool MatchesField(System.Reflection.FieldInfo f)
    {
        if (string.IsNullOrEmpty(search)) return true;
        string s = search.Trim();
        return ObjectNames.NicifyVariableName(f.Name).IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 || f.Name.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>One overridable number: a tick, its value (editable when ticked) and the default. True if anything changed.</summary>
    private static bool OverrideRow(string label, bool isBool, bool isInt, float def, bool on, float value, out bool nowOn, out float now)
    {
        EditorGUILayout.BeginHorizontal();
        nowOn = EditorGUILayout.ToggleLeft(label, on, GUILayout.Width(260f));
        float shown = on ? value : def;
        using (new EditorGUI.DisabledScope(!nowOn))
        {
            if (isBool) now = EditorGUILayout.Toggle(shown >= 0.5f, GUILayout.Width(90f)) ? 1f : 0f;
            else if (isInt) now = EditorGUILayout.IntField(Mathf.RoundToInt(shown), GUILayout.Width(90f));
            else now = EditorGUILayout.FloatField(shown, GUILayout.Width(90f));
        }
        GUILayout.Label("default " + (isBool ? (def >= 0.5f ? "on" : "off") : def.ToString("0.###")), EditorStyles.miniLabel);
        EditorGUILayout.EndHorizontal();
        return nowOn != on || (nowOn && !Mathf.Approximately(now, value));
    }

    private void CreateTuning()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources")) AssetDatabase.CreateFolder("Assets", "Resources");
        tuning = CreateInstance<BattleTuning>();
        AssetDatabase.CreateAsset(tuning, TuningPath);
        AssetDatabase.SaveAssets();
    }
}
