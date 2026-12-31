using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacticsGame.Core
{
    /// <summary>
    /// An AI that has a say in where its unit drops in as a reinforcement (ReinforcementSystem.ScheduleDrop): the unit it wants
    /// to land near (a melee unit lands within MeleeDropDistance of it), or null to land like a ranged unit, well away from
    /// everyone. BasicEnemyAI answers for every style (overridable); AIRouter asks the unit's own.
    /// </summary>
    public interface IDropPreference
    {
        Unit DropNear(BattleSimulation sim, Unit unit);
    }

    /// <summary>
    /// Dropping in from the sky (a reinforcement): a lift downward from DropHeight to the ground. The unit can't act on the
    /// way down; a damaging hit knocks it out of the sky into a fall (stun and fall damage) from wherever it is.
    /// </summary>
    public class DropState : LiftState
    {
        public override AirState Air { get { return AirState.Dropping; } }
        public override void OnStruck(BattleSimulation sim, HitContext hit)
        {
            if (hit.Dealt > 0f && !Unit.IsUnstoppable) sim.Reinforcements.KnockOutOfDrop(Unit, hit.Source);
        }
    }

    /// <summary>A reinforcement still to come (ReinforcementSystem.Pending).</summary>
    public class PendingDrop
    {
        public UnitDefinition Definition;
        public Team Team;
        public float At;
        public bool Anywhere;   // a random open spot (an endless wave's), not where the unit prefers
    }

    /// <summary>
    /// Reinforcements, owned by the battle (BattleSimulation.Reinforcements). An encounter's later waves (EnemyEntry.ArriveAfter)
    /// are scheduled at the start; each arrives at its time dropped from DropHeight metres (DropStarted), taking DropSeconds to
    /// land. Where depends on the range it prefers: melee units land within MeleeDropDistance of the unit their AI picks
    /// (IDropPreference: by default the most hurt enemy); ranged ones at a random open spot at least RangedDropClearance from
    /// every unit. Endless waves (the final encounter) keep units of a pool coming (StartWaves).
    /// </summary>
    public sealed class ReinforcementSystem
    {
        private readonly BattleSimulation sim;
        private BattleRules Rules { get { return sim.Rules; } }
        private TerrainMap Terrain { get { return sim.Terrain; } }

        private readonly List<PendingDrop> drops = new List<PendingDrop>();
        private int dropCounter;

        // endless waves: every 'every' seconds, 'count' of the pool drop in at random spots
        private List<UnitDefinition> wavePool;
        private Team waveTeam;
        private float waveEvery, waveNext;
        private int waveCount, waveCap, wavePick;

        internal ReinforcementSystem(BattleSimulation sim) { this.sim = sim; }

        /// <summary>Drop a 'def' unit onto 'team' from the sky 'at' seconds into the battle (now, if that has passed).</summary>
        /// <param name="anywhere">Land at a random open spot (RandomDropClearance from everyone), whatever the unit prefers.</param>
        public void ScheduleDrop(UnitDefinition def, Team team, float at, bool anywhere = false)
        {
            sim.Recording(BattleCall.Drop(def, team, at, anywhere));
            try
            {
                if (def == null) return;
                drops.Add(new PendingDrop { Definition = def, Team = team, At = at, Anywhere = anywhere });
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>
        /// Keep reinforcements coming for the rest of the battle (or until StopWaves): from 'firstAt' seconds, every 'every'
        /// seconds 'count' units of 'pool' (in turn) drop onto 'team' at random spots, as long as fewer than 'cap' of that side
        /// are up (0 = no limit).
        /// </summary>
        public void StartWaves(IList<UnitDefinition> pool, Team team, float firstAt, float every, int count, int cap)
        {
            sim.Recording(BattleCall.Waves(pool, team, firstAt, every, count, cap));
            try
            {
                wavePool = pool != null ? pool.Where(p => p != null).ToList() : null;
                if (wavePool == null || wavePool.Count == 0 || every <= 0f || count <= 0) { wavePool = null; return; }
                waveTeam = team; waveNext = firstAt; waveEvery = every; waveCount = count; waveCap = cap;
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>No more waves; the drops already on their way still come, unless 'cancelPending' (Split The Minds).</summary>
        public void StopWaves(bool cancelPending)
        {
            sim.Recording(BattleCall.Number(BattleCallKind.StopReinforcementWaves, 0f, cancelPending));
            try
            {
                wavePool = null;
                if (cancelPending) drops.RemoveAll(d => d.Team == waveTeam && d.Anywhere);
            }
            finally { sim.EndRecording(); }
        }

        /// <summary>Are endless waves running?</summary>
        public bool WavesRunning { get { return wavePool != null; } }

        /// <summary>Reinforcements still to come, in the order they were scheduled.</summary>
        public IReadOnlyList<PendingDrop> Pending { get { return drops; } }

        /// <summary>Call off the reinforcements still to come that 'match' (a won battle's, a boss phase's).</summary>
        internal void CancelDrops(System.Predicate<PendingDrop> match) { drops.RemoveAll(match); }

        /// <summary>The unit is on its way down (DropState).</summary>
        public static bool IsDropping(Unit u) { return u != null && u.States.Any(s => s is DropState); }

        /// <summary>Every tick: the drops that are due, then the next endless wave.</summary>
        internal void Tick()
        {
            float now = sim.Now;
            HurryNextWave();
            for (int i = 0; i < drops.Count; i++)
            {
                var d = drops[i];
                if (now + 1e-4f < d.At) continue;
                drops.RemoveAt(i--);
                DropIn(d);
            }
            if (wavePool == null || sim.Now + 1e-4f < waveNext) return;
            waveNext = sim.Now + waveEvery;
            int up = sim.State.Units.Count(u => u.IsAlive && u.Team == waveTeam && !u.IsBoss) + drops.Count(d => d.Team == waveTeam);
            for (int i = 0; i < waveCount && (waveCap <= 0 || up < waveCap); i++, up++)
                ScheduleDrop(wavePool[wavePick++ % wavePool.Count], waveTeam, sim.Now, true);
        }

        /// <summary>Down to one enemy (map objectives aside), with more still to come: the next wave of them comes LoneEnemySeconds from now.</summary>
        private void HurryNextWave()
        {
            float next = float.MaxValue, soon = sim.Now + Rules.Reinforcements.LoneEnemySeconds;
            foreach (var d in drops) if (d.Team != Team.Player && !d.Anywhere) next = Mathf.Min(next, d.At);
            if (next == float.MaxValue || next <= soon) return;
            int up = 0, down = 0;
            foreach (var u in sim.State.Units)
                if (u.Team != Team.Player && u.HomeTeam != Team.Player && !u.IsMapObjective) { if (u.IsAlive) up++; else down++; }
            if (up != 1 || down == 0) return;   // one that began alone isn't the last one left
            foreach (var d in drops) if (d.Team != Team.Player && !d.Anywhere && d.At <= next + 1e-3f) d.At = soon;
        }

        private void DropIn(PendingDrop d)
        {
            string id = (!string.IsNullOrEmpty(d.Definition.Id) ? d.Definition.Id : !string.IsNullOrEmpty(d.Definition.DisplayName) ? d.Definition.DisplayName : "Reinforcement") + "_drop_" + (++dropCounter);
            var u = Unit.FromDefinition(d.Definition, id, d.Team, Vector3.zero);
            Vector3 landing = Terrain.OnGround(d.Anywhere ? OpenSpot(u, Rules.Reinforcements.RandomDropClearance) : DropPoint(u));
            u.Position = landing + Vector3.up * Rules.Reinforcements.DropHeight;
            sim.EnterField(u, null, d.Definition);
            float now = sim.Now;
            u.AddState(new DropState { From = u.Position, To = landing, Start = now, RiseEnd = now + Rules.Reinforcements.DropSeconds, DropAt = now + Rules.Reinforcements.DropSeconds });
            u.Phase = UnitPhase.Recovery;   // nothing to do until it lands
            u.PhaseEndsAt = now + Rules.Reinforcements.DropSeconds;
            sim.Emit(EventType.DropStarted, null, u.Id, new DropInfo { From = u.Position, To = landing, Seconds = Rules.Reinforcements.DropSeconds });
        }

        /// <summary>A dropping unit lands where it was headed and is ready once its phase runs out.</summary>
        internal void EndDrop(Unit u, DropState drop)
        {
            u.RemoveState(drop);
            u.Position = Terrain.OnGround(sim.FreeSpotNear(u, drop.To, drop.To, false));
            sim.Emit(EventType.MoveEnded, u.Id, null, new MoveEndedInfo { Position = u.Position });
        }

        /// <summary>Hit on the way down: it falls the rest of the way, with the fall's stun and damage, credited to 'source'.</summary>
        internal void KnockOutOfDrop(Unit u, Unit source)
        {
            var drop = u.States.OfType<DropState>().FirstOrDefault();
            if (drop == null || !u.IsAlive) return;
            u.RemoveState(drop);
            Vector3 landing = Terrain.OnGround(sim.FreeSpotNear(u, drop.To, drop.To, false));
            sim.StartFall(u, landing, u.Position.y - landing.y, 0f, source, false);
        }

        /// <summary>Does this unit fight up close? Its basic attack is melee (or, with none, most of its attacks are).</summary>
        public static bool PrefersMelee(Unit u)
        {
            var basic = u.Actions.Find(a => a != null && a.Id == u.BasicAttackId);
            if (basic != null) return !basic.IsRanged;
            var attacks = u.Actions.FindAll(a => a != null && a.Targeting == TargetType.Enemy && a.Damage > 0f);
            return attacks.Count > 0 && attacks.Count(a => !a.IsRanged) * 2 >= attacks.Count;
        }

        /// <summary>The default drop target for a melee unit: the enemy of its team with the least health left (as a share).</summary>
        public Unit DefaultDropTarget(Unit u)
        {
            if (!PrefersMelee(u)) return null;
            return sim.State.Units.Where(o => o.IsAlive && o.Team != u.Team).OrderBy(o => o.Health / Mathf.Max(1f, o.MaxHealth)).ThenBy(o => o.Id).FirstOrDefault();
        }

        /// <summary>Where 'u' lands: near the unit its AI picks (melee), else an open spot clear of everyone (ranged).</summary>
        private Vector3 DropPoint(Unit u)
        {
            var pref = sim.EnemyAI as IDropPreference;
            var near = pref != null ? pref.DropNear(sim, u) : DefaultDropTarget(u);
            if (near != null && near.IsAlive)
            {
                for (int i = 0; i < 24; i++)
                {
                    float ang = sim.RandomValue() * Mathf.PI * 2f, dist = Mathf.Lerp(1.5f, Mathf.Max(1.5f, Rules.Reinforcements.MeleeDropDistance), sim.RandomValue());
                    var p = sim.WalkablePointNear(near.Position + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist, near.Position);
                    if (InArea(p) && Flat(p, near.Position) <= Rules.Reinforcements.MeleeDropDistance + 0.05f && !Crowded(p, u)) return p;
                }
                return near.Position + Vector3.forward * 1.5f;
            }
            return OpenSpot(u, Rules.Reinforcements.RangedDropClearance);
        }

        /// <summary>A random open spot on the map at least 'clearance' from every unit (else the clearest of those tried).</summary>
        public Vector3 OpenSpot(Unit u, float clearance)
        {
            Vector3 best = Vector3.zero; float bestClear = -1f;
            for (int i = 0; i < 40; i++)
            {
                var a = Terrain.AreaMin + Vector2.one * 2f; var b = Terrain.AreaMax - Vector2.one * 2f;
                var p = sim.WalkablePointNear(new Vector3(Mathf.Lerp(a.x, b.x, sim.RandomValue()), 0f, Mathf.Lerp(a.y, b.y, sim.RandomValue())), Vector3.zero);
                if (!InArea(p)) continue;
                float clear = sim.State.Units.Where(o => o.IsAlive && o != u).Select(o => Flat(p, o.Position)).DefaultIfEmpty(float.MaxValue).Min();
                if (clear >= clearance) return p;
                if (clear > bestClear) { bestClear = clear; best = p; }
            }
            return best;
        }

        private bool InArea(Vector3 p)
        {
            return p.x >= Terrain.AreaMin.x && p.x <= Terrain.AreaMax.x && p.z >= Terrain.AreaMin.y && p.z <= Terrain.AreaMax.y;
        }

        private bool Crowded(Vector3 p, Unit u)
        {
            return sim.State.Units.Any(o => o.IsAlive && o != u && Flat(p, o.Position) < o.BodyRadius + u.BodyRadius + 0.2f);
        }

        private static float Flat(Vector3 a, Vector3 b) { a.y = b.y = 0f; return Vector3.Distance(a, b); }
    }
}
