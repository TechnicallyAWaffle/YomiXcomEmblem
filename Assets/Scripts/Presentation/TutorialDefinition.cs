using System.Collections.Generic;
using UnityEngine;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The tutorial as data: a squad with fixed abilities, a map, and the steps it runs through in order (TutorialRunner).
    /// Each step shows a popup (its title and text, edited here in the Inspector) and waits for its goal: a click on
    /// Continue, a key, a camera move, an order of some kind, something happening in the battle. A step can also bring
    /// units onto the field (enemies, or a new squad member), put cover down, have enemies carry out scripted orders (an
    /// attack the player has to answer), let the enemies fight or hold them still, heal the squad, make the squad's units
    /// dodge every attack (to show the dodge dash), point the camera at a unit's strain bar, and add order tiles to the
    /// panel: the squad's tiles only show once a step has added them (Reveal). The battle never ends on its own when the
    /// enemies are down (BattleSimulation.HoldVictory): the last step finishing ends it.
    /// Text may name a key by what it is bound to now: {key:Orders/Move} (a GameControls action), or {ability:praas_truth}
    /// (the key of the squad's slot with that ability).
    /// </summary>
    [CreateAssetMenu(menuName = "TacticsGame/Tutorial")]
    public class TutorialDefinition : ScriptableObject
    {
        public string DisplayName = "Tutorial";
        [TextArea(2, 4)] public string Description = "Learn the controls with a Fighter and a Sharpshooter.";
        [Tooltip("The map it is played on (empty: whatever map is loaded).")]
        public MapTemplate Map;
        [Tooltip("The squad, in spawn order (the map's player spawns), each with the abilities it brings (in slot order: the first is on the key after the basic attack's). Its basic attack, Block and Dash always come too. A member can also join later (a step's Spawns, Squad ticked).")]
        public List<TutorialUnit> Squad = new List<TutorialUnit>();
        [Tooltip("Enemies on the field from the start (more can arrive with a step's Spawns).")]
        public List<TutorialSpawn> StartingEnemies = new List<TutorialSpawn>();
        [Tooltip("The squad's units can't drop below this share of their health, so nobody falls mid-lesson (0: they can).")]
        [Range(0f, 1f)] public float SquadHealthFloor = 0.2f;
        public List<TutorialStep> Steps = new List<TutorialStep>();
        [Tooltip("The last popup, after every step: the button on it ends the tutorial.")]
        public string FinishedTitle = "Tutorial complete";
        [TextArea(2, 6)] public string FinishedText = "You know everything you need. Start a campaign from the main menu.";
        public string FinishedButton = "Back to the menu";
        [Header("Checklist")]
        [Tooltip("Heading of the checklist a step can bring up on the left (ShowChecklist): optional things to try, each ticked once done.")]
        public string ChecklistTitle = "Advanced Mechanics (Optional)";
        public List<TutorialCheck> Checklist = new List<TutorialCheck>();
    }

    /// <summary>What ticks a checklist entry.</summary>
    public enum TutorialCheckKind
    {
        TacticalView,   // the tactical view turned on (TacticalView.On)
        Prediction,     // a prediction shown (right-click held while aiming)
        WindupBuffer,   // an ability wound up toward a point on the ground (UseActionToward: free aim)
    }

    /// <summary>One entry of the checklist: a title, a line of text, and what ticks its box.</summary>
    [System.Serializable]
    public class TutorialCheck
    {
        public string Title = "";
        [TextArea(2, 4)] public string Text = "";
        public TutorialCheckKind Kind;
    }

    /// <summary>A squad member in the tutorial and the class abilities it brings (its basic attack, Block and Dash come anyway).</summary>
    [System.Serializable]
    public class TutorialUnit
    {
        public UnitDefinition Unit;
        public List<ActionDefinition> Abilities = new List<ActionDefinition>();
    }

    /// <summary>Units placed on the field: Count of Unit around Position (spread out so they don't overlap). Enemies, or (Squad)
    /// new members of the squad, with Abilities as their loadout.</summary>
    [System.Serializable]
    public class TutorialSpawn
    {
        public UnitDefinition Unit;
        public Vector3 Position;
        [Min(1)] public int Count = 1;
        [Tooltip("Position is an offset from the first squad member standing (on the ground), not a point on the map.")]
        public bool RelativeToSquad;
        [Tooltip("More than 0: it arrives this many metres from the first squad member standing, straight out from Position (the map's middle, say) through that member; Position's height is the ground it lands on. Count spread sideways.")]
        [Min(0f)] public float AwayFromSquad;
        [Tooltip("A new member of the squad (played by the player) instead of an enemy.")]
        public bool Squad;
        [Tooltip("Squad: the abilities it comes with (its basic attack, Block and Dash come anyway).")]
        public List<ActionDefinition> Abilities = new List<ActionDefinition>();
    }

    /// <summary>What a scripted enemy order does.</summary>
    public enum TutorialOrderKind
    {
        UseAbility,   // Ability at the target (a unit-targeted one), or at the target's feet (a point-targeted one); a melee one walks in
        DashAway,     // a dash straight away from the target, to Distance metres from it
    }

    /// <summary>An order a step gives an enemy as it starts (BattleSimulation.SubmitCommand: a held enemy carries it out).</summary>
    [System.Serializable]
    public class TutorialOrder
    {
        [Tooltip("Who: the first standing enemy of this class.")]
        public UnitDefinition Unit;
        public TutorialOrderKind Kind;
        [Tooltip("UseAbility: the ability. It needn't be one of the unit's own: an attack only a script uses is one its AI never picks.")]
        public ActionDefinition Ability;
        [Tooltip("The squad member it is aimed at: a class id, asset name or display name (empty: the first squad member standing).")]
        public string Target = "";
        [Tooltip("DashAway: how far from the target the dash ends.")]
        [Min(0f)] public float Distance = 3.5f;
        [Tooltip("UseAbility at a point: aim this many metres short of the target (toward the user), so a blast centred there can be dashed out of.")]
        [Min(0f)] public float AimShort;
    }

    /// <summary>
    /// The squad's turns waited out for the player while a step's scripted attack comes in, so they get their orders at the
    /// moment the lesson is about. The watched attack is the step's goal ability (AbilityId) of the step's enemy orders.
    /// </summary>
    public enum TutorialAutoWait
    {
        None,
        UntilWindup,    // orders as soon as the watched attack starts winding up
        UntilLanding,   // orders AutoWaitLead seconds before it lands
        Through,        // no orders until the step is over (a dodge's dash is still the player's)
    }

    /// <summary>Where a step's cover goes.</summary>
    public enum TutorialCoverPlace
    {
        Fixed,         // at Position, turned Yaw degrees
        BesideSquad,   // beside the first squad member: Forward metres toward the first standing enemy of class Facing, Side metres to
                       // the right of that line (negative: left), running across it, so stepping behind it hides from that enemy
        NearSquad,     // at Position as an offset from the first squad member (on the ground), turned Yaw degrees
    }

    /// <summary>A low wall put on the field as a step starts (WallSystem.PlaceCover): it blocks sight and shots for the rest of the battle.</summary>
    [System.Serializable]
    public class TutorialCover
    {
        public TutorialCoverPlace Place;
        [Tooltip("Fixed: the centre of its base. NearSquad: its offset from the first squad member.")]
        public Vector3 Position;
        [Tooltip("Fixed, NearSquad: degrees around Y (0: it runs along X).")]
        public float Yaw;
        [Tooltip("BesideSquad: the enemy class it shields the squad member from.")]
        public UnitDefinition Facing;
        public float Forward = 1f;
        public float Side = 3.5f;
        [Min(0.1f)] public float Length = 2.5f;
        [Tooltip("Lower than a unit (1.8m): partial cover, shots over it may still land.")]
        [Min(0.1f)] public float Height = 1.4f;
        [Min(0.1f)] public float Thickness = 0.5f;
    }

    /// <summary>What a step waits for before the next one starts.</summary>
    public enum TutorialGoal
    {
        Continue,          // the Continue button (or Enter): orders and playback wait while it is up
        PressKey,          // Action pressed (a GameControls action, so a rebound key counts)
        PanCamera,         // the camera panned by hand (Amount metres; default 4)
        RotateCamera,      // rotated by hand (Amount degrees; default 45)
        ZoomCamera,        // zoomed by hand (Amount scroll notches; default 2)
        Move,              // a move ordered
        MoveWithWaypoints, // a move through waypoints (back-to-back moves of a plan)
        UseAbility,        // an ability starts (AbilityId; empty = any)
        HitEnemy,          // an enemy takes damage (AbilityId; empty = any attack)
        Focus,             // Space held to Focus
        QueueOrders,       // a plan of two or more orders sent in one go (Planning Mode)
        Transcend,         // a Transcended ability starts (AbilityId; empty = any)
        DodgeDash,         // a dodge-dash after dodging an attack
        StopMove,          // a walk stopped from the order panel
        ChaseOrQueue,      // an attack ordered out of range: melee walks in, ranged waits until in range
        DefeatEnemies,     // Count enemies defeated (from when the step starts)
        DefeatAllEnemies,  // no enemy left standing
        Wait,              // Amount seconds of battle time pass (shown as a hint, no button)
        AvoidAttack,       // the enemy attack AbilityId comes and goes without hurting the squad (a dodge, a dash out, an interrupt,
                           // a Transcended Block); a hit restarts the step (RetryText). MustTranscend: only with a Transcended ability
        BlockAttack,       // the enemy attack AbilityId lands on a squad member who is blocking; a hit through no guard, or none, restarts it
        TranscendedMoveOnto,   // a squad member (UnitClass) lands from a Transcended Move at least Amount metres up (onto raised ground)
    }

    /// <summary>Whether the enemies act while a step is up.</summary>
    public enum TutorialEnemies { Hold, Fight }

    /// <summary>Where a step's popup sits on screen.</summary>
    /// Side (the default): the left edge, under the battle log, out of the way of the field. New values go at the end:
    /// assets store the number.
    public enum TutorialPlace { Side, Center, Left, Right, Top }

    /// <summary>One step: a popup and what moves the tutorial on. Its Title names it in the Inspector's list.</summary>
    [System.Serializable]
    public class TutorialStep
    {
        public string Title = "Step";
        [TextArea(3, 12)] public string Text = "";
        public TutorialGoal Goal = TutorialGoal.Continue;
        [Tooltip("UseAbility, HitEnemy, Transcend: only this ability counts (its id, e.g. steady_strikes). Empty: any.")]
        public string AbilityId = "";
        [Tooltip("Move, UseAbility, HitEnemy, ...: only this squad class's orders count (its UnitDefinition id or asset name). Empty: any member.")]
        public string UnitClass = "";
        [Tooltip("PressKey: the control, as \"Map/Action\" in GameControls (e.g. Orders/Focus): whatever it is bound to counts.")]
        public string Action = "";
        [Tooltip("How many times the goal must happen (orders, hits, kills).")]
        [Min(1)] public int Count = 1;
        [Tooltip("PanCamera (metres), RotateCamera (degrees), ZoomCamera (notches), Wait (seconds). 0: the goal's default.")]
        [Min(0f)] public float Amount = 0f;
        [Tooltip("Hold: enemies stand still while this step is up. Fight: they attack.")]
        public TutorialEnemies Enemies = TutorialEnemies.Hold;
        [Tooltip("As the step starts, every enemy still standing is removed (a training dummy whose lessons are done), before Spawns arrive.")]
        public bool RemoveEnemies;
        [Tooltip("Enemies that arrive as the step starts.")]
        public List<TutorialSpawn> Spawns = new List<TutorialSpawn>();
        [Tooltip("As the step starts: the squad back to full health, no strain, every cooldown ready.")]
        public bool RestoreSquad;
        [Tooltip("While the step is up, the squad's units dodge every attack (to show the dodge dash).")]
        public bool SquadAlwaysDodges;
        [Tooltip("While the step is up, nobody dodges (so a lucky dodge doesn't take the place of what the step teaches).")]
        public bool NoDodges;
        [Tooltip("A goal step shows a Skip button, for when the goal won't come up.")]
        public bool Skippable = true;
        [Tooltip("Where its popup sits. Side: the left edge, under the battle log. \"Got it\" shrinks a goal step's popup to one line there.")]
        public TutorialPlace Place = TutorialPlace.Side;
        [Tooltip("The squad orders freely while the step is up. Otherwise the step is guided: members other than UnitClass wait their turns out, and once " +
                 "the step's order is given (AbilityId; for AvoidAttack/BlockAttack, any order) the squad waits until the step is judged.")]
        public bool FreeOrders;

        [Header("Order tiles")]
        [Tooltip("Order tiles added to the panel as the step starts, outlined and pulsing while it is up: an ability's id (slash, praas_truth, dash, block...), move, focus, or * for every tile. A tile no step has added stays off the panel, and its key does nothing.")]
        public List<string> Reveal = new List<string>();
        [Tooltip("Tiles (already on the panel) that pulse until the player hovers over each of them, to draw the eye.")]
        [UnityEngine.Serialization.FormerlySerializedAs("HoverFirst")]
        public List<string> Highlight = new List<string>();

        [Header("Scripted")]
        [Tooltip("Orders given to enemies as the step starts, carried out in order (held enemies too).")]
        public List<TutorialOrder> EnemyOrders = new List<TutorialOrder>();
        [Tooltip("The squad's turns waited out for the player while the watched attack (AbilityId) comes in.")]
        public TutorialAutoWait AutoWait = TutorialAutoWait.None;
        [Tooltip("UntilLanding: seconds before the watched attack lands that the player gets their orders.")]
        [Min(0f)] public float AutoWaitLead = 0.2f;
        [Tooltip("Cover put down as the step starts (after its Spawns).")]
        public List<TutorialCover> Cover = new List<TutorialCover>();
        [Tooltip("As the step starts: the enemies back to full health, no strain, every cooldown ready.")]
        public bool RestoreEnemies;
        [Tooltip("As the step starts, every enemy recovering from an ability is ready at once, so the step's EnemyOrders start straight away.")]
        public bool EndEnemyRecovery;
        [Tooltip("As the step starts the squad becomes UNKILLABLE (health can't fall below 1) for the rest of the battle.")]
        public bool SquadUnkillable;
        [Tooltip("As the step starts the camera centres on the first standing unit of this class (either side).")]
        public UnitDefinition CameraOn;
        [Tooltip("CameraOn's strain bar is outlined and pulses while the step is up.")]
        public bool HighlightStrain;

        [Header("AvoidAttack / BlockAttack")]
        [Tooltip("AvoidAttack: it counts only if a Transcended ability was used against it.")]
        public bool MustTranscend;
        [Tooltip("Shown above the step's text after a failed try, as the attack comes again.")]
        [TextArea(2, 4)] public string RetryText = "Not quite. Try again!";

        [Tooltip("From this step on, the checklist (TutorialDefinition.Checklist) shows on the left.")]
        public bool ShowChecklist;
    }
}
