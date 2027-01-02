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
///   - Etchings: every EtchingDefinition asset: its name, category, Description, numbers (its rule's own, Params,
///     with their defaults) and the stat lines beside it on hover, each to reword or hide (EtchingDefinition.TipOverrides).
///   - Campaign: the rest of the content with words the player reads: the rituals and Form stats (ProgressionConfig), the
///     campaign, its mission builder and encounters, the tutorial and the maps.
///   - Statuses: the status catalog (Assets/Resources/StatusCatalog.asset): each status's look and description, and the
///     abilities that apply it; new statuses are added here.
///   - Battle Rules: battle-wide numbers (fall damage, focus, grapple timings...): overrides of BattleSimulation's tunable
///     fields kept in Assets/Resources/BattleTuning.asset, which every battle applies (see BattleTuning).
///   - Text: every line of interface wording the code shows (GameText: menus, notices, popups, tooltip headings, Etching
///     comparisons), found in the scripts (GameTextIndex), grouped by key; edits are kept in Assets/Resources/GameText.asset
///     and show at once, in Play mode too. An ability's own tooltip lines are changed on the ability (Abilities > Details:
///     Tooltip lines, ActionDefinition.TipOverrides), an Etching's on the Etching; the labels they all share are here (stat.).
/// Search narrows any tab by name; the Text / Numbers filter narrows Details. Edits go through Undo and mark the assets
/// dirty: Save writes them to disk. The assets are the only source of content: nothing in code writes them over.
/// </summary>
public class TuningWindow : EditorWindow
{
    private enum Tab { Abilities, Units, Etchings, Campaign, BattleRules, Text, Statuses }
    private enum Show { All, Text, Numbers }
    private static readonly string[] TabNames = { "Abilities", "Units", "Etchings", "Campaign", "Battle Rules", "Text", "Statuses" };

    private const string TuningPath = "Assets/Resources/" + BattleTuning.ResourceName + ".asset";
    private const string GameTextPath = "Assets/Resources/" + GameText.ResourceName + ".asset";

    // Table columns: the ActionDefinition fields and their headers.
    private static readonly string[] TableFields = { "Windup", "Recovery", "Cooldown", "Range", "Damage", "BaseAccuracy", "StunDuration", "StrainOnSelf", "StrainOnTarget" };
    private static readonly string[] TableHeads = { "Windup", "Recovery", "Cooldown", "Range", "Damage", "Accuracy", "Stun", "Strain", "Tgt strain" };
    private const float NameWidth = 170f, CellWidth = 64f;

    // Fields code looks up by value (renaming them breaks the ability): shown, not editable.
    private static readonly HashSet<string> Locked = new HashSet<string> { "Id", "BehaviorId", "AIProfile", "m_Script" };
    // Fields drawn their own way below the rest (an ability's Params: as its behavior's numbers; an Etching's: as its rule's).
    private static readonly HashSet<string> DrawnSeparately = new HashSet<string> { "Params", "TipOverrides" };

    private Tab tab;
    private Show show;
    private bool table = true;
    private string search = "";
    private Vector2 scroll;
    private readonly HashSet<string> open = new HashSet<string>();
    private List<ActionDefinition> actions = new List<ActionDefinition>();
    private List<UnitDefinition> units = new List<UnitDefinition>();
    private List<EtchingDefinition> etchings = new List<EtchingDefinition>();
    private List<ScriptableObject> campaign = new List<ScriptableObject>();
    private BattleTuning tuning;

    [MenuItem("Tools/Combat Test/Tuning & Text")]
    public static void Open() { GetWindow<TuningWindow>("Tuning & Text").Show(); }

    // Every pass of OnGUI (each keystroke and scroll step runs two or more) redoes only what is on screen: the long lists
    // draw through CulledRows, and what each asset needs (its folder, path, SerializedObject) is kept in its AssetRow.
    // Assets added or removed (OnProjectChange) reload the lists; scripts changing reload the window (a domain reload:
    // OnEnable), which rescans the text.
    private void OnEnable()
    {
        textIndex = null;
        Reload();
        ObjectChangeEvents.changesPublished += OnChangesPublished;
        Undo.undoRedoPerformed += OnUndoRedo;
    }

