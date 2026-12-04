using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>What a territorial unit guards (TerritoryRules). Over: it was lost, and it guards nothing from then on.</summary>
    public class TerritoryState : ControlState
    {
        public string ObjectiveId;
        public bool Over;
    }

    /// <summary>
    /// Territorial (the Abalith): it picks the map objective nearest it as it takes the field and guards the ground around that until
    /// the objective falls or goes over to its enemies. The ground it guards grows as the battle goes on (PassiveRules.TerritoryRadius,
    /// TerritoryGrowth). How it guards it is its AI's business (GuardianAI).
    /// </summary>
    public static class TerritoryRules
    {
        public const string Territorial = "territorial";

        /// <summary>The objective 'u' guards, or null.</summary>
        public static Unit Guarded(BattleSimulation sim, Unit u)
        {
            var t = u != null ? u.GetState<TerritoryState>() : null;
            return t != null && !t.Over ? sim.GetUnit(t.ObjectiveId) : null;
        }

        /// <summary>How far from what it guards a territorial unit's ground reaches now.</summary>
        public static float Radius(BattleSimulation sim) { return sim.Rules.Passives.TerritoryRadius + sim.Rules.Passives.TerritoryGrowth * sim.Now; }

        internal static void Tick(BattleSimulation sim)
        {
            foreach (var u in sim.State.Units)
            {
                if (!u.Passives.Contains(Territorial)) continue;
                var t = u.GetState<TerritoryState>();
                if (t == null)
                {
                    if (!u.IsAlive) continue;
                    t = u.AddState(new TerritoryState());
                    var pick = Nearest(sim, u);
                    t.Over = pick == null;
                    if (pick == null) continue;
                    t.ObjectiveId = pick.Id;
                    Announce(sim, u, t, true);
                }
                else if (!t.Over && (!u.IsAlive || !Holds(sim.GetUnit(t.ObjectiveId), u))) { t.Over = true; Announce(sim, u, t, false); }
            }
        }

        private static void Announce(BattleSimulation sim, Unit u, TerritoryState t, bool active)
        {
            var p = sim.Rules.Passives;
            sim.Emit(EventType.TerritoryChanged, u.Id, t.ObjectiveId, new TerritoryInfo { Radius = p.TerritoryRadius, Growth = p.TerritoryGrowth, Active = active });
        }

        /// <summary>'o' still stands for 'u' to guard: alive, and not gone over to its enemies.</summary>
        private static bool Holds(Unit o, Unit u) { return o != null && o.IsAlive && (o.Team == u.Team || o.Team != Team.Player); }

        private static Unit Nearest(BattleSimulation sim, Unit u)
        {
            Unit best = null;
            float near = float.MaxValue;
            foreach (var o in sim.State.Units)
            {
                if (!o.IsMapObjective || o.Definition.Bodiless || !Holds(o, u)) continue;
                float d = (o.Position - u.Position).sqrMagnitude;
                if (d < near) { near = d; best = o; }
            }
            return best;
        }
    }
}
