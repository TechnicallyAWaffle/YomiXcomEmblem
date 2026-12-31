using System.Collections.Generic;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// Abilities one unit's ability lends its allies for a while (Lead's Follow, Locus of Attention's dash, Unstable Axis's
    /// blink), owned by the battle (BattleSimulation.Grants). A grant names what it lends, who to (the squad units the player
    /// orders on its source's side, its source aside, standing within Radius of a unit or a point) and how long it lasts (a
    /// time, and a condition: Lead's while its mark holds). Each unit in reach has the ability (Unit.Actions, and
    /// Unit.TemporaryActions so the order panel shows it with the universal actions) and loses it once out of reach or the
    /// grant is over, never while using it. A one-use grant is spent by each unit as it starts the ability.
    /// The objectives' own lent abilities (BattleSimulation.TickProximityGrants: Overwrite) are kept apart.
    /// </summary>
    public sealed class GrantSystem
    {
        public sealed class Grant
        {
            public Unit Source;               // whose ability lends it
            public ActionDefinition From;     // that ability
            public ActionDefinition Action;   // what it lends
            public string TargetId;           // the unit the lent ability is for (Follow's FATED enemy); null: any
            public Unit Around;               // reach is measured from this unit (Lead: the marked enemy; Locus: the Strategist) ...
            public Vector3 Point;             // ... or, with none, from this point (Unstable Axis)
            public float Radius;
            public float EndsAt;
            public System.Func<bool> Holds;   // it lasts only while this holds (null: until EndsAt)
            public bool OneUse;               // each unit can use it once
            public Unit Only;                 // only this unit has it (Pull The Trigger); null: every ally in reach
            public bool InRangeOnly;          // only units with TargetId within the lent ability's own range have it (Follow)
            internal readonly HashSet<string> Spent = new HashSet<string>();
            internal bool Ended;

            /// <summary>Is 'u' within its reach now?</summary>
            public bool Reaches(Unit u)
            {
                Vector3 c = Around != null ? Around.Position : Point;
                return BattleSimulation.FlatDistance(u.Position, c) <= Radius + u.BodyRadius + 1e-3f;
            }
        }

        private readonly BattleSimulation sim;
        private readonly List<Grant> grants = new List<Grant>();
        // What each unit has been lent through here, by unit id (so Overwrite's and its class's own are never taken away).
        private readonly Dictionary<string, HashSet<ActionDefinition>> lent = new Dictionary<string, HashSet<ActionDefinition>>();

        internal GrantSystem(BattleSimulation sim)
        {
            this.sim = sim;
            sim.Triggers.Subscribe(TriggerType.ActionStarted, ctx =>
            {
                var u = ctx.Subject;
                if (u == null || ctx.Action == null || !IsLent(u, ctx.Action)) return;
                foreach (var g in grants) if (g.OneUse && g.Action == ctx.Action) g.Spent.Add(u.Id);
            });
        }

        /// <summary>
        /// Lend 'action' to the squad allies of 'source' within 'radius' of 'around' (or of 'point', with no unit), for 'seconds'
        /// and while 'holds' does. The first units get it straight away.
        /// </summary>
        public Grant Lend(Unit source, ActionDefinition from, ActionDefinition action, Unit around, Vector3 point, float radius, float seconds,
                          string targetId = null, System.Func<bool> holds = null, bool oneUse = false, bool inRangeOnly = false, Unit only = null)
        {
            if (source == null || action == null) return null;
            var g = new Grant
            {
                Source = source, From = from, Action = action, TargetId = targetId, Around = around, Point = point, Radius = radius,
                EndsAt = seconds >= BattleSimulation.UntimedStatus ? float.MaxValue : sim.Now + Mathf.Max(BattleSimulation.TickLength, seconds),
                Holds = holds, OneUse = oneUse, InRangeOnly = inRangeOnly, Only = only,
            };
            grants.Add(g);   // what it lends is the lending ability's LinkedAction, whose behavior attached with it
            Tick();
            return g;
        }

        /// <summary>The grant that lent 'def' to 'u', if it still does (the latest, if more than one).</summary>
        public Grant For(Unit u, ActionDefinition def)
        {
            if (u == null || def == null) return null;
            for (int i = grants.Count - 1; i >= 0; i--)
            {
                var g = grants[i];
                if (g.Action == def && !g.Ended && Wants(g, u)) return g;
            }
            return null;
        }

        /// <summary>May 'u' use 'def' at 'targetId'? False only when it's lent tied to another unit (Follow: the FATED enemy,
        /// a Locus dash: the mark). No target (a greyed-out check): true.</summary>
        public bool OnlyAt(Unit u, ActionDefinition def, string targetId)
        {
            var g = For(u, def);
            return g == null || g.TargetId == null || targetId == null || targetId == g.TargetId;
        }

        /// <summary>The one unit 'def', lent to 'u', can be used on (so there is nothing to aim), or null: not lent, or at anyone.</summary>
        public Unit TargetFor(Unit u, ActionDefinition def)
        {
            var g = IsLent(u, def) ? For(u, def) : null;
            return g != null && g.TargetId != null ? sim.GetUnit(g.TargetId) : null;
        }

        /// <summary>Was 'def' lent to 'u' here (rather than being one of its own)?</summary>
        public bool IsLent(Unit u, ActionDefinition def)
        {
            HashSet<ActionDefinition> set;
            return u != null && def != null && lent.TryGetValue(u.Id, out set) && set.Contains(def);
        }

        /// <summary>The grant is over now, for everyone (Follow spends Lead's mark).</summary>
        public void End(Grant g)
        {
            if (g == null) return;
            g.Ended = true;
            Tick();
        }

        /// <summary>Abilities have just resolved: one lent for a single use goes before its user, who may be ready again at once,
        /// can order it a second time.</summary>
        internal void TakeBackSpent() { if (grants.Exists(g => g.OneUse && g.Spent.Count > 0)) Tick(); }

        /// <summary>Does 'g' lend its ability to 'u' now?</summary>
        private bool Wants(Grant g, Unit u)
        {
            if (u == g.Source || !u.IsAlive || u.Team != g.Source.Team || !u.PlayerOrdered || u.CannotMove) return false;
            if (g.Only != null && u != g.Only) return false;
            if (g.OneUse && g.Spent.Contains(u.Id)) return false;
            if (!g.Reaches(u)) return false;
            if (!g.InRangeOnly) return true;
            var t = sim.GetUnit(g.TargetId);
            return t != null && Vector3.Distance(u.Position, t.Position) <= u.ActionStat(g.Action, ActionStat.Range);   // as CanUse measures it
        }

        /// <summary>Every tick, after movement: grants running out, and who is in reach of the rest.</summary>
        internal void Tick()
        {
            if (grants.Count == 0 && lent.Count == 0) return;
            float now = sim.Now;
            for (int i = grants.Count - 1; i >= 0; i--)
            {
                var g = grants[i];
                if (g.Ended || now + 1e-4f >= g.EndsAt || !g.Source.IsAlive || (g.Around != null && !g.Around.IsAlive) || (g.Holds != null && !g.Holds()))
                {
                    g.Ended = true;
                    grants.RemoveAt(i);
                }
            }
            // What each unit should have now.
            var wanted = new Dictionary<string, HashSet<ActionDefinition>>();
            foreach (var g in grants)
                foreach (var u in sim.State.Units)
                {
                    if (!Wants(g, u)) continue;
                    HashSet<ActionDefinition> w;
                    if (!wanted.TryGetValue(u.Id, out w)) wanted[u.Id] = w = new HashSet<ActionDefinition>();
                    w.Add(g.Action);
                }
            // Give what is wanted ...
            foreach (var kv in wanted)
            {
                var u = sim.GetUnit(kv.Key);
                HashSet<ActionDefinition> has;
                if (!lent.TryGetValue(u.Id, out has)) lent[u.Id] = has = new HashSet<ActionDefinition>();
                foreach (var def in kv.Value)
                {
                    if (has.Contains(def) || u.Actions.Contains(def)) continue;   // a unit's own ability is never lent over
                    u.Actions.Add(def); u.TemporaryActions.Add(def.Id); has.Add(def);
                }
            }
            // ... and take back what isn't, once it is no longer being used.
            List<string> emptied = null;
            foreach (var kv in lent)
            {
                var u = sim.GetUnit(kv.Key);
                HashSet<ActionDefinition> w;
                wanted.TryGetValue(kv.Key, out w);
                foreach (var def in new List<ActionDefinition>(kv.Value))
                {
                    if (w != null && w.Contains(def)) continue;
                    if (u != null && u.IsAlive && Using(u, def)) continue;
                    if (u != null) { u.Actions.Remove(def); u.TemporaryActions.Remove(def.Id); }
                    kv.Value.Remove(def);
                }
                if (kv.Value.Count == 0) (emptied ?? (emptied = new List<string>())).Add(kv.Key);
            }
            if (emptied != null) foreach (var id in emptied) lent.Remove(id);
        }

        private static bool Using(Unit u, ActionDefinition def)
        {
            return (u.ActiveAction != null && u.ActiveAction.Definition == def) || (u.Channel != null && u.Channel.Action.Definition == def);
        }
    }
}
