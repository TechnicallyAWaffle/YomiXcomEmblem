using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// The sections of an ActionDefinition's fields (each field names its own: SectionAttribute). The ability Inspector and the
    /// Tuning window show the common sections always, a behavior's own specialist sections (ActionBehavior.Sections), and any
    /// section the asset already has something set in; the rest are left out. Titles, order and grouping are the editor's
    /// (ActionSectionView).
    /// </summary>
    [System.Flags]
    public enum ActionSection
    {
        None = 0,
        // Specialist: only some behaviors read them.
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
        // Common: always shown.
        Identity = 1 << 13,
        BehaviorNumbers = 1 << 14,
        Targeting = 1 << 15,
        Timing = 1 << 16,
        Cost = 1 << 17,
        Requirements = 1 << 18,
        Hit = 1 << 19,
        Weakpoints = 1 << 20,
        Statuses = 1 << 21,
        Links = 1 << 22,
        Transcend = 1 << 23,
        Presentation = 1 << 24,
        Text = 1 << 25,
    }

    /// <summary>The section of the editor an ActionDefinition field is shown in. Every field has one (a content test checks).</summary>
    [System.AttributeUsage(System.AttributeTargets.Field)]
    public sealed class SectionAttribute : System.Attribute
    {
        public readonly ActionSection Section;
        public SectionAttribute(ActionSection section) { Section = section; }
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
