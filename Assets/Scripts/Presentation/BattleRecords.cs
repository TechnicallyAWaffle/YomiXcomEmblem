using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// Saved battles (BattleRecord) on disk: JSON files in the player's data folder (Application.persistentDataPath/replays).
    /// A record carries the content it was played with (ContentHash), the build (GameVersion, and the build's GUID in a
    /// player) and the platform; one that doesn't match the running game is refused, never played (DesignPrinciples.md:
    /// replays are shared on the same platform and build only, and a content mismatch is refused).
    /// </summary>
    public static class BattleRecords
    {
        public const string Folder = "replays";

        public static string FolderPath { get { return Path.Combine(Application.persistentDataPath, Folder); } }

        /// <summary>The running game, as a record names it (Application.version, plus the build's GUID outside the Editor).</summary>
        public static string ThisBuild { get { return Application.version + (string.IsNullOrEmpty(Application.buildGUID) ? "" : "+" + Application.buildGUID); } }
        public static string ThisPlatform { get { return Application.platform.ToString(); } }

        /// <summary>The battle as it stands, ready to save: its ids written down and its header filled in.</summary>
        public static BattleRecord Capture(BattleSimulation sim, MapTemplate map, IContentResolver resolver)
        {
            var record = BattleRecord.Of(sim);
            record.FillIds();
            record.MapName = map != null ? map.name : "";
            record.GameVersion = ThisBuild;
            record.Platform = ThisPlatform;
            record.SavedAt = System.DateTime.UtcNow.ToString("o");
            record.ContentHash = ContentHash(record, resolver);
            return record;
        }

        /// <summary>Write it to the replays folder; returns the file's path (null if it couldn't be written).</summary>
        public static string Save(BattleRecord record, string name = null)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                string file = Path.Combine(FolderPath, (name ?? "battle-" + System.DateTime.Now.ToString("yyyyMMdd-HHmmss")) + ".json");
                string temp = file + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(record));
                if (File.Exists(file)) File.Delete(file);
                File.Move(temp, file);
                return file;
            }
            catch (System.Exception e) { Debug.LogError("BattleRecords: couldn't save: " + e.Message); return null; }
        }

        /// <summary>Saved battles, newest first.</summary>
        public static List<string> List()
        {
            if (!Directory.Exists(FolderPath)) return new List<string>();
            return Directory.GetFiles(FolderPath, "*.json").OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        }

        /// <summary>Read a saved battle; null (with 'error') if it can't be read.</summary>
        public static BattleRecord Load(string path, out string error)
        {
            error = null;
            try
            {
                var r = JsonUtility.FromJson<BattleRecord>(File.ReadAllText(path));
                if (r == null) error = "the file is empty";
                return r;
            }
            catch (System.Exception e) { error = e.Message; return null; }
        }

        /// <summary>Why this record can't be played here (null: it can): another format, platform, build, or content.</summary>
        public static string Refusal(BattleRecord r, IContentResolver resolver)
        {
            if (r.FormatVersion != BattleRecord.CurrentFormat) return "it was saved in another record format (" + r.FormatVersion + ", this game reads " + BattleRecord.CurrentFormat + ")";
            if (r.Platform != ThisPlatform) return "it was played on " + r.Platform + " (this is " + ThisPlatform + ")";
            if (r.GameVersion != ThisBuild) return "it was played with another version of the game (" + r.GameVersion + ", this is " + ThisBuild + ")";
            string hash;
            try { hash = ContentHash(r, resolver); }
            catch (System.Exception e) { return "it uses content this game doesn't have (" + e.Message + ")"; }
            if (hash != r.ContentHash) return "the units or abilities it used have changed since it was played";
            return null;
        }

        // ------------------------------------------------------------------ the content hash

        /// <summary>
        /// A hash of every asset the battle can reach: its units' and dropped units' definitions, their abilities (and those
        /// abilities' linked, follow-up, Diverged and summoned units' abilities), its extra abilities and its units' AI Tactics tiers and AI Style weights, each as JSON (asset
        /// references left out: what they point to is hashed in its own right). Any edit to one of them changes it.
        /// </summary>
        public static string ContentHash(BattleRecord r, IContentResolver resolver)
        {
            var units = new HashSet<UnitDefinition>();
            var actions = new HashSet<ActionDefinition>();
            System.Action<UnitDefinition> unit = null;
            System.Action<ActionDefinition> action = null;
            action = a =>
            {
                if (a == null || !actions.Add(a)) return;
                action(a.LinkedAction); action(a.DivergedVersion);
                if (a.FollowUps != null) foreach (var x in a.FollowUps) action(x);
                if (a.LinkedAbilities != null) foreach (var x in a.LinkedAbilities) action(x);
                unit(a.SummonUnit);
                if (a.SummonUnits != null) foreach (var u in a.SummonUnits) unit(u);
            };
            unit = u =>
            {
                if (u == null || !units.Add(u)) return;
                action(u.BasicAttack); action(u.Universal); action(u.Dash); action(u.Vault);
                if (u.Actions != null) foreach (var a in u.Actions) action(a);
                action(u.DivergeAction); action(u.RegressAction); action(u.InsanityAction); action(u.ProximityAction); action(u.LastStandAction); action(u.LowHealthAction);
                unit(u.ReviveAs);
            };
            foreach (var u in r.Units)
            {
                var def = u.Definition ?? (string.IsNullOrEmpty(u.DefinitionId) ? null : resolver.Unit(u.DefinitionId));
                if (!string.IsNullOrEmpty(u.DefinitionId) && def == null) throw new System.InvalidOperationException("no unit '" + u.DefinitionId + "'");
                unit(def);
                if (u.Actions != null) foreach (var a in u.Actions) action(a);   // in memory: what it holds
                else foreach (var id in u.ActionIds) action(resolver.Action(null, null, id, def));
            }
            foreach (var c in r.Calls)
                foreach (var id in c.UnitDefIds)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    var def = resolver.Unit(id);
                    if (def == null) throw new System.InvalidOperationException("no unit '" + id + "'");
                    unit(def);
                }
            foreach (var id in r.ExtraActionIds) action(resolver.Action(null, null, id));

            var tiers = new HashSet<AITacticsDefinition>(units.Where(u => u.Tactics != null).Select(u => u.Tactics));   // how sharply the AI plays them
            var weights = new HashSet<AIStyleDefinition>(units.Where(u => u.StyleWeights != null).Select(u => u.StyleWeights));   // and by what numbers
            var parts = units.Select(u => "U:" + ContentCatalog.IdOf(u) + ":" + Strip(JsonUtility.ToJson(u)))
                .Concat(actions.Select(a => "A:" + a.Id + ":" + a.name + ":" + Strip(JsonUtility.ToJson(a))))
                .Concat(tiers.Select(t => "T:" + t.name + ":" + Strip(JsonUtility.ToJson(t))))
                .Concat(weights.Select(w => "W:" + w.name + ":" + Strip(JsonUtility.ToJson(w))))
                .OrderBy(s => s, System.StringComparer.Ordinal);
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", parts)));
                return System.BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            }
        }

        private static readonly Regex InstanceId = new Regex("\"instanceID\":-?\\d+");
        private static string Strip(string json) { return InstanceId.Replace(json, "\"instanceID\":0"); }

        // ------------------------------------------------------------------ finding a saved battle's assets and map

        /// <summary>Turns a record's ids back into assets: units from the content catalog; abilities as the unit using them
        /// knows them, else from any catalog unit's kit (followed through links, follow-ups, forms and summons).</summary>
        public class CatalogResolver : IContentResolver
        {
            private readonly ContentCatalog catalog;
            private Dictionary<string, ActionDefinition> everyAction;

            public CatalogResolver(ContentCatalog catalog) { this.catalog = catalog; }

            public UnitDefinition Unit(string id) { return catalog != null ? catalog.Unit(id) : null; }

            public ActionDefinition Action(BattleSimulation sim, string unitId, string id, UnitDefinition owner = null)
            {
                if (string.IsNullOrEmpty(id)) return null;
                var u = sim != null && unitId != null ? sim.GetUnit(unitId) : null;
                if (u != null) foreach (var a in u.KnownActions()) if (a != null && a.Id == id) return a;
                if (owner != null) { var a = Reach(new[] { owner }).FirstOrDefault(x => x.Id == id); if (a != null) return a; }
                if (everyAction == null)
                {
                    everyAction = new Dictionary<string, ActionDefinition>();
                    if (catalog != null) foreach (var a in Reach(catalog.Units)) if (!everyAction.ContainsKey(a.Id)) everyAction[a.Id] = a;
                }
                ActionDefinition found;
                return everyAction.TryGetValue(id, out found) ? found : null;
            }

            private static IEnumerable<ActionDefinition> Reach(IEnumerable<UnitDefinition> roots)
            {
                var seenUnits = new HashSet<UnitDefinition>(); var seen = new HashSet<ActionDefinition>();
                var units = new Stack<UnitDefinition>(roots.Where(x => x != null));
                var list = new List<ActionDefinition>();
                System.Action<ActionDefinition> add = null;
                add = a =>
                {
                    if (a == null || !seen.Add(a)) return;
                    list.Add(a);
                    add(a.LinkedAction); add(a.DivergedVersion);
                    if (a.FollowUps != null) foreach (var x in a.FollowUps) add(x);
                    if (a.LinkedAbilities != null) foreach (var x in a.LinkedAbilities) add(x);
                    if (a.SummonUnit != null) units.Push(a.SummonUnit);
                    if (a.SummonUnits != null) foreach (var s in a.SummonUnits) if (s != null) units.Push(s);
                };
                while (units.Count > 0)
                {
                    var u = units.Pop();
                    if (!seenUnits.Add(u)) continue;
                    add(u.BasicAttack); add(u.Universal); add(u.Dash); add(u.Vault);
                    if (u.Actions != null) foreach (var a in u.Actions) add(a);
                    add(u.DivergeAction); add(u.RegressAction); add(u.InsanityAction); add(u.ProximityAction); add(u.LastStandAction); add(u.LowHealthAction);
                    if (u.ReviveAs != null) units.Push(u.ReviveAs);
                }
                return list;
            }
        }

        /// <summary>The map a record was played on, among the campaign's (its built missions' pool, its hand-made missions and
        /// finale) and the one loaded now. Null if it names none, or no such map is known.</summary>
        public static MapTemplate FindMap(string name, CampaignDefinition campaign, MapTemplate current)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (current != null && current.name == name) return current;
            if (campaign == null) return null;
            if (campaign.Builder != null) { var m = campaign.Builder.Map(name); if (m != null) return m; }
            foreach (var e in campaign.Missions) if (e != null && e.Map != null && e.Map.name == name) return e.Map;
            if (campaign.Finale != null && campaign.Finale.Map != null && campaign.Finale.Map.name == name) return campaign.Finale.Map;
            return null;
        }
    }
}
