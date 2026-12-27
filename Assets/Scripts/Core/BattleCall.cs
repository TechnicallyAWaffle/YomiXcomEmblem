using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>Every call from outside that moves a battle on or changes it (BattleSimulation's journal). New kinds go at the
    /// end: a saved battle names them by number.</summary>
    public enum BattleCallKind
    {
        RunUntilDecision, SubmitCommand, SubmitDodgeDash, SubmitDodgeDashTo, CancelMove, StopWait, CancelMesmer, SetFlag,
        CreepWhileDeciding, UnleashFreedomsEmbrace, ScheduleDrop, SpawnUnitNow, StartReinforcementWaves, StopReinforcementWaves,
        StartTemperance, StartFifthNotion, DevKillTeam, DevKillUnit, DevRestoreTeam, DevWeakenTeam, PlaceCover, DevGrantTeamStatus, DevEndRecovery,
        StopPlan, StartMartyr,   // appended: values are saved
    }

    /// <summary>Turns the content ids a saved battle names back into assets (BattleRecord's loader; null when every call
    /// still holds its assets, as a fork's do).</summary>
    public interface IContentResolver
    {
        UnitDefinition Unit(string id);
        /// <summary>The ability 'id': as 'unitId' knows it in 'sim', or as 'owner' (a unit's definition) has it, if either does
        /// (several assets may share an id); else any with that id.</summary>
        ActionDefinition Action(BattleSimulation sim, string unitId, string id, UnitDefinition owner = null);
    }

    /// <summary>A unit's order as data (UnitCommand with its ability by id), for the journal and a saved battle.</summary>
    [System.Serializable]
    public class CommandRecord
    {
        public string UnitId;
        public CommandType Type;
        public string ActionId;
        public string TargetUnitId, SecondTargetId;
        public Vector3 TargetPos;
        public List<Vector3> Waypoints = new List<Vector3>();
        public bool HasWaypoints;
        public float WaitSeconds;
        public bool WaitForRange, Transcend, Aimed, NoFocus, Stoppable, UntilRested, FreeAim;
        public float Facing;

        [System.NonSerialized] public ActionDefinition Action;   // the asset itself, while in memory

        public static CommandRecord From(UnitCommand c)
        {
            return new CommandRecord
            {
                UnitId = c.UnitId, Type = c.Type, Action = c.Action, TargetUnitId = c.TargetUnitId, SecondTargetId = c.SecondTargetId,
                TargetPos = c.TargetPos, HasWaypoints = c.Waypoints != null, Waypoints = c.Waypoints != null ? new List<Vector3>(c.Waypoints) : new List<Vector3>(),
                WaitSeconds = c.WaitSeconds, WaitForRange = c.WaitForRange, Transcend = c.Transcend, Aimed = c.Aimed, NoFocus = c.NoFocus,
                Stoppable = c.Stoppable, UntilRested = c.UntilRested, FreeAim = c.FreeAim, Facing = c.Facing,
            };
        }

        /// <summary>The order again (a fresh object each time: the battle may change what it is given).</summary>
        public UnitCommand ToCommand(BattleSimulation sim, IContentResolver resolver)
        {
            if (Action == null && !string.IsNullOrEmpty(ActionId))
            {
                if (resolver == null) throw new System.InvalidOperationException("A saved order names ability '" + ActionId + "' and no resolver was given");
                Action = resolver.Action(sim, UnitId, ActionId);
            }
            return new UnitCommand
            {
                UnitId = UnitId, Type = Type, Action = Action, TargetUnitId = TargetUnitId, SecondTargetId = SecondTargetId, TargetPos = TargetPos,
                Waypoints = HasWaypoints ? new List<Vector3>(Waypoints) : null, WaitSeconds = WaitSeconds, WaitForRange = WaitForRange,
                Transcend = Transcend, Aimed = Aimed, NoFocus = NoFocus, Stoppable = Stoppable, UntilRested = UntilRested, FreeAim = FreeAim, Facing = Facing,
            };
        }
    }

    /// <summary>
    /// One journaled call, as data: its kind and its arguments (unit ids, numbers, a point, an order; unit definitions and
    /// abilities by id). Apply makes the same call on another battle: a fork (BattleSimulation.Fork), or a battle loaded
    /// from a record (BattleRecord). In memory a call keeps its assets too, so a fork needs no lookup; their ids are written
    /// down only when the battle is saved (FillIds), since reading an asset's name needs Unity.
    /// </summary>
    [System.Serializable]
    public class BattleCall
    {
        public BattleCallKind Kind;
        public string UnitId;
        public Team Team;
        public int Int, Int2;
        public float A, B, C;
        public bool Bool;
        public Vector3 Point, Point2;
        public CommandRecord Command;
        public List<string> UnitDefIds = new List<string>();   // ScheduleDrop / SpawnUnitNow / StartFifthNotion: one; StartReinforcementWaves: the pool
        public string ActionId;                                 // StartFifthNotion's ascension ability, StartMartyr's PURPOSE; DevGrantTeamStatus's status id
        public List<string> ActionIds = new List<string>();     // SpawnUnitNow: the loadout it comes with, if HasLoadout
        public bool HasLoadout;                                 // SpawnUnitNow: ActionIds is its loadout (else its definition's abilities)

        [System.NonSerialized] public List<UnitDefinition> UnitDefs;
        [System.NonSerialized] public ActionDefinition ActionDef;
        [System.NonSerialized] public List<ActionDefinition> ActionDefs;

        /// <summary>Write the ids of the assets it holds (before saving it).</summary>
        public void FillIds()
        {
            if (UnitDefs != null) { UnitDefIds = new List<string>(); foreach (var d in UnitDefs) UnitDefIds.Add(ContentCatalog.IdOf(d)); }
            if (ActionDef != null) ActionId = ActionDef.Id;
            if (ActionDefs != null) { ActionIds = new List<string>(); foreach (var a in ActionDefs) if (a != null) ActionIds.Add(a.Id); }
            if (Command != null && Command.Action != null) Command.ActionId = Command.Action.Id;
        }

        private UnitDefinition Def(int i, IContentResolver resolver)
        {
            if (UnitDefs != null && i < UnitDefs.Count) return UnitDefs[i];
            if (resolver == null) throw new System.InvalidOperationException("A saved call names a unit and no resolver was given");
            return i < UnitDefIds.Count ? resolver.Unit(UnitDefIds[i]) : null;
        }

        private List<UnitDefinition> Defs(IContentResolver resolver)
        {
            if (UnitDefs != null) return new List<UnitDefinition>(UnitDefs);
            var list = new List<UnitDefinition>();
            for (int i = 0; i < UnitDefIds.Count; i++) list.Add(Def(i, resolver));
            return list;
        }

        /// <summary>The ability the call names (ActionId), or null.</summary>
        private ActionDefinition Ability(BattleSimulation sim, IContentResolver resolver)
        {
            if (ActionDef != null || string.IsNullOrEmpty(ActionId)) return ActionDef;
            if (resolver == null) throw new System.InvalidOperationException("A saved call names ability '" + ActionId + "' and no resolver was given");
            return resolver.Action(sim, null, ActionId);
        }

        /// <summary>The loadout a SpawnUnitNow names (null: none named), for 'owner'.</summary>
        private List<ActionDefinition> Loadout(BattleSimulation sim, UnitDefinition owner, IContentResolver resolver)
        {
            if (ActionDefs != null) return new List<ActionDefinition>(ActionDefs);
            if (!HasLoadout) return null;
            if (resolver == null) throw new System.InvalidOperationException("A saved call names a loadout and no resolver was given");
            var list = new List<ActionDefinition>();
            foreach (var id in ActionIds) if (!string.IsNullOrEmpty(id)) list.Add(resolver.Action(sim, null, id, owner));
            return list;
        }

        /// <summary>Make this call on 'sim'.</summary>
        public void Apply(BattleSimulation sim, IContentResolver resolver = null)
        {
            switch (Kind)
            {
                case BattleCallKind.RunUntilDecision: sim.RunUntilDecision(A); break;
                case BattleCallKind.SubmitCommand: sim.SubmitCommand(Command.ToCommand(sim, resolver)); break;
                case BattleCallKind.SubmitDodgeDash: sim.SubmitDodgeDash(UnitId, Int); break;
                case BattleCallKind.SubmitDodgeDashTo: sim.SubmitDodgeDashTo(UnitId, Point); break;
                case BattleCallKind.CancelMove: sim.CancelMove(UnitId, Bool); break;
                case BattleCallKind.StopWait: sim.StopWait(UnitId, Bool); break;
                case BattleCallKind.StopPlan: sim.Plans.Stop(UnitId); break;
                case BattleCallKind.CancelMesmer: sim.CancelMesmer(UnitId); break;
                case BattleCallKind.SetFlag: sim.SetFlag((BattleFlag)Int, A); break;
                case BattleCallKind.CreepWhileDeciding: sim.CreepWhileDeciding(A); break;
                case BattleCallKind.UnleashFreedomsEmbrace: DeliverancePassives.UnleashFreedomsEmbrace(sim, sim.GetUnit(UnitId)); break;
                case BattleCallKind.ScheduleDrop: sim.Reinforcements.ScheduleDrop(Def(0, resolver), Team, A, Bool); break;
                case BattleCallKind.SpawnUnitNow: { var def = Def(0, resolver); sim.SpawnUnitNow(def, Team, Point, Loadout(sim, def, resolver)); break; }
                case BattleCallKind.StartReinforcementWaves: sim.Reinforcements.StartWaves(Defs(resolver), Team, A, B, Int, Int2); break;
                case BattleCallKind.StopReinforcementWaves: sim.Reinforcements.StopWaves(Bool); break;
                case BattleCallKind.StartTemperance: sim.Temperance.Start(A); break;
                case BattleCallKind.StartFifthNotion: sim.StartFifthNotion(Def(0, resolver), Ability(sim, resolver), A, B); break;
                case BattleCallKind.StartMartyr: MartyrRules.Start(sim, Def(0, resolver), Ability(sim, resolver), A, B, C); break;
                case BattleCallKind.DevKillTeam: sim.DevKillTeam(Team); break;
                case BattleCallKind.DevKillUnit: sim.DevKillUnit(sim.GetUnit(UnitId)); break;
                case BattleCallKind.DevRestoreTeam: sim.DevRestoreTeam(Team); break;
                case BattleCallKind.DevWeakenTeam: sim.DevWeakenTeam(Team); break;
                case BattleCallKind.PlaceCover: sim.Walls.PlaceCover(Point, Point2, A, B, C); break;
                case BattleCallKind.DevGrantTeamStatus: sim.DevGrantTeamStatus(Team, ActionId, (StatusFlags)Int); break;
                case BattleCallKind.DevEndRecovery: sim.DevEndRecovery(UnitId); break;
                default: throw new System.InvalidOperationException("Unknown battle call " + Kind);
            }
        }

        // ---- how each journaled call writes itself down (BattleSimulation's Recording)
        public static BattleCall Run(float maxSeconds) { return new BattleCall { Kind = BattleCallKind.RunUntilDecision, A = maxSeconds }; }
        public static BattleCall Submit(UnitCommand cmd) { return new BattleCall { Kind = BattleCallKind.SubmitCommand, UnitId = cmd.UnitId, Command = CommandRecord.From(cmd) }; }
        public static BattleCall Unit(BattleCallKind kind, string unitId, int i = 0, bool b = false) { return new BattleCall { Kind = kind, UnitId = unitId, Int = i, Bool = b }; }
        public static BattleCall At(BattleCallKind kind, string unitId, Vector3 point) { return new BattleCall { Kind = kind, UnitId = unitId, Point = point }; }
        public static BattleCall Number(BattleCallKind kind, float a, bool b = false) { return new BattleCall { Kind = kind, A = a, Bool = b }; }
        public static BattleCall Flag(BattleFlag flag, float value) { return new BattleCall { Kind = BattleCallKind.SetFlag, Int = (int)flag, A = value }; }
        public static BattleCall ForTeam(BattleCallKind kind, Team team) { return new BattleCall { Kind = kind, Team = team }; }
        public static BattleCall Drop(UnitDefinition def, Team team, float at, bool anywhere)
        { return new BattleCall { Kind = BattleCallKind.ScheduleDrop, UnitDefs = new List<UnitDefinition> { def }, Team = team, A = at, Bool = anywhere }; }
        public static BattleCall Spawn(UnitDefinition def, Team team, Vector3 at, IList<ActionDefinition> loadout = null)
        {
            return new BattleCall { Kind = BattleCallKind.SpawnUnitNow, UnitDefs = new List<UnitDefinition> { def }, Team = team, Point = at,
                                    ActionDefs = loadout != null ? new List<ActionDefinition>(loadout) : null, HasLoadout = loadout != null };
        }
        public static BattleCall Cover(Vector3 center, Vector3 dir, float length, float height, float thickness)
        { return new BattleCall { Kind = BattleCallKind.PlaceCover, Point = center, Point2 = dir, A = length, B = height, C = thickness }; }
        public static BattleCall Waves(IList<UnitDefinition> pool, Team team, float firstAt, float every, int count, int cap)
        { return new BattleCall { Kind = BattleCallKind.StartReinforcementWaves, UnitDefs = pool != null ? new List<UnitDefinition>(pool) : new List<UnitDefinition>(), Team = team, A = firstAt, B = every, Int = count, Int2 = cap }; }
        public static BattleCall FifthNotion(UnitDefinition carrier, ActionDefinition ascension, float strikeAfter, float hastenSeconds)
        { return new BattleCall { Kind = BattleCallKind.StartFifthNotion, UnitDefs = new List<UnitDefinition> { carrier }, ActionDef = ascension, A = strikeAfter, B = hastenSeconds }; }
        public static BattleCall Martyr(UnitDefinition kind, ActionDefinition purpose, float revealAfter, float castAfter, float radiusScale)
        { return new BattleCall { Kind = BattleCallKind.StartMartyr, UnitDefs = new List<UnitDefinition> { kind }, ActionDef = purpose, A = revealAfter, B = castAfter, C = radiusScale }; }
    }
}
