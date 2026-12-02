using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using TacticsGame.Core;
using TacticsGame.Presentation;

/// <summary>
/// The roguelike campaign's mission builder asset (Assets/Campaign/MissionBuilder): every map in the project and a
/// ballpark pool of enemies and objectives (costs 1-10, counts, cooldowns, minimum mission levels) to tune on the asset.
/// Ensure makes it if it is missing and hands it to a campaign that has none; entries already on it keep their tuning.
/// It adds each enemy, objective and map once (MissionBuilderDefinition.OfferedUnits / OfferedMaps): one taken off the
/// asset is not put back.
/// </summary>
public static class MissionBuilderAssets
{
    public const string AssetPath = "Assets/Campaign/MissionBuilder.asset";

    /// <summary>Ballpark spawn numbers by unit asset name: cost, min count, max count, mission cooldown, minimum mission level.</summary>
    private static readonly Dictionary<string, int[]> EnemyBallpark = new Dictionary<string, int[]>
    {
        { "Caster",      new[] { 3, 1, 3, 0, 0 } },
        { "Brutebeast",  new[] { 4, 1, 2, 0, 0 } },
        { "Assassin",    new[] { 4, 1, 2, 0, 1 } },
        { "Skirmisher",  new[] { 3, 1, 3, 0, 1 } },
        { "Sniper",      new[] { 4, 1, 2, 0, 1 } },
        { "Howler",      new[] { 2, 1, 3, 0, 2 } },
        { "Healer",      new[] { 4, 1, 1, 0, 2 } },
        { "Matriarch",   new[] { 6, 1, 1, 1, 3 } },
        { "Zola",        new[] { 7, 1, 1, 1, 3 } },
        { "Wraith",      new[] { 1, 2, 4, 0, 4 } },
        { "Primavaeran", new[] { 6, 1, 2, 0, 4 } },
        { "Monarch",     new[] { 9, 1, 1, 2, 5 } },
        { "Exemplar",    new[] { 8, 1, 1, 2, 7 } },
    };

    private static readonly Dictionary<string, int[]> ObjectiveBallpark = new Dictionary<string, int[]>
    {
        { "Omen", new[] { 3, 1, 2, 1, 1 } },
        { "FifthNotion", new[] { 2, 1, 1, 1, 1 } },   // + half its carrier's points (UnitDefinition.CarrierCostShare)
        { "Obliterator", new[] { 5, 1, 1, 1, 1 } },
        { "Convergence", new[] { 7, 1, 1, 2, 1 } },
    };

    /// <summary>The conditions a new objective option brings with it (MissionRules ids), by unit asset name.</summary>
    private static readonly Dictionary<string, string[]> ObjectiveRules = new Dictionary<string, string[]>
    {
        { "FifthNotion", new[] { FifthNotionRule.Id } },
    };

    [MenuItem("Tools/Combat Test/Mission Builder Asset")]
    public static void EnsureMenu()
    {
        var campaign = AssetDatabase.LoadAssetAtPath<CampaignDefinition>("Assets/Campaign/Campaign.asset");
        Selection.activeObject = Ensure(campaign);
    }

    /// <summary>The mission builder asset (made if missing, new maps and pool entries added); 'campaign' gets it if it has none.</summary>
    public static MissionBuilderDefinition Ensure(CampaignDefinition campaign)
    {
        var builder = AssetDatabase.LoadAssetAtPath<MissionBuilderDefinition>(AssetPath);
        if (builder == null)
        {
            builder = ScriptableObject.CreateInstance<MissionBuilderDefinition>();
            AssetDatabase.CreateAsset(builder, AssetPath);
        }
        var units = AssetDatabase.FindAssets("t:UnitDefinition").Select(g => AssetDatabase.LoadAssetAtPath<UnitDefinition>(AssetDatabase.GUIDToAssetPath(g))).Where(u => u != null).ToList();
        var maps = AssetDatabase.FindAssets("t:MapTemplate").Select(g => AssetDatabase.LoadAssetAtPath<MapTemplate>(AssetDatabase.GUIDToAssetPath(g))).Where(m => m != null).ToList();
        if (!builder.OfferedRecorded && (builder.Settings.Enemies.Count > 0 || builder.Maps.Count > 0))
        {
            // An asset from before the record: everything it could have been given counts as given, so nothing removed comes back.
            builder.OfferedUnits.AddRange(units.Where(u => EnemyBallpark.ContainsKey(u.name) || ObjectiveBallpark.ContainsKey(u.name)));
            builder.OfferedMaps.AddRange(maps);
        }
        builder.OfferedRecorded = true;
        AddOptions(builder.Settings.Enemies, EnemyBallpark, units, builder.OfferedUnits);
        AddOptions(builder.Settings.Objectives, ObjectiveBallpark, units, builder.OfferedUnits);
        foreach (var o in builder.Settings.Objectives) if (o.Rules == null) o.Rules = new List<MissionRule>();
        foreach (var map in maps)
        {
            if (builder.OfferedMaps.Contains(map)) continue;
            builder.OfferedMaps.Add(map);
            if (!builder.Maps.Contains(map)) builder.Maps.Add(map);
        }
        EditorUtility.SetDirty(builder);
        AssetDatabase.SaveAssetIfDirty(builder);
        if (campaign != null && campaign.Builder == null)
        {
            campaign.Builder = builder;
            if (campaign.Finale == null) campaign.Finale = campaign.Missions.LastOrDefault(m => m != null && m.Spec != null && m.Spec.Enemies.Exists(e => e != null && e.Unit != null && e.Unit.Boss));
            EditorUtility.SetDirty(campaign);
            AssetDatabase.SaveAssetIfDirty(campaign);
        }
        return builder;
    }

    /// <summary>Adds each ballpark unit not yet 'offered' to 'pool' (and records it offered): never one offered before.</summary>
    private static void AddOptions(List<SpawnOption> pool, Dictionary<string, int[]> ballpark, List<UnitDefinition> units, List<UnitDefinition> offered)
    {
        foreach (var kv in ballpark)
        {
            var unit = units.Find(u => u.name == kv.Key);
            if (unit == null || offered.Contains(unit)) continue;
            offered.Add(unit);
            if (pool.Exists(o => o != null && o.Unit == unit)) continue;
            var n = kv.Value;
            var option = new SpawnOption { Unit = unit, Cost = n[0], MinCount = n[1], MaxCount = n[2], MissionCooldown = n[3], MinimumMissionLevel = n[4] };
            string[] rules;
            if (ObjectiveRules.TryGetValue(kv.Key, out rules)) foreach (var r in rules) option.Rules.Add(new MissionRule { Id = r });   // the conditions it is
            pool.Add(option);
        }
    }
}
