using System.Collections.Generic;
using TacticsGame.Core;
using UnityEngine;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The passives' icons (Assets/Resources/PassiveCatalog.asset: drop a picture on a passive's Icon). A passive with none, or
    /// not listed, shows its initials. What a passive is called and does is text: PassiveDisplay (Tuning &amp; Text > Text, passive.).
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Passive Catalog")]
    public class PassiveCatalog : ScriptableObject
    {
        public const string ResourceName = "PassiveCatalog";

        [System.Serializable]
        public class Entry
        {
            [PassiveId] public string Id = "";
            [Tooltip("Its picture on the class selection screen (none: its initials).")]
            public Texture2D Icon;
        }

        public List<Entry> Passives = new List<Entry>();

        private static PassiveCatalog current;

        /// <summary>The passive's icon, or null.</summary>
        public static Texture2D IconOf(string id)
        {
            if (current == null) current = Resources.Load<PassiveCatalog>(ResourceName);
            var e = current != null ? current.Passives.Find(p => p != null && p.Id == id) : null;
            return e != null ? e.Icon : null;
        }
    }
}