    private void OnDisable()
    {
        ObjectChangeEvents.changesPublished -= OnChangesPublished;
        Undo.undoRedoPerformed -= OnUndoRedo;
        DropRows();
    }

    private void OnProjectChange() { Reload(); Repaint(); }
    private void OnChangesPublished(ref ObjectChangeEventStream stream) { statusUsers = null; }   // an ability's statuses may have changed
    private void OnUndoRedo() { statusUsers = null; Repaint(); }

    private void Reload()
    {
        DropRows();
        actions = Find<ActionDefinition>().OrderBy(a => RowOf(a).Folder).ThenBy(a => a.DisplayName).ToList();
        units = Find<UnitDefinition>().OrderBy(u => RowOf(u).Folder).ThenBy(u => u.DisplayName).ToList();
        etchings = Find<EtchingDefinition>().OrderBy(e => e.Name).ToList();
        campaign = new IEnumerable<ScriptableObject>[]
        {
            Find<ProgressionConfig>(), Find<CampaignDefinition>(), Find<MissionBuilderDefinition>(), Find<EncounterDefinition>(),
            Find<TutorialDefinition>(), Find<MapTemplate>(),
        }.SelectMany(x => x).OrderBy(a => RowOf(a).Folder).ThenBy(a => a.name).ToList();
        tuning = AssetDatabase.LoadAssetAtPath<BattleTuning>(TuningPath);
        gameText = AssetDatabase.LoadAssetAtPath<GameText>(GameTextPath);
        statusUsers = null;
    }

    // ------------------------------------------------------------------ what each asset needs, kept between passes

    /// <summary>An asset as the lists show it: its folder (its class), its path, and the SerializedObject its fields are
    /// edited through (Update()d each time it is drawn, so edits made elsewhere show).</summary>
    private class AssetRow
    {
        public Object Asset;
        public string Folder, Path;
        public SerializedObject So;
    }

    private readonly Dictionary<Object, AssetRow> rows = new Dictionary<Object, AssetRow>();

    private AssetRow RowOf(Object o)
    {
        AssetRow row;
        if (rows.TryGetValue(o, out row) && row.So.targetObject != null) return row;
        string path = AssetDatabase.GetAssetPath(o);
        row = new AssetRow { Asset = o, Path = path, Folder = FolderOf(path), So = new SerializedObject(o) };
        rows[o] = row;
        return row;
    }

    private void DropRows()
    {
        foreach (var r in rows.Values) r.So.Dispose();
        rows.Clear();
    }

    private readonly CulledRows tableList = new CulledRows(20f), detailList = new CulledRows(20f), textList = new CulledRows(64f), statusList = new CulledRows(80f);
    private float viewHeight;   // the scroll view's visible height, this pass

