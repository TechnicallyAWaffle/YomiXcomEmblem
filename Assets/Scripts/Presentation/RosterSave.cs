using System.IO;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>How reading a saved roster went (RosterSave.Load).</summary>
    public enum SaveLoadStatus
    {
        Loaded,       // read it
        Missing,      // there is no save
        Unreadable,   // there is one, but it couldn't be read (damaged, or written by a newer version): a copy was kept (BackupPath)
    }

    /// <summary>A saved roster as read from disk: the roster (null unless Loaded), and why not.</summary>
    public struct SaveLoadResult
    {
        public SaveLoadStatus Status;
        public SquadRoster Roster;
        public string Error;        // Unreadable: what went wrong
        public string BackupPath;   // Unreadable: where the unreadable file was copied (null if even that failed)
    }

    /// <summary>
    /// The squad roster on disk: JSON in the player's data folder (Application.persistentDataPath/&lt;file&gt;).
    /// A save is never lost to a bad read: a file that can't be read is copied aside before anything can overwrite it, and
    /// a write goes to a temporary file that then replaces the old save (which is kept as &lt;file&gt;.bak).
    /// </summary>
    public static class RosterSave
    {
        public const string FileName = "roster.json";

        public static string FilePath { get { return PathOf(FileName); } }
        public static string PathOf(string file) { return Path.Combine(Application.persistentDataPath, file); }

        /// <summary>Read the saved roster: Loaded, Missing, or Unreadable (with the file copied aside first).</summary>
        public static SaveLoadResult Load(string file = FileName)
        {
            string path = PathOf(file);
            if (!File.Exists(path)) return new SaveLoadResult { Status = SaveLoadStatus.Missing };
            string error;
            try
            {
                var roster = JsonUtility.FromJson<SquadRoster>(File.ReadAllText(path));
                if (roster == null) error = "the file is empty";
                else if (roster.SaveVersion > SquadRoster.CurrentSaveVersion) error = "it was written by a newer version of the game (save version " + roster.SaveVersion + ")";
                else return new SaveLoadResult { Status = SaveLoadStatus.Loaded, Roster = roster };
            }
            catch (System.Exception e) { error = e.Message; }

            string backup = KeepAside(path);
            Debug.LogError("RosterSave: couldn't read " + path + ": " + error + (backup != null ? ". A copy was kept at " + backup : ". Copying it aside failed too"));
            return new SaveLoadResult { Status = SaveLoadStatus.Unreadable, Error = error, BackupPath = backup };
        }

        /// <summary>Write the roster (stamped with the current save version). False if it couldn't be written; the old save is then untouched.</summary>
        public static bool Save(SquadRoster roster, string file = FileName)
        {
            if (roster == null) return false;
            string path = PathOf(file), temp = path + ".tmp";
            try
            {
                roster.SaveVersion = SquadRoster.CurrentSaveVersion;
                File.WriteAllText(temp, JsonUtility.ToJson(roster, true));
                if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
                else File.Move(temp, path);
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError("RosterSave: couldn't write " + path + ": " + e.Message);
                try { if (File.Exists(temp)) File.Delete(temp); } catch (System.Exception) { }
                return false;
            }
        }

        public static void Delete(string file = FileName)
        {
            string path = PathOf(file);
            try { if (File.Exists(path)) File.Delete(path); }
            catch (System.Exception e) { Debug.LogWarning("RosterSave: couldn't delete " + path + ": " + e.Message); }
        }

        /// <summary>Copy an unreadable save beside it under a new name (never replacing an earlier copy). Null if it failed.</summary>
        private static string KeepAside(string path)
        {
            try
            {
                string stamp = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
                string copy = path + ".unreadable-" + stamp;
                for (int i = 1; File.Exists(copy); i++) copy = path + ".unreadable-" + stamp + "-" + i;
                File.Copy(path, copy);
                return copy;
            }
            catch (System.Exception) { return null; }
        }
    }
}
