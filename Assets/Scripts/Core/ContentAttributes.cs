using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The specialist sections of an ActionDefinition (each one of its [Header] groups that only some behaviors read). The
    /// ability Inspector and the Tuning window show the common sections always, a behavior's own sections
    /// (ActionBehavior.Sections), and any section the asset already has something set in; the rest are folded away.
    /// </summary>
    [System.Flags]
    public enum ActionSection
    {
        None = 0,
        Forms = 1 << 0,
        Area = 1 << 1,
        Aura = 1 << 2,
        Summon = 1 << 3,
        GuardBreak = 1 << 4,
        Channel = 1 << 5,
        AerialSlam = 1 << 6,
        Support = 1 << 7,
        Traps = 1 << 8,
        LinkedAction = 1 << 9,
        Charge = 1 << 10,
        Projectiles = 1 << 11,
        Schemas = 1 << 12,
    }

    // ---- Id fields the editor offers as a list (Editor/IdDrawers.cs). Validate Content checks the same ids.

    /// <summary>A behavior id (ActionBehaviors).</summary>
    public class BehaviorIdAttribute : PropertyAttribute { }

    /// <summary>An AI style (UnitAIs.Styles, "auto"); empty = the basic AI.</summary>
    public class AIStyleAttribute : PropertyAttribute { }

    /// <summary>A passive id (ContentIds.Passives).</summary>
    public class PassiveIdAttribute : PropertyAttribute { }

    /// <summary>An Etching trait id (ContentIds.Traits); empty = none.</summary>
    public class TraitIdAttribute : PropertyAttribute { }

    /// <summary>A status id from the status catalog (StatusCatalog); new ones are added to the catalog from the field.</summary>
    public class StatusIdAttribute : PropertyAttribute { }
}