    private static List<T> Find<T>() where T : Object
    {
        return AssetDatabase.FindAssets("t:" + typeof(T).Name)
            .Select(g => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(x => x != null).ToList();
    }

    /// <summary>The folder an asset path is in (Actions/Fighter/X.asset -> "Fighter"): its class.</summary>
    private static string FolderOf(string path)
    {
        string dir = System.IO.Path.GetDirectoryName(path ?? "") ?? "";
        dir = dir.Replace('\\', '/');
        return dir.Substring(dir.LastIndexOf('/') + 1);
    }

    private bool Matches(string name, AssetRow row)
    {
        if (string.IsNullOrEmpty(search)) return true;
        string s = search.Trim();
        return (name ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               row.Asset.name.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0 ||
               row.Folder.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private void OnGUI()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        tab = (Tab)GUILayout.Toolbar((int)tab, TabNames, EditorStyles.toolbarButton, GUILayout.Width(760f));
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

        viewHeight = Mathf.Max(100f, position.height - EditorStyles.toolbar.fixedHeight);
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
            case Tab.Etchings:
                DrawAssets(etchings, e => e.Name);
                break;
            case Tab.Campaign:
                DrawAssets(campaign, a => a.name);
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

        // The rows first (a group's header, then its lines while it is open), then only those on screen are drawn. A group
        // opened or closed shows from the next pass.
        string s = (search ?? "").Trim();
        var list = new List<CulledRows.Row>();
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
                string k = "text:" + group, name = ObjectNames.NicifyVariableName(group);
                bool was = open.Contains(k) || s.Length > 0 || editedOnly;
                bool remember = s.Length == 0 && !editedOnly;
                groupOpen = was;
                list.Add(new CulledRows.Row("group:" + group, () =>
                {
                    bool now = EditorGUILayout.Foldout(was, name, true, EditorStyles.foldoutHeader);
                    if (now && !open.Contains(k) && remember) open.Add(k);
                    else if (!now) open.Remove(k);
                }));
            }
            if (!groupOpen) continue;
            var entry = e; var shown = isEdited ? line : null;
            list.Add(new CulledRows.Row("line:" + e.Key + (shown != null ? ":edited" : ""), () => DrawTextLine(entry, shown)));
        }
        textList.Draw(list, scroll, viewHeight);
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
        var users = StatusUsers();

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

        if (catalogSo == null || catalogSo.targetObject != catalog) { if (catalogSo != null) catalogSo.Dispose(); catalogSo = new SerializedObject(catalog); }
        var so = catalogSo;
        so.Update();
        var list = so.FindProperty("Statuses");
        string s = (search ?? "").Trim();
        var shownRows = new List<CulledRows.Row>();
        var terms = so.FindProperty("Terms");   // first: the rules' own words (Weakpoints, Transcend, Dodge)
        for (int i = 0; i < terms.arraySize; i++)
        {
            var e = terms.GetArrayElementAtIndex(i);
            string id = e.FindPropertyRelative("Id").stringValue, name = e.FindPropertyRelative("Name").stringValue;
            if (s.Length > 0 && (id ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && (name ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            int index = i;
            shownRows.Add(new CulledRows.Row("term:" + id, () => DrawStatus(terms.GetArrayElementAtIndex(index), null)));
        }
        for (int i = 0; i < list.arraySize; i++)
        {
            var e = list.GetArrayElementAtIndex(i);
            string id = e.FindPropertyRelative("Id").stringValue, name = e.FindPropertyRelative("Name").stringValue, text = e.FindPropertyRelative("Description").stringValue;
            List<string> by;
            users.TryGetValue(id ?? "", out by);
            if (s.Length > 0 && (id ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && (name ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0
                && (text ?? "").IndexOf(s, System.StringComparison.OrdinalIgnoreCase) < 0 && (by == null || !by.Exists(n => n.IndexOf(s, System.StringComparison.OrdinalIgnoreCase) >= 0))) continue;
            int index = i;
            shownRows.Add(new CulledRows.Row("status:" + id, () => DrawStatus(list.GetArrayElementAtIndex(index), users)));
        }
        EditorGUI.BeginChangeCheck();
        statusList.Draw(shownRows, scroll, viewHeight);
        if (EditorGUI.EndChangeCheck()) { so.ApplyModifiedProperties(); catalog.Changed(); }
    }

    private SerializedObject catalogSo;
    private Dictionary<string, List<string>> statusUsers;

    /// <summary>Status id -> the abilities that apply it (through their status lists, or in code: StatusesApplied). Kept
    /// until an asset changes (ObjectChangeEvents), an undo, or a reload.</summary>
    private Dictionary<string, List<string>> StatusUsers()
    {
        if (statusUsers != null) return statusUsers;
        statusUsers = new Dictionary<string, List<string>>();
        foreach (var a in actions)
        {
            if (a == null) continue;
            var ids = new HashSet<string>();
            foreach (var specs in StatusGlossary.SpecLists(a)) if (specs != null) foreach (var spec in specs) if (spec != null && !string.IsNullOrEmpty(spec.Id)) ids.Add(spec.Id);
            foreach (var id in ActionBehaviors.Get(a.BehaviorId).StatusesApplied(a)) ids.Add(id);
            foreach (var id in ids)
            {
                List<string> l;
                if (!statusUsers.TryGetValue(id, out l)) statusUsers[id] = l = new List<string>();
                l.Add(a.DisplayName);
            }
        }
        return statusUsers;
    }

    /// <summary>One status of the catalog: its look, its description, and the abilities that apply it.</summary>
    private static void DrawStatus(SerializedProperty e, Dictionary<string, List<string>> users)   // 'users' null: a term
    {
        string id = e.FindPropertyRelative("Id").stringValue;
        List<string> by = null;
        if (users != null) users.TryGetValue(id ?? "", out by);
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField(StatusDisplay.NameOf(id).ToUpperInvariant() + "   (" + id + ")" + (by != null ? "   used by " + string.Join(", ", by.ToArray()) : users == null ? "   a word of the rules, not a status" : "   not applied by any ability asset"), EditorStyles.miniBoldLabel);
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PropertyField(e.FindPropertyRelative("Name"), GUIContent.none);
        if (users != null) EditorGUILayout.PropertyField(e.FindPropertyRelative("Word"), GUIContent.none, GUILayout.Width(140f));
        EditorGUILayout.PropertyField(e.FindPropertyRelative("Color"), GUIContent.none, GUILayout.Width(70f));
        if (users != null) EditorGUILayout.PropertyField(e.FindPropertyRelative("Icon"), GUIContent.none, GUILayout.Width(110f));
        EditorGUIUtility.labelWidth = 62f;
        if (users != null) EditorGUILayout.PropertyField(e.FindPropertyRelative("CountsUp"), new GUIContent("Counts up"), GUILayout.Width(80f));
        if (users != null) EditorGUILayout.PropertyField(e.FindPropertyRelative("Important"), new GUIContent("Important"), GUILayout.Width(80f));
        EditorGUILayout.PropertyField(e.FindPropertyRelative("Hidden"), new GUIContent("Hidden"), GUILayout.Width(80f));
        EditorGUIUtility.labelWidth = 0f;
        EditorGUILayout.EndHorizontal();
        var desc = e.FindPropertyRelative("Description");
        desc.stringValue = EditorGUILayout.TextArea(desc.stringValue ?? "", EditorStyles.textArea);
        if (string.IsNullOrEmpty(desc.stringValue)) EditorGUILayout.LabelField("(no description: no popup beside the abilities and Etchings that name it)", EditorStyles.centeredGreyMiniLabel);
        // The words that name it in text (StatusKeywords): its name as Name In Text allows, then its Keywords, comma-separated.
        EditorGUILayout.BeginHorizontal();
        var keywords = e.FindPropertyRelative("Keywords");
        var words = new List<string>();
        for (int i = 0; i < keywords.arraySize; i++) words.Add(keywords.GetArrayElementAtIndex(i).stringValue);
        string joined = string.Join(", ", words.ToArray());
        EditorGUIUtility.labelWidth = 120f;
        string edited = EditorGUILayout.DelayedTextField(new GUIContent("Keywords in text", "Other words for it in ability, Etching and status text, comma-separated (whole words, any case): CRIPPLES, CRIPPLING."), joined);
        EditorGUIUtility.labelWidth = 100f;
        EditorGUILayout.PropertyField(e.FindPropertyRelative("NameInText"), new GUIContent("Name in text", "When its name names it in text. Caps Only: a name that is also a common word (Reduction) counts only in ALL CAPS."), GUILayout.Width(190f));
        EditorGUIUtility.labelWidth = 0f;
        EditorGUILayout.EndHorizontal();
        if (edited != joined)
        {
            var parts = edited.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            keywords.arraySize = parts.Count;
            for (int i = 0; i < parts.Count; i++) keywords.GetArrayElementAtIndex(i).stringValue = parts[i];
        }
        EditorGUILayout.EndVertical();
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
        if (def.TipOverrides == null) def.TipOverrides = new List<ActionDefinition.TipOverride>();
        DrawOverrides(def, def.TipOverrides, raw);
        EditorGUI.indentLevel--;
    }

    /// <summary>The stat lines beside an Etching on hover (EtchingTipView), to reword or hide the same way.</summary>
    private void DrawStatLines(EtchingDefinition e)
    {
        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("Stat lines", EditorStyles.miniBoldLabel);
        if (e.TipOverrides == null) e.TipOverrides = new List<ActionDefinition.TipOverride>();
        DrawOverrides(e, e.TipOverrides, EtchingTipView.Worked(e).Select(c => new KeyValuePair<string, string>(c.Label, c.Value)).ToList());
        EditorGUI.indentLevel--;
    }

    /// <summary>Popup lines as worked out ('raw'), each with Edit / Hide to add an override for it, then the owner's overrides
    /// (its TipOverrides field).</summary>
    private void DrawOverrides(Object owner, List<ActionDefinition.TipOverride> overrides, List<KeyValuePair<string, string>> raw)
    {
        foreach (var c in raw)
        {
            bool has = overrides.Exists(o => o != null && string.Equals((o.Label ?? "").Trim(), c.Key, System.StringComparison.OrdinalIgnoreCase));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(c.Key, c.Value, EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(has))
            {
                if (GUILayout.Button("Edit", EditorStyles.miniButtonLeft, GUILayout.Width(40f))) AddTipOverride(owner, overrides, c.Key, false);
                if (GUILayout.Button("Hide", EditorStyles.miniButtonRight, GUILayout.Width(40f))) AddTipOverride(owner, overrides, c.Key, true);
            }
            EditorGUILayout.EndHorizontal();
        }
        var so = RowOf(owner).So;
        so.Update();
        EditorGUILayout.PropertyField(so.FindProperty("TipOverrides"), new GUIContent("Overrides"), true);
        so.ApplyModifiedProperties();
    }

    private static void AddTipOverride(Object owner, List<ActionDefinition.TipOverride> overrides, string label, bool hide)
    {
        Undo.RecordObject(owner, "Tooltip line");
        overrides.Add(new ActionDefinition.TipOverride { Label = label, Hide = hide });
        EditorUtility.SetDirty(owner);
    }

    // ------------------------------------------------------------------ abilities table

    private void DrawActionTable()
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Ability", EditorStyles.miniBoldLabel, GUILayout.Width(NameWidth));
        foreach (var h in TableHeads) GUILayout.Label(h, EditorStyles.miniBoldLabel, GUILayout.Width(CellWidth));
        EditorGUILayout.EndHorizontal();

        var list = new List<CulledRows.Row>();
        string group = null;
        foreach (var a in actions)
        {
            if (a == null) continue;
            var row = RowOf(a);
            if (!Matches(a.DisplayName, row)) continue;
            if (row.Folder != group)
            {
                group = row.Folder;
                string folder = group;
                list.Add(new CulledRows.Row("folder:" + folder, () => { GUILayout.Space(4f); EditorGUILayout.LabelField(folder, EditorStyles.boldLabel); }));
            }
            list.Add(new CulledRows.Row(row.Path, () => DrawTableRow(row)));
        }
        tableList.Draw(list, scroll, viewHeight);
    }

    private void DrawTableRow(AssetRow row)
    {
        var so = row.So;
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
            open.Add(row.Path);
            search = ((ActionDefinition)row.Asset).DisplayName;
            GUI.FocusControl(null);
        }
        EditorGUILayout.EndHorizontal();
        so.ApplyModifiedProperties();
    }

    // ------------------------------------------------------------------ details (abilities, units)

    private void DrawAssets<T>(List<T> assets, System.Func<T, string> nameOf) where T : Object
    {
        var list = new List<CulledRows.Row>();
        string group = null;
        foreach (var o in assets)
        {
            if (o == null) continue;
            var row = RowOf(o);
            string name = nameOf(o);
            if (!Matches(name, row)) continue;
            if (row.Folder != group)
            {
                group = row.Folder;
                string folder = group;
                list.Add(new CulledRows.Row("folder:" + folder, () => { GUILayout.Space(4f); EditorGUILayout.LabelField(folder, EditorStyles.boldLabel); }));
            }
            string title = string.Format("{0}   ({1})", string.IsNullOrEmpty(name) ? o.name : name, o.name);
            // An open entry is far taller than a closed one, and the Text / Numbers filter changes it: each its own height.
            string key = row.Path + (open.Contains(row.Path) ? ":open:" + show : "");
            list.Add(new CulledRows.Row(key, () => DrawDetails(row, title)));
        }
        detailList.Draw(list, scroll, viewHeight);
    }

    private void DrawDetails(AssetRow row, string title)
    {
        var o = row.Asset;
        string key = row.Path;
        bool wasOpen = open.Contains(key);
        bool isOpen = EditorGUILayout.Foldout(wasOpen, title, true);
        if (isOpen != wasOpen) { if (isOpen) open.Add(key); else open.Remove(key); }
        if (!isOpen) return;

        var so = row.So;
        so.Update();
        EditorGUI.indentLevel++;
        bool isAction = o is ActionDefinition;
        if (isAction) ActionSectionView.Draw(so, DrawProperty, Draws);
        else
        {
            var it = so.GetIterator();
            bool enter = true;
            while (it.NextVisible(enter))
            {
                enter = false;
                DrawProperty(it.Copy());
            }
        }
        EditorGUI.indentLevel--;
        so.ApplyModifiedProperties();
        var action = o as ActionDefinition;
        if (action != null && show != Show.Numbers) DrawTipLines(action);
        if (action != null && show != Show.Text) DrawBehaviorNumbers(action);
        var etching = o as EtchingDefinition;
        if (etching != null && show != Show.Numbers) DrawStatLines(etching);
        if (etching != null && show != Show.Text) DrawEtchingNumbers(etching);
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
        DrawParams(def, def.Params, declared);
        EditorGUI.indentLevel--;
    }

    /// <summary>An Etching's own numbers (what its Trait, Transcend, follow-up or condition reads: EtchingNumbers): ticked ones
    /// are set on it (its Params).</summary>
    private static void DrawEtchingNumbers(EtchingDefinition e)
    {
        var declared = EtchingNumbers.Of(e).Defaults;
        if (declared.Count == 0) return;
        EditorGUI.indentLevel++;
        EditorGUILayout.LabelField("Its rule's numbers", EditorStyles.miniBoldLabel);
        if (e.Params == null) e.Params = new List<BehaviorParam>();
        DrawParams(e, e.Params, declared);
        EditorGUI.indentLevel--;
    }

    /// <summary>A row for each declared number: its value in 'set' when ticked, its default when not.</summary>
    private static void DrawParams(Object owner, List<BehaviorParam> set, List<BehaviorParam> declared)
    {
        foreach (var p in declared)
        {
            int at = set.FindIndex(x => x.Key == p.Key);
            bool on = at >= 0, nowOn;
            float now;
            if (!OverrideRow(ObjectNames.NicifyVariableName(p.Key.Replace('_', ' ')), false, false, p.Value, on, on ? set[at].Value : p.Value, out nowOn, out now)) continue;
            Undo.RecordObject(owner, "Number");
            if (at >= 0) set.RemoveAt(at);
            if (nowOn) set.Insert(at >= 0 ? at : set.Count, new BehaviorParam(p.Key, now));
            EditorUtility.SetDirty(owner);
        }
    }

    /// <summary>Does DrawProperty draw anything for this field (given the Text / Numbers filter)?</summary>
    private bool Draws(SerializedProperty p)
    {
        if (DrawnSeparately.Contains(p.name)) return false;
        switch (p.propertyType)
        {
            case SerializedPropertyType.String: return show != Show.Numbers;
            case SerializedPropertyType.Float:
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.Boolean:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.Vector3: return show != Show.Text && !Locked.Contains(p.name);
            case SerializedPropertyType.Generic:
                if (!p.isArray) return false;
                return p.arrayElementType == "string" ? show != Show.Numbers : p.arraySize > 0 && !p.arrayElementType.StartsWith("PPtr");
            default: return false;
        }
    }

    /// <summary>One field: strings and numbers (per the Text / Numbers filter); lists of statuses opened up entry by entry;
    /// references to other assets left out.</summary>
    private void DrawProperty(SerializedProperty p)
    {
        if (!Draws(p)) return;
        if (Locked.Contains(p.name))
        {
            using (new EditorGUI.DisabledScope(true)) EditorGUILayout.TextField(p.displayName, p.stringValue);
            return;
        }
        switch (p.propertyType)
        {
            case SerializedPropertyType.String:
                EditorGUILayout.PropertyField(p);
                return;
            case SerializedPropertyType.Float:
            case SerializedPropertyType.Integer:
            case SerializedPropertyType.Boolean:
            case SerializedPropertyType.Enum:
            case SerializedPropertyType.Vector3:
                EditorGUILayout.PropertyField(p);
                return;
            case SerializedPropertyType.Generic:   // (lists of other assets aren't drawn, a unit's abilities: edit those in their own entry)
                if (p.arrayElementType == "string") { EditorGUILayout.PropertyField(p, true); return; }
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
