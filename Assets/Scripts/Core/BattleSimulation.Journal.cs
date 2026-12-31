using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>A per-battle setting (BattleSimulation.SetFlag): on/off ones are 0 or 1. New ones go at the end (a saved
    /// battle names them by number).</summary>
    public enum BattleFlag
    {
        HoldVictory, AwaitReinforcements, DevInvulnerablePlayers, DevOneHitKills, PlayersAlwaysDodge, PlayerHealthFloor, NoDodges, HoldEnemies, NoExecutions,
        HitsLand,
    }

    /// <summary>
    /// BattleSimulation: a journal of every call from outside that moved the battle on or changed it (orders, dodges, stops,
    /// time running, the encounter's setup: drops, waves, Temperance, mission rules, dev tools), in order. The battle is
    /// deterministic (one seeded random stream; AIs keep their state in the sim), so a fresh simulation from the timeline's
    /// first state, with the same seed and settings, that makes the same calls is the same battle: a saved battle is played
    /// again so (BattleRecord). Fork, for a prediction to run on, copies the battle as it stands instead: replaying it would
    /// take longer the longer it has gone on.
    /// Only top-level calls are written down (Recording returns false inside another journaled call, RunUntilDecision
    /// included), so what the sim does by itself is never replayed twice.
    /// </summary>
    public partial class BattleSimulation
    {
        private readonly List<BattleCall> journal = new List<BattleCall>();
        private int journalDepth;
        private bool replayingJournal;
        private int seed;

        /// <summary>The seed of the battle's one random stream.</summary>
        public int Seed { get { return seed; } }
        private IPathService pathService;

        /// <summary>Calls written down so far (for tests).</summary>
        public int JournalLength { get { return journal.Count; } }

        /// <summary>The calls written down so far, in order (a saved battle: BattleRecord).</summary>
        public IReadOnlyList<BattleCall> Journal { get { return journal; } }

        /// <summary>Note 'call' (the same call, as data, for a fork to make) if this is a call from outside; pair with EndRecording.</summary>
        internal void Recording(BattleCall call)
        {
            if (journalDepth == 0 && !replayingJournal) journal.Add(call);
            journalDepth++;
        }

        internal void EndRecording() { journalDepth--; }

        /// <summary>
        /// A separate simulation that is this battle as it stands now, copied (BattleCopier): nothing it does reaches this one.
        /// Its AIs are fresh ones of the same kinds, and nobody watching this battle hears of it. It shares what is over and
        /// never changes: the timeline's first state and what its events so far say.
        /// </summary>
        public BattleSimulation Fork()
        {
            var copier = new BattleCopier();
            copier.Replace(EnemyAI, FreshAI(EnemyAI));
            copier.Replace(AllyAI, FreshAI(AllyAI));
            copier.Replace(MaddenedAI, new MaddenedAI());
            copier.Replace(CommandSubmitted, null);
            copier.Replace(MoveCancelled, null);
            copier.Replace(WaitStopped, null);
            copier.Replace(Timeline, Timeline.Branch());
            copier.Replace(State.ExtraActions, State.ExtraActions);   // shared with the timeline's first state (BattleState)
            var fork = copier.Copy(this);
            fork.Timeline.Follow(copier.CopyMade);
            return fork;
        }

        /// <summary>
        /// This battle played again from the timeline's first state with the same seed, paths and settings, every journaled call
        /// made in order: the same battle, if the journal tells all of it (what saved battles rely on: tests compare it to Fork).
        /// </summary>
        public BattleSimulation PlayAgain()
        {
            var b = new BattleSimulation(Timeline.InitialState, seed, staticOcclusion, pathService, FreshAI(EnemyAI), Rules);
            b.AllyAI = FreshAI(AllyAI);
            b.MaddenedAI = new MaddenedAI();
            b.replayingJournal = true;
            try { foreach (var call in journal) call.Apply(b); }
            finally { b.replayingJournal = false; }
            return b;
        }

        /// <summary>A new AI of 'ai''s kind (an AIRouter for one that can't be made without arguments).</summary>
        private static IUnitAI FreshAI(IUnitAI ai)
        {
            if (ai == null) return new AIRouter();
            var ctor = ai.GetType().GetConstructor(System.Type.EmptyTypes);
            return ctor != null ? (IUnitAI)ctor.Invoke(null) : new AIRouter();
        }
    }
}
