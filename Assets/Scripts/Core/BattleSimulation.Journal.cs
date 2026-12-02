using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// BattleSimulation: a journal of every call from outside that moved the battle on or changed it (orders, dodges, stops,
    /// time running, the encounter's setup: drops, waves, Temperance, mission rules, dev tools), in order. The battle is
    /// deterministic (one seeded random stream; AIs keep their state in the sim), so a fresh simulation from the timeline's
    /// first state, with the same seed and settings, that makes the same calls is the same battle: Fork builds one, for a
    /// prediction to run on without touching this one.
    /// Only top-level calls are written down (Recording returns false inside another journaled call, RunUntilDecision
    /// included), so what the sim does by itself is never replayed twice.
    /// </summary>
    public partial class BattleSimulation
    {
        private readonly List<System.Action<BattleSimulation>> journal = new List<System.Action<BattleSimulation>>();
        private int journalDepth;
        private bool replayingJournal;
        private int seed;
        private IPathService pathService;

        /// <summary>Calls written down so far (for tests).</summary>
        public int JournalLength { get { return journal.Count; } }

        /// <summary>Note 'again' (the same call, for a fork to make) if this is a call from outside; pair with EndRecording.</summary>
        private void Recording(System.Action<BattleSimulation> again)
        {
            if (journalDepth == 0 && !replayingJournal) journal.Add(again);
            journalDepth++;
        }

        private void EndRecording() { journalDepth--; }

        /// <summary>
        /// A separate simulation that is this battle as it stands now: built from the timeline's first state with the same seed,
        /// paths and settings, with every journaled call made again in order. Its AIs are fresh ones of the same kinds (none of
        /// this battle's are shared, so nothing it does reaches this one). Null if it couldn't be made.
        /// </summary>
        public BattleSimulation Fork()
        {
            var b = new BattleSimulation(Timeline.InitialState, seed, staticOcclusion, pathService, FreshAI(EnemyAI));
            b.AllyAI = FreshAI(AllyAI);
            b.MaddenedAI = new MaddenedAI();
            CopySettings(this, b);
            b.replayingJournal = true;
            try { foreach (var call in journal) call(b); }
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

        /// <summary>Every public setting of plain data (numbers, flags, names) from 'from' onto 'to': what the encounter, the
        /// tutorial or the dev menu set on the battle.</summary>
        private static void CopySettings(BattleSimulation from, BattleSimulation to)
        {
            foreach (var f in typeof(BattleSimulation).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                if (f.IsInitOnly || f.IsLiteral) continue;
                var t = f.FieldType;
                if (t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(Vector2) || t == typeof(Vector3)) f.SetValue(to, f.GetValue(from));
            }
        }
    }
}
