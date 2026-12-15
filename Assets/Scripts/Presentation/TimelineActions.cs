using System.Collections.Generic;
using TacticsGame.Core;

namespace TacticsGame.Presentation
{
    /// <summary>
    /// The abilities a played timeline's events can name, by id: every starting unit's (and the ones they link to), the
    /// battle's extra ones (BROKEN ASCENSION), and a summon's once it is spawned (Add). The camera's moments look up what an
    /// ActionStarted or ActionResolved was with it (InteractionCamera, ShowcaseCamera).
    /// </summary>
    public class TimelineActions
    {
        private readonly Dictionary<string, ActionDefinition> defs = new Dictionary<string, ActionDefinition>();

        /// <summary>Start over from 'timeline''s starting units (none: empty).</summary>
        public void Reset(BattleTimeline timeline)
        {
            defs.Clear();
            if (timeline == null || timeline.InitialState == null) return;
            foreach (var u in timeline.InitialState.Units) Add(u);
            foreach (var a in timeline.InitialState.ExtraActions) if (a != null && !defs.ContainsKey(a.Id)) defs[a.Id] = a;
        }

        /// <summary>'unit''s abilities, and the ones they link to.</summary>
        public void Add(Unit unit)
        {
            if (unit == null) return;
            foreach (var a in unit.KnownActions())
                for (var d = a; d != null && !defs.ContainsKey(d.Id); d = d.LinkedAction) defs[d.Id] = d;
        }

        public bool TryGet(string id, out ActionDefinition def)
        {
            def = null;
            return id != null && defs.TryGetValue(id, out def);
        }
    }
}
