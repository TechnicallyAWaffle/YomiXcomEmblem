using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// A whole battle as data: the content and build it was played with (checked before it is played again), its seed and
    /// rules, its units exactly as they stood at the start, the map, and every call from outside in order (the journal). The
    /// same simulation made from it and given the same calls is the same battle, event for event; so a battle is saved as
    /// this, never as its timeline. Saving, loading and the checks are BattleRecords (Presentation); a record made with other
    /// content, on another platform or by another build is refused, never played (DesignPrinciples.md).
    /// </summary>
    [System.Serializable]
    public class BattleRecord
    {
        /// <summary>The layout of this class. Bump it when a change means older records can't be read.</summary>
        public const int CurrentFormat = 3;   // 2: BattleRules grouped per subsystem (Phase 6). 3: Transcended Moves in place of vaults

        public int FormatVersion = CurrentFormat;
        public string GameVersion;    // Application.version of the build that played it
        public string Platform;       // Application.platform
        public string ContentHash;    // BattleRecords.ContentHash: the content it used
        public string SavedAt;        // when (UTC, ISO 8601), for lists

        public string MapName;        // MapTemplate asset name; empty: the scene as it was
        public bool HasArea;          // the battle's ground bounds (TerrainMap.AreaMin / AreaMax), set from the map
        public Vector2 AreaMin, AreaMax;

        public int Seed;
        public BattleRules Rules = new BattleRules();
        public List<UnitRecord> Units = new List<UnitRecord>();
        public List<string> ExtraActionIds = new List<string>();   // BattleState.ExtraActions
        public List<BattleCall> Calls = new List<BattleCall>();

        /// <summary>This battle as it stands: its opening state and every call so far (ids written down for saving). The header
        /// (versions, platform, hash, map) is the saver's to fill.</summary>
        public static BattleRecord Of(BattleSimulation sim)
        {
            var r = new BattleRecord { Seed = sim.Seed, Rules = sim.Rules.Clone() };
            var start = sim.Timeline.InitialState;
            foreach (var u in start.Units) r.Units.Add(UnitRecord.From(u));
            foreach (var a in start.ExtraActions) if (a != null) r.ExtraActionIds.Add(a.Id);
            var terrain = start.Terrain;
            if (terrain != null && terrain.AreaMax != terrain.AreaMin) { r.HasArea = true; r.AreaMin = terrain.AreaMin; r.AreaMax = terrain.AreaMax; }
            r.Calls.AddRange(sim.Journal);
            return r;
        }

        /// <summary>Write down the ids of every asset it holds (before saving: an asset's name needs Unity to read).</summary>
        public void FillIds()
        {
            foreach (var u in Units) u.FillIds();
            foreach (var c in Calls) c.FillIds();
        }

        /// <summary>The battle's opening state, on 'terrain' (the map's, built the way the battle built it).</summary>
        public BattleState OpeningState(IContentResolver resolver, TerrainMap terrain)
        {
            var state = new BattleState { Terrain = terrain ?? new TerrainMap() };
            if (HasArea) { state.Terrain.AreaMin = AreaMin; state.Terrain.AreaMax = AreaMax; }
            foreach (var u in Units) state.Units.Add(u.ToUnit(resolver));
            foreach (var id in ExtraActionIds) { var a = resolver.Action(null, null, id); if (a != null) state.ExtraActions.Add(a); }
            return state;
        }

        /// <summary>Play the battle again on a new simulation (its calls, in order): it ends where the saved one ended.</summary>
        public BattleSimulation Replay(BattleState opening, IContentResolver resolver, IStaticOcclusion occlusion = null, IPathService paths = null)
        {
            var sim = new BattleSimulation(opening, Seed, occlusion, paths, null, Rules);
            foreach (var c in Calls) c.Apply(sim, resolver);
            return sim;
        }
    }

    /// <summary>A unit as it stood when the battle began (Unit.Snapshot's fields), with its assets by id.</summary>
    [System.Serializable]
    public class UnitRecord
    {
        public string Id, DisplayName, BasicAttackId, StrainName, AIProfile, DefinitionId;
        public Team Team;
        public float MaxHealth, Health, Block, BaseDodge, ReactionSpeed, Strain, MaxStrain, StrainRecoveryPerSecond, StrainRecoveryDelay, LastStrainGainAt;
        public float ActionSpeed, MoveSpeed, DashDistance, EyeHeight, BodyHeight, BodyRadius, StrainDrift;
        public Vector3 Position;
        public bool AIControlled, IsBoss, IsGhost, IsMakina;
        public List<string> ActionIds = new List<string>();
        public List<string> Passives = new List<string>();
        public List<string> Imprinted = new List<string>();
        public List<Modifier> GrowthModifiers = new List<Modifier>();
        public List<ActionModifier> GrowthActionModifiers = new List<ActionModifier>();
        public List<TraitRecord> Traits = new List<TraitRecord>();
        public List<NoteRecord> Etchings = new List<NoteRecord>();
        public List<TranscendRecord> GrantedTranscends = new List<TranscendRecord>();
        public List<FollowupRecord> GrantedFollowups = new List<FollowupRecord>();

        [System.NonSerialized] public List<ActionDefinition> Actions;   // in memory: the assets themselves
        [System.NonSerialized] public UnitDefinition Definition;

        [System.Serializable] public class TraitRecord { public string Id; public List<BehaviorParam> Params = new List<BehaviorParam>(); }
        [System.Serializable] public class NoteRecord
        {
            public string Name, Description, ActionId; public bool ChangesAbilities;
            [System.NonSerialized] public EtchingDefinition Definition;   // in memory: the asset itself
            public int Slot; public bool Transcend, Followup, Scorched;   // what it gave, and whether it was taken (EtchingNote: EtchingSuppression)
            public List<Modifier> UnitMods = new List<Modifier>();
            public List<ActionModifier> ActionMods = new List<ActionModifier>();
            public List<string> TraitIds = new List<string>();

            public static NoteRecord From(EtchingNote n)
            {
                return new NoteRecord
                {
                    Name = n.Name, Description = n.Description, Definition = n.Definition, ActionId = n.ActionId, ChangesAbilities = n.ChangesAbilities, Slot = n.Slot,
                    Transcend = n.Transcend, Followup = n.Followup, Scorched = n.Scorched,
                    UnitMods = n.UnitMods != null ? new List<Modifier>(n.UnitMods) : new List<Modifier>(),
                    ActionMods = n.ActionMods != null ? new List<ActionModifier>(n.ActionMods) : new List<ActionModifier>(),
                    TraitIds = n.TraitIds != null ? new List<string>(n.TraitIds) : new List<string>(),
                };
            }

            public EtchingNote ToNote()
            {
                return new EtchingNote
                {
                    Name = Name, Description = Description, Definition = Definition, ActionId = ActionId, ChangesAbilities = ChangesAbilities, Slot = Slot,
                    Transcend = Transcend, Followup = Followup, Scorched = Scorched,
                    UnitMods = UnitMods != null ? new List<Modifier>(UnitMods) : null,
                    ActionMods = ActionMods != null ? new List<ActionModifier>(ActionMods) : null,
                    TraitIds = TraitIds != null ? new List<string>(TraitIds) : null,
                };
            }
        }
        [System.Serializable] public class TranscendRecord { public string ActionId; public GrantedTranscend Grant; }
        [System.Serializable] public class FollowupRecord { public string ActionId; public GrantedFollowup Grant; }

        public static UnitRecord From(Unit u)
        {
            var r = new UnitRecord
            {
                Id = u.Id, DisplayName = u.DisplayName, BasicAttackId = u.BasicAttackId, StrainName = u.StrainName, AIProfile = u.AIProfile, Team = u.Team,
                MaxHealth = u.MaxHealth, Health = u.Health, Block = u.Block, BaseDodge = u.BaseDodge, ReactionSpeed = u.ReactionSpeed, Strain = u.Strain,
                MaxStrain = u.MaxStrain, StrainRecoveryPerSecond = u.StrainRecoveryPerSecond, StrainRecoveryDelay = u.StrainRecoveryDelay, LastStrainGainAt = u.LastStrainGainAt,
                ActionSpeed = u.ActionSpeed, MoveSpeed = u.MoveSpeed, DashDistance = u.DashDistance, EyeHeight = u.EyeHeight, BodyHeight = u.BodyHeight,
                BodyRadius = u.BodyRadius, StrainDrift = u.StrainDrift, Position = u.Position, AIControlled = u.AIControlled, IsBoss = u.IsBoss,
                IsGhost = u.IsGhost, IsMakina = u.IsMakina, Definition = u.Definition,
                Actions = new List<ActionDefinition>(u.Actions),
                Passives = u.Passives != null ? new List<string>(u.Passives) : new List<string>(),
                Imprinted = u.Imprinted != null ? new List<string>(u.Imprinted) : new List<string>(),
                GrowthModifiers = u.GrowthModifiers != null ? new List<Modifier>(u.GrowthModifiers) : new List<Modifier>(),
                GrowthActionModifiers = u.GrowthActionModifiers != null ? new List<ActionModifier>(u.GrowthActionModifiers) : new List<ActionModifier>(),
            };
            r.Imprinted.Sort(System.StringComparer.Ordinal);   // a set: its order means nothing, but a saved file should be stable
            if (u.Traits != null) foreach (var t in u.Traits) r.Traits.Add(new TraitRecord { Id = t.Id, Params = t.Params != null ? new List<BehaviorParam>(t.Params) : null });
            if (u.Etchings != null) foreach (var n in u.Etchings) r.Etchings.Add(NoteRecord.From(n));
            if (u.GrantedTranscends != null) foreach (var kv in u.GrantedTranscends) r.GrantedTranscends.Add(new TranscendRecord { ActionId = kv.Key, Grant = kv.Value });
            if (u.GrantedFollowups != null) foreach (var kv in u.GrantedFollowups) r.GrantedFollowups.Add(new FollowupRecord { ActionId = kv.Key, Grant = kv.Value });
            return r;
        }

        /// <summary>Write down its assets' ids (an asset's name needs Unity to read).</summary>
        public void FillIds()
        {
            if (Definition != null) DefinitionId = ContentCatalog.IdOf(Definition);
            if (Actions != null) { ActionIds = new List<string>(); foreach (var a in Actions) ActionIds.Add(a != null ? a.Id : null); }
        }

        public Unit ToUnit(IContentResolver resolver)
        {
            var def = Definition ?? (string.IsNullOrEmpty(DefinitionId) || resolver == null ? null : resolver.Unit(DefinitionId));
            var u = new Unit
            {
                Id = Id, DisplayName = DisplayName, BasicAttackId = BasicAttackId, StrainName = StrainName, AIProfile = AIProfile ?? "", Team = Team,
                MaxHealth = MaxHealth, Health = Health, Block = Block, BaseDodge = BaseDodge, ReactionSpeed = ReactionSpeed, Strain = Strain,
                MaxStrain = MaxStrain, StrainRecoveryPerSecond = StrainRecoveryPerSecond, StrainRecoveryDelay = StrainRecoveryDelay, LastStrainGainAt = LastStrainGainAt,
                ActionSpeed = ActionSpeed, MoveSpeed = MoveSpeed, DashDistance = DashDistance, EyeHeight = EyeHeight, BodyHeight = BodyHeight,
                BodyRadius = BodyRadius, StrainDrift = StrainDrift, Position = Position, AIControlled = AIControlled, IsBoss = IsBoss,
                IsGhost = IsGhost, IsMakina = IsMakina, Definition = def,
                Passives = new List<string>(Passives), Imprinted = new HashSet<string>(Imprinted),
                GrowthModifiers = new List<Modifier>(GrowthModifiers), GrowthActionModifiers = new List<ActionModifier>(GrowthActionModifiers),
                Traits = new List<UnitTrait>(), Etchings = new List<EtchingNote>(),
                GrantedTranscends = new Dictionary<string, GrantedTranscend>(), GrantedFollowups = new Dictionary<string, GrantedFollowup>(),
            };
            if (Actions != null) u.Actions = new List<ActionDefinition>(Actions);
            else
            {
                u.Actions = new List<ActionDefinition>();
                foreach (var id in ActionIds)
                {
                    var a = resolver != null ? resolver.Action(null, null, id, def) : null;
                    if (a == null) throw new System.InvalidOperationException("Unit " + Id + ": no ability '" + id + "' in this game's content");
                    u.Actions.Add(a);
                }
            }
            foreach (var t in Traits) u.Traits.Add(new UnitTrait { Id = t.Id, Params = t.Params });
            foreach (var n in Etchings) u.Etchings.Add(n.ToNote());
            foreach (var t in GrantedTranscends) u.GrantedTranscends[t.ActionId] = t.Grant;
            foreach (var f in GrantedFollowups) u.GrantedFollowups[f.ActionId] = f.Grant;
            return u;
        }
    }
}
