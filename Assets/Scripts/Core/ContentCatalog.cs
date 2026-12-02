using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Every class a save can name, so ids resolve to assets (Resources/ContentCatalog: add a new unit asset to it).</summary>
    [CreateAssetMenu(menuName = "TacticsGame/Content Catalog")]
    public class ContentCatalog : ScriptableObject
    {
        public const string ResourceName = "ContentCatalog";

        public List<UnitDefinition> Units = new List<UnitDefinition>();

        /// <summary>A unit definition's id: its Id, or its asset name.</summary>
        public static string IdOf(UnitDefinition u) { return u == null ? null : !string.IsNullOrEmpty(u.Id) ? u.Id : u.name; }

        public UnitDefinition Unit(string id) { return Units.Find(u => u != null && IdOf(u) == id); }
    }
}
